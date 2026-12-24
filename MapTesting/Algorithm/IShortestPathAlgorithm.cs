/* ============================================================================
 * [NOTE] Algorithm/IShortestPathAlgorithm.cs - Giao diện trừu tượng tìm đường ngắn nhất
 * - FindShortestPath(RouteRequest): Tìm đường 1-1 từ A đến B.
 * - FindShortestPathsFromSource(...): Tìm đường 1-N (Single-Source Multi-Target),
 *   dùng bởi ParkingService để đánh giá tất cả bãi đỗ chỉ trong tối đa 2 lượt Dijkstra.
 * - IsEdgeAllowedForMode(edge, mode): Kiểm tra phương tiện được phép đi qua cạnh hay không.
 * ============================================================================ */
namespace MapTesting.Algorithm;

public record MultiTargetRouteResult(
    IReadOnlyDictionary<string, RouteCalculationResult> RoutesByTargetId,
    DijkstraRunMetrics? Metrics);

public interface IShortestPathAlgorithm
{
    RouteCalculationResult FindShortestPath(RouteRequest request);

    MultiTargetRouteResult FindShortestPathsFromSource(
        LocationItem source,
        IReadOnlyList<LocationItem> targets,
        IReadOnlyDictionary<string, double[]> graphNodes,
        IReadOnlyList<GraphEdgeDto> graphEdges,
        IReadOnlySet<string> blockedRoadIds,
        string travelMode,
        bool reversePaths = false);

    bool IsEdgeAllowedForMode(GraphEdgeDto edge, string mode);
}
