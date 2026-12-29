using CurtainInventory.Web.Data;
using CurtainInventory.Web.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Default") ??
        "Data Source=curtain-inventory.db"));
builder.Services.AddHttpClient<AiMatchingService>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["AiService:BaseUrl"] ?? "http://127.0.0.1:8001/");
    client.Timeout = TimeSpan.FromMinutes(30);
});

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();

    var connection = db.Database.GetDbConnection();
    connection.Open();
    using (var command = connection.CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(Products);";
        var hasCategory = false;
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader["name"]?.ToString(), "Category", StringComparison.OrdinalIgnoreCase))
                    hasCategory = true;
            }
        }
        if (!hasCategory)
        {
            command.CommandText = "ALTER TABLE Products ADD COLUMN Category TEXT NULL;";
            command.ExecuteNonQuery();
        }
    }
}
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
}
app.UseStaticFiles();
app.UseRouting();
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

_ = Task.Run(async () =>
{
    await Task.Delay(TimeSpan.FromSeconds(10));
    try
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();
        var ai = scope.ServiceProvider.GetRequiredService<AiMatchingService>();
        var products = await db.Products
            .Where(p => p.ImagePath != null)
            .ToListAsync();
        var references = products.Select(p => (
            p.Code,
            p.Name,
            System.IO.Path.Combine(env.WebRootPath, p.ImagePath!.TrimStart('/').Replace('/', System.IO.Path.DirectorySeparatorChar))
        )).ToList();
        await ai.PrewarmAsync(references);
    }
    catch
    {
        // The matching service can be unavailable during startup; requests will retry normally.
    }
});

app.Run();
