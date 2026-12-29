/* ============================================================================
 * [NOTE] Models/Entities.cs - Các thực thể dữ liệu tòa nhà, khoa/đơn vị và phòng học
 * - Dùng chung cho CampusDbContext (SQLite) và CampusDirectory.
 * - BuildingInfo: Thông tin tòa nhà (FeatureId khớp GeoJSON id, Floors, Name, Code,
 *   Unit, ImageUrl, Description, UpdatedAt, danh sách Departments & Rooms).
 * - BuildingDepartment: Khoa/đơn vị trực thuộc (DepartmentName, SubjectGroup, OfficeLocation).
 * - BuildingRoom: Phòng học/làm việc theo tầng (FloorNumber, RoomCode, Position trên sơ đồ 2D,
 *   RoomName, RoomType, Capacity).
 * ============================================================================ */
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;


namespace MapTesting.Models
{
    public class BuildingInfo
    {
        [Key]
        [MaxLength(64)]
        public string FeatureId { get; set; } = string.Empty; // VD: "nha-e4", "nha-an"

        public int Floors { get; set; }

        [Required, MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(30)]
        public string? Code { get; set; }

        [MaxLength(50)]
        public string? Unit { get; set; } // Phân khu / Đơn vị (VD: B1VB2C1)

        [MaxLength(300)]
        public string ImageUrl { get; set; } = "/images/buildings/default.jpg";

        [MaxLength(1000)]
        public string? Description { get; set; }

        public DateTime UpdatedAt { get; set; } = DateTime.Now;

        // Navigation properties (1 tòa nhà -> nhiều khoa, nhiều phòng)
        public List<BuildingDepartment> Departments { get; set; } = new();
        public List<BuildingRoom> Rooms { get; set; } = new();
    }

    public class BuildingDepartment
    {
        [Key]
        public int Id { get; set; }

        [Required, MaxLength(64)]
        public string FeatureId { get; set; } = string.Empty;

        [Required, MaxLength(150)]
        public string DepartmentName { get; set; } = string.Empty;

        [MaxLength(150)]
        public string SubjectGroup { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? OfficeLocation { get; set; } // VD: "Tầng 2 - E4-201"

        [JsonIgnore]
        [ForeignKey(nameof(FeatureId))]
        public BuildingInfo? Building { get; set; }
    }

    public class BuildingRoom
    {
        [Key]
        public int Id { get; set; }

        [Required, MaxLength(64)]
        public string FeatureId { get; set; } = string.Empty;

        [Range(0, 30)]
        public int FloorNumber { get; set; } = 1; // 1 = Tầng 1, 2 = Tầng 2...

        [Required, MaxLength(30)]
        public string RoomCode { get; set; } = string.Empty; // VD: "E4-101"

        public int Position { get; set; }

        [Required, MaxLength(150)]
        public string RoomName { get; set; } = string.Empty; // VD: "Phòng thực hành CSDL"

        [Required, MaxLength(50)]
        public string RoomType { get; set; } = "Phòng học"; // Giảng đường, Phòng Lab, Văn phòng...

        public int? Capacity { get; set; } // Sức chứa (số chỗ ngồi)

        [JsonIgnore]
        [ForeignKey(nameof(FeatureId))]
        public BuildingInfo? Building { get; set; }
    }
}
