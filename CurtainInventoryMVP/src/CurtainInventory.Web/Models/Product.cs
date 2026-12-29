using System.ComponentModel.DataAnnotations;

namespace CurtainInventory.Web.Models;

public class Product
{
    public int Id { get; set; }

    [Required, StringLength(200)]
    [Display(Name = "اسم الصنف")]
    public string Name { get; set; } = "";

    [Required, StringLength(80)]
    [Display(Name = "كود الصنف")]
    public string Code { get; set; } = "";

    [StringLength(500)]
    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }

    [StringLength(100)]
    [Display(Name = "التصنيف")]
    public string? Category { get; set; }

    public string? ImagePath { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
