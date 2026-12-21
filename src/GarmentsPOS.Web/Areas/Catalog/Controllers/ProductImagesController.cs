using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Catalog.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Catalog.Controllers;

/// <summary>Product photos (CAT-04): upload, choose the main one, remove, and send them to signed-in staff.</summary>
[Area("Catalog")]
[Route("Catalog/Products")]
public sealed class ProductImagesController(ProductImageService images) : Controller
{
    /// <summary>Uploads larger than the photo limit still reach the service, which explains the limit.</summary>
    private const long UploadRequestLimit = 10 * 1024 * 1024;

    [HttpGet("images/{imageId:int}")]
    [Authorize(Policy = Permissions.Catalog.View)]
    public async Task<IActionResult> Show(int imageId, CancellationToken cancellationToken)
    {
        if (await images.OpenAsync(imageId, cancellationToken) is not { } image)
        {
            return NotFound();
        }

        // A photo id never changes its bytes (new photo = new id), so browsers may keep it.
        Response.Headers.CacheControl = "private, max-age=604800, immutable";
        return File(image.Content, image.ContentType);
    }

    [HttpPost("{id:int}/images")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    [RequestSizeLimit(UploadRequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadRequestLimit)]
    public async Task<IActionResult> Upload(int id, ProductImageFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.File is null)
        {
            this.ToastError("Choose a photo to upload.");
            return RedirectToAction("Details", "Products", new { id });
        }

        await using var content = model.File.OpenReadStream();
        var result = await images.AddAsync(id, new ProductImageUpload(content, model.File.Length, model.ColorId), cancellationToken);
        return Finish(id, result, "Photo added.");
    }

    [HttpPost("{id:int}/images/{imageId:int}/primary")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public async Task<IActionResult> MakePrimary(int id, int imageId, CancellationToken cancellationToken) =>
        Finish(id, await images.SetPrimaryAsync(id, imageId, cancellationToken), "Main photo changed.");

    [HttpPost("{id:int}/images/{imageId:int}/delete")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public async Task<IActionResult> Remove(int id, int imageId, CancellationToken cancellationToken) =>
        Finish(id, await images.RemoveAsync(id, imageId, cancellationToken), "Photo removed.");

    private IActionResult Finish(int id, Result result, string success)
    {
        if (result.IsFailure)
        {
            var error = result.Errors[0];
            if (error.Code is "image.product_not_found" or "image.not_found")
            {
                return NotFound();
            }

            this.ToastError(error.Message);
        }
        else
        {
            this.ToastSuccess(success);
        }

        return RedirectToAction("Details", "Products", new { id });
    }
}
