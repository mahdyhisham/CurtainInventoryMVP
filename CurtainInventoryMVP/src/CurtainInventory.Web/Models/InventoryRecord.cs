using System.ComponentModel.DataAnnotations;

namespace CurtainInventory.Web.Models;

public class InventoryRecord
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    [Range(1, 100000)]
    public int Quantity { get; set; } = 1;
    public DateTime CountedAt { get; set; } = DateTime.UtcNow;
    public string? SourceImagePath { get; set; }
    public string? ConfirmedBy { get; set; }
}
