namespace VirtualBar.Domain.Entities;

/// <summary>A distillery a news post is about (#142). Composite PK (PostId, DistilleryId); replaced on update.</summary>
public sealed class NewsPostDistillery
{
    public Guid PostId { get; set; }

    public NewsPost Post { get; set; } = null!;

    public Guid DistilleryId { get; set; }

    public Distillery Distillery { get; set; } = null!;
}
