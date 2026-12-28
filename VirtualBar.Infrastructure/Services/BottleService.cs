using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Bottles;
using VirtualBar.Application.DTOs.ProductRequests;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

public sealed class BottleService(
    AppDbContext db,
    ICurrentUser currentUser,
    INotificationService notificationService,
    IBadgeService badgeService,
    IProductRequestService productRequestService,
    ILogger<BottleService> logger,
    IOptions<DealRatingOptions> dealRatingOptions) : IBottleService
{
    public async Task<Result<List<BottleDto>>> GetBottlesByUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var bottles = await db.Bottles
            .Where(b => b.UserId == userId && !b.IsDeleted)
            .Include(b => b.Images.Where(i => !i.IsDeleted).OrderBy(i => i.SortOrder))
            .Include(b => b.Likes)
            .Include(b => b.Comments.Where(c => !c.IsDeleted))
            .Include(b => b.Reviews.Where(r => !r.IsDeleted))
            .Include(b => b.User)
            .Include(b => b.Distillery)
            .Include(b => b.AcquiredFromOffer!).ThenInclude(o => o.Seller)
            .Include(b => b.AcquiredFromAuctionDeal!).ThenInclude(d => d.Auction).ThenInclude(a => a.Seller)
            .Include(b => b.Product!).ThenInclude(p => p.Distillery)
            .OrderBy(b => b.DisplayOrder)
            .ThenByDescending(b => b.CreatedAt)
            .ToListAsync(cancellationToken);

        return Result<List<BottleDto>>.Ok(await WithAuctionsAsync(
            bottles.Select(b => ForViewer(MapToDto(
                b,
                b.Likes.Count,
                b.Comments.Count,
                b.Reviews.Any() ? Math.Round(b.Reviews.Average(r => (double)r.Score), 1) : (double?)null,
                b.Reviews.Count,
                b.User.DisplayName))).ToList(),
            cancellationToken));
    }

    public async Task<Result<BottleDto>> GetBottleByIdAsync(Guid bottleId, CancellationToken cancellationToken)
    {
        var bottle = await db.Bottles
            .Include(b => b.Images.Where(i => !i.IsDeleted).OrderBy(i => i.SortOrder))
            .Include(b => b.Likes)
            .Include(b => b.Comments.Where(c => !c.IsDeleted))
            .Include(b => b.Reviews.Where(r => !r.IsDeleted))
            .Include(b => b.User)
            .Include(b => b.Distillery)
            .Include(b => b.AcquiredFromOffer!).ThenInclude(o => o.Seller)
            .Include(b => b.AcquiredFromAuctionDeal!).ThenInclude(d => d.Auction).ThenInclude(a => a.Seller)
            .Include(b => b.Product!).ThenInclude(p => p.Distillery)
            .FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);

        if (bottle is null)
            return Result<BottleDto>.NotFound("Bottle not found.");

        var dto = ForViewer(MapToDto(
            bottle,
            bottle.Likes.Count,
            bottle.Comments.Count,
            bottle.Reviews.Any() ? Math.Round(bottle.Reviews.Average(r => (double)r.Score), 1) : (double?)null,
            bottle.Reviews.Count,
            bottle.User.DisplayName));

        return Result<BottleDto>.Ok((await WithAuctionsAsync([dto], cancellationToken))[0]);
    }

    public async Task<Result<BottleDto>> AddBottleAsync(AddBottleRequest request, CancellationToken cancellationToken)
    {
        var bottle = new Bottle
        {
            UserId = currentUser.UserId,
            Name = request.Name,
            DistilleryId = request.DistilleryId,
            Region = request.Region,
            Country = request.Country,
            Category = request.Category,
            Age = request.Age,
            VintageYear = request.VintageYear,
            AbvPercent = request.AbvPercent,
            VolumeMl = request.VolumeMl,
            Barcode = BarcodeFormat.Normalize(request.Barcode),
            Condition = request.Condition,
            Quantity = request.Quantity,
            Description = request.Description,
            IsLimited = request.IsLimited
        };

        var catalogMiss = false;

        if (request.ProductId is Guid productId)
        {
            bottle.ProductId = productId;
            bottle.VintageYear ??= await db.Products
                .Where(p => p.Id == productId)
                .Select(p => p.VintageYear)
                .FirstOrDefaultAsync(cancellationToken);
        }
        else
        {
            var distilleryName = request.DistilleryId is Guid distilleryId
                ? await db.Distilleries
                    .Where(d => d.Id == distilleryId && !d.IsDeleted)
                    .Select(d => d.Name)
                    .FirstOrDefaultAsync(cancellationToken)
                : null;

            var canonicalKey = ProductKey.For(distilleryName, request.Name, request.Category, request.Age, null, request.VolumeMl);

            var match = await db.Products
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.CanonicalKey == canonicalKey && !p.IsDeleted, cancellationToken);

            if (match is not null)
            {
                bottle.ProductId = match.Id;
                bottle.VintageYear ??= match.VintageYear;
            }
            else
            {
                catalogMiss = true;
            }
        }

        db.Bottles.Add(bottle);
        await RecordBarcodeAsync(bottle, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        var followerIds = await db.UserFollows
            .Where(f => f.FollowedId == currentUser.UserId)
            .Select(f => f.FollowerId)
            .ToListAsync(cancellationToken);

        var notificationName = await BottleNotificationName.OfAsync(db, bottle, cancellationToken);
        await notificationService.CreateBulkAsync(followerIds, NotificationType.NewBottleFromFollowing, bottle.Id, notificationName, cancellationToken);

        await badgeService.EvaluateAsync(currentUser.UserId, BadgeTrigger.BottleAdded, cancellationToken);

        if (catalogMiss)
        {
            try
            {
                await productRequestService.CreateAsync(new CreateProductRequestRequest
                {
                    Name = request.Name,
                    DistilleryId = request.DistilleryId,
                    Category = request.Category,
                    Age = request.Age,
                    AbvPercent = request.AbvPercent,
                    VolumeMl = request.VolumeMl,
                    // The approved product gets it, so the next scan of this barcode finds the product (#49).
                    Barcode = bottle.Barcode,
                    Country = request.Country,
                    Region = request.Region,
                    // A vintage named in the bottle's name is the product's vintage (a missing vintage of a line,
                    // #59); one the name does not show would fail the request's year rule and lose the request.
                    VintageYear = bottle.VintageYear is int vintage && ProductYears.InName(request.Name, vintage)
                        ? vintage
                        : null,
                    SourceBottleId = bottle.Id,
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Auto product request failed for bottle {BottleId}", bottle.Id);
            }
        }

        return Result<BottleDto>.Ok(MapToDto(bottle));
    }

    public async Task<Result<BottleDto>> UpdateBottleAsync(Guid bottleId, UpdateBottleRequest request, CancellationToken cancellationToken)
    {
        var bottle = await db.Bottles
            .Include(b => b.AcquiredFromOffer!).ThenInclude(o => o.Seller)
            .Include(b => b.AcquiredFromAuctionDeal!).ThenInclude(d => d.Auction).ThenInclude(a => a.Seller)
            .FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);

        bottle!.Name = request.Name;
        bottle.DistilleryId = request.DistilleryId;
        bottle.ProductId = request.ProductId;
        bottle.Region = request.Region;
        bottle.Country = request.Country;
        bottle.Category = request.Category;
        bottle.Age = request.Age;
        bottle.VintageYear = request.VintageYear;
        bottle.AbvPercent = request.AbvPercent;
        bottle.VolumeMl = request.VolumeMl;
        bottle.Barcode = BarcodeFormat.Normalize(request.Barcode);
        bottle.Condition = request.Condition;
        bottle.Quantity = request.Quantity;
        bottle.Description = request.Description;
        bottle.IsLimited = request.IsLimited;
        bottle.UpdatedAt = DateTime.UtcNow;

        await RecordBarcodeAsync(bottle, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        var likesCount = await db.BottleLikes.CountAsync(l => l.BottleId == bottleId, cancellationToken);
        var commentsCount = await db.BottleComments.CountAsync(c => c.BottleId == bottleId && !c.IsDeleted, cancellationToken);
        var reviewsCount = await db.BottleReviews.CountAsync(r => r.BottleId == bottleId && !r.IsDeleted, cancellationToken);
        var averageScore = reviewsCount == 0
            ? (double?)null
            : Math.Round(await db.BottleReviews
                .Where(r => r.BottleId == bottleId && !r.IsDeleted)
                .AverageAsync(r => (double)r.Score, cancellationToken), 1);

        return Result<BottleDto>.Ok(MapToDto(bottle, likesCount, commentsCount, averageScore, reviewsCount));
    }

    public async Task<Result<bool>> RemoveBottleAsync(Guid bottleId, CancellationToken cancellationToken)
    {
        var bottle = await db.Bottles
            .FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);

        bottle!.IsDeleted = true;
        bottle.DeletedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);

        return Result<bool>.Ok(true);
    }

    public async Task<Result<bool>> ReorderBottlesAsync(ReorderBottlesRequest request, CancellationToken cancellationToken)
    {
        var bottles = await db.Bottles
            .Where(b => b.UserId == currentUser.UserId && !b.IsDeleted)
            .ToListAsync(cancellationToken);

        var orderById = new Dictionary<Guid, int>(request.BottleIds.Count);
        for (var i = 0; i < request.BottleIds.Count; i++)
            orderById[request.BottleIds[i]] = i;

        // Bottles missing from the request (e.g. added from another tab mid-drag) keep their
        // relative order after the explicitly listed ones instead of colliding at position 0.
        var next = request.BottleIds.Count;
        var unlisted = bottles
            .Where(b => !orderById.ContainsKey(b.Id))
            .OrderBy(b => b.DisplayOrder)
            .ThenByDescending(b => b.CreatedAt);

        foreach (var bottle in unlisted)
            orderById[bottle.Id] = next++;

        var now = DateTime.UtcNow;
        foreach (var bottle in bottles)
        {
            bottle.DisplayOrder = orderById[bottle.Id];
            bottle.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);

        return Result<bool>.Ok(true);
    }

    public async Task<Result<bool>> ListForSaleAsync(Guid bottleId, ListForSaleRequest request, CancellationToken cancellationToken)
    {
        var bottle = await db.Bottles
            .FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);

        bottle!.IsForSale = true;
        bottle.ForSaleQuantity = request.Quantity;
        bottle.AskingPrice = request.AskingPrice;
        bottle.Currency = SupportedCurrencies.ToCode(request.Currency);
        bottle.ForSaleAt = DateTime.UtcNow;
        bottle.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);

        var followerIds = await db.UserFollows
            .Where(f => f.FollowedId == currentUser.UserId)
            .Select(f => f.FollowerId)
            .ToListAsync(cancellationToken);

        var notificationName = await BottleNotificationName.OfAsync(db, bottle, cancellationToken);
        await notificationService.CreateBulkAsync(followerIds, NotificationType.BottleListedForSale, bottle.Id, notificationName, cancellationToken);

        var matchingUserIds = await WishListMatching.CollectorsWishingForAsync(
            db, currentUser.UserId, bottle.Category, bottle.DistilleryId, bottle.ProductId, cancellationToken);

        await notificationService.CreateBulkAsync(matchingUserIds, NotificationType.WishListMatch, bottle.Id, notificationName, cancellationToken);

        await badgeService.EvaluateAsync(currentUser.UserId, BadgeTrigger.BottleListed, cancellationToken);

        return Result<bool>.Ok(true);
    }

    public async Task<Result<bool>> UnlistFromSaleAsync(Guid bottleId, CancellationToken cancellationToken)
    {
        var bottle = await db.Bottles
            .FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);

        bottle!.IsForSale = false;
        bottle.ForSaleQuantity = 0;
        bottle.AskingPrice = null;
        bottle.Currency = null;
        bottle.ForSaleAt = null;
        bottle.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);

        return Result<bool>.Ok(true);
    }

    public async Task<Result<List<BottleDto>>> GetMarketplaceAsync(MarketplaceQuery query, CancellationToken cancellationToken)
    {
        var q = db.Bottles
            .Where(b => !b.IsDeleted && b.IsForSale)
            .Include(b => b.Images.Where(i => !i.IsDeleted).OrderBy(i => i.SortOrder))
            .Include(b => b.Likes)
            .Include(b => b.Comments.Where(c => !c.IsDeleted))
            .Include(b => b.Reviews.Where(r => !r.IsDeleted))
            .Include(b => b.User)
            .Include(b => b.Distillery)
            .Include(b => b.AcquiredFromOffer!).ThenInclude(o => o.Seller)
            .Include(b => b.AcquiredFromAuctionDeal!).ThenInclude(d => d.Auction).ThenInclude(a => a.Seller)
            .Include(b => b.Product!).ThenInclude(p => p.Distillery)
            .AsQueryable();

        if (query.Search != null)
            q = q.Where(b => b.Name.Contains(query.Search)
                || (b.Distillery != null
                && b.Distillery.Name.Contains(query.Search)));

        if (query.Category != null)
            q = q.Where(b => b.Category == query.Category);

        q = query.Sort switch
        {
            "price_asc"  => q.OrderBy(b => b.AskingPrice),
            "price_desc" => q.OrderByDescending(b => b.AskingPrice),
            _            => q.OrderByDescending(b => b.CreatedAt),
        };

        var bottles = await q.ToListAsync(cancellationToken);

        // Each seller's ratings in short (#128): the marketplace is for logged-in collectors, so it may show them.
        var ratings = await DealRatingQueries.SummariesAsync(
            db, bottles.Select(b => b.UserId).Distinct().ToList(), DateTime.UtcNow, dealRatingOptions.Value.RatingWindow, cancellationToken);

        return Result<List<BottleDto>>.Ok(await WithAuctionsAsync(
            bottles
            .Select(b =>
            {
                var dto = MapToDto(
                    b,
                    b.Likes.Count,
                    b.Comments.Count,
                    b.Reviews.Any() ? Math.Round(b.Reviews.Average(r => (double)r.Score), 1) : (double?)null,
                    b.Reviews.Count,
                    b.User.DisplayName);
                dto.OwnerRating = ratings.GetValueOrDefault(b.UserId);
                return dto;
            })
            .ToList(),
            cancellationToken));
    }

    /// <summary>
    /// Gives each bottle the running auction whose lot holds bottles of it (#215). An auction the job has not closed yet
    /// still holds them: its bottles stay reserved until it does.
    /// </summary>
    private async Task<List<BottleDto>> WithAuctionsAsync(List<BottleDto> bottles, CancellationToken cancellationToken)
    {
        var bottleIds = bottles.Select(b => b.Id).ToList();
        var items = await db.AuctionItems
            .Where(i => bottleIds.Contains(i.BottleId) && !i.Auction.IsDeleted && i.Auction.Status == AuctionStatus.Active)
            .Select(i => new { i.BottleId, i.AuctionId })
            .ToListAsync(cancellationToken);

        var auctionOf = items
            .GroupBy(i => i.BottleId)
            .ToDictionary(g => g.Key, g => (Guid?)g.First().AuctionId);

        foreach (var bottle in bottles)
            bottle.AuctionId = auctionOf.GetValueOrDefault(bottle.Id);

        return bottles;
    }

    /// <summary>
    /// The asking price is for logged-in collectors only, like the marketplace (#103), and so is the seller a bottle was
    /// bought from (#261). A visitor still sees that the bottle is for sale and how many, but not its price or currency.
    /// </summary>
    private BottleDto ForViewer(BottleDto bottle)
    {
        if (!currentUser.IsAuthenticated)
        {
            bottle.AskingPrice = null;
            bottle.Currency = null;
            bottle.AcquiredFromUserId = null;
            bottle.AcquiredFromDisplayName = null;
        }

        return bottle;
    }

    /// <summary>Records the barcode of a linked bottle for its catalog product (#49), in the same save as the bottle.</summary>
    private Task RecordBarcodeAsync(Bottle bottle, CancellationToken cancellationToken) =>
        bottle.Barcode is string barcode && bottle.ProductId is Guid productId
            ? ProductBarcodeRecorder.RecordAsync(db, productId, barcode, bottle.UserId, cancellationToken)
            : Task.CompletedTask;

    private static BottleDto MapToDto(Bottle bottle, int likesCount = 0, int commentsCount = 0, double? averageScore = null, int reviewsCount = 0, string userDisplayName = "") => new()
    {
        Id = bottle.Id,
        UserId = bottle.UserId,
        UserDisplayName = userDisplayName,
        Name = bottle.Name,
        DistilleryId = bottle.DistilleryId,
        DistilleryName = bottle.Distillery is { IsDeleted: false } ? bottle.Distillery.Name : null,
        ProductId = bottle.ProductId,
        // A catalog name often leaves the brand out ("16 Year Old"), so whoever names the bottle needs it (#205, #259).
        ProductBrand = bottle.Product is { IsDeleted: false } product
            ? product.Brand ?? (product.Distillery is { IsDeleted: false } ? product.Distillery.Name : null)
            : null,
        Region = bottle.Region,
        Country = bottle.Country,
        Category = bottle.Category,
        Age = bottle.Age,
        VintageYear = bottle.VintageYear,
        AbvPercent = bottle.AbvPercent,
        VolumeMl = bottle.VolumeMl,
        Barcode = bottle.Barcode,
        Condition = bottle.Condition,
        Quantity = bottle.Quantity,
        Description = bottle.Description,
        IsLimited = bottle.IsLimited,
        IsForSale = bottle.IsForSale,
        ForSaleQuantity = bottle.ForSaleQuantity,
        ReservedQuantity = bottle.ReservedQuantity,
        AskingPrice = bottle.AskingPrice,
        Currency = bottle.Currency,
        LikesCount = likesCount,
        CommentsCount = commentsCount,
        AverageScore = averageScore,
        ReviewsCount = reviewsCount,
        CreatedAt = bottle.CreatedAt,
        Images = bottle.Images.Select(i => new BottleImageDto
        {
            Id = i.Id,
            Url = i.Url,
            IsPrimary = i.IsPrimary,
            SortOrder = i.SortOrder
        }).ToList(),
        // Bought through an offer or won at an auction (#215): either way, from that seller.
        AcquiredFromUserId = bottle.AcquiredFromOffer?.SellerId ?? bottle.AcquiredFromAuctionDeal?.Auction.SellerId,
        AcquiredFromDisplayName = bottle.AcquiredFromOffer?.Seller.DisplayName ?? bottle.AcquiredFromAuctionDeal?.Auction.Seller.DisplayName
    };
}
