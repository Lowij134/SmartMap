/* ============================================================================
 * [NOTE] Program.cs - Điểm khởi chạy (Entry Point) & cấu hình DI / Middleware
 * - Kiến trúc: ASP.NET Core Blazor Web App (.NET 8) chế độ InteractiveServer.
 * - Đăng ký DI Singleton (giữ state in-memory + bắn sự kiện realtime giữa các tab):
 *   + RoadTtlLeaseService   : Quản lý thời hạn (TTL) chặn đường & thông báo giờ cao điểm (SQLite).
 *   + ICampusMapDataService : Đọc & cache dữ liệu GeoJSON + đồ thị tĩnh (campus-smart-map.json).
 *   + CampusDirectory       : Đọc/ghi danh bạ tòa nhà, khoa, phòng & giảng viên (SQLite).
 *   + IShortestPathAlgorithm: Thuật toán Dijkstra tìm đường ngắn nhất (có cache đồ thị).
 *   + IRoadStatusService    : Lưu/đọc trạng thái đường hỏng/sửa (SQLite).
 *   + IRoadScheduleService  : Lưu/đọc lịch hẹn giờ chặn đường (SQLite).
 *   + IParkingService       : Quản lý chỗ trống bãi xe (SQLite) & thuật toán Min-Heap gợi ý bãi đỗ.
 * - Đăng ký EF Core DbContextFactory<CampusDbContext> kết nối SQLite (DefaultConnection).
 * - Pipeline HTTP: ExceptionHandler("/Error") & HSTS (Production) -> HTTPS -> StaticFiles
 *   -> Antiforgery -> MapRazorComponents<App>().AddInteractiveServerRenderMode().
 * ============================================================================ */
using System.IO.Compression;
using MapTesting.Components;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MapTesting.Data;
using MapTesting.Algorithm;
using MapTesting.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
    [
        "application/json",
        "application/geo+json",
        "application/javascript",
        "text/javascript",
        "text/css",
        "image/svg+xml"
    ]);
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);

var rawConnectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Data Source=App_Data/SmartCampusMap.db";
var sqliteBuilder = new SqliteConnectionStringBuilder(rawConnectionString);
if (!string.IsNullOrWhiteSpace(sqliteBuilder.DataSource)
    && !sqliteBuilder.DataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase)
    && !Path.IsPathRooted(sqliteBuilder.DataSource))
{
    sqliteBuilder.DataSource = Path.GetFullPath(
        Path.Combine(builder.Environment.ContentRootPath, sqliteBuilder.DataSource));
}
var dbDirectory = Path.GetDirectoryName(sqliteBuilder.DataSource);
if (!string.IsNullOrEmpty(dbDirectory))
{
    Directory.CreateDirectory(dbDirectory);
}
var sqliteConnectionString = sqliteBuilder.ToString();

builder.Services.AddSingleton<RoadTtlLeaseService>();
builder.Services.AddDbContextFactory<CampusDbContext>(options =>
    options.UseSqlite(sqliteConnectionString));
builder.Services.AddSingleton<ICampusMapDataService, CampusMapDataService>();
builder.Services.AddSingleton<CampusDirectory>();
builder.Services.AddSingleton<IShortestPathAlgorithm, DijkstraAlgorithm>();
builder.Services.AddSingleton<IRoadStatusService, RoadStatusService>();
builder.Services.AddSingleton<IRoadScheduleService, RoadScheduleService>();
builder.Services.AddHostedService<RoadScheduleMonitorService>();
builder.Services.AddSingleton<IParkingService, ParkingService>();
// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

if (!EF.IsDesignTime)
{
    using (var scope = app.Services.CreateScope())
    {
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<CampusDbContext>>();
        using var db = dbFactory.CreateDbContext();
        db.Database.Migrate();
    }

    // Khởi nạp & đồng bộ dữ liệu ban đầu vào SQLite (tự import từ file JSON cũ nếu DB còn trống)
    await app.Services.GetRequiredService<CampusDirectory>().ReadSnapshotAsync();
    await app.Services.GetRequiredService<IParkingService>().GetAllLotsAsync();
    await app.Services.GetRequiredService<IRoadStatusService>().GetBlockedRoadsAsync();
    await app.Services.GetRequiredService<IRoadScheduleService>().GetSchedulesAsync();
    _ = app.Services.GetRequiredService<RoadTtlLeaseService>().ActiveLeases;
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseResponseCompression();

app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        var path = ctx.Context.Request.Path.Value ?? "";
        if (path.StartsWith("/lib/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/bootstrap/", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        }
        else if (path.StartsWith("/js/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/images/", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/data/campus-smart-map.json", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.CacheControl = "public, max-age=86400";
        }
    }
});
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
