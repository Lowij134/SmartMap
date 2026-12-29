/* ============================================================================
 * [NOTE] Services/RoadScheduleMonitorService.cs - Dịch vụ nền tự động kích hoạt/mở chặn đường theo giờ
 * - Chạy định kỳ mỗi 15 giây bằng PeriodicTimer.
 * - Kiểm tra 2 nguồn:
 *   1. RoadScheduleService.RefreshActiveStateAsync(): tự động bắn sự kiện OnSchedulesChanged
 *      ngay khi đồng hồ bước vào hoặc kết thúc khung giờ hẹn chặn đường.
 *   2. RoadTtlLeaseService.PurgeExpired(): tự động gỡ các đoạn đường chặn thủ công đã hết TTL
 *      để bản đồ người dùng mở lại tuyến kịp thời.
 * ============================================================================ */
namespace MapTesting.Services;

public sealed class RoadScheduleMonitorService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

    private readonly IRoadScheduleService _scheduleService;
    private readonly IRoadStatusService _roadStatusService;
    private readonly RoadTtlLeaseService _leaseService;
    private readonly ILogger<RoadScheduleMonitorService> _logger;

    public RoadScheduleMonitorService(
        IRoadScheduleService scheduleService,
        IRoadStatusService roadStatusService,
        RoadTtlLeaseService leaseService,
        ILogger<RoadScheduleMonitorService> logger)
    {
        _scheduleService = scheduleService;
        _roadStatusService = roadStatusService;
        _leaseService = leaseService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Khởi tạo trạng thái signature ban đầu ngay khi app chạy
        try
        {
            await _scheduleService.RefreshActiveStateAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Lỗi khởi tạo trạng thái lịch hẹn chặn đường");
        }

        using var timer = new PeriodicTimer(PollInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await _scheduleService.RefreshActiveStateAsync();

                var expired = _leaseService.PurgeExpired();
                if (expired.Count > 0)
                {
                    var expiredIds = expired.Select(x => x.RoadId).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var current = await _roadStatusService.GetBlockedRoadsAsync();
                    var remaining = current.Where(r => !expiredIds.Contains(r.RoadId)).ToList();
                    if (remaining.Count != current.Count)
                    {
                        await _roadStatusService.SaveBlockedRoadsAsync(remaining);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Lỗi kiểm tra định kỳ lịch hẹn chặn đường");
            }
        }
    }
}
