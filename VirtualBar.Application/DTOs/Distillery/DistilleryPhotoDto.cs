namespace VirtualBar.Application.DTOs.Distillery;

/// <summary>A distillery photo (#142); the primary one is the page's header.</summary>
public sealed class DistilleryPhotoDto
{
    public Guid Id { get; set; }

    public string Url { get; set; } = string.Empty;

    public bool IsPrimary { get; set; }

    public int SortOrder { get; set; }
}
