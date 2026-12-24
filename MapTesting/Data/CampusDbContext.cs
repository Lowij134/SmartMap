/* ============================================================================
 * [NOTE] Data/CampusDbContext.cs - EF Core DbContext cho cơ sở dữ liệu khuôn viên
 * - Quản lý 3 bảng SQL Server: Buildings, Departments, Rooms.
 * - Quan hệ 1-N (FeatureId FK) với DeleteBehavior.Cascade (xóa tòa -> xóa khoa & phòng).
 * - Unique Index trên (FeatureId, RoomCode) để chống trùng mã phòng trong cùng tòa nhà.
 * - LƯU Ý KỸ THUẬT: Entities.cs hiện có thêm 3 cột (BuildingInfo.Floors,
 *   BuildingDepartment.SubjectGroup, BuildingRoom.Position) chưa có trong Migration
 *   20261207073013_InitCampusBuildings.cs -> cần tạo thêm Migration mới nếu dùng SQL Server.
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
        }
    }
}
