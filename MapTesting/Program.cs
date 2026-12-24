/* ============================================================================
 * [NOTE] Program.cs - Điểm khởi chạy (Entry Point) & cấu hình DI / Middleware
 * - Kiến trúc: ASP.NET Core Blazor Web App (.NET 8) chế độ InteractiveServer.
 * - Đăng ký DI Singleton (giữ state in-memory + bắn sự kiện realtime giữa các tab):
 *   + RoadTtlLeaseService   : Quản lý thời hạn (TTL) chặn đường & thông báo giờ cao điểm.
 *   + ICampusMapDataService : Đọc & cache dữ liệu GeoJSON + đồ thị (campus-smart-map.json).
 *   + CampusDirectory       : Đọc/ghi danh bạ tòa nhà & giảng viên (App_Data/directory.json).
 *   + IShortestPathAlgorithm: Thuật toán Dijkstra tìm đường ngắn nhất (có cache đồ thị).
 *   + IRoadStatusService    : Lưu/đọc trạng thái đường hỏng/sửa (wwwroot/data/road-statuses.json).
 *   + IParkingService       : Quản lý chỗ trống bãi xe & thuật toán Min-Heap gợi ý bãi đỗ.
 * - Đăng ký EF Core DbContextFactory<CampusDbContext> kết nối SQL Server (DefaultConnection).
 * - Pipeline HTTP: ExceptionHandler("/Error") & HSTS (Production) -> HTTPS -> StaticFiles
 *   -> Antiforgery -> MapRazorComponents<App>().AddInteractiveServerRenderMode().
 * ============================================================================ */
using MapTesting.Components;
using Microsoft.EntityFrameworkCore;
using MapTesting.Data;
using MapTesting.Algorithm;
using MapTesting.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<RoadTtlLeaseService>();
builder.Services.AddDbContextFactory<CampusDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddSingleton<ICampusMapDataService, CampusMapDataService>();
builder.Services.AddSingleton<CampusDirectory>();
builder.Services.AddSingleton<IShortestPathAlgorithm, DijkstraAlgorithm>();
builder.Services.AddSingleton<IRoadStatusService, RoadStatusService>();
builder.Services.AddSingleton<IParkingService, ParkingService>();
// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
