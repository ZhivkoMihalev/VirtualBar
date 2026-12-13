namespace VirtualBar.Application.Interfaces;

/// <summary>
/// What happens to auctions with time (#215), called only by <c>AuctionCloseJob</c>. It takes no user input, so it has
/// no validation decorator; each auction or deal is handled on its own, and a failure is logged without stopping the rest.
/// </summary>
public interface IAuctionCloser
{
    /// <summary>Closes the running auctions whose end has passed: sold to the leader, or unsold and the bottles freed.</summary>
    /// <returns>How many auctions it closed.</returns>
    Task<int> CloseEndedAsync(CancellationToken cancellationToken);

    /// <summary>Tells the bidders and watchers of each auction about to end, once per auction.</summary>
    /// <returns>How many auctions it sent the notice for.</returns>
    Task<int> SendEndingSoonAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Expires the lot offers a next bidder did not answer in time, and frees the bottles of a seller who did not decide
    /// in time.
    /// </summary>
    /// <returns>How many offers and decisions it expired.</returns>
    Task<int> ExpireDecisionsAsync(CancellationToken cancellationToken);
}
