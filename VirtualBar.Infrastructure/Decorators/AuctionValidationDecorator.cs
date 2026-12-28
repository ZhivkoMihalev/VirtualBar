using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Auctions;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Infrastructure.Decorators;

/// <summary>
/// The guards of <see cref="AuctionService"/> (#215). What it checks against the database is a fast path on what it read:
/// the service's conditional updates decide again against the rows themselves.
/// </summary>
public sealed class AuctionValidationDecorator(
    IAuctionService inner,
    AppDbContext db,
    ICurrentUser currentUser,
    IOptions<AuctionOptions> auctionOptions,
    TimeProvider timeProvider) : IAuctionService
{
    public const string NotFoundMessage = "Auction not found.";

    public const string SellerOnlyMessage = "Only the seller can change this auction.";

    /// <summary>The refusal of a lot with a bottle that has no photo (#237).</summary>
    public const string PhotoRequiredMessage = "Every bottle of the lot needs a photo.";

    private AuctionOptions Options => auctionOptions.Value;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<AuctionDetailDto>> StartAsync(StartAuctionRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.AcceptLegalNotice)
            return Result<AuctionDetailDto>.Fail("The legal notice must be accepted to start an auction.");

        if (string.IsNullOrWhiteSpace(request.Currency))
            return Result<AuctionDetailDto>.Fail("Currency is required.");

        if (!SupportedCurrencies.IsSupported(request.Currency))
            return Result<AuctionDetailDto>.Fail(SupportedCurrencies.NotSupportedMessage);

        if (PricesError(request.StartingPrice, request.MinIncrement, request.ReservePrice) is string pricesError)
            return Result<AuctionDetailDto>.Fail(pricesError);

        if (!Options.Durations.Contains(request.DurationDays ?? Options.DefaultDurationDays))
            return Result<AuctionDetailDto>.Fail($"Duration must be one of {string.Join(", ", Options.Durations)} days.");

        if (request.Items is not { Count: > 0 })
            return Result<AuctionDetailDto>.Fail("Add at least one bottle to the lot.");

        if (request.Items.Any(i => i.Quantity < 1))
            return Result<AuctionDetailDto>.Fail("Each bottle of the lot needs a quantity of at least 1.");

        if (request.Items.Select(i => i.BottleId).Distinct().Count() != request.Items.Count)
            return Result<AuctionDetailDto>.Fail("A bottle can be in the lot only once.");

        if (request.Items.Sum(i => (long)i.Quantity) > Options.MaxBottlesPerLot)
            return Result<AuctionDetailDto>.Fail($"A lot holds at most {Options.MaxBottlesPerLot} bottles.");

        if (TextError(request.Title, request.Description, request.Items.Count) is string textError)
            return Result<AuctionDetailDto>.Fail(textError);

        var ids = request.Items.Select(i => i.BottleId).ToList();
        var bottles = await db.Bottles
            .Where(b => ids.Contains(b.Id) && !b.IsDeleted)
            .Select(b => new
            {
                b.Id,
                b.UserId,
                Free = b.Quantity - b.ReservedQuantity,
                HasPhoto = b.Images.Any(i => !i.IsDeleted),
            })
            .ToListAsync(cancellationToken);

        if (bottles.Count != ids.Count)
            return Result<AuctionDetailDto>.NotFound("Bottle not found.");

        if (bottles.Any(b => b.UserId != currentUser.UserId))
            return Result<AuctionDetailDto>.Forbidden("Only your own bottles can go into your lot.");

        if (request.Items.Any(i => bottles.First(b => b.Id == i.BottleId).Free < i.Quantity))
            return Result<AuctionDetailDto>.Conflict(AuctionService.NoBottleLeftMessage, AuctionErrorReasons.NoBottleLeft);

        // A sale shows the bottle (#237): every bottle of the lot needs a photo.
        if (bottles.Any(b => !b.HasPhoto))
            return Result<AuctionDetailDto>.Conflict(PhotoRequiredMessage, AuctionErrorReasons.PhotoRequired);

        var running = await db.Auctions
            .CountAsync(a => a.SellerId == currentUser.UserId && !a.IsDeleted && a.Status == AuctionStatus.Active, cancellationToken);

        if (running >= Options.MaxRunningPerSeller)
            return Result<AuctionDetailDto>.Conflict(
                $"You can run at most {Options.MaxRunningPerSeller} auctions at once.", AuctionErrorReasons.TooManyRunning);

        return await inner.StartAsync(request, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> EditAsync(Guid auctionId, EditAuctionRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var auction = await FindAsync(auctionId, cancellationToken);

        if (auction is null)
            return Result<AuctionDetailDto>.NotFound(NotFoundMessage);

        if (auction.SellerId != currentUser.UserId)
            return Result<AuctionDetailDto>.Forbidden(SellerOnlyMessage);

        if (RunningWithoutBidsError(auction) is { } conflict)
            return conflict;

        if (PricesError(request.StartingPrice, request.MinIncrement, request.ReservePrice) is string pricesError)
            return Result<AuctionDetailDto>.Fail(pricesError);

        var entries = await db.AuctionItems.CountAsync(i => i.AuctionId == auctionId, cancellationToken);

        if (TextError(request.Title, request.Description, entries) is string textError)
            return Result<AuctionDetailDto>.Fail(textError);

        return await inner.EditAsync(auctionId, request, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> CancelAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var auction = await FindAsync(auctionId, cancellationToken);

        if (auction is null)
            return Result<AuctionDetailDto>.NotFound(NotFoundMessage);

        if (auction.SellerId != currentUser.UserId)
            return Result<AuctionDetailDto>.Forbidden(SellerOnlyMessage);

        if (RunningWithoutBidsError(auction) is { } conflict)
            return conflict;

        return await inner.CancelAsync(auctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> AdminCancelAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<AuctionDetailDto>.Forbidden("Only administrators can do this.");

        var auction = await FindAsync(auctionId, cancellationToken);

        if (auction is null)
            return Result<AuctionDetailDto>.NotFound(NotFoundMessage);

        if (auction.Status != AuctionStatus.Active)
            return Result<AuctionDetailDto>.Conflict(AuctionService.AuctionEndedMessage, AuctionErrorReasons.AuctionEnded);

        return await inner.AdminCancelAsync(auctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> PlaceBidAsync(Guid auctionId, PlaceBidRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var auction = await FindAsync(auctionId, cancellationToken);

        if (auction is null)
            return Result<AuctionDetailDto>.NotFound(NotFoundMessage);

        if (auction.SellerId == currentUser.UserId)
            return Result<AuctionDetailDto>.Forbidden("You cannot bid on your own auction.");

        if (auction.Status != AuctionStatus.Active || auction.EndsAt <= Now)
            return Result<AuctionDetailDto>.Conflict(AuctionService.AuctionEndedMessage, AuctionErrorReasons.AuctionEnded);

        if (request.Amount > Options.MaxAmount || !AuctionPricing.IsWholeCents(request.Amount))
            return Result<AuctionDetailDto>.Fail($"A bid is at most {Options.MaxAmount:0.##}, in whole cents.");

        var minimum = AuctionPricing.NextMinimumBid(auction.StartingPrice, auction.CurrentPrice, auction.MinIncrement, Options.DefaultIncrementPercent);

        // Once a bid is in, a bid below the minimum comes from a page that bid made stale: refuse it as the database
        // refuses a bid that lost the race, so the endpoint sends the auction as it now stands (#234).
        if (request.Amount < minimum && auction.BidsCount > 0)
            return Result<AuctionDetailDto>.Conflict($"Another bid came first: bid at least {minimum:0.##}.", AuctionErrorReasons.BidTooLow);

        if (request.Amount < minimum)
            return Result<AuctionDetailDto>.Fail($"Bid at least {minimum:0.##}.", AuctionErrorReasons.BidTooLow);

        return await inner.PlaceBidAsync(auctionId, request, cancellationToken);
    }

    public async Task<Result<bool>> WatchAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (await WatchError(auctionId, cancellationToken) is { } error)
            return error;

        return await inner.WatchAsync(auctionId, cancellationToken);
    }

    public async Task<Result<bool>> UnwatchAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (await WatchError(auctionId, cancellationToken) is { } error)
            return error;

        return await inner.UnwatchAsync(auctionId, cancellationToken);
    }

    public async Task<Result<AuctionDetailDto>> GetAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!await db.Auctions.AnyAsync(a => a.Id == auctionId && !a.IsDeleted, cancellationToken))
            return Result<AuctionDetailDto>.NotFound(NotFoundMessage);

        return await inner.GetAsync(auctionId, cancellationToken);
    }

    public async Task<Result<PagedResult<AuctionCardDto>>> ListActiveAsync(AuctionListQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Over HTTP the model binder already refuses an undefined value; this guards a caller in code.
        if (query.Category is SpiritCategory category && !Enum.IsDefined(category))
            return Result<PagedResult<AuctionCardDto>>.Fail("Unknown category.");

        // A deep page is an expensive OFFSET and never a real reader; refuse it rather than run it.
        if (query.Page > AuctionListQuery.MaxPage)
            return Result<PagedResult<AuctionCardDto>>.Fail("Page is out of range.");

        var normalized = new AuctionListQuery
        {
            Category = query.Category,
            Page = Math.Max(1, query.Page),
            PageSize = query.PageSize < 1 ? AuctionListQuery.DefaultPageSize : Math.Min(query.PageSize, AuctionListQuery.MaxPageSize),
        };

        return await inner.ListActiveAsync(normalized, cancellationToken);
    }

    public async Task<Result<List<AuctionCardDto>>> ListSellingAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await inner.ListSellingAsync(cancellationToken);
    }

    public async Task<Result<List<AuctionCardDto>>> ListBiddingAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await inner.ListBiddingAsync(cancellationToken);
    }

    private Task<Auction?> FindAsync(Guid auctionId, CancellationToken cancellationToken) =>
        db.Auctions.AsNoTracking().FirstOrDefaultAsync(a => a.Id == auctionId && !a.IsDeleted, cancellationToken);

    /// <summary>An edit or a cancel by the seller needs the auction running without a bid.</summary>
    private Result<AuctionDetailDto>? RunningWithoutBidsError(Auction auction)
    {
        if (auction.Status != AuctionStatus.Active || auction.EndsAt <= Now)
            return Result<AuctionDetailDto>.Conflict(AuctionService.AuctionEndedMessage, AuctionErrorReasons.AuctionEnded);

        if (auction.BidsCount > 0)
            return Result<AuctionDetailDto>.Conflict(AuctionService.HasBidsMessage, AuctionErrorReasons.HasBids);

        return null;
    }

    /// <summary>Watching needs a live auction of someone else's.</summary>
    private async Task<Result<bool>?> WatchError(Guid auctionId, CancellationToken cancellationToken)
    {
        var auction = await FindAsync(auctionId, cancellationToken);

        if (auction is null)
            return Result<bool>.NotFound(NotFoundMessage);

        if (auction.SellerId == currentUser.UserId)
            return Result<bool>.Forbidden("You cannot watch your own auction.");

        return null;
    }

    /// <summary>The prices of a start or an edit, each at most <c>Auctions:MaxAmount</c> and in whole cents.</summary>
    private string? PricesError(decimal startingPrice, decimal? minIncrement, decimal? reservePrice)
    {
        var max = Options.MaxAmount;

        if (startingPrice <= 0 || startingPrice > max || !AuctionPricing.IsWholeCents(startingPrice))
            return $"The starting price must be greater than 0 and at most {max:0.##}, in whole cents.";

        if (minIncrement is decimal increment && (increment <= 0 || increment > max || !AuctionPricing.IsWholeCents(increment)))
            return $"The minimum increment must be greater than 0 and at most {max:0.##}, in whole cents.";

        if (reservePrice is decimal reserve && (reserve < startingPrice || reserve > max || !AuctionPricing.IsWholeCents(reserve)))
            return $"The reserve price must be at least the starting price and at most {max:0.##}, in whole cents.";

        return null;
    }

    /// <summary>A title is needed for a lot of more than one entry; a single entry's lot is named after its bottle.</summary>
    private static string? TextError(string? title, string? description, int entries)
    {
        var trimmedTitle = title?.Trim();

        if (string.IsNullOrEmpty(trimmedTitle) && entries > 1)
            return "A lot of more than one bottle needs a title.";

        if (trimmedTitle?.Length > AuctionLimits.MaxTitleLength)
            return $"The title is at most {AuctionLimits.MaxTitleLength} characters.";

        if (description?.Trim().Length > AuctionLimits.MaxDescriptionLength)
            return $"The description is at most {AuctionLimits.MaxDescriptionLength} characters.";

        return null;
    }
}
