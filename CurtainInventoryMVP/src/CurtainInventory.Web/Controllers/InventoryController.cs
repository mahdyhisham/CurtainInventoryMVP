using CurtainInventory.Web.Data;
using CurtainInventory.Web.Models;
using CurtainInventory.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CurtainInventory.Web.Controllers;

public class InventoryController(AppDbContext db, AiMatchingService ai, IWebHostEnvironment env) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        ViewBag.ProductsCount = await db.Products.CountAsync(p => p.ImagePath != null);
        ViewBag.Categories = await db.Products
            .Where(p => p.ImagePath != null && p.Category != null && p.Category != "")
            .Select(p => p.Category!)
            .Distinct()
            .OrderBy(c => c)
            .ToListAsync();
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(15_000_000)]
    public async Task<IActionResult> Match(IFormFile? image, string? category)
    {
        if (image is null || image.Length == 0)
        {
            TempData["Error"] = "اختار صورة أولاً.";
            return RedirectToAction(nameof(Index));
        }
        if (string.IsNullOrWhiteSpace(category))
        {
            TempData["Error"] = "اختَر التصنيف أولاً لتسريع المطابقة.";
            return RedirectToAction(nameof(Index));
        }

        var products = await db.Products
            .Where(p => p.ImagePath != null && p.Category == category)
            .ToListAsync();
        if (products.Count == 0)
        {
            TempData["Error"] = "أضف أصنافاً وصورها المرجعية أولاً.";
            return RedirectToAction(nameof(Index));
        }

        var refs = products.Select(p => (
            p.Code, p.Name,
            Path.Combine(env.WebRootPath, p.ImagePath!.TrimStart('/').Replace('/', Path.DirectorySeparatorChar))
        )).ToList();

        try
        {
            var result = await ai.MatchAsync(image, refs);
            if (!result.success)
            {
                TempData["Error"] = result.message;
                return RedirectToAction(nameof(Index));
            }

            var uploadedFolder = Path.Combine(env.WebRootPath, "uploads", "inventory");
            Directory.CreateDirectory(uploadedFolder);
            var filename = $"{Guid.NewGuid():N}{Path.GetExtension(image.FileName)}";
            var fullPath = Path.Combine(uploadedFolder, filename);
            await using (var fs = System.IO.File.Create(fullPath))
                await image.CopyToAsync(fs);

            TempData["QueryImage"] = $"/uploads/inventory/{filename}";
            TempData["Matches"] = System.Text.Json.JsonSerializer.Serialize(result.matches);
            return RedirectToAction(nameof(Results));
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"تعذر الاتصال بخدمة AI: {ex.Message}";
            return RedirectToAction(nameof(Index));
        }
    }

    [HttpGet]
    public IActionResult Results()
    {
        ViewBag.QueryImage = TempData["QueryImage"];
        var json = TempData["Matches"] as string;
        ViewBag.Matches = json ?? "[]";
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(string code, int quantity = 1, string? sourceImagePath = null)
    {
        var product = await db.Products.SingleOrDefaultAsync(p => p.Code == code);
        if (product is null) return NotFound();
        if (quantity < 1 || quantity > 100000)
        {
            TempData["Error"] = "الكمية غير صحيحة.";
            return RedirectToAction(nameof(Index));
        }
        db.InventoryRecords.Add(new InventoryRecord
        {
            ProductId = product.Id,
            Quantity = quantity,
            SourceImagePath = sourceImagePath
        });
        await db.SaveChangesAsync();
        TempData["Message"] = $"تم تسجيل {quantity} من الصنف {product.Name}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Report()
    {
        var report = await db.InventoryRecords
            .Include(r => r.Product)
            .GroupBy(r => new { r.ProductId, r.Product!.Code, r.Product.Name })
            .Select(g => new InventorySummary(g.Key.Code, g.Key.Name, g.Sum(x => x.Quantity), g.Count()))
            .OrderBy(x => x.Name).ToListAsync();
        return View(report);
    }
}

public record InventorySummary(string Code, string Name, int TotalQuantity, int CountOperations);
