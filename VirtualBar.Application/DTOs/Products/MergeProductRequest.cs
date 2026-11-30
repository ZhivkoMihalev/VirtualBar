namespace VirtualBar.Application.DTOs.Products;

/// <summary>Merges the product in the route (the duplicate) into <see cref="TargetProductId"/>, the one that stays (#126).</summary>
public sealed class MergeProductRequest
{
    public Guid TargetProductId { get; set; }

    /// <summary>True (the default) only reports what would move and changes nothing.</summary>
    public bool DryRun { get; set; } = true;
}
