/* ============================================================================
 * [NOTE] Models/ParkingModels.cs - Toàn bộ model & DTO cho nghiệp vụ Bãi đỗ xe thông minh
 * - ParkingLotState: Trạng thái 1 bãi đỗ (LotId khớp GeoJSON, đối tượng phục vụ,
 *   sức chứa/đang gửi xe máy & ô tô, IsClosed, Note).
 *   + Thuộc tính tính toán ([JsonIgnore]): SupportsMotorbike/Car, MotorbikeAvailable/CarAvailable.
 *   + GetStatusLevel(mode): Trả về "closed" | "unsupported" | "full" | "nearly_full" (>=80%) | "open".
 *   + IsAllowedForTarget(): Lọc theo đối tượng ("all" | "student" | "staff").
 * - ParkingEventLog: Bản ghi nhật ký xe vào/ra lưu trong Queue FIFO.
 * - ParkingRecommendation: Kết quả gợi ý bãi đỗ (chặng lái xe + chặng đi bộ + TotalScore).
 * - ExcludedParkingLot: Bãi bị loại kèm mã lý do (closed/target/unsupported/full/unreachable).
 * - ParkingAlgorithmDebugInfo / ParkingHeapCandidateDebug: Thông số telemetry hiệu năng.
 * - ParkingSearchResult: Kết quả tổng hợp trả về UI (Recommendations + ExcludedLots + DebugInfo).
 * - ParkingMapPayload: Payload gửi sang JS MapLibre.js để vẽ badge trạng thái bãi xe.
 * ============================================================================ */
using System.Text.Json.Serialization;
using MapTesting.Algorithm;

namespace MapTesting.Models;

public class ParkingLotState
{
    public string LotId { get; set; } = string.Empty;      // Khớp FeatureId trong JSON (VD: "bai-de-xe-can-bo")
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string AllowedTarget { get; set; } = "Tất cả";  // "Cán bộ" | "Học viên" | "Tất cả"

    public bool AllowMotorbike { get; set; } = true;
    public int MotorbikeCapacity { get; set; } = 60;
    public int MotorbikeOccupied { get; set; } = 25;

    public bool AllowCar { get; set; } = true;
    public int CarCapacity { get; set; } = 15;
    public int CarOccupied { get; set; } = 6;

    public bool IsClosed { get; set; }
    public string? Note { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    [JsonIgnore]
    public bool SupportsMotorbike => AllowMotorbike && MotorbikeCapacity > 0;

    [JsonIgnore]
    public bool SupportsCar => AllowCar && CarCapacity > 0;

    [JsonIgnore]
    public int MotorbikeAvailable => (IsClosed || !SupportsMotorbike) ? 0 : Math.Max(0, MotorbikeCapacity - MotorbikeOccupied);

    [JsonIgnore]
    public int CarAvailable => (IsClosed || !SupportsCar) ? 0 : Math.Max(0, CarCapacity - CarOccupied);

    public bool SupportsMode(string travelMode) => travelMode switch
    {
        "car" => SupportsCar,
        "motorbike" => SupportsMotorbike,
        _ => SupportsMotorbike || SupportsCar
    };

    public bool IsAllowedForTarget(string? targetGroup)
    {
        if (string.IsNullOrWhiteSpace(targetGroup) || string.Equals(targetGroup, "all", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.IsNullOrWhiteSpace(AllowedTarget) || AllowedTarget.Contains("Tất cả", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(targetGroup, "student", StringComparison.OrdinalIgnoreCase))
            return AllowedTarget.Contains("Học viên", StringComparison.OrdinalIgnoreCase)
                || AllowedTarget.Contains("Khách", StringComparison.OrdinalIgnoreCase);

        if (string.Equals(targetGroup, "staff", StringComparison.OrdinalIgnoreCase))
            return AllowedTarget.Contains("Cán bộ", StringComparison.OrdinalIgnoreCase)
                || AllowedTarget.Contains("Giảng viên", StringComparison.OrdinalIgnoreCase);

        return true;
    }

    public int GetAvailableForMode(string travelMode) => travelMode switch
    {
        "car" => CarAvailable,
        "motorbike" => MotorbikeAvailable,
        _ => MotorbikeAvailable + CarAvailable
    };

    public int GetCapacityForMode(string travelMode) => travelMode switch
    {
        "car" => SupportsCar ? CarCapacity : 0,
        "motorbike" => SupportsMotorbike ? MotorbikeCapacity : 0,
        _ => (SupportsMotorbike ? MotorbikeCapacity : 0) + (SupportsCar ? CarCapacity : 0)
    };

    public int GetOccupiedForMode(string travelMode) => travelMode switch
    {
        "car" => SupportsCar ? Math.Min(CarOccupied, CarCapacity) : 0,
        "motorbike" => SupportsMotorbike ? Math.Min(MotorbikeOccupied, MotorbikeCapacity) : 0,
        _ => (SupportsMotorbike ? Math.Min(MotorbikeOccupied, MotorbikeCapacity) : 0)
             + (SupportsCar ? Math.Min(CarOccupied, CarCapacity) : 0)
    };

    /// <summary>"open" | "nearly_full" | "full" | "unsupported" | "closed"</summary>
    public string GetStatusLevel(string travelMode = "all")
    {
        if (IsClosed) return "closed";
        if (!SupportsMode(travelMode)) return "unsupported";
        int cap = GetCapacityForMode(travelMode);
        int avail = GetAvailableForMode(travelMode);
        if (cap <= 0) return "unsupported";
        if (avail == 0) return "full";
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
    string DriveTimeText,
    List<string> DriveRoadNames,
    bool IsDetour,
    double DetourExtraMeters,
    double WalkDistanceMeters,
    string? WalkTimeText,
    double TotalScore,
    List<double[]> DriveCoords,
    List<double[]> WalkCoords);

public record ExcludedParkingLot(
    ParkingLotState Lot,
    string ReasonCode,
    string ReasonText);

public record ParkingHeapCandidateDebug(
    string LotName,
    string StatusLevel,
    double DriveMeters,
    double WalkMeters,
    double OccupancyPenalty,
    double TotalScore);

public record ParkingAlgorithmDebugInfo(
    double TotalElapsedMs,
    int DijkstraCallCount,
    DijkstraRunMetrics? DriveMetrics,
    DijkstraRunMetrics? WalkMetrics,
    List<ParkingHeapCandidateDebug> RankedScores);

public record ParkingSearchResult(
    List<ParkingRecommendation> Recommendations,
    List<ExcludedParkingLot> ExcludedLots,
    ParkingAlgorithmDebugInfo? DebugInfo = null);

public record ParkingMapPayload(
    string LotId,
    string BadgeText,
    string StatusLevel,
    string DetailText,
    bool IsSelected = false);