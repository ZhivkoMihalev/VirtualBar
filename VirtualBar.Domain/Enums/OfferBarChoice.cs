namespace VirtualBar.Domain.Enums;

/// <summary>
/// What the buyer of a completed deal chose to do with the bottle (#218). It means something only for an offer whose
/// status is <see cref="OfferStatus.Accepted"/>. Append-only: the values are stored as ints, so never reorder or rename a
/// member.
/// </summary>
public enum OfferBarChoice
{
    /// <summary>The bottle is in the buyer's bar. The column's default, so every deal completed before #218 reads as added.</summary>
    Added,

    /// <summary>The buyer confirmed receipt and has not answered yet; the bottle waits, hidden.</summary>
    Pending,

    /// <summary>The buyer answered "No, thanks"; they can still add the bottle later.</summary>
    Skipped,
}
