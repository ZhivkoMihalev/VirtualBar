namespace VirtualBar.Domain.Entities;

/// <summary>A distillery's description and history in one language (#142). Composite PK (DistilleryId, LanguageCode).</summary>
public sealed class DistilleryTranslation
{
    public Guid DistilleryId { get; set; }

    public Distillery Distillery { get; set; } = null!;

    public string LanguageCode { get; set; } = string.Empty;

    /// <summary>Plain text with paragraphs.</summary>
    public string About { get; set; } = string.Empty;
}
