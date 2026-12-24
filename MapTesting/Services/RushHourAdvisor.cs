/* ============================================================================
 * [NOTE] Services/RushHourAdvisor.cs - Bộ cố vấn phát hiện khung giờ cao điểm học viện
 * - Định nghĩa 3 khung giờ mặc định (DefaultWindows):
 *   + Sáng (06:45 - 07:30): Vào ca / Đầu giờ sáng.
 *   + Trưa (11:30 - 12:15): Chuyển ca trưa.
 *   + Chiều (16:45 - 17:30): Tan tầm / Cuối giờ.
 * - DetectCurrentWindow(): Trả về khung giờ đang diễn ra (hoặc null).
 * - GetNextOrActiveWindow(): Phục vụ chế độ "Mô phỏng (Demo)" trong RushHourSuggestionBanner.
 * ============================================================================ */
namespace MapTesting.Services;

public sealed record RushHourWindow(
    string Code,
    string Label,
    TimeOnly Start,
    TimeOnly End,
    string SuggestedNotice);

public static class RushHourAdvisor
{
    public static readonly IReadOnlyList<RushHourWindow> DefaultWindows =
    [
        new(
            "morning",
            "Vào ca / Đầu giờ sáng",
            new TimeOnly(6, 45),
            new TimeOnly(7, 30),
            "Giờ cao điểm vào ca: ưu tiên làn đi thẳng, giảm tốc độ tại các nút giao và cổng học viện."),
        new(
            "noon",
            "Chuyển ca trưa",
            new TimeOnly(11, 30),
            new TimeOnly(12, 15),
            "Giờ cao điểm trưa: đông học viên di chuyển tới giảng đường/nhà ăn, hạn chế quay đầu."),
        new(
            "evening",
            "Tan tầm / Cuối giờ",
            new TimeOnly(16, 45),
            new TimeOnly(17, 30),
            "Giờ cao điểm tan tầm: nhường đường cho xe trực ban và phân luồng theo hướng dẫn.")
    ];

    public static RushHourWindow? DetectCurrentWindow(TimeOnly? currentTime = null)
    {
        var now = currentTime ?? TimeOnly.FromDateTime(DateTime.Now);
        foreach (var w in DefaultWindows)
        {
            if (now >= w.Start && now <= w.End)
                return w;
        }
        return null;
    }

    public static RushHourWindow GetNextOrActiveWindow(TimeOnly? currentTime = null)
    {
        var now = currentTime ?? TimeOnly.FromDateTime(DateTime.Now);
        return DetectCurrentWindow(now)
            ?? DefaultWindows.FirstOrDefault(w => now < w.Start)
            ?? DefaultWindows[0];
    }
}