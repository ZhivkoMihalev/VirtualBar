namespace VirtualBar.Application.Common;

/// <summary>The bounds of a collector's bottle entry.</summary>
public static class BottleLimits
{
    /// <summary>
    /// The most bottles one entry stands for: the add and update forms refuse more, and a bought bottle joins an entry
    /// only while the entry stays within it (#220).
    /// </summary>
    public const int MaxQuantity = 99;
}
