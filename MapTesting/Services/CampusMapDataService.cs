using System.Text.Json;
using MapTesting.Algorithm;

namespace MapTesting.Services;

public class CampusMapDataService : ICampusMapDataService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _mapJsonPath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private CampusMapData? _cache;

    public CampusMapDataService(IWebHostEnvironment env)
    {
        var webRoot = env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot");
        _mapJsonPath = Path.Combine(webRoot, "data", "campus-smart-map.json");
    }

    public async Task<CampusMapData> GetMapDataAsync(bool forceReload = false)
    {
        if (!forceReload && _cache is not null)
            return _cache;

        await _lock.WaitAsync();
        try
        {
            if (!forceReload && _cache is not null)
                return _cache;

            if (!File.Exists(_mapJsonPath))
                throw new FileNotFoundException("Không tìm thấy file wwwroot/data/campus-smart-map.json", _mapJsonPath);

            await using var stream = File.OpenRead(_mapJsonPath);
            var root = await JsonSerializer.DeserializeAsync<MapJsonRoot>(stream, JsonOptions)
                ?? new MapJsonRoot();

            var locations = new List<LocationItem>();
            var buildingSeeds = new List<CampusBuildingSeed>();
            var parkingSeeds = new List<CampusParkingSeed>();

            foreach (var f in root.Features)
            {
                var p = f.Properties;
                if (p is null || string.IsNullOrWhiteSpace(p.Id)) continue;

                var name = string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name;

                if (p.IsRoutable == true && p.Center is { Length: 2 })
                {
                    locations.Add(new LocationItem(
                        Id: p.Id,
                        Name: name,
                        Code: p.Code ?? "",
                        Category: p.Category,
                        NearestNodeId: p.NearestNodeId ?? "",
                        Lng: p.Center[0],
                        Lat: p.Center[1],
                        Description: p.Description ?? ""
                    ));
                }

                if (p.IsRoutable == true && p.Category is "building" or "yard" or "water" or "gate")
                {
                    buildingSeeds.Add(new CampusBuildingSeed(
                        FeatureId: p.Id,
                        Name: name,
                        Code: p.Code,
                        Unit: p.Unit,
                        Description: p.Description
                    ));
                }

                if (string.Equals(p.SubCategory, "parking", StringComparison.OrdinalIgnoreCase))
                {
                    parkingSeeds.Add(new CampusParkingSeed(
                        LotId: p.Id,
                        Name: name,
                        Code: p.Code ?? ""
                    ));
                }
            }

            var orderedLocations = locations
                .OrderBy(x => x.Category == "gate" ? 0 : x.Category == "building" ? 1 : 2)
                .ThenBy(x => x.Name)
                .ToList();

            var graphNodes = root.RoutingGraph?.Nodes
                .Where(n => n.Coordinates is { Length: 2 })
                .ToDictionary(n => n.Id, n => n.Coordinates)
                ?? new Dictionary<string, double[]>();

            var graphEdges = root.RoutingGraph?.Edges ?? new List<GraphEdgeDto>();

            _cache = new CampusMapData(orderedLocations, graphNodes, graphEdges, buildingSeeds, parkingSeeds);
            return _cache;
        }
        finally
        {
            _lock.Release();
        }
    }

    private class MapJsonRoot
    {
        public RoutingGraphDto? RoutingGraph { get; set; }
        public List<GeoFeatureDto> Features { get; set; } = new();
    }

    private class GeoFeatureDto
    {
        public FeaturePropsDto? Properties { get; set; }
    }

    private class FeaturePropsDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Code { get; set; }
        public string? Unit { get; set; }
        public string Category { get; set; } = "";
        public string? SubCategory { get; set; }
        public bool? IsRoutable { get; set; }
        public string? NearestNodeId { get; set; }
        public double[]? Center { get; set; }
        public string? Description { get; set; }
    }
}
