namespace VirtualBar.Domain.Enums;

/// <summary>
/// A collector's side in a deal (#128). Append-only: the values are stored as ints, so never reorder or rename a member.
/// </summary>
public enum DealRole
{
    Seller,

    Buyer,
}
