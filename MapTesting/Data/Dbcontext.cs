using MapTesting.Models;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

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
