using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Products;

/// <summary>
/// Every editable field of a catalog product (#126). The edit replaces them all: a field left empty is cleared. The
/// image has endpoints of its own, since it is uploaded, never given as an address (#131).
/// </summary>
public sealed class UpdateProductRequest
{
    public string? Name { get; set; }

    public string? Brand { get; set; }

    public Guid? DistilleryId { get; set; }

    public SpiritCategory Category { get; set; }

    public string? Country { get; set; }

    public string? Region { get; set; }

    public int? Age { get; set; }

    public int? VintageYear { get; set; }

    public int? ReleaseYear { get; set; }

    public double? AbvPercent { get; set; }

    public int? VolumeMl { get; set; }

    public string? Barcode { get; set; }

    public string? Description { get; set; }
}
