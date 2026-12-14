using MapTesting.Algorithm;
using MapTesting.Models;

namespace MapTesting.Services;

public interface IParkingService
{
    event Action? OnParkingChanged;
    Task<IReadOnlyList<ParkingLotState>> GetAllLotsAsync();
    Task<ParkingLotState?> GetLotByIdAsync(string lotId);
    Task SaveLotsAsync(IEnumerable<ParkingLotState> lots);
    Task<bool> RecordVehicleMovementAsync(string lotId, string vehicleType, int delta);
    IReadOnlyList<ParkingEventLog> GetRecentLogs();

    /// <summary>Dùng Min-Heap xếp hạng bãi đỗ tối ưu (Chặng 1: Lái xe tới bãi + Chặng 2: Đi bộ tới tòa nhà)</summary>
    Task<List<ParkingRecommendation>> RecommendBestParkingAsync(
        LocationItem start,
        LocationItem destination,
        string travelMode,
        IReadOnlyList<LocationItem> allLocations,
        IReadOnlyDictionary<string, double[]> graphNodes,
        IReadOnlyList<GraphEdgeDto> graphEdges,
        IReadOnlySet<string> blockedRoadIds);
}