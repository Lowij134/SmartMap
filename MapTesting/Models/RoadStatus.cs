namespace MapTesting.Models;

/// <summary>Trạng thái sự cố của một đoạn đường do Quản trị viên đánh dấu.</summary>
public class RoadStatusRecord
{
    public string RoadId { get; set; } = string.Empty;

    /// <summary>"maintenance" | "damaged" | "closed"</summary>
    public string StatusType { get; set; } = "maintenance";

    public string? Reason { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public string GetStatusLabel() => StatusType switch
    {
        "damaged" => "Đường hỏng",
        "closed" => "Tạm cấm đường",
        _ => "Đang sửa chữa"
    };

    public RoadStatusRecord Clone() => (RoadStatusRecord)MemberwiseClone();
}

public record BlockedRoadMapPayload(string RoadId, string StatusType, string StatusLabel, string? Reason);
