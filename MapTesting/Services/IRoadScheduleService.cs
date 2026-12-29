/* ============================================================================
 * [NOTE] Services/IRoadScheduleService.cs - Interface quản lý lịch hẹn giờ chặn đường
 * - Cung cấp CRUD lịch hẹn (Get/Save/Delete/SetEnabled), tính danh sách đoạn đường đang
 *   bị chặn theo lịch tại một thời điểm bất kỳ (phục vụ cả realtime và mô phỏng thử)
 *   và sự kiện OnSchedulesChanged để đồng bộ tức thời sang bản đồ người dùng.
 * ============================================================================ */
using MapTesting.Models;

namespace MapTesting.Services;

public interface IRoadScheduleService
{
    event Action? OnSchedulesChanged;

    Task<IReadOnlyList<RoadBlockSchedule>> GetSchedulesAsync();
    Task SaveScheduleAsync(RoadBlockSchedule schedule);
    Task DeleteScheduleAsync(string scheduleId);
    Task SetScheduleEnabledAsync(string scheduleId, bool enabled);

    /// <summary>Trả về các đoạn đường đang bị chặn bởi các lịch hẹn có hiệu lực tại <paramref name="atLocalTime"/> (mặc định: hiện tại).</summary>
    Task<IReadOnlyList<RoadStatusRecord>> GetActiveScheduledBlocksAsync(DateTime? atLocalTime = null);

    /// <summary>Kiểm tra nếu tập tuyến đường bị chặn theo lịch thay đổi theo thời gian thì bắn sự kiện OnSchedulesChanged.</summary>
    Task<bool> RefreshActiveStateAsync(DateTime? atLocalTime = null);
}
