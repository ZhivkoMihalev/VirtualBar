namespace VirtualBar.Application.Common;

/// <summary>
/// The bounds of an admin's edit of a catalog product (#126), in one place for the validation and the documentation.
/// Age, ABV and volume are the bounds a product request has when it is created and approved.
/// </summary>
public static class ProductEditLimits
{
    public const int MaxNameLength = 200;

    public const int MaxBrandLength = 200;

    /// <summary>The longest country or region.</summary>
    public const int MaxPlaceLength = 100;

    public const int MaxDescriptionLength = 4_000;

    public const int MinAge = 1;

    public const int MaxAge = 100;

    public const double MinAbvPercent = 1;

    public const double MaxAbvPercent = 96;

    public const int MinVolumeMl = 20;

    public const int MaxVolumeMl = 6_000;

    public const long MaxImageBytes = 10 * 1024 * 1024;
}
