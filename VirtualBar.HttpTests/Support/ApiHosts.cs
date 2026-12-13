using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.HttpTests.Support;

/// <summary>
/// The app in each configuration the tests need, started on first use and shared by every test class (see
/// <see cref="ApiCollection"/>). All of them use one throwaway database: the first host's startup creates it
/// (migrations + seeders, exactly as in production) and it is dropped when the run ends. Tests keep out of each
/// other's way by registering collectors with unique emails (<see cref="AuthApi.NewEmail"/>).
/// </summary>
public sealed class ApiHosts : IAsyncLifetime
{
    // Always a name of our own: the drop at the end can never reach the development database.
    private readonly string _database = $"VirtualBar_HttpTests_{Guid.NewGuid():N}";

    private readonly List<ApiFactory> _started = [];

    private readonly Lazy<ApiFactory> _confirmationOn;

    private readonly Lazy<ApiFactory> _confirmationOff;

    private readonly Lazy<ApiFactory> _emailUnreachable;

    private readonly Lazy<ApiFactory> _e2eEnabled;

    private readonly Lazy<ApiFactory> _withWebApp;

    private readonly Lazy<ApiFactory> _behindProxy;

    private readonly Lazy<ApiFactory> _behindProxyWithoutForwardedHeaders;

    private readonly List<FreshUserProfile> _profiles = [];

    private readonly Lazy<ApiFactory> _container;

    private readonly Lazy<ApiFactory> _otherContainer;

    public ApiHosts()
    {
        _confirmationOn = new(() => Start(new Dictionary<string, string>
        {
            ["Identity:RequireConfirmedEmail"] = "true",
        }));

        _confirmationOff = new(() => Start(new Dictionary<string, string>
        {
            ["Identity:RequireConfirmedEmail"] = "false",
        }));

        _e2eEnabled = new(() => Start(new Dictionary<string, string>
        {
            ["Identity:RequireConfirmedEmail"] = "false",
            ["E2E:Enabled"] = "true",
        }));

        // Port 1 on the loopback address refuses the connection at once, so every email fails as with an SMTP outage.
        _emailUnreachable = new(() => Start(new Dictionary<string, string>
        {
            ["Identity:RequireConfirmedEmail"] = "true",
            ["Email:PickupDirectory"] = "",
            ["Email:SmtpHost"] = "127.0.0.1",
            ["Email:SmtpPort"] = "1",
        }));

        _withWebApp = new(() =>
        {
            var factory = Start(new Dictionary<string, string>
            {
                ["Identity:RequireConfirmedEmail"] = "false",
            });
            WebAppBuild.WriteTo(factory.WebRoot);
            return factory;
        });

        _behindProxy = new(() => StartBehindProxy(forwardedHeaders: true));
        _behindProxyWithoutForwardedHeaders = new(() => StartBehindProxy(forwardedHeaders: false));
        _container = new(StartInContainer);
        _otherContainer = new(StartInContainer);
    }

    /// <summary>As in production: a new account has to confirm its email before it can log in.</summary>
    public ApiFactory ConfirmationOn => _confirmationOn.Value;

    /// <summary>As in Development and the E2E suite: a new account can log in straight away.</summary>
    public ApiFactory ConfirmationOff => _confirmationOff.Value;

    /// <summary>As the E2E workflow runs the app: confirmation off and <c>E2E:Enabled</c>, which maps the suite's endpoints (#215).</summary>
    public ApiFactory E2eEnabled => _e2eEnabled.Value;

    /// <summary>Confirmation on, and no email can be sent: the SMTP server refuses every connection.</summary>
    public ApiFactory EmailUnreachable => _emailUnreachable.Value;

    /// <summary>As in the Docker image: the web root holds a build of the React app (#185).</summary>
    public ApiFactory WithWebApp => _withWebApp.Value;

    /// <summary>The auth rate limit allows <see cref="AuthPermitLimitBehindProxy"/> requests a minute.</summary>
    public const int AuthPermitLimitBehindProxy = 3;

    /// <summary>
    /// Behind a reverse proxy, as on Azure: every request comes from <see cref="ProxyConnection.Address"/>, and
    /// <c>ForwardedHeaders:Enabled</c> reads the client's address from <c>X-Forwarded-For</c> (#186). The auth rate
    /// limit is low enough to reach.
    /// </summary>
    public ApiFactory BehindProxy => _behindProxy.Value;

    /// <summary>The same proxy without <c>ForwardedHeaders:Enabled</c>, the default.</summary>
    public ApiFactory BehindProxyWithoutForwardedHeaders => _behindProxyWithoutForwardedHeaders.Value;

    /// <summary>
    /// As the app runs in a container: confirmation on, and a user profile of its own that starts empty
    /// (<see cref="FreshUserProfile"/>, #187).
    /// </summary>
    public ApiFactory Container => _container.Value;

    /// <summary>
    /// Another container on the same database, like the app after a restart or a deploy, or a second instance (#187).
    /// </summary>
    public ApiFactory OtherContainer => _otherContainer.Value;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var factory in _started)
            await factory.DisposeAsync();

        foreach (var profile in _profiles)
            profile.Delete();

        if (_started.Count > 0)
            await DropDatabaseAsync();
    }

    private ApiFactory StartInContainer()
    {
        var profile = new FreshUserProfile();
        _profiles.Add(profile);

        return Start(
            new Dictionary<string, string>
            {
                ["Identity:RequireConfirmedEmail"] = "true",
            },
            services => services.AddSingleton<IPostConfigureOptions<KeyManagementOptions>>(profile));
    }

    private ApiFactory StartBehindProxy(bool forwardedHeaders) => Start(
        new Dictionary<string, string>
        {
            ["Identity:RequireConfirmedEmail"] = "false",
            ["ForwardedHeaders:Enabled"] = forwardedHeaders ? "true" : "false",
            ["RateLimiting:AuthPermitLimit"] = AuthPermitLimitBehindProxy.ToString(),
        },
        services => services.AddTransient<IStartupFilter, ProxyConnection>());

    private ApiFactory Start(
        IReadOnlyDictionary<string, string> settings,
        Action<IServiceCollection>? configureServices = null)
    {
        if (TestSqlServer.UnreachableReason is { } reason)
            throw new InvalidOperationException($"The HTTP tests need SQL Server: {reason}.");

        var factory = new ApiFactory(
            TestSqlServer.ForDatabase(_database), settings, configureServices: configureServices);
        _started.Add(factory);
        return factory;
    }

    private async Task DropDatabaseAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(TestSqlServer.ForDatabase(_database))
            .Options;

        await using var db = new AppDbContext(options);
        await db.Database.EnsureDeletedAsync();
    }
}
