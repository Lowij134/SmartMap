using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;


namespace MapTesting.Models
{
    public class BuildingInfo
    {
        [Key]
        [MaxLength(64)]
        public string FeatureId { get; set; } = string.Empty; // VD: "nha-e4", "nha-an"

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

        [MaxLength(100)]
        public string? OfficeLocation { get; set; } // VD: "Tầng 2 - E4-201"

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

        [Required, MaxLength(150)]
        public string RoomName { get; set; } = string.Empty; // VD: "Phòng thực hành CSDL"

        [Required, MaxLength(50)]
        public string RoomType { get; set; } = "Phòng học"; // Giảng đường, Phòng Lab, Văn phòng...

        public int? Capacity { get; set; } // Sức chứa (số chỗ ngồi)

        [ForeignKey(nameof(FeatureId))]
        public BuildingInfo? Building { get; set; }
    }
}
