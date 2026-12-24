/* ============================================================================
 * [NOTE] Services/RoadTtlLeaseService.cs - Quản lý thời hạn (TTL) chặn đường & lưu ý cao điểm
 * - Lưu 2 file bền vững trong thư mục App_Data/:
 *   1. road-ttl-leases.json  : Thời hạn hiệu lực (Indefinite, 30p, 2h, EndOfDay) cho từng đoạn đường chặn.
 *   2. rush-hour-notice.json : Thông báo giờ cao điểm toàn khuôn viên (mặc định hết hạn sau 90 phút).
 * - Cung cấp PurgeExpired() (được Test.razor gọi để tự động gỡ đoạn đường hết hạn),
 *   SyncActiveRoads() (đồng bộ sau khi Admin lưu) và FormatMetaLine() (hiển thị đếm ngược).
 * - LƯU Ý: RushHourSuggestionBanner đã gọi SetRushHourNotice(), nhưng Test.razor hiện
 *   chưa render banner đọc từ GetActiveRushHourNotice() lên màn hình người dùng.
 * ============================================================================ */
using System.Text.Encodings.Web;
using System.Text.Json;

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
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly Dictionary<string, RoadTtlLease> _leases = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly string _filePath;
    private readonly string _rushNoticePath;
    private RushHourNoticeState? _activeRushHourNotice;

    public event Action? OnChanged;
    public event Action<IReadOnlyList<RoadTtlLease>>? OnExpired;

    public RoadTtlLeaseService(IWebHostEnvironment env)
    {
        var dataDir = Path.Combine(env.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dataDir);
        _filePath = Path.Combine(dataDir, "road-ttl-leases.json");
        _rushNoticePath = Path.Combine(dataDir, "rush-hour-notice.json");
        LoadFromDiskSafe();
        LoadRushNoticeSafe();
    }

    public RushHourNoticeState? GetActiveRushHourNotice()
    {
        lock (_lock)
        {
            if (_activeRushHourNotice is null) return null;
            if (_activeRushHourNotice.IsExpired(DateTimeOffset.Now))
            {
                _activeRushHourNotice = null;
                SaveRushNoticeSafe();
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
            _activeRushHourNotice = new RushHourNoticeState
            {
                WindowLabel = string.IsNullOrWhiteSpace(windowLabel) ? "Giờ cao điểm" : windowLabel.Trim(),
                Notice = notice.Trim(),
                ActivatedAt = now,
                ExpiresAt = durationMinutes > 0 ? now.AddMinutes(durationMinutes) : null
            };
            SaveRushNoticeSafe();
        }
        OnChanged?.Invoke();
    }

    public void ClearRushHourNotice()
    {
        var changed = false;
        lock (_lock)
        {
            if (_activeRushHourNotice is not null)
            {
                _activeRushHourNotice = null;
                SaveRushNoticeSafe();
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
            _leases[roadId] = new RoadTtlLease(
                roadId,
                string.IsNullOrWhiteSpace(roadName) ? roadId : roadName.Trim(),
                statusLabel,
                string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                now,
                expiresAt,
                preset);
            SaveToDiskSafe();
        }

        OnChanged?.Invoke();
    }

    public void RemoveLease(string roadId)
    {
        var removed = false;
        lock (_lock)
        {
            removed = _leases.Remove(roadId);
            if (removed) SaveToDiskSafe();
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
            var toRemove = _leases.Keys.Where(id => !set.Contains(id)).ToList();
            foreach (var id in toRemove)
            {
                changed |= _leases.Remove(id);
            }
            if (changed) SaveToDiskSafe();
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
            foreach (var pair in _leases.Where(p => p.Value.IsExpired(now)).ToList())
            {
                expired.Add(pair.Value);
                _leases.Remove(pair.Key);
            }
            if (expired.Count > 0) SaveToDiskSafe();
        }

        if (expired.Count > 0)
        {
            OnExpired?.Invoke(expired);
            OnChanged?.Invoke();
        }

        return expired;
    }

    private void LoadFromDiskSafe()
    {
        try
        {
            if (!File.Exists(_filePath)) return;
            var json = File.ReadAllText(_filePath);
            var list = JsonSerializer.Deserialize<List<RoadTtlLease>>(json, JsonOptions);
            if (list is null) return;

            var now = DateTimeOffset.Now;
            var expiredAny = false;
            lock (_lock)
            {
                _leases.Clear();
                foreach (var item in list)
                {
                    if (string.IsNullOrWhiteSpace(item.RoadId)) continue;
                    if (item.IsExpired(now))
                    {
                        expiredAny = true;
                        continue;
                    }
                    _leases[item.RoadId] = item;
                }
                if (expiredAny) SaveToDiskSafe();
            }
        }
        catch { }
    }

    private void SaveToDiskSafe()
    {
        try
        {
            var tmp = _filePath + ".tmp";
            var list = _leases.Values.OrderByDescending(x => x.UpdatedAt).ToList();
            File.WriteAllText(tmp, JsonSerializer.Serialize(list, JsonOptions));
            File.Move(tmp, _filePath, overwrite: true);
        }
        catch { }
    }

    private void LoadRushNoticeSafe()
    {
        try
        {
            if (!File.Exists(_rushNoticePath)) return;
            var json = File.ReadAllText(_rushNoticePath);
            var notice = JsonSerializer.Deserialize<RushHourNoticeState>(json, JsonOptions);
            lock (_lock)
            {
                _activeRushHourNotice = notice is not null && !notice.IsExpired(DateTimeOffset.Now) ? notice : null;
            }
        }
        catch { }
    }

    private void SaveRushNoticeSafe()
    {
        try
        {
            if (_activeRushHourNotice is null)
            {
                if (File.Exists(_rushNoticePath)) File.Delete(_rushNoticePath);
                return;
            }
            var tmp = _rushNoticePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_activeRushHourNotice, JsonOptions));
            File.Move(tmp, _rushNoticePath, overwrite: true);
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