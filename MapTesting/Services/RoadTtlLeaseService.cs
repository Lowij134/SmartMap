/* ============================================================================
 * [NOTE] Services/RoadTtlLeaseService.cs - Quản lý thời hạn (TTL) chặn đường & lưu ý cao điểm
 * - Lưu bền vững trong SQLite (bảng RoadTtlLeases & RushHourNotices; lần đầu tự import
 *   từ App_Data/road-ttl-leases.json và App_Data/rush-hour-notice.json nếu có):
 *   1. RoadTtlLeases   : Thời hạn hiệu lực (Indefinite, 30p, 2h, EndOfDay) cho từng đoạn đường chặn.
 *   2. RushHourNotices : Thông báo giờ cao điểm toàn khuôn viên (mặc định hết hạn sau 90 phút).
 * - Cung cấp PurgeExpired() (được RoadScheduleMonitorService & Test.razor gọi để tự động gỡ
 *   đoạn đường hết hạn), SyncActiveRoads() (đồng bộ sau khi Admin lưu) và FormatMetaLine().
 * ============================================================================ */
using System.Text.Encodings.Web;
using System.Text.Json;
using MapTesting.Data;
using MapTesting.Models;
using Microsoft.EntityFrameworkCore;

namespace MapTesting.Services;

public enum OpsTtlPreset
{
    Indefinite,
    Minutes30,
    Hours2,
    EndOfDay
}

public sealed record RoadTtlLease(
    string RoadId,
    string RoadName,
    string StatusLabel,
    string? Reason,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ExpiresAt,
    OpsTtlPreset Preset = OpsTtlPreset.Hours2)
{
    public bool IsExpired(DateTimeOffset now) => ExpiresAt.HasValue && now >= ExpiresAt.Value;
}

public sealed class RushHourNoticeState
{
    public string WindowLabel { get; set; } = string.Empty;
    public string Notice { get; set; } = string.Empty;
    public DateTimeOffset ActivatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? ExpiresAt { get; set; }

    public bool IsExpired(DateTimeOffset now) => ExpiresAt.HasValue && now >= ExpiresAt.Value;
}

public sealed class RoadTtlLeaseService
{
    private const string RoadTtlMigratedKey = "RoadTtlMigrated";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly Dictionary<string, RoadTtlLease> _leases = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly IDbContextFactory<CampusDbContext> _dbFactory;
    private readonly string _legacyFilePath;
    private readonly string _legacyRushNoticePath;
    private RushHourNoticeState? _activeRushHourNotice;
    private bool _loaded;

    public event Action? OnChanged;
    public event Action<IReadOnlyList<RoadTtlLease>>? OnExpired;

    public RoadTtlLeaseService(IWebHostEnvironment env, IDbContextFactory<CampusDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
        var dataDir = Path.Combine(env.ContentRootPath, "App_Data");
        _legacyFilePath = Path.Combine(dataDir, "road-ttl-leases.json");
        _legacyRushNoticePath = Path.Combine(dataDir, "rush-hour-notice.json");
    }

    public RushHourNoticeState? GetActiveRushHourNotice()
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            if (_activeRushHourNotice is null) return null;
            if (_activeRushHourNotice.IsExpired(DateTimeOffset.Now))
            {
                _activeRushHourNotice = null;
                SaveRushNoticeSafeLocked();
                return null;
            }
            return _activeRushHourNotice;
        }
    }

    public void SetRushHourNotice(string notice, string? windowLabel = null, int durationMinutes = 90)
    {
        if (string.IsNullOrWhiteSpace(notice)) return;
        var now = DateTimeOffset.Now;
        lock (_lock)
        {
            EnsureLoadedLocked();
            _activeRushHourNotice = new RushHourNoticeState
            {
                WindowLabel = string.IsNullOrWhiteSpace(windowLabel) ? "Giờ cao điểm" : windowLabel.Trim(),
                Notice = notice.Trim(),
                ActivatedAt = now,
                ExpiresAt = durationMinutes > 0 ? now.AddMinutes(durationMinutes) : null
            };
            SaveRushNoticeSafeLocked();
        }
        OnChanged?.Invoke();
    }

    public void ClearRushHourNotice()
    {
        var changed = false;
        lock (_lock)
        {
            EnsureLoadedLocked();
            if (_activeRushHourNotice is not null)
            {
                _activeRushHourNotice = null;
                SaveRushNoticeSafeLocked();
                changed = true;
            }
        }
        if (changed) OnChanged?.Invoke();
    }

    public IReadOnlyList<RoadTtlLease> ActiveLeases
    {
        get
        {
            lock (_lock)
            {
                EnsureLoadedLocked();
                return _leases.Values
                    .OrderByDescending(x => x.UpdatedAt)
                    .ToList();
            }
        }
    }

    public RoadTtlLease? GetLease(string roadId)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            return _leases.TryGetValue(roadId, out var lease) ? lease : null;
        }
    }

    public DateTimeOffset? ResolveExpiry(OpsTtlPreset preset, DateTimeOffset now) => preset switch
    {
        OpsTtlPreset.Minutes30 => now.AddMinutes(30),
        OpsTtlPreset.Hours2 => now.AddHours(2),
        OpsTtlPreset.EndOfDay => new DateTimeOffset(
            now.Year, now.Month, now.Day, 23, 59, 0, now.Offset),
        _ => null
    };

    public void SetLease(
        string roadId,
        string roadName,
        string statusLabel,
        string? reason,
        OpsTtlPreset preset)
    {
        if (string.IsNullOrWhiteSpace(roadId)) return;

        var now = DateTimeOffset.Now;
        var expiresAt = ResolveExpiry(preset, now);

        lock (_lock)
        {
            EnsureLoadedLocked();
            _leases[roadId] = new RoadTtlLease(
                roadId,
                string.IsNullOrWhiteSpace(roadName) ? roadId : roadName.Trim(),
                statusLabel,
                string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                now,
                expiresAt,
                preset);
            SaveLeasesSafeLocked();
        }

        OnChanged?.Invoke();
    }

    public void RemoveLease(string roadId)
    {
        var removed = false;
        lock (_lock)
        {
            EnsureLoadedLocked();
            removed = _leases.Remove(roadId);
            if (removed) SaveLeasesSafeLocked();
        }

        if (removed)
            OnChanged?.Invoke();
    }

    public void SyncActiveRoads(IEnumerable<string> activeRoadIds)
    {
        var set = activeRoadIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changed = false;

        lock (_lock)
        {
            EnsureLoadedLocked();
            var toRemove = _leases.Keys.Where(id => !set.Contains(id)).ToList();
            foreach (var id in toRemove)
            {
                changed |= _leases.Remove(id);
            }
            if (changed) SaveLeasesSafeLocked();
        }

        if (changed)
            OnChanged?.Invoke();
    }

    public IReadOnlyList<RoadTtlLease> PurgeExpired(DateTimeOffset? atTime = null)
    {
        var now = atTime ?? DateTimeOffset.Now;
        List<RoadTtlLease> expired = [];

        lock (_lock)
        {
            EnsureLoadedLocked();
            foreach (var pair in _leases.Where(p => p.Value.IsExpired(now)).ToList())
            {
                expired.Add(pair.Value);
                _leases.Remove(pair.Key);
            }
            if (expired.Count > 0) SaveLeasesSafeLocked();
        }

        if (expired.Count > 0)
        {
            OnExpired?.Invoke(expired);
            OnChanged?.Invoke();
        }

        return expired;
    }

    private void EnsureLoadedLocked()
    {
        if (_loaded) return;
        _loaded = true;

        try
        {
            using var db = _dbFactory.CreateDbContext();
            var now = DateTimeOffset.Now;
            var isMigrated = db.AppMetadata.AsNoTracking().Any(m => m.Key == RoadTtlMigratedKey);
            var dbLeases = db.RoadTtlLeases.AsNoTracking().ToList();
            var dbNotice = db.RushHourNotices.AsNoTracking().FirstOrDefault(n => n.Id == 1);

            if (!isMigrated && dbLeases.Count == 0 && dbNotice is null)
            {
                _leases.Clear();
                if (File.Exists(_legacyFilePath))
                {
                    var list = JsonSerializer.Deserialize<List<RoadTtlLease>>(
                        File.ReadAllText(_legacyFilePath), JsonOptions);
                    if (list is not null)
                    {
                        foreach (var item in list)
                        {
                            if (string.IsNullOrWhiteSpace(item.RoadId) || item.IsExpired(now)) continue;
                            _leases[item.RoadId] = item;
                        }
                    }
                }

                if (File.Exists(_legacyRushNoticePath))
                {
                    var notice = JsonSerializer.Deserialize<RushHourNoticeState>(
                        File.ReadAllText(_legacyRushNoticePath), JsonOptions);
                    _activeRushHourNotice = notice is not null && !notice.IsExpired(now) ? notice : null;
                }

                SaveLeasesSafeLocked();
                SaveRushNoticeSafeLocked();
                MarkMigratedSafeLocked();
                return;
            }

            _leases.Clear();
            var expiredAny = false;
            foreach (var row in dbLeases)
            {
                var lease = new RoadTtlLease(
                    row.RoadId,
                    row.RoadName,
                    row.StatusLabel,
                    row.Reason,
                    row.UpdatedAt,
                    row.ExpiresAt,
                    row.Preset);
                if (lease.IsExpired(now))
                {
                    expiredAny = true;
                    continue;
                }
                _leases[lease.RoadId] = lease;
            }

            if (dbNotice is not null)
            {
                var state = new RushHourNoticeState
                {
                    WindowLabel = dbNotice.WindowLabel,
                    Notice = dbNotice.Notice,
                    ActivatedAt = dbNotice.ActivatedAt,
                    ExpiresAt = dbNotice.ExpiresAt
                };
                if (state.IsExpired(now))
                {
                    _activeRushHourNotice = null;
                    SaveRushNoticeSafeLocked();
                }
                else
                {
                    _activeRushHourNotice = state;
                }
            }

            if (expiredAny) SaveLeasesSafeLocked();
            if (!isMigrated) MarkMigratedSafeLocked();
        }
        catch { }
    }

    private void SaveLeasesSafeLocked()
    {
        try
        {
            using var db = _dbFactory.CreateDbContext();
            using var tx = db.Database.BeginTransaction();

            db.RoadTtlLeases.ExecuteDelete();
            db.RoadTtlLeases.AddRange(_leases.Values.Select(l => new RoadTtlLeaseEntity
            {
                RoadId = l.RoadId,
                RoadName = l.RoadName,
                StatusLabel = l.StatusLabel,
                Reason = l.Reason,
                UpdatedAt = l.UpdatedAt,
                ExpiresAt = l.ExpiresAt,
                Preset = l.Preset
            }));

            db.SaveChanges();
            tx.Commit();
        }
        catch { }
    }

    private void SaveRushNoticeSafeLocked()
    {
        try
        {
            using var db = _dbFactory.CreateDbContext();
            using var tx = db.Database.BeginTransaction();

            db.RushHourNotices.ExecuteDelete();
            if (_activeRushHourNotice is not null)
            {
                db.RushHourNotices.Add(new RushHourNoticeEntity
                {
                    Id = 1,
                    WindowLabel = _activeRushHourNotice.WindowLabel,
                    Notice = _activeRushHourNotice.Notice,
                    ActivatedAt = _activeRushHourNotice.ActivatedAt,
                    ExpiresAt = _activeRushHourNotice.ExpiresAt
                });
            }

            db.SaveChanges();
            tx.Commit();
        }
        catch { }
    }

    private void MarkMigratedSafeLocked()
    {
        try
        {
            using var db = _dbFactory.CreateDbContext();
            var meta = db.AppMetadata.Find(RoadTtlMigratedKey);
            if (meta is null)
                db.AppMetadata.Add(new AppMetadataEntity { Key = RoadTtlMigratedKey, Value = "true", UpdatedAt = DateTimeOffset.Now });
            else
                meta.UpdatedAt = DateTimeOffset.Now;
            db.SaveChanges();
        }
        catch { }
    }

    public static string FormatMetaLine(RoadTtlLease lease, DateTimeOffset now)
    {
        var updated = $"Cập nhật lúc {lease.UpdatedAt:HH:mm}";
        if (!lease.ExpiresAt.HasValue)
            return $"{updated} • Vô thời hạn đến khi mở lại";

        var remaining = lease.ExpiresAt.Value - now;
        if (remaining <= TimeSpan.Zero)
            return $"{updated} • Đã hết hiệu lực";

        var countdown = remaining.TotalHours >= 1
            ? $"{(int)remaining.TotalHours}g {remaining.Minutes:D2}p"
            : $"{Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))} phút";

        return $"{updated} • Dự kiến thông xe sau {countdown} (đến {lease.ExpiresAt.Value:HH:mm})";
    }
}
