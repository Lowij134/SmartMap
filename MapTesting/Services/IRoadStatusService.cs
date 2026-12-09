using MapTesting.Models;

namespace MapTesting.Services;

public interface IRoadStatusService
{
    event Action? OnRoadStatusesChanged;
    Task<IReadOnlyList<RoadStatusRecord>> GetBlockedRoadsAsync();
    Task SaveBlockedRoadsAsync(IEnumerable<RoadStatusRecord> records);
}
