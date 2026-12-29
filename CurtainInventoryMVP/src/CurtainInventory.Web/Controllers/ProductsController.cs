using CurtainInventory.Web.Data;
using CurtainInventory.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ClosedXML.Excel;
using ClosedXML.Excel.Drawings;
using System.Text;

namespace CurtainInventory.Web.Controllers;

public class ProductsController(AppDbContext db, IWebHostEnvironment env) : Controller
{
    public async Task<IActionResult> Index() =>
        View(await db.Products.OrderBy(p => p.Name).ToListAsync());

    public IActionResult Create() => View(new Product());

    public IActionResult Import() => View();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Import(IFormFile? workbook)
    {
        if (workbook is null || workbook.Length == 0)
        {
            TempData["Error"] = "اختَر ملف Excel أولاً.";
            return RedirectToAction(nameof(Import));
        }

        var extension = Path.GetExtension(workbook.FileName).ToLowerInvariant();
        if (extension is not ".xlsx" and not ".xlsm")
        {
            TempData["Error"] = "ارفع ملف Excel بصيغة XLSX فقط.";
            return RedirectToAction(nameof(Import));
        }

        var imported = 0;
        var skippedExisting = 0;
        var skippedInvalid = 0;
        var skippedDuplicate = 0;

        await using var stream = new MemoryStream();
        await workbook.CopyToAsync(stream);
        stream.Position = 0;

        try
        {
            using var excel = new XLWorkbook(stream);
            await using var transaction = await db.Database.BeginTransactionAsync();

            foreach (var sheet in excel.Worksheets)
            {
                var picturesByRow = new Dictionary<int, IXLPicture>();
                foreach (var picture in sheet.Pictures)
                {
                    var row = picture.TopLeftCell.Address.RowNumber;
                    if (!picturesByRow.ContainsKey(row)) picturesByRow[row] = picture;
                }

                var existingCodes = await db.Products.Select(p => p.Code).ToListAsync();
                var seenCodes = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);

                var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
                for (var row = 2; row <= lastRow; row++)
                {
                    var name = sheet.Cell(row, 1).GetString().Trim();
                    var code = sheet.Cell(row, 2).GetString().Trim().Trim('\u00a0', ' ');
                    var notes = sheet.Cell(row, 3).GetString().Trim();

                    if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(code))
                        continue;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(code))
                    {
                        skippedInvalid++;
                        continue;
                    }
                    if (seenCodes.Contains(code))
                    {
                        var exists = await db.Products.AnyAsync(p => p.Code == code);
                        if (exists) skippedExisting++;
                        else skippedDuplicate++;
                        continue;
                    }

                    var product = new Product
                    {
                        Name = name.Length > 200 ? name[..200] : name,
                        Code = code.Length > 80 ? code[..80] : code,
                        Notes = string.IsNullOrWhiteSpace(notes)
                            ? null
                            : notes.Length > 500 ? notes[..500] : notes,
                        Category = sheet.Name.Trim().Length > 100
                            ? sheet.Name.Trim()[..100]
                            : sheet.Name.Trim()
                    };

                    if (picturesByRow.TryGetValue(row, out var picture))
                        product.ImagePath = await SaveWorkbookImage(picture);

                    db.Products.Add(product);
                    seenCodes.Add(product.Code);
                    imported++;
                }
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception ex)
        {
            TempData["Error"] = "تعذر قراءة ملف Excel: " + ex.Message;
            return RedirectToAction(nameof(Import));
        }

        var summary = new StringBuilder($"تم استيراد {imported} صنف.");
        if (skippedExisting > 0) summary.Append($" تم تخطي {skippedExisting} صنفاً بكود موجود مسبقاً.");
        if (skippedDuplicate > 0) summary.Append($" تم تخطي {skippedDuplicate} كود متكرر داخل الشيت.");
        if (skippedInvalid > 0) summary.Append($" تم تخطي {skippedInvalid} صف غير مكتمل.");
        TempData["Message"] = summary.ToString();
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Product product, IFormFile? image)
    {
        if (image is not null && image.Length > 0 && !IsImage(image))
            ModelState.AddModelError("image", "ارفع ملف صورة فقط.");
        if (await db.Products.AnyAsync(p => p.Code == product.Code))
            ModelState.AddModelError(nameof(product.Code), "كود الصنف مستخدم بالفعل.");
        if (!ModelState.IsValid) return View(product);

        if (image is not null) product.ImagePath = await SaveImage(image);
        db.Products.Add(product);
        await db.SaveChangesAsync();
        TempData["Message"] = "تم حفظ الصنف.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Edit(int id)
    {
        var product = await db.Products.FindAsync(id);
        return product is null ? NotFound() : View(product);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Product input, IFormFile? image)
    {
        var product = await db.Products.FindAsync(id);
        if (product is null) return NotFound();
        if (await db.Products.AnyAsync(p => p.Code == input.Code && p.Id != id))
            ModelState.AddModelError(nameof(input.Code), "كود الصنف مستخدم بالفعل.");
        if (image is not null && !IsImage(image))
            ModelState.AddModelError("image", "ارفع ملف صورة فقط.");
        if (!ModelState.IsValid) return View(input);

        product.Name = input.Name;
        product.Code = input.Code;
        product.Category = input.Category;
        product.Notes = input.Notes;
        if (image is not null) product.ImagePath = await SaveImage(image);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var product = await db.Products.FindAsync(id);
        if (product is not null)
        {
            if (await db.InventoryRecords.AnyAsync(r => r.ProductId == id))
                TempData["Error"] = "لا يمكن حذف صنف تم تسجيله في الجرد.";
            else
            {
                db.Products.Remove(product);
                await db.SaveChangesAsync();
            }
        }
        return RedirectToAction(nameof(Index));
    }

    private bool IsImage(IFormFile file) =>
        file.ContentType.StartsWith("image/") &&
        new[] { ".jpg", ".jpeg", ".png", ".webp" }.Contains(Path.GetExtension(file.FileName).ToLowerInvariant());

    private async Task<string> SaveWorkbookImage(IXLPicture picture)
    {
        var folder = Path.Combine(env.WebRootPath, "uploads", "products");
        Directory.CreateDirectory(folder);
        var extension = picture.Format switch
        {
            XLPictureFormat.Png => ".png",
            XLPictureFormat.Jpeg => ".jpg",
            XLPictureFormat.Gif => ".gif",
            _ => ".png"
        };
        var name = $"{Guid.NewGuid():N}{extension}";
        await using var stream = System.IO.File.Create(Path.Combine(folder, name));
        await stream.WriteAsync(picture.ImageStream.ToArray());
        return $"/uploads/products/{name}";
    }

    private async Task<string> SaveImage(IFormFile image)
    {
        var folder = Path.Combine(env.WebRootPath, "uploads", "products");
        Directory.CreateDirectory(folder);
        var name = $"{Guid.NewGuid():N}{Path.GetExtension(image.FileName).ToLowerInvariant()}";
        await using var stream = System.IO.File.Create(Path.Combine(folder, name));
        await image.CopyToAsync(stream);
        return $"/uploads/products/{name}";
    }
}
