namespace VirtualBar.Application.DTOs.Distillery;

/// <summary>A distillery's admin-written profile with both translations, for the admin's form (#142).</summary>
public sealed class DistilleryProfileDto
{
    public int? FoundedYear { get; set; }

    public string? WebsiteUrl { get; set; }

    /// <summary>Every stored translation, Bulgarian first.</summary>
    public List<DistilleryTranslationDto> Translations { get; set; } = [];
}
