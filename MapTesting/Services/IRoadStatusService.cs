/* ============================================================================
 * [NOTE] Services/IRoadStatusService.cs - Interface quản lý trạng thái tuyến đường chặn
 * - Cung cấp event OnRoadStatusesChanged và 2 hàm đọc/lưu danh sách RoadStatusRecord.
 * ============================================================================ */
using MapTesting.Models;

namespace MapTesting.Services;

public interface IRoadStatusService
{
    event Action? OnRoadStatusesChanged;
    Task<IReadOnlyList<RoadStatusRecord>> GetBlockedRoadsAsync();
    Task SaveBlockedRoadsAsync(IEnumerable<RoadStatusRecord> records);
}
