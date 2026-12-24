/* ============================================================================
 * [NOTE] Models/RoadStatus.cs - Model trạng thái sự cố/chặn đường & payload bản đồ
 * - RoadStatusRecord: Lưu RoadId (khớp edge id), StatusType ("maintenance"|"damaged"|"closed"),
 *   Reason, PeakNote (lưu ý giờ cao điểm), ExpiresAt (hạn tự mở), UpdatedAt.
 *   + GetStatusLabel(): Nhãn tiếng Việt tương ứng StatusType.
 *   + GetCombinedReason(): Ghép Reason và PeakNote ngăn cách bởi " • ".
 * - BlockedRoadMapPayload: Record truyền sang MapLibre.js (setBlockedRoads).
 * ============================================================================ */
namespace MapTesting.Models;

/// <summary>Trạng thái sự cố của một đoạn đường do Quản trị viên đánh dấu.</summary>
public class RoadStatusRecord
{
    public string RoadId { get; set; } = string.Empty;

    /// <summary>"maintenance" | "damaged" | "closed"</summary>
    public string StatusType { get; set; } = "maintenance";

    public string? Reason { get; set; }

    public string? PeakNote { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.Now;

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

public record BlockedRoadMapPayload(string RoadId, string StatusType, string StatusLabel, string? Reason);
