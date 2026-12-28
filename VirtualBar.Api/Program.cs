using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;
using Serilog;
using VirtualBar.Api.Extensions;
using VirtualBar.Api.Middleware;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Infrastructure;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, config) =>
    config.ReadFrom.Configuration(context.Configuration)
          .Enrich.FromLogContext());

// EF Core 10 logs a connection open that a client's cancellation interrupted at Debug, and an error it expects (startup
// checking whether a new database exists) at Debug too; only a real failure is an error (#194).
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddIdentity<AppUser, IdentityRole<Guid>>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = true;

    options.User.RequireUniqueEmail = true;

    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

    options.SignIn.RequireConfirmedEmail =
        builder.Configuration.GetValue<bool?>("Identity:RequireConfirmedEmail")
        ?? !builder.Environment.IsDevelopment();
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// Identity signs the confirmation and reset tokens in the emails with the Data Protection keys. By default they live in
// the user profile, which a container loses on every restart and deploy, and which two instances do not share: every
// link sent before is then refused. The database keeps them for every restart and every instance (#187). The fixed
// name keeps them valid whatever path the app runs from.
builder.Services.AddDataProtection()
    .SetApplicationName("VirtualBar")
    .PersistKeysToDbContext<AppDbContext>();

var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("Jwt:Key is not configured.");

if (Encoding.UTF8.GetByteCount(jwtKey) < 32 || jwtKey.Contains("CHANGE_THIS", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException(
        "Jwt:Key must be a unique, high-entropy secret of at least 32 bytes. Replace the placeholder value.");

// The pickup directory writes every email to disk instead of sending it: fine for development and the E2E tests,
// but anywhere else nobody would get their confirmation or reset emails, and the links would sit in files.
if (!builder.Environment.IsDevelopment() && !string.IsNullOrWhiteSpace(builder.Configuration["Email:PickupDirectory"]))
    throw new InvalidOperationException(
        "Email:PickupDirectory is for development only. Remove it to send emails over SMTP.");

// The E2E suite's own endpoints (#215, E2eEndpoints) end an auction at once: anywhere but a development machine or the
// E2E workflow they would let any collector close any auction.
var e2eEnabled = builder.Configuration.GetValue<bool>(E2eEndpoints.EnabledSetting);

if (!builder.Environment.IsDevelopment() && e2eEnabled)
    throw new InvalidOperationException(
        $"{E2eEndpoints.EnabledSetting} is for development and the E2E tests only. Remove it.");

// A deal rating shows at the latest when its window closes (#128): 0 days would show every rating at once, and a
// window of years would keep them hidden, so a mistyped value stops the app instead.
var ratingWindowDays = builder.Configuration.GetValue<int?>($"{DealRatingOptions.SectionName}:RatingWindowDays")
    ?? DealRatingOptions.DefaultRatingWindowDays;

if (ratingWindowDays is < DealRatingOptions.MinRatingWindowDays or > DealRatingOptions.MaxRatingWindowDays)
    throw new InvalidOperationException(
        $"{DealRatingOptions.SectionName}:RatingWindowDays must be between {DealRatingOptions.MinRatingWindowDays} and {DealRatingOptions.MaxRatingWindowDays} days.");

// The auctions' settings (#215): a mistyped limit, duration or deadline stops the app instead of reaching an auction.
if (AuctionOptions.From(builder.Configuration).Validate() is { } auctionSettingsError)
    throw new InvalidOperationException(auctionSettingsError);

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ValidateIssuer = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidateAudience = true,
        ValidAudience = builder.Configuration["Jwt:Audience"],
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero
    };

    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            var userManager = context.HttpContext.RequestServices
                .GetRequiredService<UserManager<AppUser>>();

            var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var tokenStamp = context.Principal?.FindFirstValue(AuthService.SecurityStampClaim);

            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(tokenStamp))
            {
                context.Fail("Invalid token.");
                return;
            }

            var user = await userManager.FindByIdAsync(userId);
            if (user is null)
            {
                context.Fail("Invalid token.");
                return;
            }

            var currentStamp = await userManager.GetSecurityStampAsync(user);
            if (!string.Equals(currentStamp, tokenStamp, StringComparison.Ordinal))
                context.Fail("Token has been revoked.");
        }
    };
});

builder.Services.AddAuthorization();

// 10 auth requests a minute per IP (the client's, behind a proxy with ForwardedHeaders:Enabled, #186). The E2E workflow raises it, because the whole Playwright suite
// registers and logs in from one machine; nothing else sets it.
var authPermitLimit = builder.Configuration.GetValue<int?>("RateLimiting:AuthPermitLimit") ?? 10;

// The limiter refuses a limit below 1, but only once it is created, on the first request: the app would start, and
// every login and registration would answer 500 (#292).
if (authPermitLimit < 1)
    throw new InvalidOperationException("RateLimiting:AuthPermitLimit must be above 0.");

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter()));

builder.Services.AddInfrastructure(builder.Configuration);

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:5173"];

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials());
});

builder.Services.AddOpenApi();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();

    var adminEmail = app.Configuration["AdminEmail"];
    if (!string.IsNullOrWhiteSpace(adminEmail))
    {
        var adminUser = await db.Users.FirstOrDefaultAsync(u => u.Email == adminEmail);
        if (adminUser is not null && (!adminUser.IsAdmin || !adminUser.EmailConfirmed))
        {
            adminUser.IsAdmin = true;
            adminUser.EmailConfirmed = true;
            await db.SaveChangesAsync();
        }
    }

    await DistillerySeeder.SeedDistilleriesAsync(db);
    await ProductSeeder.SeedProductsAsync(
        db,
        scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(ProductSeeder)));
}

var uploadsPath = Path.Combine(
    app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"),
    "uploads", "bottles");
Directory.CreateDirectory(uploadsPath);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

// Behind a reverse proxy (Azure App Service, Container Apps) every request comes from the proxy's address, over http.
// ForwardedHeaders:Enabled reads the client's address and scheme from the X-Forwarded-For and X-Forwarded-Proto headers
// the proxy adds, first in the pipeline, so the auth rate limit and the request log see each client (#186). Only the
// last address is taken, the one the proxy appended: an X-Forwarded-For a client sends itself cannot pick its partition.
// Any proxy is trusted, so it stays off where the app is reachable without one: dotnet run, the tests, a bare container.
if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled"))
{
    var forwardedHeaders = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        ForwardLimit = 1,
    };
    forwardedHeaders.KnownIPNetworks.Clear();
    forwardedHeaders.KnownProxies.Clear();
    app.UseForwardedHeaders(forwardedHeaders);
}

app.UseCors();

app.UseMiddleware<RequestResponseLoggingMiddleware>();
app.UseMiddleware<GlobalExceptionMiddleware>();

app.UseStaticFilesOfWebApp();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

if (e2eEnabled)
    app.MapE2eEndpoints();

app.MapWebApp();

await app.RunAsync();

// VirtualBar.HttpTests starts the whole app through WebApplicationFactory<Program>, which needs the class
// generated for these top-level statements to be public.
public partial class Program { }
