/* ============================================================================
 * [NOTE] Services/CampusDirectory.cs - Kho lưu trữ SQLite danh bạ Tòa nhà & Giảng viên
 * - Lưu bền vững trong SQLite (CampusDbContext: Buildings, Departments, Rooms,
 *   AcademicUnits, Lecturers, AppMetadata).
 * - Lần khởi chạy đầu tiên nếu SQLite chưa khởi tạo: tự động import từ
 *   App_Data/directory.json (nếu có) hoặc seed từ lecturers.json + BuildingSeeds.
 * - Thread-safe bằng SemaphoreSlim(1,1).
 * - Optimistic Concurrency: Kiểm tra `Guid Version` lưu trong AppMetadata trước khi Save;
 *   báo lỗi nếu dữ liệu đã bị sửa ở tab/cửa sổ khác.
 * - Sự kiện realtime: Bắn `Changed` và gọi `map.NotifyBuildingsChanged()` để Test.razor
 *   tự động nạp lại tòa nhà, giảng viên và rebuild CampusSearchIndex.
 * ============================================================================ */
using System.Text.Json;
using MapTesting.Data;
using MapTesting.Models;
using Microsoft.EntityFrameworkCore;

namespace MapTesting.Services;

public record AcademicUnit(string DepartmentName, string SubjectGroup);
public class DirectoryData
{
    public Guid Version { get; set; }
    public List<AcademicUnit> Units { get; set; } = [];
    public List<BuildingInfo> Buildings { get; set; } = [];
    public List<Lecturer> People { get; set; } = [];
}

// One process per database. Callers receive independent edit copies.
public sealed class CampusDirectory(
    IWebHostEnvironment env,
    ICampusMapDataService map,
    IDbContextFactory<CampusDbContext> dbFactory)
{
    private const string DirectoryVersionKey = "DirectoryVersion";
    private const string DirectoryInitializedKey = "DirectoryInitialized";

    readonly SemaphoreSlim gate = new(1, 1);
    readonly string legacyFile = Path.Combine(env.ContentRootPath, "App_Data", "directory.json");
    DirectoryData? snapshotCache;
    byte[]? serializedCache;
    public event Action? Changed;

    async Task<DirectoryData> ReadCore()
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var isInitialized = await db.AppMetadata.AsNoTracking()
            .AnyAsync(m => m.Key == DirectoryInitializedKey);
        var hasExistingDbRows = isInitialized
            || await db.Buildings.AsNoTracking().AnyAsync()
            || await db.Lecturers.AsNoTracking().AnyAsync();

        DirectoryData data;
        bool shouldPersist = false;

        if (hasExistingDbRows)
        {
            var versionStr = await db.AppMetadata.AsNoTracking()
                .Where(m => m.Key == DirectoryVersionKey)
                .Select(m => m.Value)
                .FirstOrDefaultAsync();

            var buildings = await db.Buildings
                .Include(b => b.Departments)
                .Include(b => b.Rooms)
                .AsSplitQuery()
                .AsNoTracking()
                .ToListAsync();

            var units = await db.AcademicUnits
                .AsNoTracking()
                .Select(u => new AcademicUnit(u.DepartmentName, u.SubjectGroup))
                .ToListAsync();

            var people = await db.Lecturers
                .AsNoTracking()
                .OrderBy(l => l.Id)
                .Select(l => new Lecturer(
                    l.Name,
                    l.Faculty,
                    l.Department,
                    l.Subjects,
                    l.BuildingId,
                    l.Room,
                    l.Hours,
                    l.Email,
                    l.Phone,
                    l.Photo,
                    l.Sample,
                    l.JobTitle))
                .ToListAsync();

            data = new DirectoryData
            {
                Version = Guid.TryParse(versionStr, out var parsed) && parsed != Guid.Empty
                    ? parsed
                    : Guid.NewGuid(),
                Units = units,
                Buildings = buildings,
                People = people
            };

            if (!isInitialized)
                shouldPersist = true;
        }
        else
        {
            if (File.Exists(legacyFile))
            {
                data = JsonSerializer.Deserialize<DirectoryData>(await File.ReadAllTextAsync(legacyFile))
                    ?? throw new InvalidDataException();
            }
            else
            {
                data = new DirectoryData();
                var seedLecturersPath = Path.Combine(env.ContentRootPath, "lecturers.json");
                if (File.Exists(seedLecturersPath))
                {
                    data.People = JsonSerializer.Deserialize<List<Lecturer>>(
                        await File.ReadAllTextAsync(seedLecturersPath)) ?? [];
                }
            }

            if (data.Version == Guid.Empty)
                data.Version = Guid.NewGuid();

            shouldPersist = true;
        }

        var source = await map.GetMapDataAsync();
        var ids = source.Locations
            .Where(x => x.Category == "building" || PlaceDetails.Simple(x.Id))
            .Select(x => x.Id)
            .ToHashSet();

        foreach (var seed in source.BuildingSeeds.Where(x => ids.Contains(x.FeatureId)))
        {
            if (data.Buildings.Any(b => b.FeatureId == seed.FeatureId)) continue;
            var b = new BuildingInfo
            {
                FeatureId = seed.FeatureId,
                Name = seed.Name,
                Code = seed.Code,
                Description = seed.Description,
                Unit = seed.Unit,
                ImageUrl = ""
            };
            if (b.FeatureId == "nha-hieu-bo") b.ImageUrl = "/images/buildings/nha-hieu-bo-1796629379.jpg";
            foreach (var teacher in data.People.Where(t => t.BuildingId == b.FeatureId))
            {
                var parts = teacher.Room.Split(" · Tầng ");
                if (parts.Length != 2 || !int.TryParse(parts[1], out var floor)) continue;
                var code = parts[0].Replace("Phòng ", "");
                if (!b.Rooms.Any(r => r.RoomCode == code))
                    b.Rooms.Add(new()
                    {
                        FeatureId = b.FeatureId,
                        RoomCode = code,
                        FloorNumber = floor,
                        RoomName = RoomRules.TypeFor(b.FeatureId) ?? "Phòng làm việc",
                        RoomType = RoomRules.TypeFor(b.FeatureId) ?? "Văn phòng"
                    });
                if (!b.Departments.Any(d => d.DepartmentName == teacher.Faculty && d.SubjectGroup == teacher.Department))
                    b.Departments.Add(new()
                    {
                        FeatureId = b.FeatureId,
                        DepartmentName = teacher.Faculty,
                        SubjectGroup = teacher.Department
                    });
            }
            data.Buildings.Add(b);
            shouldPersist = true;
        }

        var monument = data.Buildings.Find(b => b.FeatureId == "tuong-dai-bac");
        if (monument != null)
        {
            if (monument.Name == "Tượng đài Bác") monument.Name = "Tượng đài Bác Hồ";
            if (monument.Description == "Khuôn viên Tượng đài Bác") monument.Description = "Khuôn viên Tượng đài Bác Hồ";
        }

        // Preserve V7 teaching assignments independently from building affiliations.
        foreach (var b in data.Buildings)
        {
            if (PlaceDetails.Simple(b.FeatureId) && (string.IsNullOrWhiteSpace(b.ImageUrl) || b.ImageUrl == "/images/buildings/default.jpg"))
                b.ImageUrl = PlaceDetails.Image(b.FeatureId);
            foreach (var d in b.Departments)
                data.Units.Add(new(d.DepartmentName, d.SubjectGroup ?? ""));
            b.Departments = b.Departments.DistinctBy(d => d.DepartmentName, StringComparer.OrdinalIgnoreCase).ToList();
        }
        data.Units.AddRange(data.People.Select(t => new AcademicUnit(t.Faculty, t.Department ?? "")));
        data.Units = data.Units.Where(u => !string.IsNullOrWhiteSpace(u.DepartmentName)).Distinct().ToList();
        data.Buildings = data.Buildings.OrderBy(b => b.Name).ToList();

        if (shouldPersist)
        {
            await PersistToSqliteAsync(db, data);
        }

        return data;
    }

    static async Task PersistToSqliteAsync(CampusDbContext db, DirectoryData data)
    {
        await using var tx = await db.Database.BeginTransactionAsync();

        await db.Rooms.ExecuteDeleteAsync();
        await db.Departments.ExecuteDeleteAsync();
        await db.Buildings.ExecuteDeleteAsync();
        await db.AcademicUnits.ExecuteDeleteAsync();
        await db.Lecturers.ExecuteDeleteAsync();

        var buildingEntities = data.Buildings
            .DistinctBy(b => b.FeatureId, StringComparer.OrdinalIgnoreCase)
            .Select(b => new BuildingInfo
            {
                FeatureId = b.FeatureId,
                Floors = b.Floors,
                Name = b.Name,
                Code = b.Code,
                Unit = b.Unit,
                ImageUrl = b.ImageUrl ?? string.Empty,
                Description = b.Description,
                UpdatedAt = b.UpdatedAt == default ? DateTime.Now : b.UpdatedAt,
                Departments = b.Departments
                    .Where(d => !string.IsNullOrWhiteSpace(d.DepartmentName))
                    .DistinctBy(d => d.DepartmentName, StringComparer.OrdinalIgnoreCase)
                    .Select(d => new BuildingDepartment
                    {
                        FeatureId = b.FeatureId,
                        DepartmentName = d.DepartmentName.Trim(),
                        SubjectGroup = d.SubjectGroup ?? string.Empty,
                        OfficeLocation = d.OfficeLocation
                    })
                    .ToList(),
                Rooms = b.Rooms
                    .Where(r => !string.IsNullOrWhiteSpace(r.RoomCode))
                    .DistinctBy(r => r.RoomCode.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(r => new BuildingRoom
                    {
                        FeatureId = b.FeatureId,
                        FloorNumber = r.FloorNumber,
                        RoomCode = r.RoomCode.Trim(),
                        Position = r.Position,
                        RoomName = string.IsNullOrWhiteSpace(r.RoomName) ? r.RoomCode.Trim() : r.RoomName,
                        RoomType = string.IsNullOrWhiteSpace(r.RoomType) ? "Phòng học" : r.RoomType,
                        Capacity = r.Capacity
                    })
                    .ToList()
            })
            .ToList();

        var unitEntities = data.Units
            .Where(u => !string.IsNullOrWhiteSpace(u.DepartmentName))
            .Distinct()
            .Select(u => new AcademicUnitEntity
            {
                DepartmentName = u.DepartmentName.Trim(),
                SubjectGroup = u.SubjectGroup ?? string.Empty
            })
            .ToList();

        var lecturerEntities = data.People
            .Select(l => new LecturerEntity
            {
                Name = l.Name,
                Faculty = l.Faculty,
                Department = l.Department ?? string.Empty,
                Subjects = l.Subjects ?? string.Empty,
                BuildingId = l.BuildingId ?? string.Empty,
                Room = l.Room ?? string.Empty,
                Hours = l.Hours ?? string.Empty,
                Email = l.Email ?? string.Empty,
                Phone = l.Phone,
                Photo = l.Photo ?? string.Empty,
                Sample = l.Sample,
                JobTitle = string.IsNullOrWhiteSpace(l.JobTitle) ? "Giảng viên" : l.JobTitle
            })
            .ToList();

        db.Buildings.AddRange(buildingEntities);
        db.AcademicUnits.AddRange(unitEntities);
        db.Lecturers.AddRange(lecturerEntities);

        var now = DateTimeOffset.Now;
        await UpsertMetadataAsync(db, DirectoryVersionKey, data.Version.ToString("D"), now);
        await UpsertMetadataAsync(db, DirectoryInitializedKey, "true", now);

        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    static async Task UpsertMetadataAsync(CampusDbContext db, string key, string value, DateTimeOffset now)
    {
        var existing = await db.AppMetadata.FindAsync(key);
        if (existing is null)
        {
            db.AppMetadata.Add(new AppMetadataEntity { Key = key, Value = value, UpdatedAt = now });
        }
        else
        {
            existing.Value = value;
            existing.UpdatedAt = now;
        }
    }

    async Task<DirectoryData> EnsureCacheLocked()
    {
        if (snapshotCache is not null && serializedCache is not null)
            return snapshotCache;

        var loaded = await ReadCore();
        snapshotCache = loaded;
        serializedCache = JsonSerializer.SerializeToUtf8Bytes(loaded);
        return loaded;
    }

    // Trả về bản chỉ đọc đã cache trong RAM (không đọc lại DB / không deserialize lại)
    public async Task<DirectoryData> ReadSnapshotAsync()
    {
        var cached = snapshotCache;
        if (cached is not null)
            return cached;

        await gate.WaitAsync();
        try { return await EnsureCacheLocked(); }
        finally { gate.Release(); }
    }

    // Trả về bản sao độc lập cho màn hình chỉnh sửa (Admin), vẫn tránh đọc lại DB
    public async Task<DirectoryData> Read()
    {
        await gate.WaitAsync();
        try
        {
            await EnsureCacheLocked();
            return JsonSerializer.Deserialize<DirectoryData>(serializedCache!)
                ?? throw new InvalidDataException();
        }
        finally { gate.Release(); }
    }

    public async Task Save(DirectoryData data)
    {
        await gate.WaitAsync();
        try
        {
            var current = await EnsureCacheLocked();
            if (current.Version != data.Version)
                throw new InvalidOperationException("Dữ liệu đã thay đổi ở cửa sổ khác. Hãy tải lại trang.");

            var next = new DirectoryData
            {
                Version = Guid.NewGuid(),
                Units = data.Units,
                Buildings = data.Buildings,
                People = data.People
            };

            await using var db = await dbFactory.CreateDbContextAsync();
            await PersistToSqliteAsync(db, next);

            data.Version = next.Version;
            snapshotCache = null;
            serializedCache = null;
        }
        finally { gate.Release(); }

        Changed?.Invoke();
        map.NotifyBuildingsChanged();
    }
}
