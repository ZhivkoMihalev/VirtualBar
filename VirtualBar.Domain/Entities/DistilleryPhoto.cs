namespace VirtualBar.Domain.Entities;

/// <summary>A photo of a distillery, uploaded by an admin (#142).</summary>
public sealed class DistilleryPhoto : BaseEntity
{
    public Guid DistilleryId { get; set; }

    public Distillery Distillery { get; set; } = null!;

    /// <summary>Always <c>/uploads/distilleries/&lt;file&gt;</c>, made by the server for this photo alone.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>The page's header image; exactly one live photo of a distillery is primary while it has any.</summary>
    public bool IsPrimary { get; set; }

    public int SortOrder { get; set; }
}
