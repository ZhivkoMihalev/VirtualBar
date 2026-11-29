using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Distillery;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Decorators;

public sealed class DistilleryValidationDecorator(IDistilleryService inner, AppDbContext db) : IDistilleryService
{
    public async Task<Result<List<DistilleryDto>>> GetAllAsync(SpiritCategory? category, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await inner.GetAllAsync(category, cancellationToken);
    }

    public async Task<Result<DistilleryDetailDto>> GetDistilleryAsync(Guid distilleryId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!await db.Distilleries.AnyAsync(d => d.Id == distilleryId && !d.IsDeleted, cancellationToken))
            return Result<DistilleryDetailDto>.NotFound("Distillery not found.");

        return await inner.GetDistilleryAsync(distilleryId, cancellationToken);
    }
}
