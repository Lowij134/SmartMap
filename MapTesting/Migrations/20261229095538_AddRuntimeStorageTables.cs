using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MapTesting.Migrations
{
    /// <inheritdoc />
    public partial class AddRuntimeStorageTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AcademicUnits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DepartmentName = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    SubjectGroup = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcademicUnits", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppMetadata",
                columns: table => new
                {
                    Key = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Value = table.Column<string>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppMetadata", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "Lecturers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Faculty = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Department = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Subjects = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    BuildingId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Room = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Hours = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Phone = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Photo = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Sample = table.Column<bool>(type: "INTEGER", nullable: false),
                    JobTitle = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Lecturers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ParkingLots",
                columns: table => new
                {
                    LotId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Code = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    AllowedTarget = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    AllowMotorbike = table.Column<bool>(type: "INTEGER", nullable: false),
                    MotorbikeCapacity = table.Column<int>(type: "INTEGER", nullable: false),
                    MotorbikeOccupied = table.Column<int>(type: "INTEGER", nullable: false),
                    AllowCar = table.Column<bool>(type: "INTEGER", nullable: false),
                    CarCapacity = table.Column<int>(type: "INTEGER", nullable: false),
                    CarOccupied = table.Column<int>(type: "INTEGER", nullable: false),
                    IsClosed = table.Column<bool>(type: "INTEGER", nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ParkingLots", x => x.LotId);
                });

            migrationBuilder.CreateTable(
                name: "RoadSchedules",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    RoadIdsJson = table.Column<string>(type: "TEXT", nullable: false),
                    StatusType = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    PeakNote = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    Recurrence = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    DaysOfWeekJson = table.Column<string>(type: "TEXT", nullable: false),
                    SpecificDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    StartTime = table.Column<TimeOnly>(type: "TEXT", nullable: false),
                    EndTime = table.Column<TimeOnly>(type: "TEXT", nullable: false),
                    IsEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoadSchedules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RoadStatuses",
                columns: table => new
                {
                    RoadId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    StatusType = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    PeakNote = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoadStatuses", x => x.RoadId);
                });

            migrationBuilder.CreateTable(
                name: "RoadTtlLeases",
                columns: table => new
                {
                    RoadId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    RoadName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    StatusLabel = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Preset = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoadTtlLeases", x => x.RoadId);
                });

            migrationBuilder.CreateTable(
                name: "RushHourNotices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WindowLabel = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Notice = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    ActivatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RushHourNotices", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AcademicUnits");

            migrationBuilder.DropTable(
                name: "AppMetadata");

            migrationBuilder.DropTable(
                name: "Lecturers");

            migrationBuilder.DropTable(
                name: "ParkingLots");

            migrationBuilder.DropTable(
                name: "RoadSchedules");

            migrationBuilder.DropTable(
                name: "RoadStatuses");

            migrationBuilder.DropTable(
                name: "RoadTtlLeases");

            migrationBuilder.DropTable(
                name: "RushHourNotices");
        }
    }
}
