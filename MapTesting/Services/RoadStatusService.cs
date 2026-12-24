/* ============================================================================
 * [NOTE] Services/RoadStatusService.cs - Lưu trữ & đồng bộ trạng thái đường hỏng/đang sửa
 * - Đọc/ghi danh sách RoadStatusRecord tại wwwroot/data/road-statuses.json (atomic .tmp).
 * - Chuẩn hóa StatusType hợp lệ ("maintenance" | "damaged" | "closed") và tự lọc bỏ
 *   bản ghi đã quá ExpiresAt khi khởi nạp lần đầu.
 * - Bắn sự kiện OnRoadStatusesChanged SAU khi nhả SemaphoreSlim để tránh deadlock.
 * ============================================================================ */
using System.Text.Encodings.Web;
using System.Text.Json;
using MapTesting.Models;

namespace MapTesting.Services;

/// <summary>
/// Lưu trạng thái đường hỏng / đang sửa vào wwwroot/data/road-statuses.json
/// và thông báo cho các trang đang mở khi Quản trị viên lưu thay đổi.
/// </summary>
public class RoadStatusService : IRoadStatusService
{
    private static readonly string[] ValidTypes = { "maintenance", "damaged", "closed" };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _filePath;
    private readonly ILogger<RoadStatusService> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<RoadStatusRecord>? _cache;

    public event Action? OnRoadStatusesChanged;

    public RoadStatusService(IWebHostEnvironment env, ILogger<RoadStatusService> logger)
    {
        _logger = logger;
        _filePath = Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "data", "road-statuses.json");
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

            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var tmpPath = _filePath + ".tmp";
            await File.WriteAllTextAsync(tmpPath, JsonSerializer.Serialize(list, JsonOptions));
            File.Move(tmpPath, _filePath, overwrite: true);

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
            if (File.Exists(_filePath))
            {
                var json = await File.ReadAllTextAsync(_filePath);
                var loaded = JsonSerializer.Deserialize<List<RoadStatusRecord>>(json, JsonOptions) ?? new();
                var now = DateTimeOffset.Now;
                var active = loaded.Where(r => !r.ExpiresAt.HasValue || r.ExpiresAt.Value > now).ToList();
                _cache = active;

                if (active.Count != loaded.Count)
                {
                    var tmpPath = _filePath + ".tmp";
                    await File.WriteAllTextAsync(tmpPath, JsonSerializer.Serialize(active, JsonOptions));
                    File.Move(tmpPath, _filePath, overwrite: true);
                }
                return;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể đọc file trạng thái đường {FilePath}", _filePath);
        }

        _cache = new List<RoadStatusRecord>();
    }
}
