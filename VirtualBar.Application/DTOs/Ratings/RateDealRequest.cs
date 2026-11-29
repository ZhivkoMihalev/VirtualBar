namespace VirtualBar.Application.DTOs.Ratings;

/// <summary>A rating of the other side of a deal, given or changed (#128).</summary>
public sealed class RateDealRequest
{
    /// <summary>1 to 5.</summary>
    public int Stars { get; set; }

    /// <summary>Optional; trimmed, at most 500 characters, and a blank one is none.</summary>
    public string? Comment { get; set; }
}
