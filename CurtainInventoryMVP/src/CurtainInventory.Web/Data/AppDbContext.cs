using CurtainInventory.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace CurtainInventory.Web.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<InventoryRecord> InventoryRecords => Set<InventoryRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>()
            .HasIndex(p => p.Code).IsUnique();
        modelBuilder.Entity<Product>()
            .Property(p => p.Name).HasMaxLength(200).IsRequired();
        modelBuilder.Entity<Product>()
            .Property(p => p.Code).HasMaxLength(80).IsRequired();
        modelBuilder.Entity<InventoryRecord>()
            .HasOne(r => r.Product)
            .WithMany()
            .HasForeignKey(r => r.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
