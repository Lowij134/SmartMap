using System.Text.Encodings.Web;
using System.Text.Json;
using MapTesting.Algorithm;
using MapTesting.Models;

namespace MapTesting.Services;

public class ParkingService : IParkingService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _statusFilePath;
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
        ICampusMapDataService mapDataService,
        IShortestPathAlgorithm routing,
        ILogger<ParkingService> logger)
    {
        _mapDataService = mapDataService;
        _routing = routing;
        _logger = logger;
        var webRoot = env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot");
        _statusFilePath = Path.Combine(webRoot, "data", "parking-status.json");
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

            await PersistToFileAsync();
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

            await PersistToFileAsync();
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
        IReadOnlySet<string> blockedRoadIds)
    {
        var normalizedMode = string.Equals(travelMode, "car", StringComparison.OrdinalIgnoreCase)
            ? "car"
            : "motorbike";
        var modeLabel = TravelModeHelper.GetLabel(normalizedMode);

        var lots = await GetAllLotsAsync();
        var locById = allLocations.ToDictionary(l => l.Id, StringComparer.OrdinalIgnoreCase);

        // CTDL 3: Min-Heap xếp hạng bãi xe có tổng lộ trình tối ưu nhất
        var minHeap = new PriorityQueue<ParkingRecommendation, double>();
        var excluded = new List<ExcludedParkingLot>();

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

            // Chặng 1: Lái xe từ điểm xuất phát -> Bãi đỗ xe
            double driveDist;
            string driveTimeText;
            List<string> driveRoadNames;
            bool isDetour = false;
            double detourExtra = 0;
            List<double[]> driveCoords;

            if (string.Equals(start.Id, lotLoc.Id, StringComparison.OrdinalIgnoreCase))
            {
                driveDist = 0;
                driveTimeText = "Ngay tại bãi";
                driveRoadNames = new List<string>();
                driveCoords = new List<double[]>
                {
                    new[] { start.Lng, start.Lat },
                    new[] { lotLoc.Lng, lotLoc.Lat }
                };
            }
            else
            {
                var driveCalc = _routing.FindShortestPath(
                    new RouteRequest(start, lotLoc, graphNodes, graphEdges, blockedRoadIds, normalizedMode));

                if (!driveCalc.Success || driveCalc.Route is null)
                {
                    // Trường hợp hai điểm quá gần nhau (cùng chiếu về 1 điểm trên khung đường, VD: Nhà xe 1 -> Nhà xe 2)
                    if (driveCalc.FailureReason == RouteFailureReason.SameSnappedPoint)
                    {
                        driveDist = GeoMath.ApproxMeters(start.Lng, start.Lat, lotLoc.Lng, lotLoc.Lat);
                        driveTimeText = "~15 giây";
                        driveRoadNames = new List<string> { "Đoạn nối nội khu sát bãi đỗ" };
                        driveCoords = new List<double[]>
                        {
                            new[] { start.Lng, start.Lat },
                            new[] { lotLoc.Lng, lotLoc.Lat }
                        };
                    }
                    else
                    {
                        var reason = blockedRoadIds.Count > 0
                            ? $"Đường vào cho {modeLabel} đang bị chặn"
                            : $"Không có đường {modeLabel} tiếp cận";
                        excluded.Add(new ExcludedParkingLot(lot, "unreachable", reason));
                        continue;
                    }
                }
                else
                {
                    driveDist = driveCalc.Route.TotalDistanceMeters;
                    driveTimeText = driveCalc.Route.EstimatedTimeText;
                    driveRoadNames = driveCalc.Route.RoadNames;
                    isDetour = driveCalc.Route.IsDetour;
                    detourExtra = driveCalc.Route.DetourExtraMeters;
                    driveCoords = driveCalc.Coords;
                }
            }

            // Chặng 2 (tùy chọn): Đi bộ từ Bãi đỗ xe -> Tòa nhà đích
            double walkDist = 0;
            string? walkTimeText = null;
            var walkCoords = new List<double[]>();
            if (destination is not null && !string.Equals(lotLoc.Id, destination.Id, StringComparison.OrdinalIgnoreCase))
            {
                var walkCalc = _routing.FindShortestPath(
                    new RouteRequest(lotLoc, destination, graphNodes, graphEdges, blockedRoadIds, "walk"));
                if (!walkCalc.Success || walkCalc.Route is null)
                {
                    if (walkCalc.FailureReason == RouteFailureReason.SameSnappedPoint)
                    {
                        walkDist = GeoMath.ApproxMeters(lotLoc.Lng, lotLoc.Lat, destination.Lng, destination.Lat);
                        walkTimeText = "~15 giây";
                        walkCoords = new List<double[]>
                        {
                            new[] { lotLoc.Lng, lotLoc.Lat },
                            new[] { destination.Lng, destination.Lat }
                        };
                    }
                    else
                    {
                        excluded.Add(new ExcludedParkingLot(lot, "unreachable", "Không có lối đi bộ tới điểm đến"));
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

            // Trọng số ưu tiên giảm quãng đường đi bộ (hệ số 1.4) + phạt nhẹ nếu bãi sắp đầy
            double occupancyPenalty = lot.GetStatusLevel(normalizedMode) == "nearly_full" ? 25.0 : 0.0;
            double score = driveDist + (walkDist * 1.4) + occupancyPenalty;

            var rec = new ParkingRecommendation(
                Lot: lot,
                LotLocation: lotLoc,
                DriveDistanceMeters: driveDist,
                DriveTimeText: driveTimeText,
                DriveRoadNames: driveRoadNames,
                IsDetour: isDetour,
                DetourExtraMeters: detourExtra,
                WalkDistanceMeters: walkDist,
                WalkTimeText: walkTimeText,
                TotalScore: score,
                DriveCoords: driveCoords,
                WalkCoords: walkCoords);

            minHeap.Enqueue(rec, score);
        }

        var results = new List<ParkingRecommendation>();
        while (minHeap.TryDequeue(out var best, out _))
        {
            results.Add(best);
        }

        return new ParkingSearchResult(results, excluded);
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

        // 2. Ghi đè số liệu đã lưu từ parking-status.json nếu có
        if (File.Exists(_statusFilePath))
        {
            try
            {
                var saved = JsonSerializer.Deserialize<List<ParkingLotState>>(
                    await File.ReadAllTextAsync(_statusFilePath), JsonOptions) ?? new();
                foreach (var item in saved)
                {
                    if (_lotMap.ContainsKey(item.LotId))
                    {
                        _lotMap[item.LotId] = item;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể đọc file trạng thái bãi xe {FilePath}", _statusFilePath);
            }
        }
    }

    private async Task PersistToFileAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_statusFilePath)!);
        var tmp = _statusFilePath + ".tmp";
        var list = _lotMap!.Values.OrderBy(x => x.Name).ToList();
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(list, JsonOptions));
        File.Move(tmp, _statusFilePath, overwrite: true);
    }
}