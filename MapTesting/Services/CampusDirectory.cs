/* ============================================================================
 * [NOTE] Services/CampusDirectory.cs - Kho lưu trữ JSON danh bạ Tòa nhà & Giảng viên
 * - Lưu tại: App_Data/directory.json (tự động seed lần đầu từ lecturers.json +
 *   ICampusMapDataService.BuildingSeeds nếu file chưa tồn tại).
 * - Thread-safe bằng SemaphoreSlim(1,1).
 * - Optimistic Concurrency: Kiểm tra `Guid Version` trước khi Save; báo lỗi nếu dữ liệu
 *   đã bị sửa ở tab/cửa sổ khác.
 * - Atomic Write: Ghi file .tmp -> sao lưu .bak -> File.Move(overwrite: true).
 * - Sự kiện realtime: Bắn `Changed` và gọi `map.NotifyBuildingsChanged()` để Test.razor
 *   tự động nạp lại tòa nhà, giảng viên và rebuild CampusSearchIndex.
 * ============================================================================ */
using System.Text.Json;
using MapTesting.Models;

namespace MapTesting.Services;

public record AcademicUnit(string DepartmentName,string SubjectGroup);
public class DirectoryData
{
    public Guid Version { get; set; }
    public List<AcademicUnit> Units {get;set;} = [];
    public List<BuildingInfo> Buildings { get; set; } = [];
    public List<Lecturer> People { get; set; } = [];
}

// One process per data directory. Callers receive independent edit copies.
public sealed class CampusDirectory(IWebHostEnvironment env, ICampusMapDataService map)
{
    readonly SemaphoreSlim gate = new(1,1);
    readonly string file = Path.Combine(env.ContentRootPath, "App_Data", "directory.json");
    static readonly JsonSerializerOptions options = new() { WriteIndented = true };
    public event Action? Changed;

    async Task<DirectoryData> ReadCore()
    {
        DirectoryData data;
        if (File.Exists(file))
        {
            data = JsonSerializer.Deserialize<DirectoryData>(await File.ReadAllTextAsync(file))
                ?? throw new InvalidDataException();
        }
        else
        {
            data = new();
            data.People = JsonSerializer.Deserialize<List<Lecturer>>(await File.ReadAllTextAsync(
                Path.Combine(env.ContentRootPath,"lecturers.json"))) ?? [];
        }
        var source = await map.GetMapDataAsync();
        var ids = source.Locations.Where(x=>x.Category=="building" || PlaceDetails.Simple(x.Id)).Select(x=>x.Id).ToHashSet();
        foreach (var seed in source.BuildingSeeds.Where(x=>ids.Contains(x.FeatureId)))
        {
            if (data.Buildings.Any(b=>b.FeatureId==seed.FeatureId)) continue;
            var b = new BuildingInfo { FeatureId=seed.FeatureId, Name=seed.Name, Code=seed.Code,
                Description=seed.Description, Unit=seed.Unit, ImageUrl="" };
            if (b.FeatureId=="nha-hieu-bo") b.ImageUrl="/images/buildings/nha-hieu-bo-1796629379.jpg";
            foreach (var teacher in data.People.Where(t=>t.BuildingId==b.FeatureId))
            {
                var parts = teacher.Room.Split(" · Tầng ");
                if (parts.Length!=2 || !int.TryParse(parts[1],out var floor)) continue;
                var code=parts[0].Replace("Phòng ","");
                if (!b.Rooms.Any(r=>r.RoomCode==code))
                    b.Rooms.Add(new(){FeatureId=b.FeatureId,RoomCode=code,FloorNumber=floor,RoomName=RoomRules.TypeFor(b.FeatureId)??"Phòng làm việc",RoomType=RoomRules.TypeFor(b.FeatureId)??"Văn phòng"});
                if (!b.Departments.Any(d=>d.DepartmentName==teacher.Faculty && d.SubjectGroup==teacher.Department))
                    b.Departments.Add(new(){FeatureId=b.FeatureId, DepartmentName=teacher.Faculty, SubjectGroup=teacher.Department});
            }
            data.Buildings.Add(b);
        }
        var monument=data.Buildings.Find(b=>b.FeatureId=="tuong-dai-bac");
        if(monument!=null){
            if(monument.Name=="Tượng đài Bác")monument.Name="Tượng đài Bác Hồ";
            if(monument.Description=="Khuôn viên Tượng đài Bác")monument.Description="Khuôn viên Tượng đài Bác Hồ";
        }
        // Preserve V7 teaching assignments independently from building affiliations.
        foreach(var b in data.Buildings)
        {
            if(PlaceDetails.Simple(b.FeatureId) && (string.IsNullOrWhiteSpace(b.ImageUrl) || b.ImageUrl=="/images/buildings/default.jpg"))
                b.ImageUrl=PlaceDetails.Image(b.FeatureId);
            foreach(var d in b.Departments)
                data.Units.Add(new(d.DepartmentName,d.SubjectGroup??""));
            b.Departments=b.Departments.DistinctBy(d=>d.DepartmentName,StringComparer.OrdinalIgnoreCase).ToList();
        }
        data.Units.AddRange(data.People.Select(t=>new AcademicUnit(t.Faculty,t.Department??"")));
        data.Units=data.Units.Where(u=>!string.IsNullOrWhiteSpace(u.DepartmentName)).Distinct().ToList();
        data.Buildings=data.Buildings.OrderBy(b=>b.Name).ToList();
        return data;
    }

    public async Task<DirectoryData> Read()
    {
        await gate.WaitAsync();
        try { return await ReadCore(); }
        finally { gate.Release(); }
    }

    public async Task Save(DirectoryData data)
    {
        await gate.WaitAsync();
        var temp=file+"."+Guid.NewGuid()+".tmp";
        try
        {
            if ((await ReadCore()).Version != data.Version)
                throw new InvalidOperationException("Dữ liệu đã thay đổi ở cửa sổ khác. Hãy tải lại trang.");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);

            var next=new DirectoryData {Version=Guid.NewGuid(),Units=data.Units,Buildings=data.Buildings,People=data.People};
            await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(next,options));
            if(File.Exists(file)) File.Copy(file,file+".bak",true);
            File.Move(temp,file,true);
            data.Version=next.Version;
        }
        finally { gate.Release(); if(File.Exists(temp)) File.Delete(temp); }
        Changed?.Invoke();
        map.NotifyBuildingsChanged();
    }
}
