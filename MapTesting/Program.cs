using MapTesting.Components;
using Microsoft.EntityFrameworkCore;
using MapTesting.Data;
using MapTesting.Algorithm;
using MapTesting.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContextFactory<CampusDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddScoped<AdminAuthService>();
builder.Services.AddSingleton<ICampusMapDataService, CampusMapDataService>();
builder.Services.AddSingleton<IShortestPathAlgorithm, DijkstraAlgorithm>();
builder.Services.AddSingleton<IRoadStatusService, RoadStatusService>();
builder.Services.AddSingleton<IParkingService, ParkingService>();
builder.Services.AddSingleton<AdminOpsService>();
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
