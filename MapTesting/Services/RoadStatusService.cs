/* ============================================================================
 * [NOTE] Services/RoadStatusService.cs - Lưu trữ & đồng bộ trạng thái đường hỏng/đang sửa
 * - Đọc/ghi danh sách RoadStatusRecord trong SQLite (bảng RoadStatuses; lần đầu tự
 *   import từ wwwroot/data/road-statuses.json nếu có).
 * - Chuẩn hóa StatusType hợp lệ ("maintenance" | "damaged" | "closed") và tự lọc bỏ
 *   bản ghi đã quá ExpiresAt khi khởi nạp lần đầu.
 * - Bắn sự kiện OnRoadStatusesChanged SAU khi nhả SemaphoreSlim để tránh deadlock.
 * ============================================================================ */
using System.Text.Encodings.Web;
using System.Text.Json;
using MapTesting.Data;
using MapTesting.Models;
using Microsoft.EntityFrameworkCore;

namespace MapTesting.Services;

/// <summary>
/// Lưu trạng thái đường hỏng / đang sửa vào SQLite (bảng RoadStatuses)
/// và thông báo cho các trang đang mở khi Quản trị viên lưu thay đổi.
/// </summary>
public class RoadStatusService : IRoadStatusService
{
    private const string RoadStatusesMigratedKey = "RoadStatusesMigrated";
    private static readonly string[] ValidTypes = { "maintenance", "damaged", "closed" };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _legacyFilePath;
    private readonly IDbContextFactory<CampusDbContext> _dbFactory;
    private readonly ILogger<RoadStatusService> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<RoadStatusRecord>? _cache;

    public event Action? OnRoadStatusesChanged;

    public RoadStatusService(
        IWebHostEnvironment env,
        IDbContextFactory<CampusDbContext> dbFactory,
        ILogger<RoadStatusService> logger)
    {
        _dbFactory = dbFactory;
        _logger = logger;
        _legacyFilePath = Path.Combine(
            env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"),
            "data",
            "road-statuses.json");
    }

    public async Task<IReadOnlyList<RoadStatusRecord>> GetBlockedRoadsAsync()
    {
        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            return _cache!.Select(r => r.Clone()).ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveBlockedRoadsAsync(IEnumerable<RoadStatusRecord> records)
    {
        await _lock.WaitAsync();
        try
        {
            var normalized = new Dictionary<string, RoadStatusRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in records)
            {
                if (string.IsNullOrWhiteSpace(r.RoadId)) continue;
                var id = r.RoadId.Trim();
                normalized[id] = new RoadStatusRecord
                {
                    RoadId = id,
                    StatusType = ValidTypes.Contains(r.StatusType) ? r.StatusType : "maintenance",
                    Reason = string.IsNullOrWhiteSpace(r.Reason) ? null : r.Reason.Trim(),
                    PeakNote = string.IsNullOrWhiteSpace(r.PeakNote) ? null : r.PeakNote.Trim(),
                    ExpiresAt = r.ExpiresAt,
                    UpdatedAt = DateTime.Now
                };
            }

            var list = normalized.Values.OrderBy(x => x.RoadId, StringComparer.OrdinalIgnoreCase).ToList();
            await PersistListAsync(list);
            _cache = list;
        }
        finally
        {
            _lock.Release();
        }

        // Báo thay đổi SAU khi nhả khóa để tránh deadlock
        OnRoadStatusesChanged?.Invoke();
    }

    private async Task EnsureLoadedAsync()
    {
        if (_cache is not null) return;

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var isMigrated = await db.AppMetadata.AsNoTracking()
                .AnyAsync(m => m.Key == RoadStatusesMigratedKey);
            var rows = await db.RoadStatuses.AsNoTracking().ToListAsync();
            var now = DateTimeOffset.Now;

            if (!isMigrated && rows.Count == 0 && File.Exists(_legacyFilePath))
            {
                var json = await File.ReadAllTextAsync(_legacyFilePath);
                var loaded = JsonSerializer.Deserialize<List<RoadStatusRecord>>(json, JsonOptions) ?? new();
                var active = loaded
                    .Where(r => !string.IsNullOrWhiteSpace(r.RoadId) && (!r.ExpiresAt.HasValue || r.ExpiresAt.Value > now))
                    .OrderBy(r => r.RoadId, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                await PersistListAsync(active);
                _cache = active;
                return;
            }

            var activeDb = rows
                .Where(r => !r.ExpiresAt.HasValue || r.ExpiresAt.Value > now)
                .OrderBy(r => r.RoadId, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (!isMigrated || activeDb.Count != rows.Count)
            {
                await PersistListAsync(activeDb);
            }

            _cache = activeDb;
            return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể đọc trạng thái đường từ SQLite");
        }

        _cache = new List<RoadStatusRecord>();
    }

    private async Task PersistListAsync(List<RoadStatusRecord> list)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        await db.RoadStatuses.ExecuteDeleteAsync();
        db.RoadStatuses.AddRange(list.Select(r => r.Clone()));

        var meta = await db.AppMetadata.FindAsync(RoadStatusesMigratedKey);
        if (meta is null)
            db.AppMetadata.Add(new AppMetadataEntity { Key = RoadStatusesMigratedKey, Value = "true", UpdatedAt = DateTimeOffset.Now });
        else
            meta.UpdatedAt = DateTimeOffset.Now;

        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}
