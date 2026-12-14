using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VirtualBar.Api.Extensions;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Auctions;
using VirtualBar.Application.DTOs.Ratings;
using VirtualBar.Application.Interfaces;

namespace VirtualBar.Api.Controllers;

/// <summary>
/// Auctions (#215): a collector sells a lot of their own bottles to the highest bidder. The auctions are public; every
/// change needs a collector, and the decorators decide who may make it.
/// </summary>
[ApiController]
[Route("api/auctions")]
[Authorize]
public sealed class AuctionsController(
    IAuctionService auctionService,
    IAuctionDealService auctionDealService,
    IDealRatingService dealRatingService) : ControllerBase
{
    /// <summary>Lists the running auctions, the soonest to end first.</summary>
    /// <param name="query">An optional category, the page (from 1) and its size (1–48, 24 by default).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">One page of auction cards and whether more follow.</response>
    /// <response code="400">An unknown category, or a page beyond 1000.</response>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> ListActive([FromQuery] AuctionListQuery query, CancellationToken cancellationToken)
    {
        var result = await auctionService.ListActiveAsync(query, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Returns an auction's page: more for its seller, a bidder or a buyer, and pseudonyms for everyone else.</summary>
    /// <param name="id">The auction identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The auction as the caller may see it.</response>
    /// <response code="404">The auction does not exist.</response>
    [HttpGet("{id:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await auctionService.GetAsync(id, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Lists the current collector's own auctions, newest first, each with its latest deal.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The collector's auctions.</response>
    [HttpGet("selling")]
    public async Task<IActionResult> ListSelling(CancellationToken cancellationToken)
    {
        var result = await auctionService.ListSellingAsync(cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Lists the auctions the current collector bid on or watches, the running ones first, each with their deal.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The auctions.</response>
    [HttpGet("bidding")]
    public async Task<IActionResult> ListBidding(CancellationToken cancellationToken)
    {
        var result = await auctionService.ListBiddingAsync(cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Starts an auction of the current collector's bottles, which are reserved for it until it ends.</summary>
    /// <param name="request">The lot, the prices, the duration, the texts, and the accepted legal notice.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="201">Auction started; returns its page.</response>
    /// <response code="400">The legal notice not accepted, an unsupported currency, a price, duration, text or lot out of bounds.</response>
    /// <response code="403">A bottle of the lot is another collector's.</response>
    /// <response code="404">A bottle of the lot does not exist.</response>
    /// <response code="409">A bottle of the lot is no longer free (<c>NoBottleLeft</c>), or the collector runs too many auctions (<c>TooManyRunning</c>).</response>
    [HttpPost]
    public async Task<IActionResult> Start([FromBody] StartAuctionRequest request, CancellationToken cancellationToken)
    {
        var result = await auctionService.StartAsync(request, cancellationToken);
        return result.Success
            ? CreatedAtAction(nameof(Get), new { id = result.Data!.Id }, result.Data)
            : result.ToActionResult(this);
    }

    /// <summary>Changes a running auction's texts and prices while it has no bid.</summary>
    /// <param name="id">The auction identifier.</param>
    /// <param name="request">The texts and the prices.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Auction changed; returns its page.</response>
    /// <response code="400">A price or text out of bounds.</response>
    /// <response code="403">The current collector is not the seller.</response>
    /// <response code="404">The auction does not exist.</response>
    /// <response code="409">The auction has ended (<c>AuctionEnded</c>) or has a bid (<c>HasBids</c>).</response>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Edit(Guid id, [FromBody] EditAuctionRequest request, CancellationToken cancellationToken)
    {
        var result = await auctionService.EditAsync(id, request, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>The seller cancels a running auction that has no bid; its bottles are freed.</summary>
    /// <param name="id">The auction identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Auction cancelled; returns its page.</response>
    /// <response code="403">The current collector is not the seller.</response>
    /// <response code="404">The auction does not exist.</response>
    /// <response code="409">The auction has ended (<c>AuctionEnded</c>) or has a bid (<c>HasBids</c>).</response>
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancellationToken)
    {
        var result = await auctionService.CancelAsync(id, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>An administrator cancels a running auction, with or without bids; its bottles are freed.</summary>
    /// <param name="id">The auction identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Auction cancelled; returns its page.</response>
    /// <response code="403">The current collector is not an administrator.</response>
    /// <response code="404">The auction does not exist.</response>
    /// <response code="409">The auction has ended (<c>AuctionEnded</c>).</response>
    [HttpPost("{id:guid}/admin-cancel")]
    public async Task<IActionResult> AdminCancel(Guid id, CancellationToken cancellationToken)
    {
        var result = await auctionService.AdminCancelAsync(id, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Places a bid of at least the next minimum; a bid in the last minutes extends the auction.</summary>
    /// <param name="id">The auction identifier.</param>
    /// <param name="request">The amount, in the auction's currency.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Bid placed; returns the auction's page.</response>
    /// <response code="400">An amount below the starting price of an auction without a bid (<c>BidTooLow</c>), above the limit or not in whole cents.</response>
    /// <response code="403">The auction is the current collector's own.</response>
    /// <response code="404">The auction does not exist.</response>
    /// <response code="409">An amount below the next minimum once the auction has a bid, or another bid came first (<c>BidTooLow</c>), or the auction has ended (<c>AuctionEnded</c>); the body carries the fresh page as <c>auction</c>.</response>
    [HttpPost("{id:guid}/bids")]
    public async Task<IActionResult> PlaceBid(Guid id, [FromBody] PlaceBidRequest request, CancellationToken cancellationToken)
    {
        var result = await auctionService.PlaceBidAsync(id, request, cancellationToken);
        if (result.Success)
            return Ok(result.Data);

        if (result.ErrorCode != ErrorCode.Conflict)
            return result.ToActionResult(this);

        // The page moved on under the bidder: send it with the refusal, so it updates without a second request.
        var auction = await auctionService.GetAsync(id, cancellationToken);
        return Conflict(new { error = result.Error, reason = result.Reason, auction = auction.Data });
    }

    /// <summary>Watches an auction, to hear when it is about to end; watching it again changes nothing.</summary>
    /// <param name="id">The auction identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The auction is watched.</response>
    /// <response code="403">The auction is the current collector's own.</response>
    /// <response code="404">The auction does not exist.</response>
    [HttpPut("{id:guid}/watch")]
    public async Task<IActionResult> Watch(Guid id, CancellationToken cancellationToken)
    {
        var result = await auctionService.WatchAsync(id, cancellationToken);
        return result.Success ? Ok() : result.ToActionResult(this);
    }

    /// <summary>Stops watching an auction; stopping again changes nothing.</summary>
    /// <param name="id">The auction identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The auction is not watched.</response>
    /// <response code="403">The auction is the current collector's own.</response>
    /// <response code="404">The auction does not exist.</response>
    [HttpDelete("{id:guid}/watch")]
    public async Task<IActionResult> Unwatch(Guid id, CancellationToken cancellationToken)
    {
        var result = await auctionService.UnwatchAsync(id, cancellationToken);
        return result.Success ? Ok() : result.ToActionResult(this);
    }

    /// <summary>The seller offers the lot to the next bidder at their highest bid, after the last deal fell through.</summary>
    /// <param name="id">The auction identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Lot offered; returns the auction's page.</response>
    /// <response code="403">The current collector is not the seller.</response>
    /// <response code="404">The auction does not exist.</response>
    /// <response code="409">No deal waits for the seller's decision, or no bidder is left.</response>
    [HttpPost("{id:guid}/offer-next")]
    public async Task<IActionResult> OfferNext(Guid id, CancellationToken cancellationToken)
    {
        var result = await auctionDealService.OfferNextAsync(id, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>The seller keeps the lot after the last deal fell through; its bottles are freed.</summary>
    /// <param name="id">The auction identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Bottles freed; returns the auction's page.</response>
    /// <response code="403">The current collector is not the seller.</response>
    /// <response code="404">The auction does not exist.</response>
    /// <response code="409">No deal waits for the seller's decision.</response>
    [HttpPost("{id:guid}/release")]
    public async Task<IActionResult> Release(Guid id, CancellationToken cancellationToken)
    {
        var result = await auctionDealService.ReleaseAsync(id, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>The buyer confirms receiving the lot: the deal completes and they are asked whether to add it to their bar.</summary>
    /// <param name="dealId">The deal identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Deal completed; returns the auction's page.</response>
    /// <response code="403">The current collector is not the buyer.</response>
    /// <response code="404">The deal does not exist.</response>
    /// <response code="409">The deal is not awaiting receipt.</response>
    [HttpPost("deals/{dealId:guid}/confirm-receipt")]
    public async Task<IActionResult> ConfirmReceipt(Guid dealId, CancellationToken cancellationToken)
    {
        var result = await auctionDealService.ConfirmReceiptAsync(dealId, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Puts the bottles of a completed deal into the buyer's bar, also after they first said no.</summary>
    /// <param name="dealId">The deal identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Bottles added; returns the auction's page.</response>
    /// <response code="403">The current collector is not the buyer.</response>
    /// <response code="404">The deal does not exist.</response>
    /// <response code="409">The deal is not completed, its bottles are already in the bar, or they are gone.</response>
    [HttpPost("deals/{dealId:guid}/add-to-bar")]
    public async Task<IActionResult> AddToBar(Guid dealId, CancellationToken cancellationToken)
    {
        var result = await auctionDealService.AddToBarAsync(dealId, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>The buyer of a completed deal answers "No, thanks" to adding its bottles; they can add them later.</summary>
    /// <param name="dealId">The deal identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Answer saved; returns the auction's page.</response>
    /// <response code="403">The current collector is not the buyer.</response>
    /// <response code="404">The deal does not exist.</response>
    /// <response code="409">The deal is not completed, or the buyer has already answered.</response>
    [HttpPost("deals/{dealId:guid}/skip-add-to-bar")]
    public async Task<IActionResult> SkipAddToBar(Guid dealId, CancellationToken cancellationToken)
    {
        var result = await auctionDealService.SkipAddToBarAsync(dealId, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Cancels a deal awaiting receipt: the seller frees the lot, the buyer leaves the decision to the seller.</summary>
    /// <param name="dealId">The deal identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Deal cancelled; returns the auction's page.</response>
    /// <response code="403">The current collector is neither the buyer nor the seller.</response>
    /// <response code="404">The deal does not exist.</response>
    /// <response code="409">The deal is not awaiting receipt.</response>
    [HttpPost("deals/{dealId:guid}/cancel")]
    public async Task<IActionResult> CancelDeal(Guid dealId, CancellationToken cancellationToken)
    {
        var result = await auctionDealService.CancelAsync(dealId, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>The bidder the lot was offered to accepts it at their highest bid; the deal then awaits receipt.</summary>
    /// <param name="dealId">The deal identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Offer accepted; returns the auction's page.</response>
    /// <response code="403">The lot was not offered to the current collector.</response>
    /// <response code="404">The deal does not exist.</response>
    /// <response code="409">The deal is not offered, or the time to answer is up.</response>
    [HttpPost("deals/{dealId:guid}/accept")]
    public async Task<IActionResult> AcceptOffer(Guid dealId, CancellationToken cancellationToken)
    {
        var result = await auctionDealService.AcceptOfferAsync(dealId, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>The bidder the lot was offered to declines it; the seller then decides again.</summary>
    /// <param name="dealId">The deal identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Offer declined; returns the auction's page.</response>
    /// <response code="403">The lot was not offered to the current collector.</response>
    /// <response code="404">The deal does not exist.</response>
    /// <response code="409">The deal is no longer offered: answered already, or expired by the job.</response>
    [HttpPost("deals/{dealId:guid}/decline")]
    public async Task<IActionResult> DeclineOffer(Guid dealId, CancellationToken cancellationToken)
    {
        var result = await auctionDealService.DeclineOfferAsync(dealId, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Rates the other side of an auction deal that ended, completed or cancelled, within the rating window.</summary>
    /// <param name="dealId">The deal identifier.</param>
    /// <param name="request">1 to 5 stars and an optional comment.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Rating saved; returns it as its rater sees it, hidden until the other side rates too.</response>
    /// <response code="400">Invalid stars or comment, a deal that has not ended, or its rating window has closed.</response>
    /// <response code="403">The current collector is neither the buyer nor the seller.</response>
    /// <response code="404">The deal does not exist.</response>
    /// <response code="409">The current collector has already rated this deal.</response>
    [HttpPost("deals/{dealId:guid}/rating")]
    public async Task<IActionResult> Rate(Guid dealId, [FromBody] RateDealRequest request, CancellationToken cancellationToken)
    {
        var result = await dealRatingService.RateAuctionDealAsync(dealId, request, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Changes the current collector's rating of an auction deal while it is still hidden.</summary>
    /// <param name="dealId">The deal identifier.</param>
    /// <param name="request">1 to 5 stars and an optional comment.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Rating changed; returns it.</response>
    /// <response code="400">Invalid stars or comment.</response>
    /// <response code="403">The current collector is neither the buyer nor the seller.</response>
    /// <response code="404">The deal does not exist, or the current collector has not rated it.</response>
    /// <response code="409">The rating already shows, so it is final.</response>
    [HttpPut("deals/{dealId:guid}/rating")]
    public async Task<IActionResult> UpdateRating(Guid dealId, [FromBody] RateDealRequest request, CancellationToken cancellationToken)
    {
        var result = await dealRatingService.UpdateAuctionDealRatingAsync(dealId, request, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }
}
