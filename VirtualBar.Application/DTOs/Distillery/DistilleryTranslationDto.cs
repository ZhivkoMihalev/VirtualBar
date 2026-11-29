namespace VirtualBar.Application.DTOs.Distillery;

/// <summary>A distillery's description in one language, as the admin's form reads and sends it (#142).</summary>
public sealed class DistilleryTranslationDto
{
    public string LanguageCode { get; set; } = string.Empty;

    public string About { get; set; } = string.Empty;
}
