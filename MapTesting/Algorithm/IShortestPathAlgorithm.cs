namespace MapTesting.Algorithm;

public interface IShortestPathAlgorithm
{
    RouteCalculationResult FindShortestPath(RouteRequest request);
    bool IsEdgeAllowedForMode(GraphEdgeDto edge, string mode);
}
