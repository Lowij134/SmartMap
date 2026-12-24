/* ============================================================================
 * [NOTE] Services/IParkingService.cs - Interface dịch vụ quản lý & gợi ý Bãi đỗ xe
 * - CRUD trạng thái bãi đỗ (GetAllLotsAsync, GetLotByIdAsync, SaveLotsAsync).
 * - RecordVehicleMovementAsync(): Ghi nhận xe vào/ra (+1/-1) theo thời gian thực.
 * - GetRecentLogs(): Lấy nhật ký xe ra/vào từ Queue FIFO.
 * - FindBestParkingAsync(): Xếp hạng bãi đỗ tối ưu bằng Multi-Target Dijkstra + Min-Heap.
 * ============================================================================ */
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

    /// <summary>
    /// Dùng Min-Heap xếp hạng bãi đỗ phù hợp loại xe, còn chỗ trống và tránh các bãi đầy / tạm đóng / không hỗ trợ.
    /// Nếu destination = null thì chỉ tìm đường lái xe tối ưu tới bãi đỗ; nếu có destination thì tối ưu cả chặng đi bộ tiếp.
    /// </summary>
    Task<ParkingSearchResult> FindBestParkingAsync(
        LocationItem start,
        LocationItem? destination,
        string travelMode,
        IReadOnlyList<LocationItem> allLocations,
        IReadOnlyDictionary<string, double[]> graphNodes,
        IReadOnlyList<GraphEdgeDto> graphEdges,
        IReadOnlySet<string> blockedRoadIds,
        string targetGroup = "all");
}