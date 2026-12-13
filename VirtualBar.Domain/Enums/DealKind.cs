namespace VirtualBar.Domain.Enums;

/// <summary>
/// What a rated deal was (#215): an offer on a bottle or the sale of an auction's lot. Append-only: the values reach the
/// frontend as numbers, so never reorder or rename a member.
/// </summary>
public enum DealKind
{
    Offer,

    Auction,
}
