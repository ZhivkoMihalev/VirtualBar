using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Distillery;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.Interfaces;

public interface IDistilleryService
{
    Task<Result<List<DistilleryDto>>> GetAllAsync(SpiritCategory? category, CancellationToken cancellationToken);

    /// <summary>
    /// The distillery page (#129): the distillery, its catalog products count, and the community score, top flavors,
    /// owners and listings count over every non-deleted bottle of it. <c>NotFound</c> for an unknown or deleted
    /// distillery.
    /// </summary>
    Task<Result<DistilleryDetailDto>> GetDistilleryAsync(Guid distilleryId, CancellationToken cancellationToken);
}
