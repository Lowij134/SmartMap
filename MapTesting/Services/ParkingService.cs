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
    private readonly string _mapJsonPath;
    private readonly IShortestPathAlgorithm _routing;
    private readonly SemaphoreSlim _lock = new(1, 1);

    // CTDL 1: Hash Table tra cứu O(1) theo LotId
    private Dictionary<string, ParkingLotState>? _lotMap;

    // CTDL 2: Queue (FIFO) lưu tối đa 20 sự kiện xe ra/vào gần nhất
    private readonly Queue<ParkingEventLog> _recentLogs = new();
    private const int MaxLogEntries = 20;

    public event Action? OnParkingChanged;

    public ParkingService(IWebHostEnvironment env, IShortestPathAlgorithm routing)
    {
        _routing = routing;
        var webRoot = env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot");
        _statusFilePath = Path.Combine(webRoot, "data", "parking-status.json");
        _mapJsonPath = Path.Combine(webRoot, "data", "campus-smart-map.json");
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
                int next = lot.CarOccupied + delta;
                if (next < 0 || next > lot.CarCapacity) return false;
                lot.CarOccupied = next;
            }
            else
            {
                int next = lot.MotorbikeOccupied + delta;
                if (next < 0 || next > lot.MotorbikeCapacity) return false;
                lot.MotorbikeOccupied = next;
            }

            lot.UpdatedAt = DateTime.Now;
            changed = true;

            // Đưa vào Queue (FIFO)
            if (_recentLogs.Count >= MaxLogEntries)
                _recentLogs.Dequeue();

            _recentLogs.Enqueue(new ParkingEventLog(
                Timestamp: DateTime.Now,
                LotName: lot.Name,
                ActionText: delta > 0 ? $"Xe vào (+{delta})" : $"Xe ra ({delta})",
                VehicleLabel: vehicleType == "car" ? "Ô tô" : "Xe máy"
            ));

            await PersistToFileAsync();
        }
        finally
        {
            _lock.Release();
        }

        if (changed) OnParkingChanged?.Invoke();
        return changed;
    }

    public IReadOnlyList<ParkingEventLog> GetRecentLogs() => _recentLogs.Reverse().ToList();

    public async Task<List<ParkingRecommendation>> RecommendBestParkingAsync(
        LocationItem start,
        LocationItem destination,
        string travelMode,
        IReadOnlyList<LocationItem> allLocations,
        IReadOnlyDictionary<string, double[]> graphNodes,
        IReadOnlyList<GraphEdgeDto> graphEdges,
        IReadOnlySet<string> blockedRoadIds)
    {
        var lots = await GetAllLotsAsync();
        var locById = allLocations.ToDictionary(l => l.Id, StringComparer.OrdinalIgnoreCase);

        // CTDL 3: Min-Heap xếp hạng bãi xe có tổng lộ trình (Lái xe + Đi bộ) tối ưu nhất
        var minHeap = new PriorityQueue<ParkingRecommendation, double>();

        foreach (var lot in lots)
        {
            if (lot.IsClosed || lot.GetAvailableForMode(travelMode) <= 0) continue;
            if (!locById.TryGetValue(lot.LotId, out var lotLoc)) continue;

            // Chặng 1: Lái xe từ điểm xuất phát -> Bãi đỗ xe
            var driveCalc = _routing.FindShortestPath(
                new RouteRequest(start, lotLoc, graphNodes, graphEdges, blockedRoadIds, travelMode));
            if (!driveCalc.Success || driveCalc.Route is null) continue;

            // Chặng 2: Đi bộ từ Bãi đỗ xe -> Tòa nhà đích
            double walkDist = 0;
            var walkCoords = new List<double[]>();
            if (!string.Equals(lotLoc.Id, destination.Id, StringComparison.OrdinalIgnoreCase))
            {
                var walkCalc = _routing.FindShortestPath(
                    new RouteRequest(lotLoc, destination, graphNodes, graphEdges, blockedRoadIds, "walk"));
                if (!walkCalc.Success || walkCalc.Route is null) continue;
                walkDist = walkCalc.Route.TotalDistanceMeters;
                walkCoords = walkCalc.Coords;
            }

            // Trọng số ưu tiên giảm quãng đường đi bộ (hệ số 1.4) + phạt nhẹ nếu bãi sắp đầy
            double occupancyPenalty = lot.GetStatusLevel(travelMode) == "nearly_full" ? 25.0 : 0.0;
            double score = driveCalc.Route.TotalDistanceMeters + (walkDist * 1.4) + occupancyPenalty;

            var rec = new ParkingRecommendation(
                Lot: lot,
                LotLocation: lotLoc,
                DriveDistanceMeters: driveCalc.Route.TotalDistanceMeters,
                WalkDistanceMeters: walkDist,
                TotalScore: score,
                DriveCoords: driveCalc.Coords,
                WalkCoords: walkCoords);

            minHeap.Enqueue(rec, score);
        }

        var results = new List<ParkingRecommendation>();
        while (minHeap.TryDequeue(out var best, out _))
        {
            results.Add(best);
        }
        return results;
    }

    private async Task EnsureLoadedAsync()
    {
        if (_lotMap is not null) return;
        _lotMap = new Dictionary<string, ParkingLotState>(StringComparer.OrdinalIgnoreCase);

        // 1. Nạp danh sách bãi xe từ campus-smart-map.json (subCategory == "parking")
        if (File.Exists(_mapJsonPath))
        {
            await using var s = File.OpenRead(_mapJsonPath);
            using var doc = await JsonDocument.ParseAsync(s);
            foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
            {
                if (!f.TryGetProperty("properties", out var p)) continue;
                var subCat = p.TryGetProperty("subCategory", out var sc) ? sc.GetString() : "";
                if (!string.Equals(subCat, "parking", StringComparison.OrdinalIgnoreCase)) continue;

                var id = p.GetProperty("id").GetString() ?? "";
                var name = p.TryGetProperty("name", out var n) ? n.GetString() ?? id : id;
                var code = p.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(id)) continue;

                bool isStaffLot = id.Contains("can-bo", StringComparison.OrdinalIgnoreCase);
                _lotMap[id] = new ParkingLotState
                {
                    LotId = id,
                    Name = name,
                    Code = code,
                    AllowedTarget = isStaffLot ? "Cán bộ & Giảng viên" : "Học viên & Khách",
                    MotorbikeCapacity = isStaffLot ? 50 : 120,
                    MotorbikeOccupied = isStaffLot ? 38 : 74,
                    CarCapacity = isStaffLot ? 20 : 8,
                    CarOccupied = isStaffLot ? 14 : 3
                };
            }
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
            catch { }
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