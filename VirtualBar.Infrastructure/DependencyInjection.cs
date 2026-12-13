using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Entities;
using VirtualBar.Application.Options;
using VirtualBar.Infrastructure.Decorators;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;
using VirtualBar.Infrastructure.Services.Pricing;

namespace VirtualBar.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();

        services.Configure<EmailSettings>(configuration.GetSection("Email"));
        services.AddScoped<IEmailService, EmailService>();

        services.AddScoped<ICurrentUser, CurrentUserService>();
        services.AddScoped<AuthService>();
        services.AddScoped<IAuthService>(sp => new AuthValidationDecorator(
            sp.GetRequiredService<AuthService>(),
            sp.GetRequiredService<UserManager<AppUser>>(),
            sp.GetRequiredService<SignInManager<AppUser>>(),
            sp.GetRequiredService<ICurrentUser>(),
            sp.GetRequiredService<ILogger<AuthValidationDecorator>>()));

        services.AddScoped<BottleService>();
        services.AddScoped<IBottleService>(sp => new BottleValidationDecorator(
            sp.GetRequiredService<BottleService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<BottleLikeService>();
        services.AddScoped<IBottleLikeService>(sp => new BottleLikeValidationDecorator(
            sp.GetRequiredService<BottleLikeService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<BottleCommentService>();
        services.AddScoped<IBottleCommentService>(sp => new BottleCommentValidationDecorator(
            sp.GetRequiredService<BottleCommentService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<BottleReviewService>();
        services.AddScoped<IBottleReviewService>(sp => new BottleReviewValidationDecorator(
            sp.GetRequiredService<BottleReviewService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<UserFollowService>();
        services.AddScoped<IUserFollowService>(sp => new UserFollowValidationDecorator(
            sp.GetRequiredService<UserFollowService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<MessageService>();
        services.AddScoped<IMessageService>(sp => new MessageValidationDecorator(
            sp.GetRequiredService<MessageService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));


        services.AddScoped<BottleImageService>();
        services.AddScoped<IBottleImageService>(sp => new BottleImageValidationDecorator(
            sp.GetRequiredService<BottleImageService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<ProductLookupService>();
        services.AddScoped<IProductLookupService>(sp =>
            new ProductValidationDecorator(
                sp.GetRequiredService<ProductLookupService>(),
                sp.GetRequiredService<ILogger<ProductValidationDecorator>>()));

        services.AddScoped<ProductCatalogService>();
        services.AddScoped<IProductCatalogService>(sp => new ProductCatalogValidationDecorator(
            sp.GetRequiredService<ProductCatalogService>(),
            sp.GetRequiredService<AppDbContext>()));

        services.AddScoped<ProductBarcodeService>();
        services.AddScoped<IProductBarcodeService>(sp => new ProductBarcodeValidationDecorator(
            sp.GetRequiredService<ProductBarcodeService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<ProductAdminService>();
        services.AddScoped<IProductAdminService>(sp => new ProductAdminValidationDecorator(
            sp.GetRequiredService<ProductAdminService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<ProductRequestService>();
        services.AddScoped<IProductRequestService>(sp => new ProductRequestValidationDecorator(
            sp.GetRequiredService<ProductRequestService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<UserProfileService>();
        services.AddScoped<IUserProfileService>(sp => new UserProfileValidationDecorator(
            sp.GetRequiredService<UserProfileService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<NewsService>();
        services.AddScoped<INewsService>(sp => new NewsValidationDecorator(
            sp.GetRequiredService<NewsService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<FeedService>();
        services.AddScoped<IFeedService>(sp => new FeedValidationDecorator(
            sp.GetRequiredService<FeedService>()));

        services.AddScoped<NotificationService>();
        services.AddScoped<INotificationService>(sp => new NotificationValidationDecorator(
            sp.GetRequiredService<NotificationService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<BadgeService>();
        services.AddScoped<IBadgeService>(sp => new BadgeValidationDecorator(
            sp.GetRequiredService<BadgeService>(),
            sp.GetRequiredService<AppDbContext>()));

        services.AddScoped<WishListService>(sp => new WishListService(
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>(),
            sp.GetRequiredService<IWebHostEnvironment>()));
        services.AddScoped<IWishListService>(sp => new WishListValidationDecorator(
            sp.GetRequiredService<WishListService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<DistilleryService>();
        services.AddScoped<IDistilleryService>(sp => new DistilleryValidationDecorator(
            sp.GetRequiredService<DistilleryService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>(),
            sp.GetRequiredService<ILogger<DistilleryValidationDecorator>>()));

        services.AddScoped<OfferService>();
        services.AddScoped<IOfferService>(sp => new OfferValidationDecorator(
            sp.GetRequiredService<OfferService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.Configure<DealRatingOptions>(configuration.GetSection(DealRatingOptions.SectionName));
        services.AddScoped<DealRatingService>();
        services.AddScoped<IDealRatingService>(sp => new DealRatingValidationDecorator(
            sp.GetRequiredService<DealRatingService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>(),
            sp.GetRequiredService<IOptions<DealRatingOptions>>()));

        // --- Auctions (#215) ---
        services.Configure<AuctionOptions>(configuration.GetSection(AuctionOptions.SectionName));

        services.AddScoped<AuctionService>();
        services.AddScoped<IAuctionService>(sp => new AuctionValidationDecorator(
            sp.GetRequiredService<AuctionService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>(),
            sp.GetRequiredService<IOptions<AuctionOptions>>(),
            sp.GetRequiredService<TimeProvider>()));

        services.AddScoped<AuctionDealService>();
        services.AddScoped<IAuctionDealService>(sp => new AuctionDealValidationDecorator(
            sp.GetRequiredService<AuctionDealService>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<ICurrentUser>(),
            sp.GetRequiredService<TimeProvider>()));

        // The job closes ended auctions and runs the deals' deadlines, each run in a scope of its own.
        services.AddScoped<IAuctionCloser, AuctionCloser>();
        services.AddHostedService<AuctionCloseJob>();

        // Ends an auction now for the E2E suite; its endpoint is mapped only with E2E:Enabled (Development only).
        services.AddScoped<IE2eAuctionService, E2eAuctionService>();

        // --- Collection value (bottle price estimation) ---
        services.Configure<PricingOptions>(configuration.GetSection(PricingOptions.SectionName));
        services.Configure<AnthropicOptions>(configuration.GetSection(AnthropicOptions.SectionName));
        services.Configure<InternalProviderOptions>(configuration.GetSection(InternalProviderOptions.SectionName));

        // Shared daily spend cap for billed Anthropic calls — consumed by the provider and the pre-warm job.
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<AnthropicDailyCallBudget>();

        services.AddHttpClient<ClaudeMarketResearchProvider>((sp, client) =>
        {
            var anthropic = sp.GetRequiredService<IOptions<AnthropicOptions>>().Value;

            if (!string.IsNullOrWhiteSpace(anthropic.BaseUrl))
                client.BaseAddress = new Uri(anthropic.BaseUrl);

            if (!string.IsNullOrWhiteSpace(anthropic.ApiKey))
                client.DefaultRequestHeaders.Add("x-api-key", anthropic.ApiKey);

            if (!string.IsNullOrWhiteSpace(anthropic.AnthropicVersion))
                client.DefaultRequestHeaders.Add("anthropic-version", anthropic.AnthropicVersion);
        });

        services.AddScoped<InternalMarketPriceProvider>();

        services.AddScoped<PriceEstimationService>();
        services.AddScoped<IPriceEstimationService>(sp => new PriceEstimationValidationDecorator(
            sp.GetRequiredService<PriceEstimationService>(),
            sp.GetRequiredService<ICurrentUser>()));

        services.AddScoped<PriceSnapshotPruneService>();
        services.AddScoped<IPriceSnapshotPruneService>(sp => new PriceSnapshotPruneValidationDecorator(
            sp.GetRequiredService<PriceSnapshotPruneService>(),
            sp.GetRequiredService<ICurrentUser>()));

        // Pre-warm: a periodic hosted job researches the top-N most-owned stale bottles within budget.
        services.AddScoped<PreWarmWorker>();
        services.AddHostedService<PreWarmRefreshJob>();

        return services;
    }
}
