namespace VirtualBar.Application.DTOs.Distillery;

/// <summary>
/// The whole profile (#142): each field replaces the stored one, and the translations replace the stored ones, so an
/// omitted language is removed.
/// </summary>
public sealed class UpdateDistilleryProfileRequest
{
    public int? FoundedYear { get; set; }

    /// <summary>Blank clears it; otherwise an absolute <c>https://</c> URL.</summary>
    public string? WebsiteUrl { get; set; }

    /// <summary><c>bg</c> and <c>en</c>, each at most once; one with a blank <c>About</c> is dropped.</summary>
    public List<DistilleryTranslationDto> Translations { get; set; } = [];
}
