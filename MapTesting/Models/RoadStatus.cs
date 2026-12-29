/* ============================================================================
 * [NOTE] Models/RoadStatus.cs - Model trạng thái sự cố/chặn đường & payload bản đồ
 * - RoadStatusRecord: Lưu RoadId (khớp edge id), StatusType ("maintenance"|"damaged"|"closed"),
 *   Reason, PeakNote (lưu ý giờ cao điểm), ExpiresAt (hạn tự mở), UpdatedAt; và metadata
 *   tùy chọn cho đoạn đường chặn theo lịch hẹn (IsScheduled, ScheduleId, ScheduleName, ScheduleWindowLabel).
 *   + GetStatusLabel(): Nhãn tiếng Việt tương ứng StatusType.
 *   + GetCombinedReason(): Ghép Reason và PeakNote ngăn cách bởi " • ".
 * - BlockedRoadMapPayload: Record truyền sang MapLibre.js (setBlockedRoads).
 * ============================================================================ */
using System.Text.Json.Serialization;

namespace MapTesting.Models;

/// <summary>Trạng thái sự cố của một đoạn đường do Quản trị viên đánh dấu hoặc kích hoạt theo lịch hẹn.</summary>
public class RoadStatusRecord
{
    public string RoadId { get; set; } = string.Empty;

    /// <summary>"maintenance" | "damaged" | "closed"</summary>
    public string StatusType { get; set; } = "maintenance";

    public string? Reason { get; set; }

    public string? PeakNote { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    /// <summary>True nếu bản ghi được sinh tự động từ lịch hẹn giờ chặn đường (không lưu vào road-statuses.json).</summary>
    [JsonIgnore]
    public bool IsScheduled { get; set; }

    [JsonIgnore]
    public string? ScheduleId { get; set; }

    [JsonIgnore]
    public string? ScheduleName { get; set; }

    [JsonIgnore]
    public string? ScheduleWindowLabel { get; set; }

    public string GetStatusLabel() => StatusType switch
    {
        "damaged" => "Đường hỏng",
        "closed" => "Tạm cấm đường",
        _ => "Đang sửa chữa"
    };

    public string? GetCombinedReason()
    {
        var hasReason = !string.IsNullOrWhiteSpace(Reason);
        var hasPeak = !string.IsNullOrWhiteSpace(PeakNote);
        if (hasReason && hasPeak) return $"{Reason!.Trim()} • {PeakNote!.Trim()}";
        if (hasReason) return Reason!.Trim();
        if (hasPeak) return PeakNote!.Trim();
        return null;
    }

    public RoadStatusRecord Clone() => (RoadStatusRecord)MemberwiseClone();
}

public record BlockedRoadMapPayload(
    string RoadId,
    string StatusType,
    string StatusLabel,
    string? Reason,
    bool IsScheduled = false,
    string? ScheduleWindow = null,
    string? ScheduleName = null,
    bool IsPreview = false);
