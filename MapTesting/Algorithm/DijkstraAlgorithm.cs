namespace MapTesting.Algorithm;

/// <summary>
/// Thuật toán Dijkstra tìm đường ngắn nhất trên khung đường khuôn viên.
/// Lớp này không giữ trạng thái nên có thể đăng ký Singleton.
/// </summary>
public class DijkstraAlgorithm : IShortestPathAlgorithm
{
    public RouteCalculationResult FindShortestPath(RouteRequest request)
    {
        var graphNodes = request.GraphNodes;
        var travelMode = request.TravelMode;
        var startLoc = request.Start;
        var endLoc = request.End;
        var blockedRoadIds = request.BlockedRoadIds;

        // Lọc các đoạn đường phù hợp phương tiện & chưa bị chặn
        var modeEdgesAll = request.GraphEdges
            .Where(e => IsEdgeAllowedForMode(e, travelMode) && graphNodes.ContainsKey(e.From) && graphNodes.ContainsKey(e.To))
            .ToList();

        var availableEdges = modeEdgesAll
            .Where(e => !blockedRoadIds.Contains(e.Id))
            .ToList();

        if (availableEdges.Count == 0)
        {
            return RouteCalculationResult.Fail(
                $"Tất cả các tuyến đường cho {GetTravelModeLabel(travelMode).ToLowerInvariant()} hiện đang bị chặn.");
        }

        // Chiếu điểm A và điểm B lên ĐÚNG KHUNG ĐƯỜNG hợp lệ gần nhất (tuyến không đi vào trong tòa nhà)
        var startSnap = SnapLocationToRoad(startLoc, availableEdges, graphNodes);
        var endSnap = SnapLocationToRoad(endLoc, availableEdges, graphNodes);

        if (startSnap is null || endSnap is null)
        {
            return RouteCalculationResult.Fail(
                $"Không tìm thấy khung đường tiếp cận khả dụng cho {GetTravelModeLabel(travelMode).ToLowerInvariant()}.");
        }

        var computed = RunDijkstraOnSnappedGraph(startSnap, endSnap, availableEdges, graphNodes);
        if (computed is null)
        {
            return RouteCalculationResult.Fail(blockedRoadIds.Count > 0
                ? $"Không tìm thấy tuyến {GetTravelModeLabel(travelMode).ToLowerInvariant()} khả dụng do các tuyến nối đã bị chặn."
                : $"Không tìm thấy tuyến đường liên thông cho {GetTravelModeLabel(travelMode).ToLowerInvariant()}.");
        }

        if (computed.Coords.Count < 2)
        {
            return RouteCalculationResult.Fail(
                $"Hai địa điểm đang dùng chung một điểm dừng trên khung đường {GetTravelModeLabel(travelMode).ToLowerInvariant()} (rất gần nhau). Hãy chuyển sang chế độ Đi bộ để xem lối đi nội khu.");
        }

        // Kiểm tra xem tuyến có phải đường vòng tránh đoạn bị chặn hay không
        bool isDetour = false;
        double detourExtraMeters = 0;
        if (blockedRoadIds.Count > 0)
        {
            var baselineStart = SnapLocationToRoad(startLoc, modeEdgesAll, graphNodes);
            var baselineEnd = SnapLocationToRoad(endLoc, modeEdgesAll, graphNodes);
            if (baselineStart is not null && baselineEnd is not null)
            {
                var baseline = RunDijkstraOnSnappedGraph(baselineStart, baselineEnd, modeEdgesAll, graphNodes);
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
            var walkEdges = request.GraphEdges
                .Where(e => !blockedRoadIds.Contains(e.Id) && graphNodes.ContainsKey(e.From) && graphNodes.ContainsKey(e.To))
                .ToList();
            var startWalkSnap = SnapLocationToRoad(startLoc, walkEdges, graphNodes);
            var endWalkSnap = SnapLocationToRoad(endLoc, walkEdges, graphNodes);

            if (startWalkSnap is not null && startSnap.DistanceToBuildingMeters > startWalkSnap.DistanceToBuildingMeters + 14)
            {
                notes.Add($"Xuất phát từ khung đường {GetTravelModeLabel(travelMode).ToLowerInvariant()} gần {startLoc.Name} nhất (cách ~{startSnap.DistanceToBuildingMeters:0} m).");
            }
            if (endWalkSnap is not null && endSnap.DistanceToBuildingMeters > endWalkSnap.DistanceToBuildingMeters + 14)
            {
                notes.Add($"{endLoc.Name} nằm trong khu vực hạn chế {GetTravelModeLabel(travelMode).ToLowerInvariant()} — tuyến dừng trên khung đường gần nhất (cách ~{endSnap.DistanceToBuildingMeters:0} m).");
            }
        }

        var accessNote = notes.Count > 0 ? string.Join(" ", notes) : null;
        var timeText = FormatEstimatedTime(computed.TotalDistanceMeters, travelMode);

        var routeResult = new RouteResult(
            TotalDistanceMeters: computed.TotalDistanceMeters,
            EstimatedTimeText: timeText,
            JunctionCount: computed.JunctionCount,
            RoadNames: computed.RoadNames,
            TravelMode: travelMode,
            IsDetour: isDetour,
            DetourExtraMeters: detourExtraMeters,
            AccessNote: accessNote
        );

        return RouteCalculationResult.Ok(routeResult, computed.Coords);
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

            var ax = (p1[0] - loc.Lng) * 111320 * cosLat;
            var ay = (p1[1] - loc.Lat) * 110720;
            var bx = (p2[0] - loc.Lng) * 111320 * cosLat;
            var by = (p2[1] - loc.Lat) * 110720;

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

    private DijkstraPathOutput? RunDijkstraOnSnappedGraph(
        SnappedRoadPoint startSnap,
        SnappedRoadPoint endSnap,
        List<GraphEdgeDto> availableEdges,
        IReadOnlyDictionary<string, double[]> graphNodes)
    {
        const string StartKey = "__START__";
        const string EndKey = "__END__";

        var adj = new Dictionary<string, List<(string To, double Weight, string RoadName, string EdgeId)>>();
        var nodeCoords = new Dictionary<string, double[]>(graphNodes)
        {
            [StartKey] = startSnap.Coord,
            [EndKey] = endSnap.Coord
        };

        void AddUndirected(string u, string v, double w, string name, string edgeId)
        {
            if (!adj.ContainsKey(u)) adj[u] = new();
            if (!adj.ContainsKey(v)) adj[v] = new();
            adj[u].Add((v, w, name, edgeId));
            adj[v].Add((u, w, name, edgeId));
        }

        foreach (var edge in availableEdges)
        {
            AddUndirected(edge.From, edge.To, edge.Weight, edge.Name, edge.Id);
        }

        // Gắn nút ảo START và END trực tiếp lên đúng đoạn khung đường tương ứng
        AddUndirected(StartKey, startSnap.Edge.From, startSnap.Edge.Weight * startSnap.T, startSnap.Edge.Name, startSnap.Edge.Id);
        AddUndirected(StartKey, startSnap.Edge.To, startSnap.Edge.Weight * (1.0 - startSnap.T), startSnap.Edge.Name, startSnap.Edge.Id);

        AddUndirected(EndKey, endSnap.Edge.From, endSnap.Edge.Weight * endSnap.T, endSnap.Edge.Name, endSnap.Edge.Id);
        AddUndirected(EndKey, endSnap.Edge.To, endSnap.Edge.Weight * (1.0 - endSnap.T), endSnap.Edge.Name, endSnap.Edge.Id);

        if (startSnap.Edge.Id == endSnap.Edge.Id)
        {
            var directWeight = startSnap.Edge.Weight * Math.Abs(endSnap.T - startSnap.T);
            AddUndirected(StartKey, EndKey, directWeight, startSnap.Edge.Name, startSnap.Edge.Id);
        }

        var dist = new Dictionary<string, double>();
        var prevNode = new Dictionary<string, string>();
        var prevRoad = new Dictionary<string, string>();
        var prevEdgeId = new Dictionary<string, string>();
        var pq = new PriorityQueue<string, double>();

        foreach (var nodeId in nodeCoords.Keys)
            dist[nodeId] = double.PositiveInfinity;

        dist[StartKey] = 0;
        pq.Enqueue(StartKey, 0);

        while (pq.TryDequeue(out var current, out var currentDist))
        {
            if (currentDist > dist[current]) continue;
            if (current == EndKey) break;

            if (!adj.TryGetValue(current, out var neighbors)) continue;

            foreach (var (next, weight, roadName, edgeId) in neighbors)
            {
                var newDist = currentDist + weight;
                if (newDist < dist[next])
                {
                    dist[next] = newDist;
                    prevNode[next] = current;
                    prevRoad[next] = roadName;
                    prevEdgeId[next] = edgeId;
                    pq.Enqueue(next, newDist);
                }
            }
        }

        if (double.IsPositiveInfinity(dist[EndKey]))
            return null;

        var pathNodes = new List<string>();
        var roadNames = new List<string>();
        var usedEdgeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cur = EndKey;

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

        pathNodes.Reverse();
        roadNames.Reverse();

        // Chỉ giữ các tọa độ nằm trên khung đường và loại bỏ điểm trùng sát nhau (< 0.3m)
        var coords = new List<double[]>();
        foreach (var nid in pathNodes)
        {
            if (!nodeCoords.TryGetValue(nid, out var c)) continue;
            if (coords.Count == 0 || ApproxMeters(coords[^1][0], coords[^1][1], c) >= 0.3)
            {
                coords.Add(c);
            }
        }

        var junctionCount = pathNodes.Count(id => id != StartKey && id != EndKey);
        return new DijkstraPathOutput(dist[EndKey], coords, roadNames, usedEdgeIds, junctionCount);
    }

    private static string FormatEstimatedTime(double meters, string mode)
    {
        var speedMetersPerMin = mode switch
        {
            "car" => 380.0,       // ~23 km/h trong khuôn viên
            "motorbike" => 300.0, // ~18 km/h trong khuôn viên
            _ => 75.0             // ~4.5 km/h đi bộ
        };

        var totalSeconds = (int)Math.Round((meters / speedMetersPerMin) * 60.0);
        if (totalSeconds < 60)
            return $"~{Math.Max(10, totalSeconds)} giây";

        var mins = Math.Max(1, (int)Math.Round(meters / speedMetersPerMin));
        return $"~{mins} phút";
    }

    private static string GetTravelModeLabel(string mode) => mode switch
    {
        "car" => "Ô tô",
        "motorbike" => "Xe máy",
        _ => "Đi bộ"
    };

    private static double ApproxMeters(double lng1, double lat1, double[] coord2)
    {
        var dx = (coord2[0] - lng1) * 111320 * Math.Cos(lat1 * Math.PI / 180.0);
        var dy = (coord2[1] - lat1) * 110720;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
