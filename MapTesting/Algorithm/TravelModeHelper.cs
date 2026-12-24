/* ============================================================================
 * [NOTE] Algorithm/TravelModeHelper.cs - Tiện ích dùng chung cho chế độ di chuyển & bãi xe
 * - Ánh xạ travelMode ("walk" | "motorbike" | "car") sang nhãn, icon, mô tả luật đi.
 * - Vận tốc ước lượng ETA: Đi bộ 4.5 km/h (1.25 m/s), Xe máy 18 km/h (5 m/s), Ô tô 22.8 km/h (6.33 m/s).
 * - FormatEstimatedTime() & FormatDistanceCompact(): Định dạng thời gian/khoảng cách gọn.
 * - GetParkingBadgeClass() & GetParkingStatusText(): Quy ước màu Bootstrap & nhãn trạng thái bãi đỗ.
 * ============================================================================ */
namespace MapTesting.Algorithm;

/// <summary>
/// Chuẩn hóa nhãn, biểu tượng, vận tốc ước lượng ETA và màu trạng thái bãi đỗ dùng chung toàn ứng dụng.
/// </summary>
public static class TravelModeHelper
{
    public static string GetLabel(string mode) => mode switch
    {
        "car" => "Ô tô",
        "motorbike" => "Xe máy",
        _ => "Đi bộ"
    };

    public static string GetIcon(string mode) => mode switch
    {
        "car" => "🚗",
        "motorbike" => "🏍",
        _ => "🚶"
    };

    public static string GetDescription(string mode) => mode switch
    {
        "car" => "Chỉ di chuyển trên đường ngoài, các trục chính và trục Bắc Sân điều lệnh.",
        "motorbike" => "Đi được đường trục chính và đường nội bộ khu Hành chính, khu E, Nam Nhà ăn.",
        _ => "Đi được tất cả tuyến đường, lối tắt qua sân chào cờ và hành lang giữa các tòa nhà."
    };

    /// <summary>Vận tốc trung bình trong khuôn viên (m/s), đồng bộ giữa ước lượng lộ trình và GPS live.</summary>
    public static double GetSpeedMetersPerSecond(string mode) => mode switch
    {
        "car" => 380.0 / 60.0,       // ~22.8 km/h
        "motorbike" => 300.0 / 60.0, // 18.0 km/h
        _ => 75.0 / 60.0             // 4.5 km/h
    };

    public static string FormatEstimatedTime(double meters, string mode)
    {
        var speedMps = GetSpeedMetersPerSecond(mode);
        var totalSeconds = (int)Math.Round(meters / speedMps);
        if (totalSeconds < 60)
            return $"~{Math.Max(10, totalSeconds)} giây";

        var mins = Math.Max(1, (int)Math.Round(totalSeconds / 60.0));
        return $"~{mins} phút";
    }

    public static string FormatDistanceCompact(double meters)
        => meters >= 1000 ? $"{meters / 1000.0:0.0} km" : $"{meters:0} m";

    public static string GetParkingBadgeClass(string status, bool includeTextColor = false) => (status, includeTextColor) switch
    {
        ("closed", true) => "bg-dark text-white",
        ("closed", false) => "bg-dark",
        ("unsupported", true) => "bg-secondary text-white",
        ("unsupported", false) => "bg-secondary",
        ("full", true) => "bg-danger text-white",
        ("full", false) => "bg-danger",
        ("nearly_full", _) => "bg-warning text-dark",
        (_, true) => "bg-success text-white",
        _ => "bg-success"
    };

    public static string GetParkingStatusText(string status) => status switch
    {
        "closed" => "Tạm đóng",
        "unsupported" => "Không nhận xe",
        "full" => "Hết chỗ",
        "nearly_full" => "Sắp đầy",
        _ => "Còn chỗ"
    };
}
