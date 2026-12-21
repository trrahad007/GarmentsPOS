using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Catalog.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Catalog.Controllers;

/// <summary>Products and their size × colour variants.</summary>
[Area("Catalog")]
[Route("Catalog/Products")]
public sealed class ProductsController(ProductService products, ProductImageService images) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Catalog.View)]
    public async Task<IActionResult> Index(string? q, int? categoryId, ProductStatusFilter status, int? page, CancellationToken cancellationToken)
    {
        var rows = await products.ListAsync(new ProductQuery(q, categoryId, status, page), cancellationToken);
        var options = await products.FormOptionsAsync(categoryId, null, cancellationToken);
        return View(new ProductListViewModel(rows, q, categoryId, status, options.Categories, Has(Permissions.Catalog.Manage)));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Permissions.Catalog.View)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken)
    {
        if (await products.GetDetailsAsync(id, cancellationToken) is not { } product)
        {
            return NotFound();
        }

        var generate = new GenerateVariantsViewModel { SellingPrice = product.DefaultSellingPrice };
        var photos = await images.ListAsync(id, cancellationToken);
        return View(new ProductDetailsViewModel(product, Has(Permissions.Catalog.Manage), Has(Permissions.Catalog.VariantsManage), Has(Permissions.Catalog.PricesEdit), generate, photos));
    }

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public Task<IActionResult> Create(CancellationToken cancellationToken) => FormAsync(new ProductFormViewModel(), cancellationToken);

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public Task<IActionResult> Create(ProductFormViewModel model, CancellationToken cancellationToken) => SaveAsync(null, model, cancellationToken);

    [HttpGet("{id:int}/edit")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        if (await products.GetForEditAsync(id, cancellationToken) is not { } input)
        {
            return NotFound();
        }

        return await FormAsync(ProductFormViewModel.From(id, input), cancellationToken);
    }

    [HttpPost("{id:int}/edit")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public Task<IActionResult> Edit(int id, ProductFormViewModel model, CancellationToken cancellationToken) => SaveAsync(id, model, cancellationToken);

    [HttpPost("{id:int}/delete")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await products.DeleteAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            this.ToastError(result.Errors[0].Message);
            return RedirectToAction(nameof(Details), new { id });
        }

        this.ToastSuccess("The product was removed.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id:int}/variants/generate")]
    [Authorize(Policy = Permissions.Catalog.VariantsManage)]
    public async Task<IActionResult> GenerateVariants(int id, GenerateVariantsViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!ModelState.IsValid)
        {
            this.ToastError(ModelState.Values.SelectMany(v => v.Errors).First().ErrorMessage);
            return RedirectToAction(nameof(Details), new { id });
        }

        var result = await products.GenerateVariantsAsync(id, model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "product.not_found")
            {
                return NotFound();
            }

            this.ToastError(result.Errors[0].Message);
        }
        else if (result.Value == 0)
        {
            this.ToastInfo("Those size and colour combinations already exist. Nothing new was added.");
        }
        else
        {
            this.ToastSuccess(result.Value == 1 ? "Added 1 variant." : $"Added {result.Value} variants.");
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:int}/variants/barcodes")]
    [Authorize(Policy = Permissions.Catalog.VariantsManage)]
    public async Task<IActionResult> AssignBarcodes(int id, CancellationToken cancellationToken)
    {
        var result = await products.AssignInternalBarcodesAsync(id, cancellationToken);
        if (result.Value == 0)
        {
            this.ToastInfo("Every variant already has a barcode.");
        }
        else
        {
            this.ToastSuccess(result.Value == 1 ? "Assigned 1 in-store barcode." : $"Assigned {result.Value} in-store barcodes.");
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet("{id:int}/variants/{variantId:int}/edit")]
    [Authorize(Policy = Permissions.Catalog.VariantsManage)]
    public async Task<IActionResult> EditVariant(int id, int variantId, CancellationToken cancellationToken)
    {
        if (await products.GetVariantAsync(id, variantId, cancellationToken) is not { } view)
        {
            return NotFound();
        }

        var model = VariantFormViewModel.From(view);
        model.CanEditPrice = Has(Permissions.Catalog.PricesEdit);
        return View(model);
    }

    [HttpPost("{id:int}/variants/{variantId:int}/edit")]
    [Authorize(Policy = Permissions.Catalog.VariantsManage)]
    public async Task<IActionResult> EditVariant(int id, int variantId, VariantFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (await products.GetVariantAsync(id, variantId, cancellationToken) is not { } view)
        {
            return NotFound();
        }

        model.View = view;
        model.CanEditPrice = Has(Permissions.Catalog.PricesEdit);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await products.UpdateVariantAsync(id, variantId, model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            AddErrors(result);
            return View(model);
        }

        this.ToastSuccess($"Saved {view.Sku}.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:int}/variants/{variantId:int}/delete")]
    [Authorize(Policy = Permissions.Catalog.VariantsManage)]
    public async Task<IActionResult> RemoveVariant(int id, int variantId, CancellationToken cancellationToken)
    {
        var result = await products.RemoveVariantAsync(id, variantId, cancellationToken);
        if (result.IsFailure)
        {
            this.ToastError(result.Errors[0].Message);
        }
        else
        {
            this.ToastSuccess("The variant was removed.");
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<IActionResult> SaveAsync(int? id, ProductFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Id = id;
        if (!ModelState.IsValid)
        {
            return await FormAsync(model, cancellationToken);
        }

        var result = await products.SaveAsync(id, model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "product.not_found")
            {
                return NotFound();
            }

            AddErrors(result);
            return await FormAsync(model, cancellationToken);
        }

        this.ToastSuccess(id is null ? $"Added “{model.Name.Trim()}”. Now add its sizes and colours." : $"Saved changes to “{model.Name.Trim()}”.");
        return RedirectToAction(nameof(Details), new { id = result.Value });
    }

    private async Task<IActionResult> FormAsync(ProductFormViewModel model, CancellationToken cancellationToken)
    {
        var current = model.Id is { } id ? await products.GetForEditAsync(id, cancellationToken) : null;
        model.Options = await products.FormOptionsAsync(current?.CategoryId, current?.BrandId, cancellationToken);
        model.CanEditPrice = model.IsNew || Has(Permissions.Catalog.PricesEdit);
        model.HasVariants = model.Id is { } productId && (await products.GetDetailsAsync(productId, cancellationToken))?.Variants.Count > 0;
        return View("Form", model);
    }

    private void AddErrors(Result result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Message);
        }
    }

    private bool Has(string permission) => User.HasClaim(AppClaimTypes.Permission, permission);
}
