/* ============================================================================
 * [NOTE] Models/StorageEntities.cs - Các thực thể EF Core lưu trạng thái vận hành trong SQLite
 * - AcademicUnitEntity : Danh mục Khoa / Bộ môn dùng chung cho CampusDirectory.
 * - LecturerEntity     : Hồ sơ Giảng viên (chuyển từ directory.json / lecturers.json).
 * - RoadScheduleEntity : Lịch hẹn giờ chặn tuyến đường (chuyển từ road-schedules.json).
 * - RoadTtlLeaseEntity : Thời hạn (TTL) chặn đường thủ công (chuyển từ road-ttl-leases.json).
 * - RushHourNoticeEntity: Thông báo giờ cao điểm toàn khuôn viên (chuyển từ rush-hour-notice.json).
 * - AppMetadataEntity  : Bảng key-value lưu phiên bản concurrency & cờ khởi tạo dữ liệu.
 * ============================================================================ */
using System.ComponentModel.DataAnnotations;
using MapTesting.Services;

namespace MapTesting.Models;

public class AcademicUnitEntity
{
    [Key]
    public int Id { get; set; }

    [Required, MaxLength(150)]
    public string DepartmentName { get; set; } = string.Empty;

    [MaxLength(150)]
    public string SubjectGroup { get; set; } = string.Empty;
}

public class LecturerEntity
{
    [Key]
    public int Id { get; set; }

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string Faculty { get; set; } = string.Empty;

    [MaxLength(150)]
    public string Department { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Subjects { get; set; } = string.Empty;

    [Required, MaxLength(64)]
    public string BuildingId { get; set; } = string.Empty;

    [MaxLength(100)]
    public string Room { get; set; } = string.Empty;

    [MaxLength(200)]
    public string Hours { get; set; } = string.Empty;

    [MaxLength(150)]
    public string Email { get; set; } = string.Empty;

    [MaxLength(50)]
    public string? Phone { get; set; }

    [MaxLength(300)]
    public string Photo { get; set; } = string.Empty;

    public bool Sample { get; set; } = true;

    [MaxLength(100)]
    public string JobTitle { get; set; } = "Giảng viên";
}

public class RoadScheduleEntity
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Danh sách RoadId lưu dạng JSON array.</summary>
    public string RoadIdsJson { get; set; } = "[]";

    [Required, MaxLength(30)]
    public string StatusType { get; set; } = "closed";

    [MaxLength(500)]
    public string? Reason { get; set; }

    [MaxLength(300)]
    public string? PeakNote { get; set; }

    public RoadScheduleRecurrence Recurrence { get; set; } = RoadScheduleRecurrence.Weekly;

    /// <summary>Danh sách DayOfWeek lưu dạng JSON array.</summary>
    public string DaysOfWeekJson { get; set; } = "[]";

    public DateOnly? SpecificDate { get; set; }

    public TimeOnly StartTime { get; set; } = new(6, 45);

    public TimeOnly EndTime { get; set; } = new(8, 0);

    public bool IsEnabled { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}

public class RoadTtlLeaseEntity
{
    [Key]
    [MaxLength(64)]
    public string RoadId { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string RoadName { get; set; } = string.Empty;

    [Required, MaxLength(60)]
    public string StatusLabel { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Reason { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    public DateTimeOffset? ExpiresAt { get; set; }

    public OpsTtlPreset Preset { get; set; } = OpsTtlPreset.Hours2;
}

public class RushHourNoticeEntity
{
    [Key]
    public int Id { get; set; } = 1;

    [Required, MaxLength(120)]
    public string WindowLabel { get; set; } = string.Empty;

    [Required, MaxLength(1000)]
    public string Notice { get; set; } = string.Empty;

    public DateTimeOffset ActivatedAt { get; set; } = DateTimeOffset.Now;

    public DateTimeOffset? ExpiresAt { get; set; }
}

public class AppMetadataEntity
{
    [Key]
    [MaxLength(100)]
    public string Key { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}
