using VirtualBar.Application.DTOs.Bottles;
using VirtualBar.Domain.Entities;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// The one <see cref="BottleImage"/> → <see cref="BottleImageDto"/> mapping, shared by the answer to an upload
/// (<see cref="BottleImageService"/>) and the bottle itself (<see cref="BottleService"/>), so a photo looks the same in
/// both (#256).
/// </summary>
internal static class BottleImageMapping
{
    public static BottleImageDto ToDto(BottleImage image) => new()
    {
        Id = image.Id,
        Url = image.Url,
        IsPrimary = image.IsPrimary,
        SortOrder = image.SortOrder
    };
}
