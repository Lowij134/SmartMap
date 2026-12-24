# 📘 SmartMap2 — Tài Liệu Phân Tích Code & Component Chi Tiết (Toàn Bộ 83/83 File)

> **Dự án**: Bản đồ số khuôn viên **Học viện Kỹ thuật và Công nghệ An ninh** (`SmartMap2 / MapTesting`)  
> **Nền tảng**: ASP.NET Core 8.0 Blazor Web App (`InteractiveServer`) + MapLibre GL JS v4.7.1 + Three.js r149 + EF Core SqlServer 8.0.34  
> **Phạm vi**: Đã đọc & ghi chú đầy đủ **83/83 file** trong `E:\Users\PC\source\repos\Project\SmartMap2` (trong đó **61 file mã nguồn/cấu hình/CSS/JS/Razor** đã được gắn thêm comment chi tiết trực tiếp ở đầu file mà **không thay đổi logic**, đã kiểm chứng `dotnet build` đạt **0 Warning, 0 Error**; **22 file** là 8 file JSON chuẩn, 11 ảnh nhị phân, 2 file Bootstrap nén/map và 1 `README.md` không thể/không nên chèn comment trực tiếp nên được ghi chú đầy đủ trong tài liệu này).

---

## 🧭 1. Tổng Quan Kiến Trúc Hệ Thống

### 1.1 Sơ đồ kiến trúc & luồng dữ liệu

```mermaid
flowchart TB
    subgraph UI["Tầng Giao Diện (Blazor InteractiveServer)"]
        App["App.razor / Routes.razor / MainLayout.razor"]
        MapPage["Test.razor ('/', '/map')\n4 Tab: Tra cứu | Tìm đường | Đỗ xe | Giảng viên"]
        AdminPage["Admin.razor ('/admin*')\n4 Tab: Tòa nhà | Giảng viên | Tuyến đường | Bãi xe"]
        MapComps["Components/Map/\nBuildingDetailModal | FloorPlan | NavigationActionButtons"]
        AdminComps["Components/Admin/\nBuildingAdminTab | RoadAdminTab | ParkingAdminTab\nRoadTtlPicker | RushHourSuggestionBanner"]
    end

    subgraph JS["Tầng Đồ Họa & GPS Client (wwwroot/js)"]
        MapLibre["MapLibre.js (window.campusMapLibre)\nMapLibre GL + GPS Kalman + Snap-to-Road + Turn-by-Turn"]
        Three3D["Campus3DLayer.js\nThree.js Custom WebGL 3D (Tòa nhà + 22k Cỏ + Hoa + Cây)"]
        Textures["Texture.js\nProcedural Canvas Textures (2D Pattern & 3D PBR Maps)"]
    end

    subgraph Algo["Tầng Thuật Toán (Algorithm/)"]
        Dijkstra["DijkstraAlgorithm\nGraph Cache + Road Snap + Multi-Target + Detour"]
        SearchIdx["CampusSearchIndex\nVietnamese Normalizer + Prefix Trie + Inverted Index"]
        GeoHelper["GeoMath & TravelModeHelper"]
    end

    subgraph Svc["Tầng Dịch Vụ Singleton (Services/)"]
        MapDataSvc["CampusMapDataService\nCache GeoJSON & Graph"]
        DirSvc["CampusDirectory\nOptimistic Concurrency + Atomic Save"]
        ParkSvc["ParkingService\nHashTable O(1) + Queue FIFO + Min-Heap"]
        RoadSvc["RoadStatusService\nBlocked Roads Event Bus"]
        TtlSvc["RoadTtlLeaseService & RushHourAdvisor\nTTL Leases + Rush Hour Notice"]
    end

    subgraph Storage["Tầng Lưu Trữ"]
        CampusJson["wwwroot/data/campus-smart-map.json\n(123 features, 55 nodes, 74 edges)"]
        ParkJson["wwwroot/data/parking-status.json"]
        RoadJson["wwwroot/data/road-statuses.json"]
        AppData["App_Data/\nroad-ttl-leases.json, directory.json, rush-hour-notice.json"]
        SqlDb["SQL Server (CampusDbContext)\nOptional fallback/merge"]
    end

    MapPage <-->|JSInterop + JSInvokable| MapLibre
    AdminComps <-->|JSInterop RoadPickMode| MapLibre
    MapLibre --> Three3D
    MapLibre --> Textures
    Three3D --> Textures

    MapPage --> MapComps
    AdminPage --> AdminComps

    MapPage --> Dijkstra & SearchIdx & MapDataSvc & DirSvc & ParkSvc & RoadSvc & TtlSvc & SqlDb
    AdminComps --> MapDataSvc & DirSvc & ParkSvc & RoadSvc & TtlSvc
    ParkSvc --> Dijkstra & MapDataSvc

    MapDataSvc --> CampusJson
    ParkSvc --> ParkJson
    RoadSvc --> RoadJson
    DirSvc --> AppData
    TtlSvc --> AppData
```

### 1.2 Những điểm kỹ thuật cực kỳ cần lưu ý (Gotchas & Phát hiện khi đọc code)

1. **Lệch schema EF Core vs `Models/Entities.cs` (Schema Drift)**:
   - `Entities.cs` đã thêm 3 cột mới: `BuildingInfo.Floors`, `BuildingDepartment.SubjectGroup`, `BuildingRoom.Position`.
   - Nhưng Migration duy nhất hiện có (`20261207073013_InitCampusBuildings.cs`) và `CampusDbContextModelSnapshot.cs` **chưa có 3 cột này**.
   - Trong `Test.razor`, truy vấn SQL Server được bọc `try/catch` nên app không crash mà âm thầm fallback sang `CampusDirectory` (JSON). Nếu muốn dùng SQL Server thực tế, cần tạo thêm Migration mới (`dotnet ef migrations add ...`).
2. **Thông báo giờ cao điểm toàn cục chưa hiển thị trên bản đồ người dùng**:
   - `RushHourSuggestionBanner.razor` gọi `LeaseService.SetRushHourNotice(...)` và báo *"Đang phát lưu ý giờ cao điểm lên bản đồ người dùng"*, lưu xuống `App_Data/rush-hour-notice.json`.
   - Tuy nhiên, **`Test.razor` chưa gọi `LeaseService.GetActiveRushHourNotice()`** để render banner cảnh báo giờ cao điểm lên bản đồ người dùng (mới chỉ đọc `LeaseService.GetLease(rec.RoadId)` cho từng đoạn đường bị chặn).
3. **2 file CSS Legacy không còn được nạp**:
   - `wwwroot/css/campus-admin.css` và `wwwroot/css/campus-map.css` **không được import** trong `App.razor`. Style thực tế đã được tách sang Blazor CSS Isolation (`Test.razor.css`, `BuildingDetailModal.razor.css`, `BuildingAdminTab.razor.css`, `RoadAdminTab.razor.css`). Đừng sửa nhầm vào 2 file legacy này!
4. **Bootstrap v5.1.0 nhưng Razor dùng class của Bootstrap v5.3**:
   - `wwwroot/bootstrap/bootstrap.min.css` là **Bootstrap v5.1.0**. Một số utility class như `bg-success-subtle`, `border-primary-subtle`, `text-success-emphasis`, `text-warning-emphasis` chỉ có từ Bootstrap 5.3+ (riêng `.bg-primary-subtle` đã được vá thủ công trong `wwwroot/app.css`).
5. **Hiệu năng GPU của `Campus3DLayer.js`**:
   - Để tạo hiệu ứng 22.000 sợi cỏ 3D đung đưa theo gió (`uTime`), hàm `render()` gọi `mapRef.triggerRepaint()` ở mỗi frame (liên tục 60fps). Trên máy yếu/laptop chạy pin có thể cân nhắc thêm tùy chọn bật/tắt animation cỏ.
6. **Lưu trữ kép & dữ liệu công khai**:
   - `road-statuses.json` và `parking-status.json` nằm trong `wwwroot/data/` (tức trình duyệt có thể tải trực tiếp qua HTTP).
   - `road-ttl-leases.json` lưu trùng thông tin thời hạn TTL tại `App_Data/road-ttl-leases.json`. `RoadStatusService` chỉ lọc hết hạn khi khởi nạp lần đầu; việc gỡ đường hết hạn lúc đang chạy phụ thuộc vào `Test.razor` gọi `LeaseService.PurgeExpired()`.
7. **Ảnh thừa/mồ côi**:
   - Có 5 file `.jpg` dạng GUID trong `wwwroot/images/directory/` từ các lần upload trước trong khi `App_Data/directory.json` chưa có mặt trong thư mục này.
   - `wwwroot/images/images.jpg` có dung lượng y hệt (59,086 bytes) `wwwroot/images/buildings/nha-hieu-bo-1796629379.jpg` (file trùng).

---

## 📂 2. Chi Tiết Từng Nhóm File (83/83 File)

---

### Nhóm 1: Cấu Hình Gốc, Solution & Entry Point (10 file)

#### 1. [.gitattributes](file:///E:/Users/PC/source/repos/Project/SmartMap2/.gitattributes)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Vai trò**: Cấu hình thuộc tính Git chuẩn hóa kết thúc dòng (`* text=auto`). Mọi quy tắc nâng cao cho `.cs`, `.csproj`, ảnh nhị phân, Office docs đang được comment mặc định.

#### 2. [.gitignore](file:///E:/Users/PC/source/repos/Project/SmartMap2/.gitignore)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Vai trò**: Mẫu `.gitignore` chuẩn của Visual Studio / .NET Core (bỏ qua `bin/`, `obj/`, `.vs/`, `*.user`, `packages/`, `node_modules/`, `.agents/`...).
- **Lưu ý**: `MapTesting.csproj.user` vẫn đang nằm cục bộ trong repo dù `*.user` bị ignore.

#### 3. [MapTesting.slnx](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting.slnx)
- **Trạng thái comment**: Đã ghi comment XML đầu file.
- **Vai trò**: Định dạng Solution XML mới (`.slnx`) của .NET/Visual Studio, trỏ tới duy nhất project `MapTesting/MapTesting.csproj`.

#### 4. [README.md](file:///E:/Users/PC/source/repos/Project/SmartMap2/README.md)
- **Trạng thái comment**: Giữ nguyên (1 dòng `# SmartMap`).
- **Vai trò**: File mô tả gốc tối giản của repository.

#### 5. [MapTesting/MapTesting.csproj](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/MapTesting.csproj)
- **Trạng thái comment**: Đã ghi comment XML đầu file.
- **Chi tiết**:
  - SDK: `Microsoft.NET.Sdk.Web`, TargetFramework: `net8.0`, `Nullable=enable`, `ImplicitUsings=enable`.
  - 2 gói NuGet: `Microsoft.EntityFrameworkCore.SqlServer` (`8.0.34`) và `Microsoft.EntityFrameworkCore.Tools` (`8.0.34`, `PrivateAssets=all`).

#### 6. [MapTesting/MapTesting.csproj.user](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/MapTesting.csproj.user)
- **Trạng thái comment**: Đã ghi comment XML đầu file.
- **Vai trò**: File tùy chọn debug cục bộ của Visual Studio (`ActiveDebugProfile = http`, `DebuggerFlavor = ProjectDebugger`).

#### 7. [MapTesting/Program.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Program.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết đăng ký DI Container**:
  - `AddSingleton<RoadTtlLeaseService>()`
  - `AddDbContextFactory<CampusDbContext>(options => options.UseSqlServer(DefaultConnection))` — dùng Factory thay vì Scoped để an toàn trong Blazor Server (nhiều thao tác async đồng thời).
  - `AddSingleton<ICampusMapDataService, CampusMapDataService>()`
  - `AddSingleton<CampusDirectory>()`
  - `AddSingleton<IShortestPathAlgorithm, DijkstraAlgorithm>()`
  - `AddSingleton<IRoadStatusService, RoadStatusService>()`
  - `AddSingleton<IParkingService, ParkingService>()`
  - `AddRazorComponents().AddInteractiveServerComponents()`
- **HTTP Pipeline**:
  - Non-Development: `UseExceptionHandler("/Error", createScopeForErrors: true)` + `UseHsts()`.
  - Chung: `UseHttpsRedirection()` -> `UseStaticFiles()` -> `UseAntiforgery()` -> `MapRazorComponents<App>().AddInteractiveServerRenderMode()`.

#### 8. [MapTesting/appsettings.json](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/appsettings.json)
- **Trạng thái comment**: JSON chuẩn (không chèn comment trong file).
- **Nội dung**:
  - `ConnectionStrings.DefaultConnection`: `Server=.;Database=SmartCampusMapDB;Trusted_Connection=True;TrustServerCertificate=True;`
  - `Logging`: `Default = Information`, `Microsoft.AspNetCore = Warning`.
  - `AllowedHosts`: `*`.

#### 9. [MapTesting/appsettings.Development.json](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/appsettings.Development.json)
- **Trạng thái comment**: JSON chuẩn.
- **Nội dung**: Cấu hình mức log cho môi trường Development (`Default = Information`, `Microsoft.AspNetCore = Warning`).

#### 10. [MapTesting/Properties/launchSettings.json](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Properties/launchSettings.json)
- **Trạng thái comment**: JSON chuẩn.
- **Nội dung**: 3 profile khởi chạy:
  - `http`: `http://localhost:5158` (`ASPNETCORE_ENVIRONMENT=Development`, `launchBrowser=true`)
  - `https`: `https://localhost:7228;http://localhost:5158`
  - `IIS Express`: `http://localhost:49795` (SSL port `44307`).
  - **Lưu ý GPS**: Để thử GPS trên trình duyệt, `localhost` được coi là Secure Context; triển khai LAN/Internet bắt buộc dùng HTTPS.

---

### Nhóm 2: Thuật Toán & Hình Học (`MapTesting/Algorithm/` — 6 file)

#### 11. [MapTesting/Algorithm/CampusSearchIndex.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Algorithm/CampusSearchIndex.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Mục đích**: Động cơ tìm kiếm tức thời đa thực thể (Địa điểm, Phòng học, Khoa/Đơn vị) hỗ trợ tiếng Việt có dấu / không dấu / viết dính liền.
- **Các thành phần**:
  - Records: `RoomSearchHit`, `DeptSearchHit`, `SearchIndexTelemetry` (đo `QueryTimeMs`, `IndexedTokenCount`, `TrieNodeCount`, số kết quả mỗi loại), `CampusSearchQueryResult`.
  - `VietnameseTextNormalizer`:
    - `Normalize(input)`: Tách dấu Unicode `FormD`, đổi `đ/Đ -> d`, bỏ ký tự `NonSpacingMark`, gom khoảng trắng thừa, chuẩn hóa về `FormC` chữ thường.
    - `Compact(input)`: Giữ lại chỉ chữ cái & chữ số (VD: `"E4-101"` -> `"e4101"`).
    - `Tokenize(normalized)`: Tách theo `TokenSeparators` (` `, `-`, `_`, `/`, `.`, `(`, `)`...) và tự thêm thêm 1 token dạng dính liền `Compact`.
  - `PrefixTrieIndex`:
    - Kết hợp **Cây tiền tố (Prefix Trie)** và **Inverted Index** (`Dictionary<string, HashSet<int>>`).
    - Mỗi `TrieNode` lưu `DocIds` của mọi tài liệu chứa tiền tố đó -> `SearchPrefix(prefix)` đạt độ phức tạp $O(L)$ với $L$ là độ dài từ khóa.
  - `CampusSearchIndex`:
    - Constructor duyệt toàn bộ `locations` + `buildingsById` để lập chỉ mục 3 loại `EntryKind`: `Department`, `Room` (gắn thêm `"tang {FloorNumber}"`), `Location` (gộp tên tòa + mã + nhãn loại + toàn bộ tên khoa & mã/tên phòng trực thuộc).
    - `Search(query, maxRooms=10, maxDepts=8)`:
      1. Tách `queryTokens`, lấy giao tập (`IntersectWith`) các `DocIds` khớp tiền tố cho từng token (truy vấn AND).
      2. Nếu kết quả rỗng -> fallback tìm tiền tố trên `compactQuery` -> nếu vẫn rỗng thì quét chuỗi con (`Contains`) trên `NormalizedFullText` và `CompactFullText`.
      3. Sắp xếp theo `OrderIndex` gốc và tách ra 3 danh sách: `Locations`, `Rooms`, `Departments` kèm `SearchIndexTelemetry`.

#### 12. [MapTesting/Algorithm/DijkstraAlgorithm.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Algorithm/DijkstraAlgorithm.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Mục đích**: Cài đặt `IShortestPathAlgorithm` tìm đường ngắn nhất trên khung đường khuôn viên.
- **Cơ chế kỹ thuật cốt lõi**:
  - **Cache đồ thị (`ConcurrentDictionary<string, CachedGraphView>`)**:
    - Khóa cache: `"{travelMode}::{blockedIds_sorted_pipe}"`.
    - Kiểm tra `ReferenceEquals(_lastEdgesRef, allEdges) && _lastEdgesCount == allEdges.Count`; nếu dữ liệu cạnh thay đổi thì tự xóa cache.
    - Dựng danh sách kề **vô hướng** (`AddUndirected`) cho các cạnh được phép đi theo `IsEdgeAllowedForMode` và không nằm trong `blockedSet`.
  - **Chiếu điểm lên khung đường (`SnapLocationToRoad`)**:
    - Nếu `loc.Category == "gate"` và có `NearestNodeId` hợp lệ -> bắt thẳng vào nút cổng (`t = 0` hoặc `1`).
    - Với mọi địa điểm khác -> chiếu vuông góc tọa độ `(Lng, Lat)` lên từng đoạn thẳng cạnh đường theo hệ mét phẳng cục bộ, kẹp $t \in [0, 1]$ (gom sát nút nếu $t < 0.04 \Rightarrow 0$ hoặc $t > 0.96 \Rightarrow 1$), chọn cạnh có khoảng cách ngắn nhất.
  - **Nút ảo & Single-Source Multi-Target Dijkstra (`RunMultiTargetDijkstra`)**:
    - Tạo nút nguồn ảo `__START__` nối tới 2 đầu cạnh `startSnap.Edge` với trọng số `w * t` và `w * (1 - t)`.
    - Tạo tập nút đích ảo `__TARGET__{targetId}` nhận cạnh vào từ 2 đầu `endSnap.Edge`. Nếu start & end cùng thuộc 1 cạnh -> thêm cạnh trực tiếp với trọng số `w * |tEnd - tStart|`.
    - Dùng `PriorityQueue<string, double>` (Min-Heap chuẩn .NET), dừng sớm khi `remainingTargets.Count == 0`.
    - Hỗ trợ `reversePaths = true`: dùng khi chạy ngược từ `Destination` tới nhiều bãi đỗ để lấy đúng chiều đi bộ `Bãi đỗ -> Điểm đến`.
    - Lọc điểm trùng tọa độ gần nhau `< 0.3m` khi dựng `Coords`.
  - **Phát hiện đường vòng (Detour) & Cảnh báo tiếp cận (`AccessNote`)**:
    - Khi `blockedRoadIds.Count > 0`: chạy thêm 1 lượt Dijkstra trên đồ thị không chặn (`modeEdgesAll`); nếu đường gốc đi qua cạnh bị chặn thì đánh dấu `IsDetour = true` và tính `DetourExtraMeters`.
    - Với xe máy/ô tô: so sánh khoảng cách từ điểm chiếu tới tòa nhà so với chế độ đi bộ; nếu xa hơn `> 14m`, tạo `AccessNote` giải thích khu vực hạn chế phương tiện.
  - **Luật phân quyền cạnh (`IsEdgeAllowedForMode`)**: Ưu tiên `edge.AllowedModes`; fallback theo `RoadType` (`car`/`motorbike` chỉ đi `external_road` hoặc `main_road`; `walk` đi tất cả).

#### 13. [MapTesting/Algorithm/GeoMath.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Algorithm/GeoMath.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Hằng số `MetersPerDegLat = 110720.0`, `MetersPerDegLngAtEquator = 111320.0`. Hàm `ApproxMeters()` tính khoảng cách xấp xỉ phẳng cục bộ bằng Euclid có hiệu chỉnh $\cos(\text{lat})$. Dùng rộng rãi trong `DijkstraAlgorithm`, `ParkingService` và `Test.razor`.

#### 14. [MapTesting/Algorithm/IShortestPathAlgorithm.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Algorithm/IShortestPathAlgorithm.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Record `MultiTargetRouteResult` và interface gồm 3 method: `FindShortestPath`, `FindShortestPathsFromSource`, `IsEdgeAllowedForMode`.

#### 15. [MapTesting/Algorithm/RoutingModels.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Algorithm/RoutingModels.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Tập hợp toàn bộ model định tuyến:
  - `LocationItem`, `SnappedRoadPoint`, `DijkstraPathOutput`, `DijkstraRunMetrics` (chứa `ElapsedMs`, `GraphCacheHit`, `NodeCount`, `EdgeCount`, `VisitedNodes`, `RelaxedEdges`, `PqEnqueues`, `PqDequeues`).
  - `RouteResult`, `RouteRequest`, `RouteFailureReason` (`None`, `AllBlocked`, `NoRoadAccess`, `Unreachable`, `SameSnappedPoint`), `RouteCalculationResult` (factory `.Ok()` / `.Fail()`).
  - DTO đọc JSON: `RoutingGraphDto`, `GraphNodeDto`, `GraphEdgeDto`.

#### 16. [MapTesting/Algorithm/TravelModeHelper.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Algorithm/TravelModeHelper.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - Nhãn & icon: `"car"` (`🚗 Ô tô`), `"motorbike"` (`🏍 Xe máy`), mặc định `"walk"` (`🚶 Đi bộ`).
  - Vận tốc ETA (`GetSpeedMetersPerSecond`): Ô tô `380/60 ≈ 6.33 m/s` (~22.8 km/h), Xe máy `300/60 = 5 m/s` (18 km/h), Đi bộ `75/60 = 1.25 m/s` (4.5 km/h).
  - Format: `FormatEstimatedTime` (`~XX giây` nếu `< 60s`, tối thiểu 10s; hoặc `~X phút`), `FormatDistanceCompact` (`m` hoặc `km`).
  - Helper màu & nhãn bãi xe: `GetParkingBadgeClass`, `GetParkingStatusText`.

---

### Nhóm 3: Cơ Sở Dữ Liệu EF Core & Migrations (`Data/` & `Migrations/` — 4 file)

#### 17. [MapTesting/Data/CampusDbContext.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Data/CampusDbContext.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Định nghĩa 3 `DbSet`: `Buildings`, `Departments`, `Rooms`. Cấu hình `OnModelCreating`: Cascade delete từ `BuildingInfo` xuống `Departments` và `Rooms` theo khóa ngoại `FeatureId`; Unique Index `(FeatureId, RoomCode)` trên bảng `Rooms`.

#### 18. [MapTesting/Migrations/20261207073013_InitCampusBuildings.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Migrations/20261207073013_InitCampusBuildings.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Migration đầu tiên tạo 3 bảng `Buildings`, `Departments`, `Rooms` kèm các index & FK Cascade. **Lưu ý**: Chưa có 3 cột `Floors`, `SubjectGroup`, `Position`.

#### 19. [MapTesting/Migrations/20261207073013_InitCampusBuildings.Designer.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Migrations/20261207073013_InitCampusBuildings.Designer.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: File auto-generated chứa `BuildTargetModel` cho Migration `20261207073013_InitCampusBuildings` (EF Core 8.0.34). Không chỉnh tay.

#### 20. [MapTesting/Migrations/CampusDbContextModelSnapshot.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Migrations/CampusDbContextModelSnapshot.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Snapshot mô hình EF Core hiện tại (khớp với migration khởi tạo, chưa cập nhật 3 cột mới của `Entities.cs`).

---

### Nhóm 4: Domain Models (`MapTesting/Models/` — 6 file)

#### 21. [MapTesting/Models/Entities.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Models/Entities.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - `BuildingInfo`: `FeatureId` (PK, MaxLength 64), `Floors` (int), `Name` (Required, 150), `Code` (30), `Unit` (50), `ImageUrl` (default `/images/buildings/default.jpg`), `Description` (1000), `UpdatedAt`, navigation `Departments` & `Rooms`.
  - `BuildingDepartment`: `Id` (PK), `FeatureId` (FK), `DepartmentName` (150), `SubjectGroup` (150), `OfficeLocation` (100).
  - `BuildingRoom`: `Id` (PK), `FeatureId` (FK), `FloorNumber` (Range 0..30), `RoomCode` (30), `Position` (thứ tự hiển thị trên sơ đồ 2D), `RoomName` (150), `RoomType` (50, default `"Phòng học"`), `Capacity` (int?).

#### 22. [MapTesting/Models/Lecturer.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Models/Lecturer.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - `Lecturer` (sealed record): 12 thuộc tính (`Name`, `Faculty`, `Department`, `Subjects`, `BuildingId`, `Room`, `Hours`, `Email`, `Phone`, `Photo`, `Sample=true`, `JobTitle="Giảng viên"`). Hàm static `Fold(string)` bỏ dấu tiếng Việt.
  - `LecturerFilter`: Lọc đồng thời theo 7 trường (`Name`, `Faculty`, `Department`, `Phone`, `Subject`, `Room`, `Email`). Tách từ tìm kiếm không dấu (`ContainsWords`), chuẩn hóa chỉ giữ chữ số cho SĐT (`Digits`), và đồng bộ dropdown Bộ môn theo Khoa (`Departments`, `SyncDepartment`).

#### 23. [MapTesting/Models/ParkingModels.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Models/ParkingModels.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - `ParkingLotState`: Lưu `LotId`, `Name`, `Code`, `AllowedTarget`, `AllowMotorbike`/`MotorbikeCapacity`/`MotorbikeOccupied`, `AllowCar`/`CarCapacity`/`CarOccupied`, `IsClosed`, `Note`, `UpdatedAt`.
    - Các property tính toán `[JsonIgnore]`: `SupportsMotorbike`, `SupportsCar`, `MotorbikeAvailable`, `CarAvailable`.
    - `IsAllowedForTarget(targetGroup)`: Khớp `"student"` với `"Học viên"/"Khách"`; `"staff"` với `"Cán bộ"/"Giảng viên"`; `"all"` hoặc `"Tất cả"` luôn `true`.
    - `GetStatusLevel(travelMode)`: Trả `"closed"` -> `"unsupported"` -> `"full"` -> `"nearly_full"` (tỷ lệ lấp đầy $\ge 80\%$) -> `"open"`.
    - `Clone()`: Shallow copy qua `MemberwiseClone()` bảo vệ state trong cache khỏi bị sửa trực tiếp từ UI.
  - Các record kết quả & payload: `ParkingEventLog`, `ParkingRecommendation`, `ExcludedParkingLot`, `ParkingHeapCandidateDebug`, `ParkingAlgorithmDebugInfo`, `ParkingSearchResult`, `ParkingMapPayload`.

#### 24. [MapTesting/Models/PlaceDetails.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Models/PlaceDetails.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Lớp tĩnh phân biệt các địa điểm "đơn giản" (`tuong-dai-bac`, `be-boi`) không có sơ đồ phòng, và ánh xạ ảnh mặc định (`/images/bac-ho.png`, `/images/be-boi.png`).

#### 25. [MapTesting/Models/RoadStatus.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Models/RoadStatus.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: `RoadStatusRecord` (`RoadId`, `StatusType` = `"maintenance"|"damaged"|"closed"`, `Reason`, `PeakNote`, `ExpiresAt`, `UpdatedAt`) kèm `GetStatusLabel()`, `GetCombinedReason()`, `Clone()`, và record `BlockedRoadMapPayload`.

#### 26. [MapTesting/Models/RoomRules.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Models/RoomRules.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Gợi ý loại phòng mặc định theo Regex mã tòa (`nha-hieu-bo` -> `"Phòng bộ môn"`, `^nha-e\d+$` -> `"Phòng ở học viên"`, `^nha-d\d+$` -> `"Phòng học"`). Cung cấp mảng 6 `Choices`, hàm `Choice()` và `Set()` tự điền `RoomName` nếu đang trùng `RoomType` hoặc trống.

---

### Nhóm 5: Tầng Dịch Vụ (`MapTesting/Services/` — 9 file)

#### 27. [MapTesting/Services/CampusDirectory.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Services/CampusDirectory.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - `AcademicUnit(DepartmentName, SubjectGroup)` và `DirectoryData` (`Version`, `Units`, `Buildings`, `People`).
  - `CampusDirectory` (Singleton): Quản lý file `App_Data/directory.json` với `SemaphoreSlim(1,1)`.
  - `ReadCore()`: Nếu chưa có `directory.json`, đọc seed giảng viên từ `lecturers.json`; bổ sung tất cả tòa nhà từ `ICampusMapDataService.BuildingSeeds`, tự động trích xuất phòng & khoa từ trường `Room` (`"Phòng 302 · Tầng 3"`) của giảng viên; chuẩn hóa tên `"Tượng đài Bác"` -> `"Tượng đài Bác Hồ"`, gán ảnh mặc định cho `nha-hieu-bo` và các điểm `PlaceDetails.Simple`.
  - `Save(DirectoryData)`: Kiểm tra `Version` chống ghi đè xung đột (Optimistic Concurrency), tạo `Version` mới, ghi file tạm `.tmp`, sao lưu `.bak`, đổi tên nguyên tử `File.Move`, rồi bắn sự kiện `Changed` + `map.NotifyBuildingsChanged()`.

#### 28. [MapTesting/Services/CampusMapDataService.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Services/CampusMapDataService.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Đọc & parse `wwwroot/data/campus-smart-map.json` một lần (double-checked locking với `SemaphoreSlim`), tách thành `Locations` (sắp xếp: `gate` -> `building` -> khác, rồi theo `Name`), `GraphNodes`, `GraphEdges`, `BuildingSeeds`, `ParkingSeeds`. Cung cấp sự kiện `OnBuildingsChanged`.

#### 29. [MapTesting/Services/ICampusMapDataService.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Services/ICampusMapDataService.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Interface + 3 records (`CampusBuildingSeed`, `CampusParkingSeed`, `CampusMapData`).

#### 30. [MapTesting/Services/IParkingService.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Services/IParkingService.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Interface dịch vụ bãi xe (`OnParkingChanged`, `GetAllLotsAsync`, `GetLotByIdAsync`, `SaveLotsAsync`, `RecordVehicleMovementAsync`, `GetRecentLogs`, `FindBestParkingAsync`).

#### 31. [MapTesting/Services/IRoadStatusService.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Services/IRoadStatusService.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Interface lưu trữ đường bị chặn (`OnRoadStatusesChanged`, `GetBlockedRoadsAsync`, `SaveBlockedRoadsAsync`).

#### 32. [MapTesting/Services/ParkingService.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Services/ParkingService.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết thuật toán & CTDL**:
  - **CTDL 1 — Hash Table**: `_lotMap` (`Dictionary<string, ParkingLotState>`) tra cứu $O(1)$ theo `LotId`.
  - **CTDL 2 — Queue FIFO**: `_recentLogs` (`Queue<ParkingEventLog>`, max 20 phần tử, khóa riêng `_logLock`) ghi nhận sự kiện `+1` / `-1` từ Admin.
  - **CTDL 3 — Min-Heap**: `PriorityQueue<ParkingRecommendation, double>` trong `FindBestParkingAsync`.
  - **Luồng `FindBestParkingAsync`**:
    1. Lọc bãi bị loại (`closed`, `target`, `unsupported`, `full`) vào `excluded`.
    2. **Chặng 1 (Lái xe)**: Gọi 1 lần `FindShortestPathsFromSource(start, driveTargets, ..., normalizedMode)` (xử lý cả trường hợp `SameSnappedPoint` bằng `GeoMath.ApproxMeters`).
    3. **Chặng 2 (Đi bộ, tùy chọn khi có `destination`)**: Gọi 1 lần `FindShortestPathsFromSource(destination, walkTargets, ..., "walk", reversePaths: true)`.
    4. **Tính điểm xếp hạng**:
       $$\text{TotalScore} = \text{DriveDist} + 1.4 \times \text{WalkDist} + \text{OccupancyPenalty}$$
       trong đó $\text{OccupancyPenalty} = 25.0$ nếu bãi đang `nearly_full` ($\ge 80\%$), ngược lại $0$. Hệ số `1.4` ưu tiên giảm quãng đường đi bộ.
    5. Rút lần lượt từ Min-Heap và đóng gói kèm `ParkingAlgorithmDebugInfo` (thời gian tổng, số lần gọi Dijkstra, metrics).
  - **Persistence**: Seed mặc định từ `ParkingSeeds` (tự nhận diện bãi `can-bo` vs `Học viên & Khách`), ghi đè bằng `wwwroot/data/parking-status.json`, lưu nguyên tử qua `.tmp` và bắn `OnParkingChanged`.

#### 33. [MapTesting/Services/RoadStatusService.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Services/RoadStatusService.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Đọc/ghi `wwwroot/data/road-statuses.json` (atomic `.tmp`). Validate `StatusType` trong `{maintenance, damaged, closed}`. Lọc bỏ bản ghi quá hạn `ExpiresAt` lúc nạp lần đầu. Bắn `OnRoadStatusesChanged` **ngoài khối lock** tránh deadlock.

#### 34. [MapTesting/Services/RoadTtlLeaseService.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Services/RoadTtlLeaseService.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - Enum `OpsTtlPreset`: `Indefinite` (0), `Minutes30` (1), `Hours2` (2), `EndOfDay` (3 - đến 23:59 cùng ngày).
  - Quản lý `App_Data/road-ttl-leases.json` (bản đồ các lease chặn đường) và `App_Data/rush-hour-notice.json` (thông báo giờ cao điểm toàn cục mặc định 90 phút).
  - Các phương thức chính: `GetActiveRushHourNotice`, `SetRushHourNotice`, `ClearRushHourNotice`, `ResolveExpiry`, `SetLease`, `RemoveLease`, `SyncActiveRoads`, `PurgeExpired` (bắn `OnExpired` + `OnChanged`), và `FormatMetaLine` hiển thị chuỗi đếm ngược thời gian thông xe dự kiến.

#### 35. [MapTesting/Services/RushHourAdvisor.cs](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Services/RushHourAdvisor.cs)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Cấu hình 3 khung giờ cao điểm cố định:
  - `morning` (`06:45 – 07:30`): Vào ca / Đầu giờ sáng.
  - `noon` (`11:30 – 12:15`): Chuyển ca trưa.
  - `evening` (`16:45 – 17:30`): Tan tầm / Cuối giờ.
  - Cung cấp `DetectCurrentWindow` và `GetNextOrActiveWindow` (cho nút Demo).

---

### Nhóm 6: Blazor Core & Layout (`Components/` & `Components/Layout/` — 7 file)

#### 36. [MapTesting/Components/App.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/App.razor)
- **Trạng thái comment**: Đã ghi comment `@* ... *@` đầu file.
- **Chi tiết**:
  - Tài liệu HTML gốc (`lang="vi"`), title `"Bản đồ số - Học viện Kỹ thuật và Công nghệ An ninh"`.
  - CSS nạp theo thứ tự: Google Font `Be Vietnam Pro`, `bootstrap/bootstrap.min.css`, `app.css`, `css/campus-shared.css`, `MapTesting.styles.css` (CSS Isolation), `maplibre-gl@4.7.1/dist/maplibre-gl.css`.
  - JS nạp theo đúng thứ tự phụ thuộc:
    1. `_framework/blazor.web.js`
    2. `maplibre-gl@4.7.1` & `three@0.149.0` (CDN `unpkg.com`)
    3. `js/Texture.js?v=3` -> `js/Campus3DLayer.js?v=3` -> `js/MapLibre.js?v=12`
  - Script keyboard inline: nhấn `Escape` để đóng `#nav-drawer-toggle`; nhấn `Enter`/`Space` khi focus `<label for="nav-drawer-toggle">` để bật/tắt drawer (hỗ trợ accessibility).

#### 37. [MapTesting/Components/Routes.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Routes.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: `<Router AppAssembly="typeof(Program).Assembly">` gắn `DefaultLayout="typeof(Layout.MainLayout)"` và `<FocusOnNavigate Selector="h1" />`.

#### 38. [MapTesting/Components/_Imports.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/_Imports.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Khai báo các `@using` toàn cục cho mọi component Razor (`System.Net.Http`, `Forms`, `Routing`, `Web`, `static RenderMode`, `Virtualization`, `JSInterop`, `MapTesting`, `MapTesting.Components`, `MapTesting.Services`).

#### 39. [MapTesting/Components/Layout/MainLayout.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Layout/MainLayout.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - Khung ứng dụng `.app-shell` không cần Blazor state để mở/đóng menu (dùng `<input type="checkbox" id="nav-drawer-toggle">` ẩn + `<label>`).
  - Topbar: nút Menu (hamburger SVG), cụm Logo (`/images/logo-hoc-vien.png`) + tên đầy đủ & rút gọn Học viện, 2 `NavLink` nhanh: **Bản đồ** (`""`, `NavLinkMatch.All`) và **Quản trị** (`"admin"`).
  - Drawer trượt bên trái chứa `<NavMenu />` + lớp phủ `.nav-backdrop`.
  - Vùng `<main>` render `@Body` full-width và hộp `#blazor-error-ui`.

#### 40. [MapTesting/Components/Layout/MainLayout.razor.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Layout/MainLayout.razor.css)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: CSS Isolation cho `MainLayout` — sticky topbar 60px gradient xanh + border đỏ 2.5px, animation drawer trượt bằng CSS sibling selector (`:checked ~ .nav-drawer`), `::deep` cho `.topbar-nav-link`, responsive ở 3 mốc `991.98px`, `767.98px`, `640.98px`.

#### 41. [MapTesting/Components/Layout/NavMenu.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Layout/NavMenu.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Nội dung bên trong drawer: Header logo + nút X đóng drawer, 2 mục `NavLink` (`Bản đồ khuôn viên`, `Quản trị`) có `onclick` tự tắt checkbox drawer, và Footer song ngữ (*Học viện Kỹ thuật và Công nghệ An ninh / Academy of Security Engineering & Technology*).

#### 42. [MapTesting/Components/Layout/NavMenu.razor.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Layout/NavMenu.razor.css)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: CSS Isolation cho `NavMenu` — header gradient xanh/viền đỏ, styling link active có vạch đứng gradient xanh-đỏ `::before`.

---

### Nhóm 7: Blazor Map Components (`Components/Map/` — 5 file)

#### 43. [MapTesting/Components/Map/BuildingDetailModal.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Map/BuildingDetailModal.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Parameters (13 tham số)**:
  - Input: `Visible`, `Location`, `CategoryLabel`, `BuildingDb`, `ParkingDetail`, `IsLoadingDetails`, `HighlightedRoomCode`, `SelectedFloorNumber`.
  - EventCallbacks: `SelectedFloorNumberChanged`, `OnClose`, `OnNavigateWithGps`, `OnSetAsStart`, `OnSetAsEnd`, `OnParkNear`.
- **Chi tiết hiển thị**:
  - Header gradient xanh với badges: Loại địa điểm, Mã tòa, Số tầng, nút Đóng.
  - Ảnh công trình bấm vào mở ảnh gốc trong tab mới (ẩn tự động qua `onerror` nếu ảnh lỗi).
  - Nếu là Bãi đỗ xe (`ParkingDetail != null`): thẻ xanh thống kê realtime chỗ trống Xe máy / Ô tô, đối tượng phục vụ, ghi chú.
  - Nếu là Tòa nhà đầy đủ (`!PlaceDetails.Simple(Location.Id)`):
    - Chips Quy mô tầng & Đơn vị quản lý.
    - Nút bật/tắt **Sơ đồ tầng 2D** (`<FloorPlan @key="BuildingDb" Building="BuildingDb" />`), tự reset `showPlan = false` khi đổi địa điểm trong `OnParametersSet()`.
    - Lưới 2 cột **Khoa / Đơn vị trực thuộc**.
    - Bộ lọc nút theo tầng + bảng danh sách phòng sắp xếp theo `Position` rồi `RoomCode`, tô vàng (`table-warning` + badge `"Đang tìm"`) khi trùng `HighlightedRoomCode`.
  - Footer 4 nút thao tác nhanh: `Dẫn đường GPS tới đây`, `Đi từ đây (A)`, `Đến đây (B)`, `Đỗ xe gần đây`.

#### 44. [MapTesting/Components/Map/BuildingDetailModal.razor.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Map/BuildingDetailModal.razor.css)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Backdrop mờ `z-index: 1055`, modal bo góc 22px, nút `.close-place` tròn, `.building-photo` (`max-height: 320px`, `cursor: zoom-in`), `.info-chip`, `.dept-card`, `.btn-floor-active`, tối ưu mobile/màn thấp (`max-height: 540px`).

#### 45. [MapTesting/Components/Map/FloorPlan.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Map/FloorPlan.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Parameters**:
  - `Building` (`EditorRequired`): Tòa nhà cần vẽ.
  - `RoomEditor` (`RenderFragment<BuildingRoom>?`): Nếu được truyền -> bật chế độ `Editing = true` (dùng trong `BuildingAdminTab`).
  - `ActiveRoom`, `OnPick`: Giao tiếp phòng đang được chọn để sửa.
- **Chi tiết logic**:
  - Sinh danh sách tầng `floors` từ hợp của các tầng có phòng và `1..Building.Floors` (clamp 0..100).
  - Thanh lọc tầng (`Tất cả tầng`, `Tầng 1`, `Tầng 2`...).
  - Sắp xếp phòng theo `Position > 0` trước, sau đó sắp xếp tự nhiên bằng `SortKey` (đệm các nhóm số lên 12 chữ số để `"102"` < `"1001"`).
  - `Kind(r)` phân 5 loại giao diện & icon SVG: `leader`, `lab`, `office`, `home`, `classroom`.
  - Chế độ xem: bấm vào ô phòng mở thanh `.info` hiển thị tên, loại, tầng, sức chứa.
  - Chế độ sửa: bấm vào ô phòng render `@RoomEditor(edit)` ngay dưới tầng tương ứng và tự chuyển tab sang tầng của `ActiveRoom`.

#### 46. [MapTesting/Components/Map/FloorPlan.razor.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Map/FloorPlan.razor.css)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Vẽ mặt bằng kiến trúc bằng CSS thuần — tường bao `.block` (`2.5px solid #2D4A63`), ô phòng `.cell` (`138px`, mobile `121px`), cửa sổ mặt trên (`.cell:before`), ký hiệu cánh cửa mở cung tròn 90° phía hành lang (`.cell i` + `:after`), dải hành lang `.hall` có nét đứt hai bên, và 5 bảng màu phòng (`classroom` vàng, `home` xanh lá, `lab` xanh dương, `office` tím, `leader` đỏ).

#### 47. [MapTesting/Components/Map/NavigationActionButtons.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Map/NavigationActionButtons.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Component nhỏ tái sử dụng ở cả tab `route` và tab `parking` của `Test.razor`. Hiển thị cặp nút `[🧭 Dẫn đường GPS]` + `[▶ Mô phỏng]` khi nhàn rỗi, hoặc nút `[⏹ Dừng ...]` tương ứng khi đang chạy.

---

### Nhóm 8: Blazor Admin Components (`Components/Admin/` — 7 file)

#### 48. [MapTesting/Components/Admin/BuildingAdminTab.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Admin/BuildingAdminTab.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Parameter**: `[Parameter] public bool Teachers { get; set; }` — quyết định hiển thị tab **Tòa nhà & Sơ đồ 2D** (`false`) hay tab **Giảng viên** (`true`).
- **Chi tiết chế độ Tòa nhà (`Teachers = false`)**:
  - Sidebar trái tìm kiếm không dấu theo tên/mã/đơn vị.
  - Chỉnh sửa tên, mã, số tầng (0..100), đơn vị quản lý, mô tả (riêng `PlaceDetails.Simple` chỉ hiện mô tả + ảnh).
  - Quản lý danh sách **Khoa / Phòng trực thuộc** (có `<datalist>` gợi ý từ `Units`).
  - Nhúng `<FloorPlan>` kèm `RoomEditor`: thêm phòng tự sinh mã `"{newFloor}{i:00}"`, sửa tầng/vị trí/mã/sức chứa/tên/loại phòng (hỗ trợ `"Phòng khác"`), xóa phòng (chặn nếu có giảng viên đang ở phòng đó).
  - Khi lưu: tự động cập nhật `Room` của giảng viên nếu đổi mã/tầng phòng (`moved` dictionary), chặn nếu xóa mất phòng/bộ môn đang được giảng viên sử dụng.
- **Chi tiết chế độ Giảng viên (`Teachers = true`)**:
  - Khối `<details>` **Quản lý Khoa / Phòng và Bộ môn**: tạo mới hoặc đổi tên Khoa/Bộ môn và đồng bộ hàng loạt sang cả `Units`, `Buildings.Departments` và `People`.
  - Form CRUD giảng viên: Họ tên, Chức vụ (9 chức vụ chuẩn + "Khác"), SĐT, Email (validate `EmailAddressAttribute`), Môn dạy, Lịch tiếp, chọn phân cấp Khoa -> Bộ môn và Tòa nhà -> Tầng -> Phòng, checkbox "Hồ sơ minh họa", nút Xóa (xác nhận qua `JS confirm`).
- **Upload ảnh (`Upload`)**: Giới hạn `10 MB`, kiểm tra **magic bytes thực tế** của PNG (`89 50 4E 47 0D 0A 1A 0A`) hoặc JPEG (`FF D8 FF`), lưu vào `wwwroot/images/directory/{Guid}.{ext}`.

#### 49. [MapTesting/Components/Admin/BuildingAdminTab.razor.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Admin/BuildingAdminTab.razor.css)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Layout 2 cột `.directory-grid`, sidebar cuộn độc lập, thẻ chọn `.directory-item.picked`, lưới form `.fields-grid` / `.fields-grid-compact`, khung `.edit-plan` & `.room-edit`, ảnh `.preview-photo`.

#### 50. [MapTesting/Components/Admin/ParkingAdminTab.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Admin/ParkingAdminTab.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - Cột trái (8/12): Hiển thị thẻ cho từng `ParkingLotState` với badge trạng thái, công tắc bật/tắt nhận Xe máy / Ô tô, nút `+1 Vào` / `-1` gọi `ParkingService.RecordVehicleMovementAsync` cập nhật tức thời, ô nhập Sức chứa / Đang gửi, công tắc `Tạm đóng bãi xe` và Ghi chú.
  - Cột phải (4/12): Hiển thị **Nhật ký xe vào/ra (Queue FIFO)** từ `ParkingService.GetRecentLogs()`.
  - Các hành động topbar: **Giả lập giờ cao điểm** (`SimulateRushHourAsync` — lấp đầy 1 bãi mở đầu tiên để test tự đổi hướng) và **Lưu cấu hình bãi xe** (`SaveAllAsync`).

#### 51. [MapTesting/Components/Admin/RoadAdminTab.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Admin/RoadAdminTab.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - Implements `IAsyncDisposable` (gọi `campusMapLibre.dispose("maplibre-admin-roads")` khi rời tab).
  - Mô hình **Draft / Save**: Mọi thay đổi chỉ cập nhật `draftBlockedRoads`, `draftPeakNotes`, `draftTtlPresets` và hiện thanh cảnh báo `.unsaved-bar` (kèm nút Lưu ngay / Hủy thay đổi).
  - Sidebar trái: lọc `Tất cả` / `Đang hỏng / sửa`, tìm kiếm theo tên/mã/lý do/lưu ý, nút `📍` bay tới đoạn đường, nút `Đánh dấu` / `Mở lại`.
  - Khi một đoạn đường đang bị đánh dấu: mở rộng trình chỉnh sửa gồm chọn loại sự cố (`maintenance`/`damaged`/`closed`), input lý do, **4 preset lý do nhanh** (Thi công, Ngập úng, Sự kiện, Cao điểm), `<RoadTtlPicker />`, và **3 preset lưu ý giờ cao điểm** (Vào ca, Tan tầm, Xe trực ban).
  - Bản đồ phải (`#maplibre-admin-roads`): bật `setRoadPickMode(true)`, nhận `[JSInvokable] OnRoadClicked(roadId)` để bấm chọn/bỏ chặn trực tiếp trên đường; có bộ điều khiển 2D/3D, xoay, zoom, chú giải.
  - `SaveChangesAsync()`: tính `ExpiresAt` theo TTL, lưu vào `RoadStatusService`, đồng bộ `LeaseService.SyncActiveRoads()` + `SetLease()`.

#### 52. [MapTesting/Components/Admin/RoadAdminTab.razor.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Admin/RoadAdminTab.razor.css)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: `.unsaved-bar`, `.roads-workspace` (`72vh`, `min-height: 520px`), `.roads-sidebar` (`400px`), `.segmented-tabs`, `.road-card.blocked`, `.map-pick-banner` đỏ nổi phía trên bản đồ, `.map-legend` đường thường/bị chặn, responsive `<= 991.98px`.

#### 53. [MapTesting/Components/Admin/RoadTtlPicker.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Admin/RoadTtlPicker.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Component nhỏ render 4 nút chọn thời hạn `OpsTtlPreset`: `Vô thời hạn`, `30 phút`, `2 giờ` (mặc định), `Hết hôm nay`.

#### 54. [MapTesting/Components/Admin/RushHourSuggestionBanner.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Admin/RushHourSuggestionBanner.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - Đặt ở đầu `Admin.razor`, implements `IDisposable` (lắng nghe `LeaseService.OnChanged`).
  - 3 trạng thái hiển thị:
    1. Đang có thông báo giờ cao điểm kích hoạt (`live-active`, nền xanh lá): hiện nút **Tắt lưu ý trên bản đồ**.
    2. Đang trong khung giờ cao điểm (hoặc bật giả lập `Test demo`): hiện gợi ý từ `RushHourAdvisor` kèm nút **⚡ Bật lưu ý ngay** (`SetRushHourNotice` + gọi `OnApplyNotice` để `Admin.razor` chuyển sang tab `roads`).
    3. Ngoài khung giờ cao điểm hoặc đã ẩn: hiện nút nhỏ **🚦 Mô phỏng khung giờ cao điểm (Demo)**.
  - **Lưu ý**: Chứa thẻ `<style>` nội tuyến trực tiếp trong file `.razor`.

---

### Nhóm 9: Blazor Pages (`Components/Pages/` — 4 file)

#### 55. [MapTesting/Components/Pages/Admin.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Pages/Admin.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Routes**: `/admin`, `/adminbuilding`, `/adminteachers`, `/adminroads`, `/adminparking` (`@rendermode InteractiveServer`).
- **Chi tiết**: Thanh tiêu đề + 4 tab chính (`buildings`, `teachers`, `roads`, `parking`) + nút quay lại `/` + `<RushHourSuggestionBanner />`. Đọc URL trong `OnInitialized()` để mở đúng tab tương ứng. Dùng `@key="@("buildings")"` và `@key="@("teachers")"` cho `<BuildingAdminTab>` để Blazor khởi tạo lại component hoàn toàn khi chuyển giữa 2 chế độ.

#### 56. [MapTesting/Components/Pages/Error.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Pages/Error.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Route**: `/Error`. Hiển thị lỗi chuẩn của template Blazor kèm `RequestId`.

#### 57. [MapTesting/Components/Pages/Test.razor](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Pages/Test.razor)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Routes**: `/` và `/map` (`@rendermode InteractiveServer`, `IAsyncDisposable`, 2.542 dòng — component trung tâm của toàn ứng dụng).
- **DI Injections (9 dịch vụ)**: `IJSRuntime`, `ICampusMapDataService`, `CampusDirectory`, `IDbContextFactory<CampusDbContext>`, `IShortestPathAlgorithm`, `IRoadStatusService`, `IParkingService`, `ILogger<Test>`, `RoadTtlLeaseService`.
- **Chi tiết 4 Tab trong Sidebar**:
  1. **Tab `search` (Tra cứu)**:
     - Ô tìm kiếm liên kết `CampusSearchIndex.Search(searchText)` trả về 3 nhóm: **Phòng khớp từ khóa** (click mở modal + nhảy đúng tầng + highlight mã phòng), **Khoa/Đơn vị khớp** (parse `"tầng X"` từ `OfficeLocation`), và **Địa điểm & Tòa nhà** (click bay tới trên map; nút `ℹ` mở modal).
     - Khối **Tình trạng bãi đỗ xe nhanh** có bộ lọc đối tượng (`Tất cả` / `Học viên` / `Cán bộ`) và nút chuyển nhanh sang tab Đỗ xe.
  2. **Tab `route` (Tìm đường)**:
     - Chọn phương tiện (`walk` / `motorbike` / `car`), điểm A (hỗ trợ `📍 Vị trí của tôi` với mã đặc biệt `__gps_current__`), nút `⇅ Đảo chiều` (chặn đảo nếu A là GPS), điểm B.
     - Hiện danh sách đoạn đường đang sửa/hỏng kèm thời gian đếm ngược từ `RoadTtlLeaseService`.
     - Hiển thị kết quả: Quãng đường, Số điểm giao, ETA, cảnh báo đường vòng (`IsDetour`), cảnh báo hạn chế phương tiện (`AccessNote`), cảnh báo nếu đích là bãi xe đang đầy/đóng (`routeParkingWarning` + nút chuyển bãi 1 chạm), danh sách tên đường đi qua, cụm `<NavigationActionButtons />`, và thẻ gợi ý bãi đỗ Min-Heap (khi đi xe máy/ô tô).
  3. **Tab `parking` (🅿️ Đỗ xe thông minh)**:
     - Chọn loại xe (`motorbike` / `car`) hiện tổng số chỗ trống, chọn đối tượng (`Tất cả` / `Học viên` / `Cán bộ`), chọn điểm A và điểm đến B tùy chọn sau khi gửi xe.
     - Gọi `ParkingService.FindBestParkingAsync`, vẽ 2 chặng (`drawParkingRoute`: lái xe tới bãi `P` + đi bộ nét đứt tới đích `B`).
     - **Tự động chuyển bãi realtime (`parkingAutoRerouteNotice`)**: Khi Admin làm đầy/đóng bãi đang chọn -> `HandleParkingChanged()` tự chạy lại và đổi sang bãi tối ưu kế tiếp!
     - Liệt kê các bãi khả dụng khác và các bãi đã tự động tránh (`ExcludedLots`).
  4. **Tab `faculty` (👨‍🏫 Giảng viên)**:
     - Bộ lọc 7 trường qua `LecturerFilter` (tên, khoa, bộ môn động, tòa/phòng, SĐT, môn học, email).
     - Danh sách thẻ `<details class="teacher-card">` có ảnh đại diện, thông tin liên hệ, nút `Xem bản đồ` và `🧭 Chỉ đường` (`RouteToTeacherAsync` tự chuyển sang tab `route`, đặt `routeTeacher` banner và chọn A là GPS nếu đang trong khuôn viên hoặc `cong-1`).
- **Hệ thống GPS & Turn-by-Turn Navigation**:
  - `ToggleGpsTrackingAsync` / `StopGpsTrackingAsync` / `RecenterGpsAsync` / `UseGpsAsStartAsync`.
  - `StartGpsNavigationAsync` -> `BeginActiveGpsNavigationAsync`: vẽ tuyến không fitView rồi gọi `campusMapLibre.startGpsNavigation(activeMode)`.
  - `[JSInvokable] OnGpsNavProgress`: cập nhật khoảng cách còn lại, hướng rẽ (`GetTurnArrowIcon`, `GetTurnInstructionText`), phát hiện lệch tuyến `offRouteMeters > 15m` (cooldown 3 giây) -> tự tính lại đường (`isGpsRerouting`), và báo đến nơi (`hasArrived`).
  - `[JSInvokable] OnGpsPositionUpdated`: cập nhật vị trí GPS, xử lý hàng đợi gán điểm A / bắt đầu dẫn đường, và tự tính lại tuyến tĩnh nếu di chuyển `>= 8m` trong khuôn viên.
- **Đồng bộ dữ liệu & Realtime Events**:
  - `LoadDirectoryAndBuildingsAsync()`: Đọc từ `CampusDirectory` (`directory.json`), sau đó thử đọc bổ sung phòng/khoa từ SQL Server (nếu sẵn có) vào những tòa chưa có dữ liệu rồi `RebuildSearchIndex()`.
  - Đăng ký 4 sự kiện trong `OnInitializedAsync` và hủy sạch trong `DisposeAsync()`: `RoadStatusService.OnRoadStatusesChanged`, `ParkingService.OnParkingChanged`, `MapDataService.OnBuildingsChanged`, `Store.Changed`.

#### 58. [MapTesting/Components/Pages/Test.razor.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/Components/Pages/Test.razor.css)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: CSS Isolation 796 dòng cho `Test.razor` — `.campus-shell`, `.campus-sidebar` (360px), `.segmented-tabs` (lưới 2x2), `.travel-mode-btn` (màu riêng walk/motorbike/car), `.gps-status-card`, `.gps-nav-banner` (xanh ngọc, xanh lá khi `.arrived`), `.map-legend`, `.faculty-filter-card`, `.teacher-card`, responsive `<= 991.98px`.

---

### Nhóm 10: Frontend JavaScript (`wwwroot/js/` — 3 file)

#### 59. [MapTesting/wwwroot/js/Texture.js](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/js/Texture.js)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - Đối tượng toàn cục `window.campusTextures`.
  - `_seededRandom(seed)`: Park-Miller LCG đảm bảo vân sinh ngẫu nhiên giống nhau giữa các phiên.
  - `register(map)`: Sinh procedural Canvas `ImageData` với `pixelRatio: 2` đăng ký vào MapLibre:
    - `pattern-grass` (256px, mảng cỏ wrap-around liền biên + 1.100 nét lá cỏ).
    - `pattern-flowers` (192px, nền cỏ + 85 bông hoa 5 bảng màu).
    - `pattern-yard` (128px, gạch lát 32px + nhiễu đá + mạch vữa).
    - `pattern-water` (192px, gradient xanh dương + sóng caustics sin/cos).
    - 8 pattern mặt tiền dự phòng `facade-*` (`admin`, `academic`, `dining`, `medical`, `sports`, `parking`, `monument`, `default`).
  - `createArchitecturalTextures(THREE)`: Sinh `THREE.CanvasTexture` (repeat wrapping, `anisotropy = 8`, sRGB):
    - `facades` (512px): 4 tầng x 4 ô cửa sổ, gờ phân tầng, khung nhôm, kính phản chiếu trời, ánh sáng đèn vàng ngẫu nhiên (`warmLights`).
    - `roofs` (256px): `terracotta`, `slate`, `cobalt` (ngói xếp lớp) và `concrete` (mái bê tông có mạch khe).

#### 60. [MapTesting/wwwroot/js/Campus3DLayer.js](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/js/Campus3DLayer.js)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**:
  - `window.Campus3DLayer.create(geojsonData, centerLngLat)` trả về Custom Layer chuẩn MapLibre (`type: 'custom'`, `renderingMode: '3d'`).
  - Hệ tọa độ: Chuyển `[lng, lat]` -> mét cục bộ `(X Đông, Y Bắc, Z Cao)` qua `maplibregl.MercatorCoordinate`; xây dựng `modelMatrix` để gắn khít với phép chiếu Mercator của MapLibre.
  - Ánh sáng 3 điểm: `HemisphereLight` + `DirectionalLight` nắng Tây Nam + `fillLight` xanh nhẹ.
  - `buildBuildings()`:
    - Xử lý đặc biệt `subCategory === 'monument'` (Tượng đài Bác): 2 bậc bệ + trụ obelisk 4 cạnh mạ vàng (`goldMat`).
    - Tòa nhà thường: Bệ đá 0.45m -> Thân `ExtrudeGeometry` dán texture mặt tiền (`repeat 1/12` ~ mỗi ô 12m) -> Gờ mái có bevel (`0.4m`) -> Mái kiến trúc vát nghiêng (`createHippedRoofGeometry`) theo loại (`admin`: cobalt, `academic/dining/medical`: terracotta, `sports/parking`: slate, còn lại: mái bằng + 2 khối HVAC).
    - `setHoveredBuilding(nextId)`: Đổi màu `emissive` (`0x3b2f00`) khi rê chuột vào tòa nhà.
  - `buildGrassAndFoliage()`:
    - **22.000 sợi cỏ 3D** (`InstancedMesh`, 2 đốt vát nhọn) với custom GLSL `ShaderMaterial` tạo sóng gió theo tọa độ thế giới & `uTime`, gradient màu từ gốc tối đến ngọn sáng.
    - **Tối đa 900 bông hoa 3D** (`DodecahedronGeometry`) trong `flower_garden`.
    - **Cây xanh 3D** (`InstancedMesh` thân trụ + tán lá 2 tầng `IcosahedronGeometry`) trong `orchard` và ven bãi cỏ, giữ khoảng cách tối thiểu 4.8m giữa các gốc.
  - `onAdd` / `render` / `onRemove`: Chia sẻ WebGL context với MapLibre (`autoClear = false`, `resetState()`, clear depth buffer).

#### 61. [MapTesting/wwwroot/js/MapLibre.js](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/js/MapLibre.js)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết 1.773 dòng của `window.campusMapLibre`**:
  - **Cấu hình bản đồ**: tâm `[106.0991531, 21.0414926]`, `zoom: 17.0` (`15.5..22`), `pitch: 50` (`maxPitch: 85`), `defaultBearing: -11.66°` (xoay khuôn viên thẳng đứng mà vẫn giữ tọa độ GPS thật), khóa `maxBounds` từ metadata GeoJSON (+0.0012° lề).
  - **18+ Layer xếp chồng theo thứ tự vẽ**:
    - Nền (`bg`) -> Sân bãi & viền (`campus-yards`, `campus-yards-outline`) -> Cỏ & Vườn hoa (`campus-green`, `campus-flower-garden`) -> Mặt nước & viền (`campus-water`, `campus-water-outline`) -> Đường 3 lớp (`campus-roads-casing`, `campus-roads`, `campus-roads-dash`) -> Đường hover (`campus-road-hover`) -> Đường chặn (`campus-blocked-casing`, `campus-blocked-line`) -> Tuyến Dijkstra (`campus-route-casing`, `campus-route-line-dashed`, `campus-route-line-solid`) -> Chặng đi bộ bãi xe (`campus-route-walk-casing`, `campus-route-walk-line`) -> Bóng tòa nhà (`campus-building-shadows`) -> Khối 3D MapLibre ẩn để bắt raycast click/hover (`campus-buildings-3d`, `campus-building-roofs`) -> Lớp Three.js (`campus-3d-world`) -> Cổng (`campus-gates`).
  - **Bỏ qua sân phụ (`ignoredYardIds`)**: 4 sân quanh Nhà ăn vẫn vẽ nền nhưng không nhận click hay gắn nhãn.
  - **Chặn đường & Road Pick Mode**: `setRoadPickMode`, `setBlockedRoads`, `flyToRoad`, `_syncBlockedRoadsLayer` (badge màu theo `damaged`/`closed`/`maintenance` + popup lý do khi bấm ở chế độ thường, hoặc gọi `OnRoadClicked` ở chế độ Admin).
  - **Phân quyền trực quan theo phương tiện (`_applyTravelModeStyle`)**: Khi chọn `car`/`motorbike`, làm mờ các đoạn đường chỉ dành cho đi bộ (`line-opacity: 0.45..0.48`) và đổi màu tuyến đường (đi bộ: nét đứt đỏ `#E01A24`; xe máy: nét liền cam `#D97706`; ô tô: nét liền xanh `#0076BE`).
  - **Bãi đỗ xe (`setParkingStatuses`, `drawParkingRoute`)**: Gắn badge màu realtime (đóng/không hỗ trợ/đầy/sắp đầy/còn chỗ) và vẽ tuyến 2 chặng (`A -> P -> B`).
  - **Mô phỏng 3D (`startNavigation`, `stopNavigation`)**: Dùng `requestAnimationFrame` chạy mũi tên SVG trên tuyến ở góc camera `pitch: 76`, `zoom: 20.2`, nội suy góc mượt `_lerpAngle`, gọi `OnNavigationEnded` khi tới đích.
  - **Động cơ GPS thực tế 2 tầng**:
    - `startGpsTracking()`: Bắt đầu bằng `enableHighAccuracy: true`, tự fallback sang `false` (Wi-Fi/mạng) nếu gặp lỗi code 2/3 trên PC/laptop; kiểm tra Secure Context; tự tắt `gpsFollowCamera` khi người dùng kéo tay bản đồ (`dragstart`).
    - **Tầng 1 — Bộ lọc Kalman 2D (`_filterGpsWithKalman`)**: Loại bỏ gói nhiễu đột biến (accuracy > 60m hoặc bước nhảy > 35m với vận tốc > 22 m/s, tối đa 2 lần liên tiếp), dự đoán phương sai theo phương tiện (`qMps = 7.0` cho xe, `2.2` cho đi bộ), cập nhật Kalman Gain $K \in [0.15, 1.0]$, vùng chết đứng yên `< 1.2m` chống trôi chấm xanh.
    - **Tầng 2 — Smart Snap-to-Road (`_applySmartSnapToRoad`)**:
      - Đang dẫn đường GPS: hút cứng lên tuyến nếu lệch $\le 15\text{m}$, pha trộn mềm trong $15\text{m}..22\text{m}$, hút vào đường khuôn viên gần nhất ($\le 18\text{m}$) khi lệch xa chờ reroute.
      - Xem bản đồ thường: chỉ hút vào đường ($\le 12\text{m}$) khi đang di chuyển rõ ràng (`speed >= 0.8 m/s`); đứng trong phòng/sân giữ nguyên tọa độ Kalman.
    - **Turn-by-Turn (`_projectOntoRoute`, `_applyGpsNavigationTick`)**: Cắt dần đoạn đường đã đi, phát hiện góc rẽ $\ge 28^\circ$ (`left`/`right`/`uturn` nếu $\ge 135^\circ$), xoay camera + mũi tên hướng, báo đến đích khi `remainingMeters <= 14 && offRouteMeters <= 25`, gửi `OnGpsNavProgress` về Blazor.

---

### Nhóm 11: Frontend CSS & Bootstrap (`wwwroot/` — 6 file)

#### 62. [MapTesting/wwwroot/app.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/app.css)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: Design tokens thương hiệu Học viện (`--brand-blue: #0076BE`, `--brand-blue-deep: #003A63`, `--brand-red: #E01A24`, surfaces, shadows, `--topbar-height: 60px`), override các biến `--bs-*` của Bootstrap, shim `.bg-primary-subtle`, focus ring, validation, và `.blazor-error-boundary`.

#### 63. [MapTesting/wwwroot/css/campus-shared.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/css/campus-shared.css)
- **Trạng thái comment**: Đã ghi comment đầu file.
- **Chi tiết**: CSS dùng chung được nạp ở `App.razor`: `.brand-accent-bar`, `.search-box`, `.modern-input`/`.modern-btn`/`.btn-soft-danger`, `.custom-scroll`, `.campus-map-wrap`, `.map-controls-stack`, `.admin-shell`/`.admin-topbar`/`.admin-main-tabs`/`.admin-card`, và toàn bộ style/animation của chấm xanh GPS (`.gps-user-marker`, `.gps-core-dot`, `.gps-pulse-ring`, `.gps-heading-cone`, `@keyframes gpsPulse`, `gpsBlink`).

#### 64. [MapTesting/wwwroot/css/campus-admin.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/css/campus-admin.css)
- **Trạng thái comment**: Đã ghi comment đầu file đánh dấu `[LEGACY]`.
- **Lưu ý**: **Không được import trong `App.razor`**. Là bản CSS cũ của trang Admin (bao gồm modal xác nhận xóa cũ `.confirm-modal-*`) trước khi chuyển sang CSS Isolation.

#### 65. [MapTesting/wwwroot/css/campus-map.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/css/campus-map.css)
- **Trạng thái comment**: Đã ghi comment đầu file đánh dấu `[LEGACY]`.
- **Lưu ý**: **Không được import trong `App.razor`**. Là bản CSS cũ của `Test.razor` + `BuildingDetailModal` (còn giữ `.segmented-tabs` 3 cột thay vì lưới 2x2 mới).

#### 66. [MapTesting/wwwroot/bootstrap/bootstrap.min.css](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/bootstrap/bootstrap.min.css)
- **Trạng thái comment**: Thư viện bên thứ 3 nén (không sửa).
- **Chi tiết**: **Bootstrap v5.1.0** bản minified (162 KB). Chú ý một số utility class Bootstrap 5.3 như `*-subtle` / `*-emphasis` không tồn tại sẵn trong phiên bản này.

#### 67. [MapTesting/wwwroot/bootstrap/bootstrap.min.css.map](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/bootstrap/bootstrap.min.css.map)
- **Trạng thái comment**: Source map bên thứ 3 (không sửa).
- **Chi tiết**: Source map CSS (449 KB) phục vụ debug CSS Bootstrap v5.1.0 trên DevTools.

---

### Nhóm 12: Dữ Liệu JSON (`lecturers.json`, `App_Data/`, `wwwroot/data/` — 5 file)

> *(Lưu ý: Theo chuẩn JSON, không chèn comment trực tiếp vào các file `.json` để tránh lỗi parse của `System.Text.Json`.)*

#### 68. [MapTesting/lecturers.json](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/lecturers.json)
- **Vai trò**: Dữ liệu mẫu (seed) danh bạ 3 giảng viên khởi tạo lần đầu cho `CampusDirectory` khi chưa tồn tại `App_Data/directory.json`:
  - `TS. Nguyễn Văn An` (CNTT / CNPM, `nha-d3`, Phòng 302 · Tầng 3)
  - `ThS. Đặng Thu Hà` (CNTT / Mạng máy tính, `nha-d2`, Phòng 201 · Tầng 2)
  - `ThS. Trần Minh An` (Ngoại ngữ / Tiếng Anh, `nha-e1`, Phòng 102 · Tầng 1)

#### 69. [MapTesting/App_Data/road-ttl-leases.json](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/App_Data/road-ttl-leases.json)
- **Vai trò**: Lưu trạng thái thời hạn hiệu lực (TTL) của các đoạn đường bị chặn bởi `RoadTtlLeaseService`.
- **Dữ liệu hiện tại**: 2 đoạn đường (`road-44` Đường trục Tây Bắc và `road-21` Đường trục chính giữa B4D14), `Preset: 2` (`Hours2`), hết hạn lúc `2026-12-24T22:59:03+07:00`.

#### 70. [MapTesting/wwwroot/data/campus-smart-map.json](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/data/campus-smart-map.json)
- **Vai trò**: Nguồn dữ liệu địa lý & đồ thị định tuyến trung tâm (385 KB), đọc bởi cả Backend (`CampusMapDataService`) và Frontend (`MapLibre.js` + `Campus3DLayer.js`).
- **Cấu trúc GeoJSON `FeatureCollection`**:
  - `metadata`: Chứa `bounds`, `defaultCenter` (`[106.0991531, 21.0414926]`)...
  - `routingGraph`: **55 nút (`nodes`)** và **74 cạnh (`edges`)** gồm:
    - `external_road`: 4 cạnh
    - `main_road`: 24 cạnh
    - `walkway`: 46 cạnh
    - Mỗi cạnh có `id`, `from`, `to`, `weight` (mét), `roadType`, `name`, `isBlocked`, `allowedModes`.
  - `features`: **123 đối tượng địa lý**:
    - `road` (74), `building` (30 — gồm 14 `academic`, 4 `parking`, 4 `service`, 3 `admin`, 2 `dining`, 2 `sports`, 1 `medical`, 1 `monument`...), `green` (8 — gồm 5 `grass`, 1 `flower_garden`, 1 `orchard`, 1 `sports_field`), `yard` (4), `water` (4 — 3 `pond`, 1 `pool`), `gate` (2), `boundary` (1).

#### 71. [MapTesting/wwwroot/data/parking-status.json](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/data/parking-status.json)
- **Vai trò**: Trạng thái sức chứa & số xe đang gửi bền vững của `ParkingService`.
- **Dữ liệu hiện tại (4 bãi)**:
  1. `bai-de-xe-can-bo` (`BXCB`, Cán bộ & Giảng viên): Xe máy 50/50 (đầy), Ô tô 20/20 (đầy).
  2. `bai-de-xe-dong` (`BXDB`, Học viên & Khách): Xe máy 74/120 (trống 46), Ô tô 3/8 (trống 5).
  3. `nha-xe-1` (`NX1`, Học viên & Khách): Xe máy 74/120 (trống 46), Ô tô 3/8 (trống 5).
  4. `nha-xe-2` (`NX2`, Học viên & Khách): Xe máy 74/120 (trống 46), Ô tô 3/8 (trống 5).
- **Lưu ý**: File vẫn chứa 2 trường cũ `MotorbikeAvailable` và `CarAvailable` (hiện bị bỏ qua khi serialize mới nhờ `[JsonIgnore]`), chưa có `AllowMotorbike`/`AllowCar` (mặc định `true` khi đọc).

#### 72. [MapTesting/wwwroot/data/road-statuses.json](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/data/road-statuses.json)
- **Vai trò**: Lưu danh sách đoạn đường đang chặn bởi `RoadStatusService`.
- **Dữ liệu hiện tại**: 2 bản ghi (`road-21`, `road-44`), `StatusType: "maintenance"`, khớp với `road-ttl-leases.json`.

---

### Nhóm 13: Tài Nguyên Ảnh Tĩnh (`wwwroot/` — 11 file)

#### 73. [MapTesting/wwwroot/favicon.png](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/favicon.png)
- **Dung lượng**: 7,296 bytes. Biểu tượng tab trình duyệt, tham chiếu tại `App.razor` (`favicon.png?v=2`).

#### 74. [MapTesting/wwwroot/images/logo-hoc-vien.png](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/images/logo-hoc-vien.png)
- **Dung lượng**: 81,461 bytes. Logo Học viện KT&CN An ninh, hiển thị trên `MainLayout.razor`, `NavMenu.razor` và huy hiệu nổi `.map-brand-badge` trong `Test.razor`.

#### 75. [MapTesting/wwwroot/images/bac-ho.png](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/images/bac-ho.png)
- **Dung lượng**: 1,880,960 bytes (~1.88 MB). Ảnh minh họa mặc định cho `tuong-dai-bac` (khai báo trong `PlaceDetails.Image()`). *(Gợi ý: có thể nén/chuyển WebP để tải nhanh hơn.)*

#### 76. [MapTesting/wwwroot/images/be-boi.png](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/images/be-boi.png)
- **Dung lượng**: 2,874,629 bytes (~2.87 MB). Ảnh minh họa mặc định cho `be-boi` (khai báo trong `PlaceDetails.Image()`). *(Gợi ý: dung lượng lớn, nên tối ưu nén.)*

#### 77. [MapTesting/wwwroot/images/images.jpg](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/images/images.jpg)
- **Dung lượng**: 59,086 bytes. Không có tham chiếu trực tiếp trong code; dung lượng giống hệt `nha-hieu-bo-1796629379.jpg` (nhiều khả năng là ảnh gốc dự phòng/trùng).

#### 78. [MapTesting/wwwroot/images/buildings/nha-hieu-bo-1796629379.jpg](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/images/buildings/nha-hieu-bo-1796629379.jpg)
- **Dung lượng**: 59,086 bytes. Ảnh đại diện mặc định gán cứng cho tòa `nha-hieu-bo` khi khởi tạo dữ liệu trong `CampusDirectory.cs`.

#### 79–83. Các ảnh đã tải lên trong `wwwroot/images/directory/` (5 file)
- 79. [00cc33da-d1fc-42d1-bb1c-94cf22caa9a0.jpg](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/images/directory/00cc33da-d1fc-42d1-bb1c-94cf22caa9a0.jpg) (284,441 bytes)
- 80. [9ab05774-9872-4280-9b27-1223b63988ec.jpg](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/images/directory/9ab05774-9872-4280-9b27-1223b63988ec.jpg) (186,786 bytes)
- 81. [ba760fe8-e154-4319-81f5-f60a75968107.jpg](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/images/directory/ba760fe8-e154-4319-81f5-f60a75968107.jpg) (236,235 bytes)
- 82. [dd65e2f5-06ba-4e7c-9fc3-888eea7bc7cc.jpg](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/images/directory/dd65e2f5-06ba-4e7c-9fc3-888eea7bc7cc.jpg) (186,786 bytes)
- 83. [fb9eab7f-ee17-470a-beaa-29cd9024c8d2.jpg](file:///E:/Users/PC/source/repos/Project/SmartMap2/MapTesting/wwwroot/images/directory/fb9eab7f-ee17-470a-beaa-29cd9024c8d2.jpg) (236,235 bytes)
- **Ghi chú chung**: Các ảnh đại diện được tải lên qua `BuildingAdminTab.Upload()` (tên sinh bằng `Guid.NewGuid() + ext`). Hiện chưa có `App_Data/directory.json` tham chiếu tới chúng trong thư mục `SmartMap2` (2 cặp có dung lượng trùng nhau 186,786 và 236,235 bytes — tải lên thử nghiệm lặp lại).

---

## ✅ 3. Bảng Kiểm Chứng & Kết Quả Build

- **Tổng số file đã rà soát & ghi chú trong tài liệu**: **83 / 83 file** (100%).
- **Tổng số file mã nguồn/cấu hình đã chèn comment trực tiếp**: **61 file** (`.cs`, `.razor`, `.razor.css`, `.css`, `.js`, `.csproj`, `.csproj.user`, `.slnx`, `.gitattributes`, `.gitignore`).
- **Tổng số file không chèn comment trực tiếp (giữ nguyên toàn vẹn)**: **22 file** (8 file JSON, 2 file Bootstrap minified/map, 11 file ảnh nhị phân, 1 `README.md` — tất cả đã được ghi chú đầy đủ trong tài liệu này).
- **Kiểm tra biên dịch**: `dotnet build MapTesting.slnx --no-restore` -> **Build succeeded (0 Warning(s), 0 Error(s))**.
