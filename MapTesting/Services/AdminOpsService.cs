using System.Text.Json;
using Microsoft.AspNetCore.Components.Forms;

namespace MapTesting.Services;

public class CampusDestinationItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "Khu Giảng đường";
    public string Description { get; set; } = "";
    public string OpeningHours { get; set; } = "06:30 - 21:30";
    public string FloorOrCapacityInfo { get; set; } = "";
    public double MapX { get; set; } = 500;
    public double MapY { get; set; } = 500;
    public string DutyOfficerName { get; set; } = "";
    public string DutyPhone { get; set; } = "";
    public string? CoverImageUrl { get; set; }
    public List<string> GalleryImageUrls { get; set; } = [];
    public bool IsCustomNewPoint { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

public class DutyContactItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string AreaName { get; set; } = "";
    public string DutyRole { get; set; } = "";
    public string PhoneNumber { get; set; } = "";
    public string KeywordsCsv { get; set; } = "";
}

public class EmergencyAlertItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string AreaName { get; set; } = "";
    public string IncidentType { get; set; } = "Sự cố giao thông";
    public string Note { get; set; } = "";
    public string Status { get; set; } = "Mới";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public class AdminOpsStateSnapshot
{
    public List<CampusDestinationItem> Destinations { get; set; } = [];
    public List<DutyContactItem> DutyContacts { get; set; } = [];
    public List<EmergencyAlertItem> EmergencyAlerts { get; set; } = [];
}

public class AdminOpsService
{
    private readonly IWebHostEnvironment _env;
    private readonly object _lock = new();
    private readonly string _stateFilePath;

    public event Action? OnOpsChanged;

    public List<CampusDestinationItem> Destinations { get; private set; } = [];
    public List<DutyContactItem> DutyContacts { get; private set; } = [];
    public List<EmergencyAlertItem> EmergencyAlerts { get; private set; } = [];

    public AdminOpsService(IWebHostEnvironment env)
    {
        _env = env;
        var dataDir = Path.Combine(_env.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dataDir);
        _stateFilePath = Path.Combine(dataDir, "admin-ops-state.json");
        LoadFromDiskSafe();
    }

    public CampusDestinationItem? FindDestinationMatch(string? codeOrName)
    {
        if (string.IsNullOrWhiteSpace(codeOrName)) return null;
        var key = codeOrName.Trim();

        return Destinations.FirstOrDefault(d =>
                   string.Equals(d.Code, key, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(d.Name, key, StringComparison.OrdinalIgnoreCase))
               ?? Destinations.FirstOrDefault(d =>
                   d.Name.Contains(key, StringComparison.OrdinalIgnoreCase) ||
                   d.Code.Contains(key, StringComparison.OrdinalIgnoreCase));
    }

    public void UpsertDestination(CampusDestinationItem item)
    {
        lock (_lock)
        {
            item.UpdatedAt = DateTime.Now;
            var idx = Destinations.FindIndex(x => x.Id == item.Id);
            if (idx >= 0)
            {
                Destinations[idx] = item;
            }
            else
            {
                Destinations.Insert(0, item);
            }
            SaveToDiskSafe();
        }
        OnOpsChanged?.Invoke();
    }

    public void DeleteDestination(string id)
    {
        lock (_lock)
        {
            Destinations.RemoveAll(x => x.Id == id);
            SaveToDiskSafe();
        }
        OnOpsChanged?.Invoke();
    }

    public DutyContactItem? ResolveDutyContact(string? areaOrLocation)
    {
        if (string.IsNullOrWhiteSpace(areaOrLocation))
            return DutyContacts.FirstOrDefault();

        var text = areaOrLocation.Trim().ToLowerInvariant();

        foreach (var contact in DutyContacts)
        {
            var keywords = contact.KeywordsCsv
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (keywords.Any(k => text.Contains(k.ToLowerInvariant())))
                return contact;
        }

        return DutyContacts.FirstOrDefault(c =>
                   text.Contains(c.AreaName.ToLowerInvariant()) ||
                   c.AreaName.ToLowerInvariant().Contains(text))
               ?? DutyContacts.FirstOrDefault();
    }

    public void RaiseEmergencyAlert(string areaName, string incidentType, string note)
    {
        lock (_lock)
        {
            EmergencyAlerts.Insert(0, new EmergencyAlertItem
            {
                AreaName = string.IsNullOrWhiteSpace(areaName) ? "Khu vực chưa xác định" : areaName.Trim(),
                IncidentType = string.IsNullOrWhiteSpace(incidentType) ? "Sự cố khẩn cấp" : incidentType.Trim(),
                Note = note.Trim(),
                Status = "Mới",
                CreatedAt = DateTime.Now
            });
            SaveToDiskSafe();
        }
        OnOpsChanged?.Invoke();
    }

    public void UpdateEmergencyStatus(string id, string status)
    {
        lock (_lock)
        {
            var item = EmergencyAlerts.FirstOrDefault(e => e.Id == id);
            if (item is not null)
            {
                item.Status = status;
                SaveToDiskSafe();
            }
        }
        OnOpsChanged?.Invoke();
    }

    public void UpsertDutyContact(DutyContactItem contact)
    {
        if (string.IsNullOrWhiteSpace(contact.AreaName)) return;
        lock (_lock)
        {
            var idx = DutyContacts.FindIndex(c => c.Id == contact.Id);
            if (idx >= 0) DutyContacts[idx] = contact;
            else DutyContacts.Add(contact);
            SaveToDiskSafe();
        }
        OnOpsChanged?.Invoke();
    }

    public void DeleteDutyContact(string id)
    {
        lock (_lock)
        {
            DutyContacts.RemoveAll(c => c.Id == id);
            SaveToDiskSafe();
        }
        OnOpsChanged?.Invoke();
    }

    public async Task<string> SaveDestinationImageAsync(IBrowserFile file)
    {
        var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "destinations");
        Directory.CreateDirectory(uploadDir);

        var ext = Path.GetExtension(file.Name);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".jpg";
        var safeFileName = $"dest_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}{ext}";
        var fullPath = Path.Combine(uploadDir, safeFileName);

        await using var stream = file.OpenReadStream(maxAllowedSize: 8 * 1024 * 1024);
        await using var fs = new FileStream(fullPath, FileMode.Create);
        await stream.CopyToAsync(fs);

        return $"/uploads/destinations/{safeFileName}";
    }

    private void LoadFromDiskSafe()
    {
        try
        {
            if (File.Exists(_stateFilePath))
            {
                var json = File.ReadAllText(_stateFilePath);
                var snapshot = JsonSerializer.Deserialize<AdminOpsStateSnapshot>(json);
                if (snapshot is not null)
                {
                    Destinations = snapshot.Destinations ?? [];
                    DutyContacts = snapshot.DutyContacts ?? [];
                    EmergencyAlerts = snapshot.EmergencyAlerts ?? [];
                }
            }
        }
        catch
        {
            Destinations = [];
            DutyContacts = [];
            EmergencyAlerts = [];
        }

        if (DutyContacts.Count == 0)
        {
            DutyContacts =
            [
                new()
                {
                    AreaName = "Cổng ra vào & An ninh",
                    DutyRole = "Trực ban cổng & bảo vệ",
                    PhoneNumber = "024.xxxx.xxx",
                    KeywordsCsv = "cổng,c1,c2,an ninh,bảo vệ"
                },
                new()
                {
                    AreaName = "Khu Giảng đường & Tòa nhà",
                    DutyRole = "Trực ban giảng đường",
                    PhoneNumber = "024.xxxx.xxx",
                    KeywordsCsv = "giảng đường,d1,d2,d3,d4,d5,d6,e1,tòa,phòng"
                },
                new()
                {
                    AreaName = "Bãi đỗ xe & Giao thông",
                    DutyRole = "Điều tiết giao thông nội bộ",
                    PhoneNumber = "024.xxxx.xxx",
                    KeywordsCsv = "xe,bãi,đỗ,đường,tuyến,giao thông"
                },
                new()
                {
                    AreaName = "Y tế & Hỗ trợ chung",
                    DutyRole = "Trực ban y tế / điều hành",
                    PhoneNumber = "024.xxxx.xxx",
                    KeywordsCsv = "y tế,bệnh xá,khẩn cấp,sức khỏe"
                }
            ];
        }
    }

    private void SaveToDiskSafe()
    {
        try
        {
            var snapshot = new AdminOpsStateSnapshot
            {
                Destinations = Destinations,
                DutyContacts = DutyContacts,
                EmergencyAlerts = EmergencyAlerts
            };

            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            File.WriteAllText(_stateFilePath, json);
        }
        catch
        {
            // Bỏ qua lỗi I/O tạm thời để không làm gián đoạn luồng UI
        }
    }
}