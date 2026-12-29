/* ============================================================================
 * [NOTE] Models/RoadSchedule.cs - Model lịch hẹn giờ chặn tuyến đường
 * - RoadScheduleRecurrence: Daily (hàng ngày), Weekly (theo các thứ trong tuần),
 *   Once (một lần theo ngày cụ thể).
 * - RoadBlockSchedule: Cấu hình 1 lịch hẹn chặn một hoặc nhiều đoạn đường theo
 *   khung giờ (hỗ trợ cả khung giờ trong ngày và qua đêm), lý do, trạng thái bật/tắt.
 *   + IsActiveAt(DateTime): Kiểm tra lịch có đang có hiệu lực tại thời điểm truyền vào.
 *   + GetActiveWindowEnd(DateTime): Thời điểm kết thúc đợt chặn đang hoạt động.
 *   + GetNextActivation(DateTime): Tính thời điểm kích hoạt tiếp theo.
 *   + GetScheduleSummary(): Chuỗi mô tả tiếng Việt ngắn gọn (VD: "Thứ 2 • 06:45 – 08:00").
 * ============================================================================ */
namespace MapTesting.Models;

public enum RoadScheduleRecurrence
{
    Daily,
    Weekly,
    Once
}

/// <summary>Lịch hẹn giờ tự động chặn một hoặc nhiều tuyến đường theo khung giờ định kỳ hoặc một lần.</summary>
public class RoadBlockSchedule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

    public string Name { get; set; } = string.Empty;

    /// <summary>Danh sách mã đoạn đường (edge Id) áp dụng theo lịch này.</summary>
    public List<string> RoadIds { get; set; } = new();

    /// <summary>"closed" | "maintenance" | "damaged"</summary>
    public string StatusType { get; set; } = "closed";

    public string? Reason { get; set; }

    public string? PeakNote { get; set; }

    public RoadScheduleRecurrence Recurrence { get; set; } = RoadScheduleRecurrence.Weekly;

    /// <summary>Các thứ áp dụng khi Recurrence == Weekly.</summary>
    public List<DayOfWeek> DaysOfWeek { get; set; } = new();

    /// <summary>Ngày áp dụng khi Recurrence == Once.</summary>
    public DateOnly? SpecificDate { get; set; }

    public TimeOnly StartTime { get; set; } = new(6, 45);

    public TimeOnly EndTime { get; set; } = new(8, 0);

    public bool IsEnabled { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    public bool IsOvernight => EndTime < StartTime;

    public bool IsValidTimeWindow => StartTime != EndTime;

    public string GetTimeRangeLabel()
        => IsOvernight
            ? $"{StartTime:HH:mm} – {EndTime:HH:mm} (+1 ngày)"
            : $"{StartTime:HH:mm} – {EndTime:HH:mm}";

    public string GetStatusLabel() => StatusType switch
    {
        "damaged" => "Đường hỏng",
        "maintenance" => "Đang sửa chữa",
        _ => "Tạm cấm đường"
    };

    /// <summary>Kiểm tra ngày <paramref name="date"/> có nằm trong quy tắc lặp của lịch không.</summary>
    public bool MatchesDate(DateOnly date) => Recurrence switch
    {
        RoadScheduleRecurrence.Daily => true,
        RoadScheduleRecurrence.Weekly => DaysOfWeek.Contains(date.DayOfWeek),
        RoadScheduleRecurrence.Once => SpecificDate.HasValue && SpecificDate.Value == date,
        _ => false
    };

    /// <summary>Kiểm tra lịch hẹn có đang có hiệu lực tại thời điểm cục bộ <paramref name="localNow"/> hay không.</summary>
    public bool IsActiveAt(DateTime localNow) => GetActiveWindowEnd(localNow).HasValue;

    /// <summary>
    /// Nếu lịch đang có hiệu lực tại <paramref name="localNow"/>, trả về thời điểm kết thúc đợt chặn hiện tại;
    /// ngược lại trả về null.
    /// </summary>
    public DateTime? GetActiveWindowEnd(DateTime localNow)
    {
        if (!IsEnabled || RoadIds.Count == 0 || !IsValidTimeWindow)
            return null;

        var today = DateOnly.FromDateTime(localNow);
        var nowTime = TimeOnly.FromDateTime(localNow);

        if (!IsOvernight)
        {
            if (MatchesDate(today) && nowTime >= StartTime && nowTime < EndTime)
                return today.ToDateTime(EndTime);
            return null;
        }

        // Khung giờ qua đêm (VD: 22:00 – 05:30)
        if (nowTime >= StartTime && MatchesDate(today))
            return today.AddDays(1).ToDateTime(EndTime);

        if (nowTime < EndTime && MatchesDate(today.AddDays(-1)))
            return today.ToDateTime(EndTime);

        return null;
    }

    /// <summary>Tìm thời điểm bắt đầu gần nhất trong tương lai (sau <paramref name="localNow"/>).</summary>
    public DateTime? GetNextActivation(DateTime localNow)
    {
        if (!IsEnabled || RoadIds.Count == 0 || !IsValidTimeWindow)
            return null;

        if (Recurrence == RoadScheduleRecurrence.Once)
        {
            if (!SpecificDate.HasValue) return null;
            var candidate = SpecificDate.Value.ToDateTime(StartTime);
            return candidate > localNow ? candidate : null;
        }

        var today = DateOnly.FromDateTime(localNow);
        for (int offset = 0; offset <= 14; offset++)
        {
            var date = today.AddDays(offset);
            if (!MatchesDate(date)) continue;
            var candidate = date.ToDateTime(StartTime);
            if (candidate > localNow)
                return candidate;
        }

        return null;
    }

    public bool IsPastOnceSchedule(DateTime localNow)
    {
        if (Recurrence != RoadScheduleRecurrence.Once || !SpecificDate.HasValue || !IsValidTimeWindow)
            return false;

        var endDate = IsOvernight ? SpecificDate.Value.AddDays(1) : SpecificDate.Value;
        var endDateTime = endDate.ToDateTime(EndTime);
        return localNow >= endDateTime;
    }

    public string GetScheduleSummary()
    {
        var timePart = GetTimeRangeLabel();
        return Recurrence switch
        {
            RoadScheduleRecurrence.Daily => $"Hàng ngày • {timePart}",
            RoadScheduleRecurrence.Once => SpecificDate.HasValue
                ? $"Ngày {SpecificDate.Value:dd/MM/yyyy} • {timePart}"
                : $"Một lần • {timePart}",
            RoadScheduleRecurrence.Weekly => $"{FormatDaysOfWeek(DaysOfWeek)} • {timePart}",
            _ => timePart
        };
    }

    public static string FormatDaysOfWeek(IEnumerable<DayOfWeek> days)
    {
        var ordered = NormalizeDays(days);
        if (ordered.Count == 0) return "Chưa chọn thứ";
        if (ordered.Count == 7) return "Mọi ngày trong tuần";

        var weekdays = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
        if (ordered.Count == 5 && weekdays.All(ordered.Contains))
            return "Thứ 2 – Thứ 6";

        if (ordered.Count == 2 && ordered.Contains(DayOfWeek.Saturday) && ordered.Contains(DayOfWeek.Sunday))
            return "Cuối tuần (T7, CN)";

        if (ordered.Count == 1)
            return GetDayLongName(ordered[0]);

        return string.Join(", ", ordered.Select(GetDayShortName));
    }

    public static List<DayOfWeek> NormalizeDays(IEnumerable<DayOfWeek> days)
    {
        // Sắp xếp theo thứ tự Thứ 2 -> Chủ nhật
        return days
            .Distinct()
            .OrderBy(d => d == DayOfWeek.Sunday ? 7 : (int)d)
            .ToList();
    }

    public static string GetDayShortName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "T2",
        DayOfWeek.Tuesday => "T3",
        DayOfWeek.Wednesday => "T4",
        DayOfWeek.Thursday => "T5",
        DayOfWeek.Friday => "T6",
        DayOfWeek.Saturday => "T7",
        DayOfWeek.Sunday => "CN",
        _ => ""
    };

    public static string GetDayLongName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Thứ 2",
        DayOfWeek.Tuesday => "Thứ 3",
        DayOfWeek.Wednesday => "Thứ 4",
        DayOfWeek.Thursday => "Thứ 5",
        DayOfWeek.Friday => "Thứ 6",
        DayOfWeek.Saturday => "Thứ 7",
        DayOfWeek.Sunday => "Chủ nhật",
        _ => ""
    };

    public RoadBlockSchedule Clone() => new()
    {
        Id = Id,
        Name = Name,
        RoadIds = RoadIds.ToList(),
        StatusType = StatusType,
        Reason = Reason,
        PeakNote = PeakNote,
        Recurrence = Recurrence,
        DaysOfWeek = DaysOfWeek.ToList(),
        SpecificDate = SpecificDate,
        StartTime = StartTime,
        EndTime = EndTime,
        IsEnabled = IsEnabled,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}
