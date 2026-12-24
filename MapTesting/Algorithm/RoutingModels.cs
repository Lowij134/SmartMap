/* ============================================================================
 * [NOTE] Algorithm/RoutingModels.cs - Toàn bộ DTO & Record cho đồ thị & tìm đường
 * - LocationItem: Địa điểm định tuyến (Id, Name, Code, Category, NearestNodeId, Lng, Lat).
 * - SnappedRoadPoint: Điểm chiếu lên cạnh đường (Edge, tham số t, Coord, khoảng cách tới tòa).
 * - DijkstraPathOutput & DijkstraRunMetrics: Kết quả thô + thông số benchmark thuật toán.
 * - RouteRequest / RouteResult / RouteCalculationResult / RouteFailureReason:
 *   Đóng gói yêu cầu, kết quả thành công/thất bại (AllBlocked, NoRoadAccess, Unreachable, SameSnappedPoint).
 * - RoutingGraphDto / GraphNodeDto / GraphEdgeDto: Schema deserialize mục `routingGraph`
 *   từ wwwroot/data/campus-smart-map.json.
 * ============================================================================ */
namespace MapTesting.Algorithm;

public record LocationItem(
    string Id, string Name, string Code, string Category,
    string NearestNodeId, double Lng, double Lat, string Description);

public record SnappedRoadPoint(
    GraphEdgeDto Edge, double T, double[] Coord, double DistanceToBuildingMeters);

public record DijkstraPathOutput(
    double TotalDistanceMeters, List<double[]> Coords,
    List<string> RoadNames, HashSet<string> UsedEdgeIds, int JunctionCount);

public record DijkstraRunMetrics(
    string Mode,
    double ElapsedMs,
    bool GraphCacheHit,
    int NodeCount,
    int EdgeCount,
    int VisitedNodes,
    int RelaxedEdges,
    int PqEnqueues,
    int PqDequeues);

public record RouteResult(
    double TotalDistanceMeters, string EstimatedTimeText,
    int JunctionCount, List<string> RoadNames,
    string TravelMode, bool IsDetour, double DetourExtraMeters, string? AccessNote,
    DijkstraRunMetrics? Metrics = null);

public record RouteRequest(
    LocationItem Start,
    LocationItem End,
    IReadOnlyDictionary<string, double[]> GraphNodes,
    IReadOnlyList<GraphEdgeDto> GraphEdges,
    IReadOnlySet<string> BlockedRoadIds,
    string TravelMode);

public enum RouteFailureReason
{
    None,
    AllBlocked,
    NoRoadAccess,
    Unreachable,
    SameSnappedPoint
}

public record RouteCalculationResult(
    bool Success,
    RouteResult? Route,
    List<double[]> Coords,
    string? ErrorMessage,
    RouteFailureReason FailureReason = RouteFailureReason.None)
{
    public static RouteCalculationResult Ok(RouteResult route, List<double[]> coords)
        => new(true, route, coords, null, RouteFailureReason.None);

    public static RouteCalculationResult Fail(string errorMessage, RouteFailureReason reason = RouteFailureReason.Unreachable)
        => new(false, null, new List<double[]>(), errorMessage, reason);
}

public class RoutingGraphDto
{
    public List<GraphNodeDto> Nodes { get; set; } = new();
    public List<GraphEdgeDto> Edges { get; set; } = new();
}

public class GraphNodeDto
{
    public string Id { get; set; } = "";
    public double[] Coordinates { get; set; } = Array.Empty<double>();
}

public class GraphEdgeDto
{
    public string Id { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public double Weight { get; set; }
    public string RoadType { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsBlocked { get; set; }
    public List<string>? AllowedModes { get; set; }
}
