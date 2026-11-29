namespace VirtualBar.Application.DTOs.Products;

/// <summary>
/// What a merge moves from the duplicate to the product that stays (#126): what would move on a dry run, what moved
/// otherwise. The counts are the same either way.
/// </summary>
public sealed class ProductMergeDto
{
    public Guid ProductId { get; set; }

    public Guid TargetProductId { get; set; }

    public bool DryRun { get; set; }

    /// <summary>The duplicate's live bottles, linked to the product that stays.</summary>
    public int BottlesMoved { get; set; }

    /// <summary>The barcodes the product that stays gains: the duplicate's own and those collectors gave it.</summary>
    public int BarcodesMoved { get; set; }

    /// <summary>The live wishes for the duplicate, now for the product that stays.</summary>
    public int WishesMoved { get; set; }

    /// <summary>Wishes for the duplicate removed because their collector already wishes for the product that stays.</summary>
    public int WishesRemoved { get; set; }

    /// <summary>The approved product requests that pointed to the duplicate.</summary>
    public int RequestsMoved { get; set; }
}
