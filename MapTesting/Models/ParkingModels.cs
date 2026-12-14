using MapTesting.Algorithm;

namespace MapTesting.Models;

public class ParkingLotState
{
    public string LotId { get; set; } = string.Empty;      // Khớp FeatureId trong JSON (VD: "bai-de-xe-can-bo")
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string AllowedTarget { get; set; } = "Tất cả";  // "Cán bộ" | "Học viên" | "Tất cả"

    public int MotorbikeCapacity { get; set; } = 60;
    public int MotorbikeOccupied { get; set; } = 25;

    public int CarCapacity { get; set; } = 15;
    public int CarOccupied { get; set; } = 6;

    public bool IsClosed { get; set; }
    public string? Note { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public int MotorbikeAvailable => IsClosed ? 0 : Math.Max(0, MotorbikeCapacity - MotorbikeOccupied);
    public int CarAvailable => IsClosed ? 0 : Math.Max(0, CarCapacity - CarOccupied);

    public int GetAvailableForMode(string travelMode) => travelMode switch
    {
        "car" => CarAvailable,
        "motorbike" => MotorbikeAvailable,
        _ => MotorbikeAvailable + CarAvailable
    };

    public int GetCapacityForMode(string travelMode) => travelMode switch
    {
        "car" => CarCapacity,
        "motorbike" => MotorbikeCapacity,
        _ => MotorbikeCapacity + CarCapacity
    };

    /// <summary>"open" | "nearly_full" | "full" | "closed"</summary>
    public string GetStatusLevel(string travelMode = "all")
    {
        if (IsClosed) return "closed";
        int cap = GetCapacityForMode(travelMode);
        int avail = GetAvailableForMode(travelMode);
        if (cap <= 0 || avail == 0) return "full";
        double ratio = (double)(cap - avail) / cap;
        return ratio >= 0.8 ? "nearly_full" : "open";
    }

    public ParkingLotState Clone() => (ParkingLotState)MemberwiseClone();
}

public record ParkingEventLog(DateTime Timestamp, string LotName, string ActionText, string VehicleLabel);

public record ParkingRecommendation(
    ParkingLotState Lot,
    LocationItem LotLocation,
    double DriveDistanceMeters,
    double WalkDistanceMeters,
    double TotalScore,
    List<double[]> DriveCoords,
    List<double[]> WalkCoords);

public record ParkingMapPayload(
    string LotId,
    string BadgeText,
    string StatusLevel,
    string DetailText);