using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using VirtualBar.Api.Controllers;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Products;
using VirtualBar.Application.Interfaces;

namespace VirtualBar.Tests.Api;

/// <summary>
/// Every action only forwards its arguments and maps the <see cref="Result{T}"/> to a status code (#126); the guards and
/// the changes behind them are covered in <c>ProductAdminServiceTests</c>.
/// </summary>
public sealed class ProductAdminControllerTests
{
    private readonly Mock<IProductAdminService> service = new();

    private ProductAdminController CreateController() => new(service.Object);

    [Fact]
    public async Task GetForEdit_WhenFound_ReturnsOkWithTheProduct()
    {
        var id = Guid.NewGuid();
        var product = new ProductEditDto { Id = id };
        service.Setup(s => s.GetForEditAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(Result<ProductEditDto>.Ok(product));

        var result = await CreateController().GetForEdit(id, CancellationToken.None);

        Assert.Same(product, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task GetForEdit_WhenNotFound_ReturnsNotFound()
    {
        service.Setup(s => s.GetForEditAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ProductEditDto>.NotFound("Product not found."));

        var result = await CreateController().GetForEdit(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task Update_WhenSaved_ReturnsOkAndForwardsTheEdit()
    {
        var id = Guid.NewGuid();
        var edit = new UpdateProductRequest { Name = "Uigeadail" };
        var product = new ProductEditDto { Id = id, Name = "Uigeadail" };
        service.Setup(s => s.UpdateAsync(id, edit, It.IsAny<CancellationToken>())).ReturnsAsync(Result<ProductEditDto>.Ok(product));

        var result = await CreateController().Update(id, edit, CancellationToken.None);

        Assert.Same(product, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task Update_WhenAnotherProductHasTheFields_ReturnsConflict()
    {
        service.Setup(s => s.UpdateAsync(It.IsAny<Guid>(), It.IsAny<UpdateProductRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ProductEditDto>.Conflict("Exists.", ProductErrorReasons.DuplicateProduct));

        var result = await CreateController().Update(Guid.NewGuid(), new UpdateProductRequest(), CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result);
    }

    [Fact]
    public async Task SetImage_WhenSaved_ReturnsOkWithTheProduct()
    {
        var id = Guid.NewGuid();
        var file = Mock.Of<IFormFile>();
        var product = new ProductEditDto { Id = id, ImageUrl = "/uploads/products/a.png" };
        service.Setup(s => s.SetImageAsync(id, file, It.IsAny<CancellationToken>())).ReturnsAsync(Result<ProductEditDto>.Ok(product));

        var result = await CreateController().SetImage(id, file, CancellationToken.None);

        Assert.Same(product, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task SetImage_WhenTheFileIsRefused_ReturnsBadRequest()
    {
        service.Setup(s => s.SetImageAsync(It.IsAny<Guid>(), It.IsAny<IFormFile>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ProductEditDto>.Fail("File must be under 10 MB."));

        var result = await CreateController().SetImage(Guid.NewGuid(), Mock.Of<IFormFile>(), CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task RemoveImage_WhenDone_ReturnsOkWithTheProduct()
    {
        var id = Guid.NewGuid();
        var product = new ProductEditDto { Id = id };
        service.Setup(s => s.RemoveImageAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(Result<ProductEditDto>.Ok(product));

        var result = await CreateController().RemoveImage(id, CancellationToken.None);

        Assert.Same(product, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task RemoveImage_WhenNotAnAdmin_ReturnsForbidden()
    {
        service.Setup(s => s.RemoveImageAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ProductEditDto>.Forbidden("Only administrators can edit catalog products."));

        var result = await CreateController().RemoveImage(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task Merge_WhenDone_ReturnsOkWithTheCounts()
    {
        var id = Guid.NewGuid();
        var request = new MergeProductRequest { TargetProductId = Guid.NewGuid() };
        var counts = new ProductMergeDto { ProductId = id, BottlesMoved = 3 };
        service.Setup(s => s.MergeAsync(id, request, It.IsAny<CancellationToken>())).ReturnsAsync(Result<ProductMergeDto>.Ok(counts));

        var result = await CreateController().Merge(id, request, CancellationToken.None);

        Assert.Same(counts, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task Merge_WhenTheTargetIsRefused_ReturnsBadRequest()
    {
        service.Setup(s => s.MergeAsync(It.IsAny<Guid>(), It.IsAny<MergeProductRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ProductMergeDto>.Fail("A product cannot be merged into itself."));

        var result = await CreateController().Merge(Guid.NewGuid(), new MergeProductRequest(), CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }
}
