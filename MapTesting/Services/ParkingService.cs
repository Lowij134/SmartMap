/* ============================================================================
 * [NOTE] Services/ParkingService.cs - Nghiệp vụ Bãi đỗ xe thông minh & xếp hạng Min-Heap
 * - Lưu trữ: Seed từ ICampusMapDataService.ParkingSeeds, lưu bền vững vào SQLite
 *   (bảng ParkingLots; lần đầu tự import từ wwwroot/data/parking-status.json nếu có).
 * - 3 Cấu trúc dữ liệu nổi bật:
 *   1. Hash Table (_lotMap: Dictionary<string, ParkingLotState>): Tra cứu O(1) theo LotId.
 *   2. Queue FIFO (_recentLogs, tối đa 20 mục): Nhật ký xe vào/ra realtime (thread-safe).
 *   3. Min-Heap (PriorityQueue<ParkingRecommendation, double>): Xếp hạng bãi tối ưu.
 * - Thuật toán FindBestParkingAsync():
 *   + Lọc bãi loại trừ (closed / sai đối tượng targetGroup / không hỗ trợ loại xe / full).
 *   + Chặng 1: Gọi 1 lượt Multi-Target Dijkstra từ Start -> tất cả bãi khả dụng.
 *   + Chặng 2 (nếu có Destination): Gọi 1 lượt Multi-Target Dijkstra từ Destination -> các bãi
 *     (reversePaths: true vì đồ thị vô hướng) để tính chặng đi bộ từ bãi tới tòa nhà.
 *   + Hàm điểm: TotalScore = DriveDist + (WalkDist * 1.4) + OccupancyPenalty (+25 nếu sắp đầy).
 *   + Bắn OnParkingChanged khi lưu/điều chỉnh để Test.razor tự reroute nếu bãi đang chọn bị đầy.
 * ============================================================================ */
using System.Text.Encodings.Web;
using System.Text.Json;
using MapTesting.Algorithm;
using MapTesting.Data;
using MapTesting.Models;
using Microsoft.EntityFrameworkCore;

namespace MapTesting.Services;

public class ParkingService : IParkingService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private const string ParkingMigratedKey = "ParkingLotsMigrated";

    private readonly string _legacyStatusFilePath;
    private readonly IDbContextFactory<CampusDbContext> _dbFactory;
    private readonly ICampusMapDataService _mapDataService;
    private readonly IShortestPathAlgorithm _routing;
    private readonly ILogger<ParkingService> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly object _logLock = new();

    // CTDL 1: Hash Table tra cứu O(1) theo LotId
    private Dictionary<string, ParkingLotState>? _lotMap;

    // CTDL 2: Queue (FIFO) lưu tối đa 20 sự kiện xe ra/vào gần nhất
    private readonly Queue<ParkingEventLog> _recentLogs = new();
    private const int MaxLogEntries = 20;

    public event Action? OnParkingChanged;

    public ParkingService(
        IWebHostEnvironment env,
        IDbContextFactory<CampusDbContext> dbFactory,
        ICampusMapDataService mapDataService,
        IShortestPathAlgorithm routing,
        ILogger<ParkingService> logger)
    {
        _dbFactory = dbFactory;
        _mapDataService = mapDataService;
        _routing = routing;
        _logger = logger;
        var webRoot = env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot");
        _legacyStatusFilePath = Path.Combine(webRoot, "data", "parking-status.json");
    }

    public async Task<IReadOnlyList<ParkingLotState>> GetAllLotsAsync()
    {
        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            return _lotMap!.Values.OrderBy(x => x.Name).Select(x => x.Clone()).ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<ParkingLotState?> GetLotByIdAsync(string lotId)
    {
        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            return _lotMap!.TryGetValue(lotId, out var lot) ? lot.Clone() : null;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveLotsAsync(IEnumerable<ParkingLotState> lots)
    {
        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            foreach (var item in lots)
            {
                if (string.IsNullOrWhiteSpace(item.LotId)) continue;
                item.MotorbikeOccupied = Math.Clamp(item.MotorbikeOccupied, 0, Math.Max(0, item.MotorbikeCapacity));
                item.CarOccupied = Math.Clamp(item.CarOccupied, 0, Math.Max(0, item.CarCapacity));
                item.UpdatedAt = DateTime.Now;
                _lotMap![item.LotId] = item.Clone();
            }

            await PersistToDatabaseAsync();
        }
        finally
        {
            _lock.Release();
        }

        OnParkingChanged?.Invoke();
    }

    public async Task<bool> RecordVehicleMovementAsync(string lotId, string vehicleType, int delta)
    {
        bool changed = false;
        await _lock.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            if (!_lotMap!.TryGetValue(lotId, out var lot) || lot.IsClosed) return false;

            if (vehicleType == "car")
            {
                if (!lot.SupportsCar) return false;
                int next = lot.CarOccupied + delta;
                if (next < 0 || next > lot.CarCapacity) return false;
                lot.CarOccupied = next;
            }
            else
            {
                if (!lot.SupportsMotorbike) return false;
                int next = lot.MotorbikeOccupied + delta;
                if (next < 0 || next > lot.MotorbikeCapacity) return false;
                lot.MotorbikeOccupied = next;
            }

            lot.UpdatedAt = DateTime.Now;
            changed = true;

            // Đưa vào Queue (FIFO) — đồng bộ luồng với GetRecentLogs()
            lock (_logLock)
            {
                if (_recentLogs.Count >= MaxLogEntries)
                    _recentLogs.Dequeue();

                _recentLogs.Enqueue(new ParkingEventLog(
                    Timestamp: DateTime.Now,
                    LotName: lot.Name,
                    ActionText: delta > 0 ? $"Xe vào (+{delta})" : $"Xe ra ({delta})",
                    VehicleLabel: TravelModeHelper.GetLabel(vehicleType)
                ));
            }

            await PersistToDatabaseAsync();
        }
        finally
        {
            _lock.Release();
        }

        if (changed) OnParkingChanged?.Invoke();
        return changed;
    }

    public IReadOnlyList<ParkingEventLog> GetRecentLogs()
    {
        lock (_logLock)
        {
            return _recentLogs.Reverse().ToList();
        }
    }

    public async Task<ParkingSearchResult> FindBestParkingAsync(
        LocationItem start,
        LocationItem? destination,
        string travelMode,
        IReadOnlyList<LocationItem> allLocations,
        IReadOnlyDictionary<string, double[]> graphNodes,
        IReadOnlyList<GraphEdgeDto> graphEdges,
        IReadOnlySet<string> blockedRoadIds,
        string targetGroup = "all")
    {
        var totalSw = System.Diagnostics.Stopwatch.GetTimestamp();
        var normalizedMode = string.Equals(travelMode, "car", StringComparison.OrdinalIgnoreCase)
            ? "car"
            : "motorbike";
        var modeLabel = TravelModeHelper.GetLabel(normalizedMode);

        var lots = await GetAllLotsAsync();
        var locById = allLocations.ToDictionary(l => l.Id, StringComparer.OrdinalIgnoreCase);

        // CTDL 3: Min-Heap xếp hạng bãi xe có tổng lộ trình tối ưu nhất
        var minHeap = new PriorityQueue<ParkingRecommendation, double>();
        var excluded = new List<ExcludedParkingLot>();
        var candidateLots = new List<(ParkingLotState Lot, LocationItem Loc)>();

        foreach (var lot in lots)
        {
            if (lot.IsClosed)
            {
                var closedReason = string.IsNullOrWhiteSpace(lot.Note)
                    ? "Bãi đang tạm đóng"
                    : $"Bãi đang tạm đóng ({lot.Note})";
                excluded.Add(new ExcludedParkingLot(lot, "closed", closedReason));
                continue;
            }

            if (!lot.IsAllowedForTarget(targetGroup))
            {
                excluded.Add(new ExcludedParkingLot(lot, "target", $"Chỉ dành cho {lot.AllowedTarget}"));
                continue;
            }

            if (!lot.SupportsMode(normalizedMode))
            {
                excluded.Add(new ExcludedParkingLot(lot, "unsupported", $"Không hỗ trợ đỗ {modeLabel}"));
                continue;
            }

            if (lot.GetAvailableForMode(normalizedMode) <= 0)
            {
                int cap = lot.GetCapacityForMode(normalizedMode);
                int occ = lot.GetOccupiedForMode(normalizedMode);
                excluded.Add(new ExcludedParkingLot(lot, "full", $"Đã đầy {modeLabel} ({occ}/{cap})"));
                continue;
            }

            if (!locById.TryGetValue(lot.LotId, out var lotLoc)) continue;
            candidateLots.Add((lot, lotLoc));
        }

        // Chặng 1: Chạy 1 lượt Single-Source Multi-Target Dijkstra từ start tới tất cả bãi đỗ khả dụng
        var driveTargets = candidateLots
            .Where(c => !string.Equals(start.Id, c.Loc.Id, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Loc)
            .ToList();

        int dijkstraCallCount = 0;
        MultiTargetRouteResult? driveMulti = null;
        if (driveTargets.Count > 0)
        {
            driveMulti = _routing.FindShortestPathsFromSource(
                start, driveTargets, graphNodes, graphEdges, blockedRoadIds, normalizedMode, reversePaths: false);
            dijkstraCallCount++;
        }

        // Lọc các bãi tiếp cận được bằng phương tiện lái xe để chạy chặng 2 (đi bộ)
        var driveMatched = new List<(
            ParkingLotState Lot,
            LocationItem Loc,
            double DriveDist,
            string DriveTimeText,
            List<string> DriveRoadNames,
            bool IsDetour,
            double DetourExtra,
            List<double[]> DriveCoords)>();

        foreach (var (lot, lotLoc) in candidateLots)
        {
            if (string.Equals(start.Id, lotLoc.Id, StringComparison.OrdinalIgnoreCase))
            {
                driveMatched.Add((
                    lot,
                    lotLoc,
                    0,
                    "Ngay tại bãi",
                    new List<string>(),
                    false,
                    0,
                    new List<double[]> { new[] { start.Lng, start.Lat }, new[] { lotLoc.Lng, lotLoc.Lat } }));
                continue;
            }

            if (driveMulti is null || !driveMulti.RoutesByTargetId.TryGetValue(lotLoc.Id, out var driveCalc))
                continue;

            if (!driveCalc.Success || driveCalc.Route is null)
            {
                if (driveCalc.FailureReason == RouteFailureReason.SameSnappedPoint)
                {
                    driveMatched.Add((
                        lot,
                        lotLoc,
                        GeoMath.ApproxMeters(start.Lng, start.Lat, lotLoc.Lng, lotLoc.Lat),
                        "~15 giây",
                        new List<string> { "Đoạn nối nội khu sát bãi đỗ" },
                        false,
                        0,
                        new List<double[]> { new[] { start.Lng, start.Lat }, new[] { lotLoc.Lng, lotLoc.Lat } }));
                }
                else
                {
                    var reason = blockedRoadIds.Count > 0
                        ? $"Đường vào cho {modeLabel} đang bị chặn"
                        : $"Không có đường {modeLabel} tiếp cận";
                    excluded.Add(new ExcludedParkingLot(lot, "unreachable", reason));
                }
            }
            else
            {
                driveMatched.Add((
                    lot,
                    lotLoc,
                    driveCalc.Route.TotalDistanceMeters,
                    driveCalc.Route.EstimatedTimeText,
                    driveCalc.Route.RoadNames,
                    driveCalc.Route.IsDetour,
                    driveCalc.Route.DetourExtraMeters,
                    driveCalc.Coords));
            }
        }

        // Chặng 2 (tùy chọn): Chạy 1 lượt Multi-Target Dijkstra từ destination (đồ thị vô hướng nên đảo ngược lộ trình)
        MultiTargetRouteResult? walkMulti = null;
        if (destination is not null && driveMatched.Count > 0)
        {
            var walkTargets = driveMatched
                .Where(c => !string.Equals(c.Loc.Id, destination.Id, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Loc)
                .ToList();

            if (walkTargets.Count > 0)
            {
                walkMulti = _routing.FindShortestPathsFromSource(
                    destination, walkTargets, graphNodes, graphEdges, blockedRoadIds, "walk", reversePaths: true);
                dijkstraCallCount++;
            }
        }

        var debugCandidates = new List<ParkingHeapCandidateDebug>();

        foreach (var item in driveMatched)
        {
            double walkDist = 0;
            string? walkTimeText = null;
            var walkCoords = new List<double[]>();

            if (destination is not null && !string.Equals(item.Loc.Id, destination.Id, StringComparison.OrdinalIgnoreCase))
            {
                if (walkMulti is not null && walkMulti.RoutesByTargetId.TryGetValue(item.Loc.Id, out var walkCalc))
                {
                    if (!walkCalc.Success || walkCalc.Route is null)
                    {
                        if (walkCalc.FailureReason == RouteFailureReason.SameSnappedPoint)
                        {
                            walkDist = GeoMath.ApproxMeters(item.Loc.Lng, item.Loc.Lat, destination.Lng, destination.Lat);
                            walkTimeText = "~15 giây";
                            walkCoords = new List<double[]>
                            {
                                new[] { item.Loc.Lng, item.Loc.Lat },
                                new[] { destination.Lng, destination.Lat }
                            };
                        }
                        else
                        {
                            excluded.Add(new ExcludedParkingLot(item.Lot, "unreachable", "Không có lối đi bộ tới điểm đến"));
                            continue;
                        }
                    }
                    else
                    {
                        walkDist = walkCalc.Route.TotalDistanceMeters;
                        walkTimeText = walkCalc.Route.EstimatedTimeText;
                        walkCoords = walkCalc.Coords;
                    }
                }
            }

            // Trọng số ưu tiên giảm quãng đường đi bộ (hệ số 1.4) + phạt nhẹ nếu bãi sắp đầy
            var statusLevel = item.Lot.GetStatusLevel(normalizedMode);
            double occupancyPenalty = statusLevel == "nearly_full" ? 25.0 : 0.0;
            double score = item.DriveDist + (walkDist * 1.4) + occupancyPenalty;

            var rec = new ParkingRecommendation(
                Lot: item.Lot,
                LotLocation: item.Loc,
                DriveDistanceMeters: item.DriveDist,
                DriveTimeText: item.DriveTimeText,
                DriveRoadNames: item.DriveRoadNames,
                IsDetour: item.IsDetour,
                DetourExtraMeters: item.DetourExtra,
                WalkDistanceMeters: walkDist,
                WalkTimeText: walkTimeText,
                TotalScore: score,
                DriveCoords: item.DriveCoords,
                WalkCoords: walkCoords);

            minHeap.Enqueue(rec, score);
            debugCandidates.Add(new ParkingHeapCandidateDebug(
                item.Lot.Name, statusLevel, item.DriveDist, walkDist, occupancyPenalty, score));
        }

        var results = new List<ParkingRecommendation>();
        while (minHeap.TryDequeue(out var best, out _))
        {
            results.Add(best);
        }

        var totalElapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(totalSw).TotalMilliseconds;
        var debugInfo = new ParkingAlgorithmDebugInfo(
            TotalElapsedMs: totalElapsedMs,
            DijkstraCallCount: dijkstraCallCount,
            DriveMetrics: driveMulti?.Metrics,
            WalkMetrics: walkMulti?.Metrics,
            RankedScores: debugCandidates.OrderBy(x => x.TotalScore).ToList());

        return new ParkingSearchResult(results, excluded, debugInfo);
    }

    private async Task EnsureLoadedAsync()
    {
        if (_lotMap is not null) return;
        _lotMap = new Dictionary<string, ParkingLotState>(StringComparer.OrdinalIgnoreCase);

        // 1. Nạp danh sách bãi xe từ ICampusMapDataService (subCategory == "parking")
        try
        {
            var mapData = await _mapDataService.GetMapDataAsync();
            foreach (var seed in mapData.ParkingSeeds)
            {
                bool isStaffLot = seed.LotId.Contains("can-bo", StringComparison.OrdinalIgnoreCase);
                _lotMap[seed.LotId] = new ParkingLotState
                {
                    LotId = seed.LotId,
                    Name = seed.Name,
                    Code = seed.Code,
                    AllowedTarget = isStaffLot ? "Cán bộ & Giảng viên" : "Học viên & Khách",
                    MotorbikeCapacity = isStaffLot ? 50 : 120,
                    MotorbikeOccupied = isStaffLot ? 38 : 74,
                    CarCapacity = isStaffLot ? 20 : 8,
                    CarOccupied = isStaffLot ? 14 : 3
                };
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể nạp danh sách bãi đỗ từ campus-smart-map.json");
        }

        // 2. Đọc số liệu đã lưu từ SQLite (hoặc import 1 lần từ parking-status.json cũ)
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var isMigrated = await db.AppMetadata.AsNoTracking()
                .AnyAsync(m => m.Key == ParkingMigratedKey);
            var saved = await db.ParkingLots.AsNoTracking().ToListAsync();

            if (saved.Count > 0 || isMigrated)
            {
                var savedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in saved)
                {
                    if (_lotMap.ContainsKey(item.LotId))
                    {
                        _lotMap[item.LotId] = item;
                        savedIds.Add(item.LotId);
                    }
                }

                // Nếu campus-smart-map.json có thêm bãi mới chưa có trong SQLite -> đồng bộ lưu
                if (!isMigrated || _lotMap.Keys.Any(k => !savedIds.Contains(k)))
                {
                    await PersistToDatabaseAsync();
                }
            }
            else
            {
                if (File.Exists(_legacyStatusFilePath))
                {
                    var legacySaved = JsonSerializer.Deserialize<List<ParkingLotState>>(
                        await File.ReadAllTextAsync(_legacyStatusFilePath), JsonOptions) ?? new();
                    foreach (var item in legacySaved)
                    {
                        if (_lotMap.ContainsKey(item.LotId))
                        {
                            _lotMap[item.LotId] = item;
                        }
                    }
                }

                await PersistToDatabaseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể nạp trạng thái bãi xe từ SQLite");
        }
    }

    private async Task PersistToDatabaseAsync()
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        await db.ParkingLots.ExecuteDeleteAsync();
        var list = _lotMap!.Values.OrderBy(x => x.Name).Select(x => x.Clone()).ToList();
        db.ParkingLots.AddRange(list);

        var meta = await db.AppMetadata.FindAsync(ParkingMigratedKey);
        if (meta is null)
            db.AppMetadata.Add(new AppMetadataEntity { Key = ParkingMigratedKey, Value = "true", UpdatedAt = DateTimeOffset.Now });
        else
            meta.UpdatedAt = DateTimeOffset.Now;

        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}