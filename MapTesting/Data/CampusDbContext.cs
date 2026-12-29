/* ============================================================================
 * [NOTE] Data/CampusDbContext.cs - EF Core DbContext cho cơ sở dữ liệu khuôn viên (SQLite)
 * - Quản lý toàn bộ dữ liệu động của ứng dụng trong App_Data/SmartCampusMap.db:
 *   + Buildings, Departments, Rooms : Danh bạ tòa nhà, khoa/đơn vị, phòng học (Cascade).
 *   + AcademicUnits, Lecturers      : Danh mục đơn vị học thuật & hồ sơ giảng viên.
 *   + ParkingLots                   : Trạng thái & sức chứa bãi đỗ xe.
 *   + RoadStatuses                  : Trạng thái đoạn đường bị chặn/hỏng/sửa chữa.
 *   + RoadSchedules                 : Lịch hẹn giờ chặn tuyến đường tự động.
 *   + RoadTtlLeases, RushHourNotices: Thời hạn (TTL) chặn đường & thông báo giờ cao điểm.
 *   + AppMetadata                   : Concurrency token & cờ đồng bộ khởi tạo ban đầu.
 * ============================================================================ */
using MapTesting.Models;
using Microsoft.EntityFrameworkCore;

namespace MapTesting.Data
{
    public class CampusDbContext : DbContext
    {
        public CampusDbContext(DbContextOptions<CampusDbContext> options) : base(options) { }

        public DbSet<BuildingInfo> Buildings => Set<BuildingInfo>();
        public DbSet<BuildingDepartment> Departments => Set<BuildingDepartment>();
        public DbSet<BuildingRoom> Rooms => Set<BuildingRoom>();
        public DbSet<AcademicUnitEntity> AcademicUnits => Set<AcademicUnitEntity>();
        public DbSet<LecturerEntity> Lecturers => Set<LecturerEntity>();
        public DbSet<ParkingLotState> ParkingLots => Set<ParkingLotState>();
        public DbSet<RoadStatusRecord> RoadStatuses => Set<RoadStatusRecord>();
        public DbSet<RoadScheduleEntity> RoadSchedules => Set<RoadScheduleEntity>();
        public DbSet<RoadTtlLeaseEntity> RoadTtlLeases => Set<RoadTtlLeaseEntity>();
        public DbSet<RushHourNoticeEntity> RushHourNotices => Set<RushHourNoticeEntity>();
        public DbSet<AppMetadataEntity> AppMetadata => Set<AppMetadataEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Xóa tòa nhà -> tự xóa các khoa & phòng trực thuộc (Cascade)
            modelBuilder.Entity<BuildingDepartment>()
                .HasOne(d => d.Building)
                .WithMany(b => b.Departments)
                .HasForeignKey(d => d.FeatureId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<BuildingRoom>()
                .HasOne(r => r.Building)
                .WithMany(b => b.Rooms)
                .HasForeignKey(r => r.FeatureId)
                .OnDelete(DeleteBehavior.Cascade);

            // Chống trùng mã phòng trong cùng một tòa nhà
            modelBuilder.Entity<BuildingRoom>()
                .HasIndex(r => new { r.FeatureId, r.RoomCode })
                .IsUnique();

            // Bãi đỗ xe
            modelBuilder.Entity<ParkingLotState>(entity =>
            {
                entity.HasKey(p => p.LotId);
                entity.Property(p => p.LotId).HasMaxLength(64);
                entity.Property(p => p.Name).HasMaxLength(150);
                entity.Property(p => p.Code).HasMaxLength(30);
                entity.Property(p => p.AllowedTarget).HasMaxLength(100);
                entity.Property(p => p.Note).HasMaxLength(500);
            });

            // Trạng thái đoạn đường chặn/hỏng/sửa (bỏ qua các thuộc tính runtime từ lịch hẹn)
            modelBuilder.Entity<RoadStatusRecord>(entity =>
            {
                entity.HasKey(r => r.RoadId);
                entity.Property(r => r.RoadId).HasMaxLength(64);
                entity.Property(r => r.StatusType).HasMaxLength(30);
                entity.Property(r => r.Reason).HasMaxLength(500);
                entity.Property(r => r.PeakNote).HasMaxLength(300);
                entity.Ignore(r => r.IsScheduled);
                entity.Ignore(r => r.ScheduleId);
                entity.Ignore(r => r.ScheduleName);
                entity.Ignore(r => r.ScheduleWindowLabel);
            });

            // Lưu enum Recurrence dạng chuỗi dễ đọc trong SQLite
            modelBuilder.Entity<RoadScheduleEntity>()
                .Property(s => s.Recurrence)
                .HasConversion<string>()
                .HasMaxLength(20);

            // Lưu enum Preset dạng chuỗi dễ đọc trong SQLite
            modelBuilder.Entity<RoadTtlLeaseEntity>()
                .Property(l => l.Preset)
                .HasConversion<string>()
                .HasMaxLength(20);
        }
    }
}
