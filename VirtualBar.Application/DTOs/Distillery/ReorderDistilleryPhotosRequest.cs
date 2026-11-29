namespace VirtualBar.Application.DTOs.Distillery;

/// <summary>Every live photo of the distillery, each once, in the new order; the first becomes the header (#142).</summary>
public sealed class ReorderDistilleryPhotosRequest
{
    public List<Guid> PhotoIds { get; set; } = [];
}
