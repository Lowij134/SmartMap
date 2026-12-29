/* ============================================================================
 * [NOTE] Services/RoadScheduleService.cs - Lưu trữ & đánh giá lịch hẹn giờ chặn đường
 * - Lưu bền vững vào SQLite (bảng RoadSchedules; lần đầu tự import từ
 *   App_Data/road-schedules.json nếu có).
 * - Đánh giá các lịch đang có hiệu lực tại thời điểm thực tế (hoặc thời điểm giả lập)
 *   và chuyển đổi thành danh sách RoadStatusRecord để hòa nhập vào bản đồ & Dijkstra.
 * - Theo dõi chữ ký tập đường đang kích hoạt (active signature) để BackgroundService
 *   tự động bắn sự kiện OnSchedulesChanged đúng lúc đến giờ chặn / hết giờ chặn.
 * ============================================================================ */
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using MapTesting.Data;
using MapTesting.Models;
using Microsoft.EntityFrameworkCore;

namespace MapTesting.Services;

public sealed class RoadScheduleService : IRoadScheduleService
{
    private const string RoadSchedulesMigratedKey = "RoadSchedulesMigrated";
    private static readonly string[] ValidTypes = { "maintenance", "damaged", "closed" };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _legacyFilePath;
    private readonly IDbContextFactory<CampusDbContext> _dbFactory;
    private readonly ILogger<RoadScheduleService> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<RoadBlockSchedule>? _cache;
    private string? _lastActiveSignature;

    public event Action? OnSchedulesChanged;

    public RoadScheduleService(
        IWebHostEnvironment env,
        IDbContextFactory<CampusDbContext> dbFactory,
        ILogger<RoadScheduleService> logger)
    {
        _dbFactory = dbFactory;
        _logger = logger;
        _legacyFilePath = Path.Combine(env.ContentRootPath, "App_Data", "road-schedules.json");
    }

    public async Task<IReadOnlyList<RoadBlockSchedule>> GetSchedulesAsync()
    {
        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            return _cache!.Select(s => s.Clone()).ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveScheduleAsync(RoadBlockSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();

            var nowOffset = DateTimeOffset.Now;
            var id = string.IsNullOrWhiteSpace(schedule.Id)
                ? Guid.NewGuid().ToString("N")[..10]
                : schedule.Id.Trim();

            var existingIndex = _cache!.FindIndex(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            var createdAt = existingIndex >= 0 ? _cache[existingIndex].CreatedAt : nowOffset;

            var normalized = new RoadBlockSchedule
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(schedule.Name) ? "Lịch chặn đường" : schedule.Name.Trim(),
                RoadIds = schedule.RoadIds
                    .Where(r => !string.IsNullOrWhiteSpace(r))
                    .Select(r => r.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                StatusType = ValidTypes.Contains(schedule.StatusType) ? schedule.StatusType : "closed",
                Reason = string.IsNullOrWhiteSpace(schedule.Reason) ? null : schedule.Reason.Trim(),
                PeakNote = string.IsNullOrWhiteSpace(schedule.PeakNote) ? null : schedule.PeakNote.Trim(),
                Recurrence = schedule.Recurrence,
                DaysOfWeek = schedule.Recurrence == RoadScheduleRecurrence.Weekly
                    ? RoadBlockSchedule.NormalizeDays(schedule.DaysOfWeek)
                    : new List<DayOfWeek>(),
                SpecificDate = schedule.Recurrence == RoadScheduleRecurrence.Once
                    ? schedule.SpecificDate
                    : null,
                StartTime = schedule.StartTime,
                EndTime = schedule.EndTime,
                IsEnabled = schedule.IsEnabled,
                CreatedAt = createdAt,
                UpdatedAt = nowOffset
            };

            if (existingIndex >= 0)
                _cache[existingIndex] = normalized;
            else
                _cache.Add(normalized);

            SortCache();
            await PersistCacheAsync();
            _lastActiveSignature = BuildSignature(EvaluateActiveBlocks(_cache, DateTime.Now));
        }
        finally
        {
            _lock.Release();
        }

        OnSchedulesChanged?.Invoke();
    }

    public async Task DeleteScheduleAsync(string scheduleId)
    {
        if (string.IsNullOrWhiteSpace(scheduleId)) return;

        var removed = false;
        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            removed = _cache!.RemoveAll(x => string.Equals(x.Id, scheduleId.Trim(), StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                await PersistCacheAsync();
                _lastActiveSignature = BuildSignature(EvaluateActiveBlocks(_cache, DateTime.Now));
            }
        }
        finally
        {
            _lock.Release();
        }

        if (removed)
            OnSchedulesChanged?.Invoke();
    }

    public async Task SetScheduleEnabledAsync(string scheduleId, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(scheduleId)) return;

        var changed = false;
        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            var item = _cache!.FirstOrDefault(x => string.Equals(x.Id, scheduleId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (item is not null && item.IsEnabled != enabled)
            {
                item.IsEnabled = enabled;
                item.UpdatedAt = DateTimeOffset.Now;
                await PersistCacheAsync();
                _lastActiveSignature = BuildSignature(EvaluateActiveBlocks(_cache!, DateTime.Now));
                changed = true;
            }
        }
        finally
        {
            _lock.Release();
        }

        if (changed)
            OnSchedulesChanged?.Invoke();
    }

    public async Task<IReadOnlyList<RoadStatusRecord>> GetActiveScheduledBlocksAsync(DateTime? atLocalTime = null)
    {
        var now = atLocalTime ?? DateTime.Now;
        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            return EvaluateActiveBlocks(_cache!, now);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<bool> RefreshActiveStateAsync(DateTime? atLocalTime = null)
    {
        var now = atLocalTime ?? DateTime.Now;
        var changed = false;

        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            var active = EvaluateActiveBlocks(_cache!, now);
            var sig = BuildSignature(active);
            if (_lastActiveSignature is null)
            {
                _lastActiveSignature = sig;
            }
            else if (!string.Equals(_lastActiveSignature, sig, StringComparison.Ordinal))
            {
                _lastActiveSignature = sig;
                changed = true;
            }
        }
        finally
        {
            _lock.Release();
        }

        if (changed)
            OnSchedulesChanged?.Invoke();

        return changed;
    }

    private static List<RoadStatusRecord> EvaluateActiveBlocks(IReadOnlyList<RoadBlockSchedule> schedules, DateTime localNow)
    {
        var resultByRoad = new Dictionary<string, RoadStatusRecord>(StringComparer.OrdinalIgnoreCase);

        foreach (var schedule in schedules)
        {
            var windowEnd = schedule.GetActiveWindowEnd(localNow);
            if (!windowEnd.HasValue) continue;

            var expiresAt = new DateTimeOffset(windowEnd.Value, TimeZoneInfo.Local.GetUtcOffset(windowEnd.Value));
            var reason = !string.IsNullOrWhiteSpace(schedule.Reason)
                ? schedule.Reason.Trim()
                : schedule.Name;
            var timeLabel = schedule.GetTimeRangeLabel();

            foreach (var roadId in schedule.RoadIds)
            {
                if (string.IsNullOrWhiteSpace(roadId)) continue;

                // Nếu nhiều lịch cùng chặn 1 đoạn đường: ưu tiên lịch có hạn kết thúc muộn hơn
                if (resultByRoad.TryGetValue(roadId, out var existing))
                {
                    if (existing.ExpiresAt.HasValue && existing.ExpiresAt.Value >= expiresAt)
                        continue;
                }

                resultByRoad[roadId] = new RoadStatusRecord
                {
                    RoadId = roadId,
                    StatusType = ValidTypes.Contains(schedule.StatusType) ? schedule.StatusType : "closed",
                    Reason = reason,
                    PeakNote = schedule.PeakNote,
                    ExpiresAt = expiresAt,
                    UpdatedAt = schedule.UpdatedAt.LocalDateTime,
                    IsScheduled = true,
                    ScheduleId = schedule.Id,
                    ScheduleName = schedule.Name,
                    ScheduleWindowLabel = timeLabel
                };
            }
        }

        return resultByRoad.Values
            .OrderBy(r => r.RoadId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string BuildSignature(IReadOnlyList<RoadStatusRecord> active)
    {
        if (active.Count == 0) return string.Empty;
        return string.Join("|", active.Select(r =>
            $"{r.RoadId}:{r.ScheduleId}:{r.StatusType}:{r.Reason}:{r.ExpiresAt?.ToUnixTimeSeconds()}"));
    }

    private void SortCache()
    {
        _cache!.Sort((a, b) =>
        {
            var cmp = a.StartTime.CompareTo(b.StartTime);
            return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static RoadScheduleEntity ToEntity(RoadBlockSchedule s) => new()
    {
        Id = s.Id,
        Name = s.Name,
        RoadIdsJson = JsonSerializer.Serialize(s.RoadIds, JsonOptions),
        StatusType = s.StatusType,
        Reason = s.Reason,
        PeakNote = s.PeakNote,
        Recurrence = s.Recurrence,
        DaysOfWeekJson = JsonSerializer.Serialize(s.DaysOfWeek, JsonOptions),
        SpecificDate = s.SpecificDate,
        StartTime = s.StartTime,
        EndTime = s.EndTime,
        IsEnabled = s.IsEnabled,
        CreatedAt = s.CreatedAt,
        UpdatedAt = s.UpdatedAt
    };

    private static RoadBlockSchedule ToModel(RoadScheduleEntity e)
    {
        var roadIds = JsonSerializer.Deserialize<List<string>>(e.RoadIdsJson, JsonOptions) ?? new();
        var days = JsonSerializer.Deserialize<List<DayOfWeek>>(e.DaysOfWeekJson, JsonOptions) ?? new();
        return new RoadBlockSchedule
        {
            Id = string.IsNullOrWhiteSpace(e.Id) ? Guid.NewGuid().ToString("N")[..10] : e.Id,
            Name = e.Name,
            RoadIds = roadIds,
            StatusType = ValidTypes.Contains(e.StatusType) ? e.StatusType : "closed",
            Reason = e.Reason,
            PeakNote = e.PeakNote,
            Recurrence = e.Recurrence,
            DaysOfWeek = e.Recurrence == RoadScheduleRecurrence.Weekly
                ? RoadBlockSchedule.NormalizeDays(days)
                : new List<DayOfWeek>(),
            SpecificDate = e.SpecificDate,
            StartTime = e.StartTime,
            EndTime = e.EndTime,
            IsEnabled = e.IsEnabled,
            CreatedAt = e.CreatedAt,
            UpdatedAt = e.UpdatedAt
        };
    }

    private async Task EnsureLoadedAsync()
    {
        if (_cache is not null) return;

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var isMigrated = await db.AppMetadata.AsNoTracking()
                .AnyAsync(m => m.Key == RoadSchedulesMigratedKey);
            var rows = await db.RoadSchedules.AsNoTracking().ToListAsync();

            if (!isMigrated && rows.Count == 0 && File.Exists(_legacyFilePath))
            {
                var json = await File.ReadAllTextAsync(_legacyFilePath);
                var loaded = JsonSerializer.Deserialize<List<RoadBlockSchedule>>(json, JsonOptions) ?? new();
                _cache = loaded
                    .Where(s => s is not null)
                    .Select(s =>
                    {
                        if (string.IsNullOrWhiteSpace(s.Id))
                            s.Id = Guid.NewGuid().ToString("N")[..10];
                        s.RoadIds ??= new();
                        s.DaysOfWeek = s.Recurrence == RoadScheduleRecurrence.Weekly
                            ? RoadBlockSchedule.NormalizeDays(s.DaysOfWeek ?? new())
                            : new();
                        s.StatusType = ValidTypes.Contains(s.StatusType) ? s.StatusType : "closed";
                        return s;
                    })
                    .ToList();
                SortCache();
                await PersistCacheAsync();
                _lastActiveSignature = BuildSignature(EvaluateActiveBlocks(_cache, DateTime.Now));
                return;
            }

            _cache = rows.Select(ToModel).ToList();
            SortCache();
            if (!isMigrated)
            {
                await PersistCacheAsync();
            }
            _lastActiveSignature = BuildSignature(EvaluateActiveBlocks(_cache, DateTime.Now));
            return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể đọc lịch hẹn chặn đường từ SQLite");
        }

        _cache = new List<RoadBlockSchedule>();
        _lastActiveSignature = string.Empty;
    }

    private async Task PersistCacheAsync()
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        await db.RoadSchedules.ExecuteDeleteAsync();
        db.RoadSchedules.AddRange(_cache!.Select(ToEntity));

        var meta = await db.AppMetadata.FindAsync(RoadSchedulesMigratedKey);
        if (meta is null)
            db.AppMetadata.Add(new AppMetadataEntity { Key = RoadSchedulesMigratedKey, Value = "true", UpdatedAt = DateTimeOffset.Now });
        else
            meta.UpdatedAt = DateTimeOffset.Now;

        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}
