using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Products;

/// <summary>
/// A catalog product's own fields as stored, for the admin's edit form (#126). Unlike the search and the product page,
/// <see cref="Brand"/> does not fall back to the distillery, so saving the form never writes a brand nobody gave.
/// </summary>
public sealed class ProductEditDto
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Brand { get; set; }

    public Guid? DistilleryId { get; set; }

    public string? DistilleryName { get; set; }

    public SpiritCategory Category { get; set; }

    public string? Country { get; set; }

    public string? Region { get; set; }

    public int? Age { get; set; }

    public int? VintageYear { get; set; }

    public int? ReleaseYear { get; set; }

    public double? AbvPercent { get; set; }

    public int? VolumeMl { get; set; }

    public string? Barcode { get; set; }

    public string? ImageUrl { get; set; }

    public string? Description { get; set; }

    public ProductOrigin Origin { get; set; }

    public DateTime? EditedAt { get; set; }
}
