/* ============================================================================
 * [NOTE] Algorithm/DijkstraAlgorithm.cs - Động cơ tìm đường ngắn nhất Dijkstra
 * - Cài đặt IShortestPathAlgorithm, đăng ký Singleton trong DI.
 * - Tính năng cốt lõi:
 *   1. Graph Caching (ConcurrentDictionary): Cache danh sách kề theo khóa
 *      "{travelMode}::{blockedRoadIds}" để tránh dựng lại đồ thị mỗi lần tìm;
 *      tự clear cache khi tham chiếu/số cạnh thay đổi.
 *   2. SnapLocationToRoad(): Chiếu vuông góc tọa độ địa điểm (A/B) lên đúng đoạn
 *      cạnh đường hợp lệ gần nhất (tham số t trong [0,1], gom sát đầu nút <0.04/>0.96).
 *      Riêng cổng ("gate") bắt trực tiếp vào NearestNodeId.
 *   3. Virtual Start/Target Nodes (__START__, __TARGET__id): Tách cạnh ảo tại điểm
 *      chiếu (kể cả khi A và B nằm trên cùng 1 cạnh) mà không biến đổi đồ thị gốc.
 *   4. Single-Source Multi-Target Dijkstra (PriorityQueue Min-Heap): Tìm đường từ
 *      1 nguồn tới nhiều đích trong 1 lượt chạy (dùng cho ParkingService tối ưu bãi xe),
 *      hỗ trợ reversePaths=true cho chặng đi bộ từ bãi -> đích trên đồ thị vô hướng.
 *   5. Detour Detection & AccessNote: Chạy baseline không chặn đường để tính quãng
 *      đường vòng thêm (+m), đồng thời cảnh báo khi xe máy/ô tô không vào sát cửa.
 *   6. Metrics (DijkstraRunMetrics): Ghi nhận ElapsedMs, CacheHit, VisitedNodes,
 *      RelaxedEdges, PqEnqueues/Dequeues.
 * ============================================================================ */
using System.Collections.Concurrent;
using System.Diagnostics;

namespace MapTesting.Algorithm;

/// <summary>
/// Thuật toán Dijkstra tìm đường ngắn nhất trên khung đường khuôn viên.
/// Cache danh sách kề theo (travelMode, blockedRoadIds) và hỗ trợ chạy một nguồn tới nhiều đích.
/// </summary>
public class DijkstraAlgorithm : IShortestPathAlgorithm
{
    private readonly record struct AdjEdge(string To, double Weight, string RoadName, string EdgeId);

    private sealed record CachedGraphView(
        List<GraphEdgeDto> Edges,
        Dictionary<string, List<AdjEdge>> Adjacency,
        int NodeCount);

    private readonly ConcurrentDictionary<string, CachedGraphView> _graphCache = new(StringComparer.Ordinal);
    private IReadOnlyList<GraphEdgeDto>? _lastEdgesRef;
    private int _lastEdgesCount = -1;

    public RouteCalculationResult FindShortestPath(RouteRequest request)
    {
        var startTs = Stopwatch.GetTimestamp();
        var graphNodes = request.GraphNodes;
        var travelMode = request.TravelMode;
        var startLoc = request.Start;
        var endLoc = request.End;
        var blockedRoadIds = request.BlockedRoadIds;

        var (modeEdgesAll, _) = GetOrBuildCachedGraph(request.GraphEdges, graphNodes, travelMode, blockedSet: null);
        var (availableGraph, cacheHit) = GetOrBuildCachedGraph(request.GraphEdges, graphNodes, travelMode, blockedRoadIds);

        var modeLabelLower = TravelModeHelper.GetLabel(travelMode).ToLowerInvariant();

        if (availableGraph.Edges.Count == 0)
        {
            return RouteCalculationResult.Fail(
                $"Tất cả các tuyến đường cho {modeLabelLower} hiện đang bị chặn.",
                RouteFailureReason.AllBlocked);
        }

        // Chiếu điểm A và điểm B lên ĐÚNG KHUNG ĐƯỜNG hợp lệ gần nhất (tuyến không đi vào trong tòa nhà)
        var startSnap = SnapLocationToRoad(startLoc, availableGraph.Edges, graphNodes);
        var endSnap = SnapLocationToRoad(endLoc, availableGraph.Edges, graphNodes);

        if (startSnap is null || endSnap is null)
        {
            return RouteCalculationResult.Fail(
                $"Không tìm thấy khung đường tiếp cận khả dụng cho {modeLabelLower}.",
                RouteFailureReason.NoRoadAccess);
        }

        var (computed, stats) = RunSingleTargetDijkstra(startSnap, endSnap, availableGraph, graphNodes);
        if (computed is null)
        {
            return RouteCalculationResult.Fail(blockedRoadIds.Count > 0
                ? $"Không tìm thấy tuyến {modeLabelLower} khả dụng do các tuyến nối đã bị chặn."
                : $"Không tìm thấy tuyến đường liên thông cho {modeLabelLower}.",
                RouteFailureReason.Unreachable);
        }

        if (computed.Coords.Count < 2)
        {
            return RouteCalculationResult.Fail(
                $"Hai địa điểm đang dùng chung một điểm dừng trên khung đường {modeLabelLower} (rất gần nhau). Hãy chuyển sang chế độ Đi bộ để xem lối đi nội khu.",
                RouteFailureReason.SameSnappedPoint);
        }

        // Kiểm tra xem tuyến có phải đường vòng tránh đoạn bị chặn hay không
        bool isDetour = false;
        double detourExtraMeters = 0;
        if (blockedRoadIds.Count > 0)
        {
            var baselineStart = SnapLocationToRoad(startLoc, modeEdgesAll.Edges, graphNodes);
            var baselineEnd = SnapLocationToRoad(endLoc, modeEdgesAll.Edges, graphNodes);
            if (baselineStart is not null && baselineEnd is not null)
            {
                var (baseline, _) = RunSingleTargetDijkstra(baselineStart, baselineEnd, modeEdgesAll, graphNodes);
                if (baseline is not null && baseline.UsedEdgeIds.Any(id => blockedRoadIds.Contains(id)))
                {
                    isDetour = true;
                    detourExtraMeters = Math.Max(0, computed.TotalDistanceMeters - baseline.TotalDistanceMeters);
                }
            }
        }

        // Tạo chú thích tiếp cận nếu phương tiện bị hạn chế đi sát cửa tòa nhà
        var notes = new List<string>();
        if (travelMode != "walk")
        {
            var (walkGraph, _) = GetOrBuildCachedGraph(request.GraphEdges, graphNodes, "walk", blockedRoadIds);
            var startWalkSnap = SnapLocationToRoad(startLoc, walkGraph.Edges, graphNodes);
            var endWalkSnap = SnapLocationToRoad(endLoc, walkGraph.Edges, graphNodes);

            if (startWalkSnap is not null && startSnap.DistanceToBuildingMeters > startWalkSnap.DistanceToBuildingMeters + 14)
            {
                notes.Add($"Xuất phát từ khung đường {modeLabelLower} gần {startLoc.Name} nhất (cách ~{startSnap.DistanceToBuildingMeters:0} m).");
            }
            if (endWalkSnap is not null && endSnap.DistanceToBuildingMeters > endWalkSnap.DistanceToBuildingMeters + 14)
            {
                notes.Add($"{endLoc.Name} nằm trong khu vực hạn chế {modeLabelLower} — tuyến dừng trên khung đường gần nhất (cách ~{endSnap.DistanceToBuildingMeters:0} m).");
            }
        }

        var accessNote = notes.Count > 0 ? string.Join(" ", notes) : null;
        var timeText = TravelModeHelper.FormatEstimatedTime(computed.TotalDistanceMeters, travelMode);
        var elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;

        var metrics = new DijkstraRunMetrics(
            Mode: travelMode,
            ElapsedMs: elapsedMs,
            GraphCacheHit: cacheHit,
            NodeCount: availableGraph.NodeCount,
            EdgeCount: availableGraph.Edges.Count,
            VisitedNodes: stats.VisitedNodes,
            RelaxedEdges: stats.RelaxedEdges,
            PqEnqueues: stats.PqEnqueues,
            PqDequeues: stats.PqDequeues);

        var routeResult = new RouteResult(
            TotalDistanceMeters: computed.TotalDistanceMeters,
            EstimatedTimeText: timeText,
            JunctionCount: computed.JunctionCount,
            RoadNames: computed.RoadNames,
            TravelMode: travelMode,
            IsDetour: isDetour,
            DetourExtraMeters: detourExtraMeters,
            AccessNote: accessNote,
            Metrics: metrics
        );

        return RouteCalculationResult.Ok(routeResult, computed.Coords);
    }

    public MultiTargetRouteResult FindShortestPathsFromSource(
        LocationItem source,
        IReadOnlyList<LocationItem> targets,
        IReadOnlyDictionary<string, double[]> graphNodes,
        IReadOnlyList<GraphEdgeDto> graphEdges,
        IReadOnlySet<string> blockedRoadIds,
        string travelMode,
        bool reversePaths = false)
    {
        var startTs = Stopwatch.GetTimestamp();
        var results = new Dictionary<string, RouteCalculationResult>(StringComparer.OrdinalIgnoreCase);

        if (targets.Count == 0)
        {
            return new MultiTargetRouteResult(results, null);
        }

        var (modeEdgesAll, _) = GetOrBuildCachedGraph(graphEdges, graphNodes, travelMode, blockedSet: null);
        var (availableGraph, cacheHit) = GetOrBuildCachedGraph(graphEdges, graphNodes, travelMode, blockedRoadIds);
        var modeLabelLower = TravelModeHelper.GetLabel(travelMode).ToLowerInvariant();

        if (availableGraph.Edges.Count == 0)
        {
            foreach (var t in targets)
            {
                results[t.Id] = RouteCalculationResult.Fail(
                    $"Tất cả các tuyến đường cho {modeLabelLower} hiện đang bị chặn.",
                    RouteFailureReason.AllBlocked);
            }
            return new MultiTargetRouteResult(results, null);
        }

        var sourceSnap = SnapLocationToRoad(source, availableGraph.Edges, graphNodes);
        if (sourceSnap is null)
        {
            foreach (var t in targets)
            {
                results[t.Id] = RouteCalculationResult.Fail(
                    $"Không tìm thấy khung đường tiếp cận khả dụng cho {modeLabelLower}.",
                    RouteFailureReason.NoRoadAccess);
            }
            return new MultiTargetRouteResult(results, null);
        }

        var targetSnaps = new Dictionary<string, SnappedRoadPoint>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in targets)
        {
            var snap = SnapLocationToRoad(target, availableGraph.Edges, graphNodes);
            if (snap is null)
            {
                results[target.Id] = RouteCalculationResult.Fail(
                    $"Không tìm thấy khung đường tiếp cận khả dụng cho {modeLabelLower}.",
                    RouteFailureReason.NoRoadAccess);
            }
            else
            {
                targetSnaps[target.Id] = snap;
            }
        }

        if (targetSnaps.Count == 0)
        {
            return new MultiTargetRouteResult(results, null);
        }

        var (pathsByTarget, stats) = RunMultiTargetDijkstra(sourceSnap, targetSnaps, availableGraph, graphNodes, reversePaths);

        // Chạy tối đa 1 lượt baseline để phát hiện đường vòng cho tất cả các bãi đỗ cùng lúc
        Dictionary<string, DijkstraPathOutput>? baselineByTarget = null;
        if (blockedRoadIds.Count > 0)
        {
            var baselineSource = SnapLocationToRoad(source, modeEdgesAll.Edges, graphNodes);
            if (baselineSource is not null)
            {
                var baselineTargetSnaps = new Dictionary<string, SnappedRoadPoint>(StringComparer.OrdinalIgnoreCase);
                foreach (var target in targets)
                {
                    if (!targetSnaps.ContainsKey(target.Id)) continue;
                    var bSnap = SnapLocationToRoad(target, modeEdgesAll.Edges, graphNodes);
                    if (bSnap is not null)
                        baselineTargetSnaps[target.Id] = bSnap;
                }
                if (baselineTargetSnaps.Count > 0)
                {
                    (baselineByTarget, _) = RunMultiTargetDijkstra(baselineSource, baselineTargetSnaps, modeEdgesAll, graphNodes, reversePaths);
                }
            }
        }

        var elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
        var metrics = new DijkstraRunMetrics(
            Mode: travelMode,
            ElapsedMs: elapsedMs,
            GraphCacheHit: cacheHit,
            NodeCount: availableGraph.NodeCount,
            EdgeCount: availableGraph.Edges.Count,
            VisitedNodes: stats.VisitedNodes,
            RelaxedEdges: stats.RelaxedEdges,
            PqEnqueues: stats.PqEnqueues,
            PqDequeues: stats.PqDequeues);

        foreach (var target in targets)
        {
            if (results.ContainsKey(target.Id)) continue;

            if (!pathsByTarget.TryGetValue(target.Id, out var computed))
            {
                results[target.Id] = RouteCalculationResult.Fail(
                    blockedRoadIds.Count > 0
                        ? $"Không tìm thấy tuyến {modeLabelLower} khả dụng do các tuyến nối đã bị chặn."
                        : $"Không tìm thấy tuyến đường liên thông cho {modeLabelLower}.",
                    RouteFailureReason.Unreachable);
                continue;
            }

            if (computed.Coords.Count < 2)
            {
                results[target.Id] = RouteCalculationResult.Fail(
                    $"Hai địa điểm đang dùng chung một điểm dừng trên khung đường {modeLabelLower} (rất gần nhau).",
                    RouteFailureReason.SameSnappedPoint);
                continue;
            }

            bool isDetour = false;
            double detourExtraMeters = 0;
            if (baselineByTarget is not null
                && baselineByTarget.TryGetValue(target.Id, out var baseline)
                && baseline.UsedEdgeIds.Any(id => blockedRoadIds.Contains(id)))
            {
                isDetour = true;
                detourExtraMeters = Math.Max(0, computed.TotalDistanceMeters - baseline.TotalDistanceMeters);
            }

            var timeText = TravelModeHelper.FormatEstimatedTime(computed.TotalDistanceMeters, travelMode);
            var routeResult = new RouteResult(
                TotalDistanceMeters: computed.TotalDistanceMeters,
                EstimatedTimeText: timeText,
                JunctionCount: computed.JunctionCount,
                RoadNames: computed.RoadNames,
                TravelMode: travelMode,
                IsDetour: isDetour,
                DetourExtraMeters: detourExtraMeters,
                AccessNote: null,
                Metrics: metrics);

            results[target.Id] = RouteCalculationResult.Ok(routeResult, computed.Coords);
        }

        return new MultiTargetRouteResult(results, metrics);
    }

    public bool IsEdgeAllowedForMode(GraphEdgeDto edge, string mode)
    {
        if (edge.AllowedModes is { Count: > 0 })
        {
            return edge.AllowedModes.Any(m => string.Equals(m, mode, StringComparison.OrdinalIgnoreCase));
        }

        return mode switch
        {
            "car" => edge.RoadType is "external_road" or "main_road",
            "motorbike" => edge.RoadType is "external_road" or "main_road",
            _ => true
        };
    }

    private (CachedGraphView Graph, bool CacheHit) GetOrBuildCachedGraph(
        IReadOnlyList<GraphEdgeDto> allEdges,
        IReadOnlyDictionary<string, double[]> graphNodes,
        string travelMode,
        IReadOnlySet<string>? blockedSet)
    {
        if (!ReferenceEquals(_lastEdgesRef, allEdges) || _lastEdgesCount != allEdges.Count)
        {
            _graphCache.Clear();
            _lastEdgesRef = allEdges;
            _lastEdgesCount = allEdges.Count;
        }

        var blockedKey = (blockedSet is null || blockedSet.Count == 0)
            ? string.Empty
            : string.Join('|', blockedSet.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));

        var cacheKey = $"{travelMode.ToLowerInvariant()}::{blockedKey}";
        if (_graphCache.TryGetValue(cacheKey, out var cached))
        {
            return (cached, true);
        }

        var filteredEdges = new List<GraphEdgeDto>();
        var adj = new Dictionary<string, List<AdjEdge>>(StringComparer.Ordinal);

        void AddUndirected(string u, string v, double w, string name, string edgeId)
        {
            if (!adj.TryGetValue(u, out var listU))
            {
                listU = new List<AdjEdge>();
                adj[u] = listU;
            }
            if (!adj.TryGetValue(v, out var listV))
            {
                listV = new List<AdjEdge>();
                adj[v] = listV;
            }
            listU.Add(new AdjEdge(v, w, name, edgeId));
            listV.Add(new AdjEdge(u, w, name, edgeId));
        }

        foreach (var e in allEdges)
        {
            if (!IsEdgeAllowedForMode(e, travelMode)) continue;
            if (!graphNodes.ContainsKey(e.From) || !graphNodes.ContainsKey(e.To)) continue;
            if (blockedSet is not null && blockedSet.Contains(e.Id)) continue;

            filteredEdges.Add(e);
            AddUndirected(e.From, e.To, e.Weight, e.Name, e.Id);
        }

        var built = new CachedGraphView(filteredEdges, adj, adj.Count);
        _graphCache[cacheKey] = built;
        return (built, false);
    }

    private SnappedRoadPoint? SnapLocationToRoad(
        LocationItem loc,
        List<GraphEdgeDto> candidateEdges,
        IReadOnlyDictionary<string, double[]> graphNodes)
    {
        if (candidateEdges.Count == 0) return null;

        // Cổng ra vào nằm ngay trên nút trục đường chính
        if (loc.Category == "gate" && !string.IsNullOrEmpty(loc.NearestNodeId) && graphNodes.TryGetValue(loc.NearestNodeId, out var gateCoord))
        {
            var gateEdge = candidateEdges.FirstOrDefault(e => e.From == loc.NearestNodeId || e.To == loc.NearestNodeId);
            if (gateEdge is not null)
            {
                var tGate = gateEdge.From == loc.NearestNodeId ? 0.0 : 1.0;
                return new SnappedRoadPoint(gateEdge, tGate, gateCoord, 0);
            }
        }

        SnappedRoadPoint? best = null;
        var cosLat = Math.Cos(loc.Lat * Math.PI / 180.0);

        foreach (var edge in candidateEdges)
        {
            if (!graphNodes.TryGetValue(edge.From, out var p1) || !graphNodes.TryGetValue(edge.To, out var p2))
                continue;

            var ax = (p1[0] - loc.Lng) * GeoMath.MetersPerDegLngAtEquator * cosLat;
            var ay = (p1[1] - loc.Lat) * GeoMath.MetersPerDegLat;
            var bx = (p2[0] - loc.Lng) * GeoMath.MetersPerDegLngAtEquator * cosLat;
            var by = (p2[1] - loc.Lat) * GeoMath.MetersPerDegLat;

            var abx = bx - ax;
            var aby = by - ay;
            var abLenSq = abx * abx + aby * aby;

            double t = 0.0;
            if (abLenSq > 1e-6)
            {
                t = Math.Clamp(-(ax * abx + ay * aby) / abLenSq, 0.0, 1.0);
            }

            // Làm gọn sát đầu nút để tránh tạo đoạn vụn quá ngắn
            if (t < 0.04) t = 0.0;
            else if (t > 0.96) t = 1.0;

            var projX = ax + t * abx;
            var projY = ay + t * aby;
            var dist = Math.Sqrt(projX * projX + projY * projY);

            var snapLng = p1[0] + t * (p2[0] - p1[0]);
            var snapLat = p1[1] + t * (p2[1] - p1[1]);

            if (best is null || dist < best.DistanceToBuildingMeters)
            {
                best = new SnappedRoadPoint(edge, t, new[] { snapLng, snapLat }, dist);
            }
        }

        return best;
    }

    private readonly record struct TraversalStats(int VisitedNodes, int RelaxedEdges, int PqEnqueues, int PqDequeues);

    private (DijkstraPathOutput? Output, TraversalStats Stats) RunSingleTargetDijkstra(
        SnappedRoadPoint startSnap,
        SnappedRoadPoint endSnap,
        CachedGraphView graph,
        IReadOnlyDictionary<string, double[]> graphNodes)
    {
        var targets = new Dictionary<string, SnappedRoadPoint>(StringComparer.OrdinalIgnoreCase)
        {
            ["__END__"] = endSnap
        };
        var (outputs, stats) = RunMultiTargetDijkstra(startSnap, targets, graph, graphNodes, reversePaths: false);
        return (outputs.TryGetValue("__END__", out var result) ? result : null, stats);
    }

    private (Dictionary<string, DijkstraPathOutput> Outputs, TraversalStats Stats) RunMultiTargetDijkstra(
        SnappedRoadPoint startSnap,
        IReadOnlyDictionary<string, SnappedRoadPoint> targetSnaps,
        CachedGraphView graph,
        IReadOnlyDictionary<string, double[]> graphNodes,
        bool reversePaths)
    {
        const string StartKey = "__START__";
        static string ToTargetNodeKey(string targetId) => $"__TARGET__{targetId}";

        var targetNodeToId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var virtualTargetCoords = new Dictionary<string, double[]>(StringComparer.Ordinal);
        var virtualIncomingToTargets = new Dictionary<string, List<AdjEdge>>(StringComparer.Ordinal);
        var directStartToTargets = new List<AdjEdge>();
        var remainingTargets = new HashSet<string>(StringComparer.Ordinal);

        void AddIncomingToTarget(string fromNode, AdjEdge edge)
        {
            if (!virtualIncomingToTargets.TryGetValue(fromNode, out var list))
            {
                list = new List<AdjEdge>();
                virtualIncomingToTargets[fromNode] = list;
            }
            list.Add(edge);
        }

        foreach (var (targetId, endSnap) in targetSnaps)
        {
            var tKey = ToTargetNodeKey(targetId);
            targetNodeToId[tKey] = targetId;
            virtualTargetCoords[tKey] = endSnap.Coord;
            remainingTargets.Add(tKey);

            AddIncomingToTarget(endSnap.Edge.From, new AdjEdge(tKey, endSnap.Edge.Weight * endSnap.T, endSnap.Edge.Name, endSnap.Edge.Id));
            AddIncomingToTarget(endSnap.Edge.To, new AdjEdge(tKey, endSnap.Edge.Weight * (1.0 - endSnap.T), endSnap.Edge.Name, endSnap.Edge.Id));

            if (string.Equals(startSnap.Edge.Id, endSnap.Edge.Id, StringComparison.OrdinalIgnoreCase))
            {
                var directWeight = startSnap.Edge.Weight * Math.Abs(endSnap.T - startSnap.T);
                directStartToTargets.Add(new AdjEdge(tKey, directWeight, startSnap.Edge.Name, startSnap.Edge.Id));
            }
        }

        var dist = new Dictionary<string, double>(graphNodes.Count + targetSnaps.Count + 1, StringComparer.Ordinal);
        var prevNode = new Dictionary<string, string>(StringComparer.Ordinal);
        var prevRoad = new Dictionary<string, string>(StringComparer.Ordinal);
        var prevEdgeId = new Dictionary<string, string>(StringComparer.Ordinal);
        var pq = new PriorityQueue<string, double>();

        double GetDist(string nodeId) => dist.TryGetValue(nodeId, out var d) ? d : double.PositiveInfinity;

        int visitedNodes = 0;
        int relaxedEdges = 0;
        int pqEnqueues = 0;
        int pqDequeues = 0;

        void TryRelax(string current, double currentDist, AdjEdge edge)
        {
            relaxedEdges++;
            var newDist = currentDist + edge.Weight;
            if (newDist < GetDist(edge.To))
            {
                dist[edge.To] = newDist;
                prevNode[edge.To] = current;
                prevRoad[edge.To] = edge.RoadName;
                prevEdgeId[edge.To] = edge.EdgeId;
                pq.Enqueue(edge.To, newDist);
                pqEnqueues++;
            }
        }

        dist[StartKey] = 0;
        pq.Enqueue(StartKey, 0);
        pqEnqueues++;

        while (pq.TryDequeue(out var current, out var currentDist))
        {
            pqDequeues++;
            if (currentDist > GetDist(current)) continue;
            visitedNodes++;

            if (remainingTargets.Remove(current))
            {
                if (remainingTargets.Count == 0) break;
                continue; // Nút đích ảo không có cạnh đi tiếp
            }

            if (current == StartKey)
            {
                TryRelax(StartKey, currentDist, new AdjEdge(startSnap.Edge.From, startSnap.Edge.Weight * startSnap.T, startSnap.Edge.Name, startSnap.Edge.Id));
                TryRelax(StartKey, currentDist, new AdjEdge(startSnap.Edge.To, startSnap.Edge.Weight * (1.0 - startSnap.T), startSnap.Edge.Name, startSnap.Edge.Id));
                foreach (var direct in directStartToTargets)
                {
                    TryRelax(StartKey, currentDist, direct);
                }
                continue;
            }

            if (graph.Adjacency.TryGetValue(current, out var neighbors))
            {
                foreach (var edge in neighbors)
                {
                    TryRelax(current, currentDist, edge);
                }
            }

            if (virtualIncomingToTargets.TryGetValue(current, out var targetEdges))
            {
                foreach (var edge in targetEdges)
                {
                    TryRelax(current, currentDist, edge);
                }
            }
        }

        var outputs = new Dictionary<string, DijkstraPathOutput>(StringComparer.OrdinalIgnoreCase);

        foreach (var (tKey, targetId) in targetNodeToId)
        {
            var totalDist = GetDist(tKey);
            if (double.IsPositiveInfinity(totalDist)) continue;

            var pathNodes = new List<string>();
            var roadNames = new List<string>();
            var usedEdgeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cur = tKey;

            while (true)
            {
                pathNodes.Add(cur);
                if (prevRoad.TryGetValue(cur, out var rName) && (roadNames.Count == 0 || roadNames[^1] != rName))
                    roadNames.Add(rName);
                if (prevEdgeId.TryGetValue(cur, out var eId))
                    usedEdgeIds.Add(eId);

                if (!prevNode.TryGetValue(cur, out var parent)) break;
                cur = parent;
            }

            if (!reversePaths)
            {
                pathNodes.Reverse();
                roadNames.Reverse();
            }

            var coords = new List<double[]>();
            foreach (var nid in pathNodes)
            {
                double[]? c;
                if (nid == StartKey) c = startSnap.Coord;
                else if (!virtualTargetCoords.TryGetValue(nid, out c) && !graphNodes.TryGetValue(nid, out c)) continue;

                if (coords.Count == 0 || GeoMath.ApproxMeters(coords[^1][0], coords[^1][1], c) >= 0.3)
                {
                    coords.Add(c);
                }
            }

            var junctionCount = pathNodes.Count(id => id != StartKey && !targetNodeToId.ContainsKey(id));
            outputs[targetId] = new DijkstraPathOutput(totalDist, coords, roadNames, usedEdgeIds, junctionCount);
        }

        return (outputs, new TraversalStats(visitedNodes, relaxedEdges, pqEnqueues, pqDequeues));
    }
}
