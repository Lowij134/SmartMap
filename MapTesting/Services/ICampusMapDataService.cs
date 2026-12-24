/* ============================================================================
 * [NOTE] Services/ICampusMapDataService.cs - Interface & Record dữ liệu bản đồ gốc
 * - Định nghĩa CampusBuildingSeed, CampusParkingSeed, CampusMapData.
 * - Sự kiện OnBuildingsChanged & NotifyBuildingsChanged() giúp đồng bộ khi Admin sửa tòa nhà.
 * ============================================================================ */
using MapTesting.Algorithm;

namespace MapTesting.Services;

public record CampusBuildingSeed(
    string FeatureId,
    string Name,
    string? Code,
    string? Unit,
    string? Description);

public record CampusParkingSeed(
    string LotId,
    string Name,
    string Code);

public record CampusMapData(
    IReadOnlyList<LocationItem> Locations,
    IReadOnlyDictionary<string, double[]> GraphNodes,
    IReadOnlyList<GraphEdgeDto> GraphEdges,
    IReadOnlyList<CampusBuildingSeed> BuildingSeeds,
    IReadOnlyList<CampusParkingSeed> ParkingSeeds);

/// <summary>
/// Đọc và cache dữ liệu bản đồ từ wwwroot/data/campus-smart-map.json dùng chung toàn ứng dụng.
/// </summary>
public interface ICampusMapDataService
{
    event Action? OnBuildingsChanged;
    void NotifyBuildingsChanged();
    Task<CampusMapData> GetMapDataAsync(bool forceReload = false);
}
