/* ============================================================================
 * [NOTE] wwwroot/js/MapLibre.js - Bộ điều khiển bản đồ tương tác chính (`window.campusMapLibre`)
 * - Singleton JS giao tiếp 2 chiều với Blazor (Test.razor & RoadAdminTab.razor) qua `dotNetHelper`.
 * - Các phân hệ chính:
 *   1. `init()` & Layers: Khởi tạo MapLibre GL (tâm [106.0991531, 21.0414926], bearing -11.66°
 *      để khuôn viên thẳng đứng), tải `/data/campus-smart-map.json`, đăng ký texture &
 *      `Campus3DLayer` Three.js, xếp chồng 18+ layer (sân, cỏ, vườn hoa, nước, đường 3 lớp,
 *      đường hover/chặn, tuyến chỉ đường nét đứt/liền, chặng đi bộ bãi xe, bóng & khối 3D ẩn bắt click).
 *   2. Road Pick & Blocked Roads (`setRoadPickMode`, `setBlockedRoads`, `flyToRoad`):
 *      Hỗ trợ Admin click chọn đoạn đường trên map và hiển thị badge/popup lý do chặn đường.
 *   3. Routing & Parking Visualization (`setTravelMode`, `drawRoute`, `drawParkingRoute`,
 *      `setParkingStatuses`, `clearRoute`): Đổi màu/độ mờ mạng đường theo phương tiện,
 *      vẽ ghim A/P/B, vẽ tuyến 2 chặng (lái xe -> bãi đỗ -> đi bộ -> đích) và badge chỗ trống.
 *   4. Camera & Simulation (`toggleStreetView`, `rotateBy`, `zoomBy`, `resetView`, `resetNorth`,
 *      `startNavigation`, `stopNavigation`): Góc nhìn phố pitch 80° và mô phỏng chạy 3D trên tuyến.
 *   5. Real-time GPS Engine (`startGpsTracking`, `_filterGpsWithKalman`, `_applySmartSnapToRoad`,
 *      `startGpsNavigation`, `_projectOntoRoute`, `_applyGpsNavigationTick`, `recenterGps`):
 *      + Web Geolocation API (tự fallback highAccuracy -> Wi-Fi/mạng trên laptop).
 *      + Bộ lọc Kalman 2D loại nhiễu đột biến (outlier rejection + vùng chết 1.2m khi đứng yên).
 *      + Smart Snap-to-Road (hút lên tuyến khi đang dẫn đường <=22m hoặc lên đường gần nhất khi đi).
 *      + Dẫn đường Turn-by-Turn: cắt dần đoạn đường đã đi, phát hiện góc rẽ >=28° (left/right/uturn),
 *        xoay camera theo hướng đi, báo đến đích (<=14m) và gọi ngược Blazor `OnGpsNavProgress`.
 * ============================================================================ */
window.campusMapLibre = {
    map: null,
    mapLoaded: false,
    dotNetHelper: null,
    geojsonData: null,
    _geojsonCache: null,
    _geojsonPromise: null,
    markers: [],
    labelEntries: [],
    routeMarkers: [],
    blockedMarkers: [],
    previewMarkers: [],
    roadAlertEntries: [],
    parkingMarkers: [],
    parkingEntries: [],
    parkingStatuses: [],
    selectedLocationId: null,
    _declutterRaf: null,
    _declutterListenersAttached: false,
    blockedRoadIds: new Set(),
    blockedRoadDetails: new Map(),
    previewRoadIds: new Set(),
    previewRoadDetails: new Map(),
    blockedPopup: null,
    containerId: null,
    hoveredBuildingId: null,
    hoveredRoadId: null,
    custom3DLayer: null,
    isRoadPickMode: false,
    currentTravelMode: 'walk',
    lastRouteCoords: [],
    navMarker: null,
    navAnimId: null,
    isNavigating: false,
    isStreetView: false,
    defaultBearing: -11.66, // Xoay góc camera để khuôn viên hiển thị thẳng đứng mà vẫn giữ nguyên tọa độ GPS thực tế
    gpsWatchId: null,
    isGpsTracking: false,
    gpsFollowCamera: true,
    gpsMarker: null,
    gpsLastPos: null,
    gpsDragListenerAttached: false,
    isGpsNavigating: false,
    gpsNavBearing: null,
    gpsNavMode: 'walk',
    isParkingMultiLegRoute: false,
    _gpsKalman: null,

    // Các ô sân quanh Nhà ăn (giữ nền hiển thị nhưng không nhận click hay gắn nhãn)
    ignoredYardIds: new Set([
        'san-nha-an-tay-bac',
        'san-nha-an-dong-bac',
        'san-nha-an-tay',
        'san-nha-an-dong'
    ]),

    _getGeoJson: function () {
        if (this._geojsonCache) return Promise.resolve(this._geojsonCache);
        if (!this._geojsonPromise) {
            this._geojsonPromise = fetch('/data/campus-smart-map.json')
                .then(res => {
                    if (!res.ok) throw new Error('HTTP ' + res.status);
                    return res.json();
                })
                .then(data => {
                    this._geojsonCache = data;
                    return data;
                })
                .catch(err => {
                    this._geojsonPromise = null;
                    console.error('Không tìm thấy file /data/campus-smart-map.json', err);
                    return null;
                });
        }
        return this._geojsonPromise;
    },

    init: function (elementId, dotNetHelper, initialState) {
        this.dispose();
        this.containerId = elementId;
        this.dotNetHelper = dotNetHelper;
        this.mapLoaded = false;

        // Nhận sẵn trạng thái ban đầu (đường chặn, bãi đỗ, phương tiện) trong 1 lần Interop duy nhất
        if (initialState && typeof initialState === 'object') {
            if (Array.isArray(initialState.blockedRoads)) {
                this.setBlockedRoads(initialState.blockedRoads);
            }
            if (Array.isArray(initialState.parkingStatuses)) {
                this.parkingStatuses = initialState.parkingStatuses;
            }
            if (initialState.travelMode) {
                this.currentTravelMode = initialState.travelMode;
            }
        }

        // Đảm bảo fetch GeoJSON chạy song song ngay lúc MapLibre khởi tạo WebGL context
        const geojsonTask = this._getGeoJson();

        this.map = new maplibregl.Map({
            container: elementId,
            center: [106.0991531, 21.0414926],
            zoom: 17.0,
            minZoom: 15.5,
            maxZoom: 22,
            pitch: 50,
            maxPitch: 85, // Mở khóa góc nhìn sát mặt đất (Street View)
            bearing: this.defaultBearing,
            antialias: true,
            style: {
                version: 8,
                sources: {},
                layers: [
                    {
                        id: 'bg',
                        type: 'background',
                        paint: { 'background-color': '#e4e0d5' }
                    }
                ]
            }
        });

        const currentMap = this.map;
        this.map.on('load', async () => {
            const geojsonData = await geojsonTask;
            if (this.map !== currentMap || !geojsonData) return;
            this.geojsonData = geojsonData;

            // 0. Nạp texture từ Texture.js TRƯỚC khi tạo các layer (bỏ qua 8 facade MapLibre nếu đã có Three.js)
            const hasTextures = Boolean(window.campusTextures);
            const willUse3DWorld = Boolean(window.Campus3DLayer && typeof THREE !== 'undefined');
            if (hasTextures) {
                window.campusTextures.register(this.map, { skipFacades: willUse3DWorld });
            } else {
                console.warn('Chưa nạp Texture.js — đang dùng màu phẳng mặc định.');
            }

            // Ánh sáng xiên tạo chiều sâu khối 3D
            this.map.setLight({
                anchor: 'viewport',
                color: '#fffbeb',
                intensity: 0.45,
                position: [1.5, 210, 45]
            });

            this.map.addSource('campus', {
                type: 'geojson',
                data: geojsonData,
                promoteId: 'id'
            });

            this.map.addSource('route', {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            });

            this.map.addSource('route-walk', {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            });

            this.map.addSource('blocked-roads', {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            });

            this.map.addSource('scheduled-preview-roads', {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            });

            this.map.addSource('road-hover', {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            });

            // 1. Lớp sân bãi (vân gạch lát + viền sân)
            this.map.addLayer({
                id: 'campus-yards',
                type: 'fill',
                source: 'campus',
                filter: ['==', ['get', 'category'], 'yard'],
                paint: hasTextures
                    ? { 'fill-pattern': 'pattern-yard', 'fill-opacity': 0.95 }
                    : { 'fill-color': ['coalesce', ['get', 'color'], '#e2e8f0'], 'fill-opacity': 0.9 }
            });

            this.map.addLayer({
                id: 'campus-yards-outline',
                type: 'line',
                source: 'campus',
                filter: ['==', ['get', 'category'], 'yard'],
                paint: {
                    'line-color': '#cbd5e1',
                    'line-width': 1.2
                }
            });

            // 2a. Lớp thảm cỏ (tách riêng vườn hoa để đổ vân cỏ)
            this.map.addLayer({
                id: 'campus-green',
                type: 'fill',
                source: 'campus',
                filter: ['all', ['==', ['get', 'category'], 'green'], ['!=', ['get', 'subCategory'], 'flower_garden']],
                paint: hasTextures
                    ? { 'fill-pattern': 'pattern-grass', 'fill-opacity': 0.92 }
                    : { 'fill-color': ['coalesce', ['get', 'color'], '#4ade80'], 'fill-opacity': 0.65 }
            });

            // 2b. Lớp Vườn hoa (vân hoa nhiều màu)
            this.map.addLayer({
                id: 'campus-flower-garden',
                type: 'fill',
                source: 'campus',
                filter: ['all', ['==', ['get', 'category'], 'green'], ['==', ['get', 'subCategory'], 'flower_garden']],
                paint: hasTextures
                    ? { 'fill-pattern': 'pattern-flowers', 'fill-opacity': 0.95 }
                    : { 'fill-color': ['coalesce', ['get', 'color'], '#ec4899'], 'fill-opacity': 0.85 }
            });

            // 3. Lớp mặt nước (vân sóng nước + viền thành bể)
            this.map.addLayer({
                id: 'campus-water',
                type: 'fill',
                source: 'campus',
                filter: ['==', ['get', 'category'], 'water'],
                paint: hasTextures
                    ? { 'fill-pattern': 'pattern-water', 'fill-opacity': 0.95 }
                    : { 'fill-color': ['coalesce', ['get', 'color'], '#38bdf8'], 'fill-opacity': 0.85 }
            });

            this.map.addLayer({
                id: 'campus-water-outline',
                type: 'line',
                source: 'campus',
                filter: ['==', ['get', 'category'], 'water'],
                paint: {
                    'line-color': '#bae6fd',
                    'line-width': 2
                }
            });

            // 4. Lớp đường 2 lớp co giãn theo tỷ lệ zoom
            this.map.addLayer({
                id: 'campus-roads-casing',
                type: 'line',
                source: 'campus',
                filter: ['==', ['get', 'category'], 'road'],
                layout: { 'line-join': 'round', 'line-cap': 'round' },
                paint: {
                    'line-color': '#d6d3cb',
                    'line-width': [
                        'interpolate', ['exponential', 2], ['zoom'],
                        16, ['match', ['get', 'subCategory'], 'external_road', 7.5, 'main_road', 5, 2.8],
                        20, ['match', ['get', 'subCategory'], 'external_road', 120, 'main_road', 80, 44]
                    ]
                }
            });

            this.map.addLayer({
                id: 'campus-roads',
                type: 'line',
                source: 'campus',
                filter: ['==', ['get', 'category'], 'road'],
                layout: { 'line-join': 'round', 'line-cap': 'round' },
                paint: {
                    'line-color': ['match', ['get', 'subCategory'], 'external_road', '#475569', 'main_road', '#64748b', '#94a3b8'],
                    'line-width': [
                        'interpolate', ['exponential', 2], ['zoom'],
                        16, ['match', ['get', 'subCategory'], 'external_road', 6, 'main_road', 3.8, 2],
                        20, ['match', ['get', 'subCategory'], 'external_road', 96, 'main_road', 60, 32]
                    ]
                }
            });

            this.map.addLayer({
                id: 'campus-roads-dash',
                type: 'line',
                source: 'campus',
                filter: ['==', ['get', 'subCategory'], 'external_road'],
                paint: {
                    'line-color': '#f8fafc',
                    'line-width': ['interpolate', ['exponential', 2], ['zoom'], 16, 1, 20, 6],
                    'line-dasharray': [4, 4]
                }
            });

            // 4b. Lớp highlight đoạn đường đang trỏ khi bật chế độ chặn đường trên bản đồ
            this.map.addLayer({
                id: 'campus-road-hover',
                type: 'line',
                source: 'road-hover',
                layout: { 'line-join': 'round', 'line-cap': 'round' },
                paint: {
                    'line-color': '#F97316',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 16, 7, 20, 16],
                    'line-opacity': 0.72
                }
            });

            // 4b. Lớp xem trước các tuyến đường có lịch chặn sắp tới (không chặn GPS snap)
            this.map.addLayer({
                id: 'campus-preview-casing',
                type: 'line',
                source: 'scheduled-preview-roads',
                layout: { 'line-join': 'round', 'line-cap': 'round' },
                paint: {
                    'line-color': '#EDE9FE',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 16, 8, 20, 24],
                    'line-opacity': 0.92
                }
            });

            this.map.addLayer({
                id: 'campus-preview-line',
                type: 'line',
                source: 'scheduled-preview-roads',
                layout: { 'line-join': 'round', 'line-cap': 'round' },
                paint: {
                    'line-color': '#7C3AED',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 16, 4, 20, 13],
                    'line-dasharray': [2, 1.5]
                }
            });

            // 4c. Lớp hiển thị các đoạn đường đang bị chặn (sửa chữa / hỏng)
            this.map.addLayer({
                id: 'campus-blocked-casing',
                type: 'line',
                source: 'blocked-roads',
                layout: { 'line-join': 'round', 'line-cap': 'round' },
                paint: {
                    'line-color': '#FEF08A',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 16, 8, 20, 26],
                    'line-opacity': 0.95
                }
            });

            this.map.addLayer({
                id: 'campus-blocked-line',
                type: 'line',
                source: 'blocked-roads',
                layout: { 'line-join': 'round', 'line-cap': 'round' },
                paint: {
                    'line-color': '#DC2626',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 16, 4.5, 20, 15],
                    'line-dasharray': [1.4, 1.2]
                }
            });

            // 5. Lớp tuyến chỉ đường Dijkstra (nét đứt cho Đi bộ, nét liền cho Xe máy / Ô tô)
            this.map.addLayer({
                id: 'campus-route-casing',
                type: 'line',
                source: 'route',
                layout: { 'line-join': 'round', 'line-cap': 'round' },
                paint: {
                    'line-color': '#ffffff',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 16, 6.5, 20, 15],
                    'line-opacity': 0.95
                }
            });

            this.map.addLayer({
                id: 'campus-route-line-dashed',
                type: 'line',
                source: 'route',
                layout: { 'line-join': 'round', 'line-cap': 'round', 'visibility': 'visible' },
                paint: {
                    'line-color': '#E01A24',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 16, 3.8, 20, 8.5],
                    'line-dasharray': [2, 1.5]
                }
            });

            this.map.addLayer({
                id: 'campus-route-line-solid',
                type: 'line',
                source: 'route',
                layout: { 'line-join': 'round', 'line-cap': 'round', 'visibility': 'none' },
                paint: {
                    'line-color': '#0076BE',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 16, 4.2, 20, 9.5]
                }
            });

            // 5b. Chặng đi bộ tiếp từ bãi đỗ xe tới tòa nhà đích (nét đứt đỏ)
            this.map.addLayer({
                id: 'campus-route-walk-casing',
                type: 'line',
                source: 'route-walk',
                layout: { 'line-join': 'round', 'line-cap': 'round' },
                paint: {
                    'line-color': '#ffffff',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 16, 6, 20, 14],
                    'line-opacity': 0.92
                }
            });

            this.map.addLayer({
                id: 'campus-route-walk-line',
                type: 'line',
                source: 'route-walk',
                layout: { 'line-join': 'round', 'line-cap': 'round' },
                paint: {
                    'line-color': '#E01A24',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 16, 3.6, 20, 8],
                    'line-dasharray': [2, 1.5]
                }
            });

            // 6a. Bóng đổ tòa nhà xuống mặt sân
            this.map.addLayer({
                id: 'campus-building-shadows',
                type: 'fill',
                source: 'campus',
                filter: ['==', ['get', 'category'], 'building'],
                paint: {
                    'fill-color': '#0f172a',
                    'fill-opacity': 0.22,
                    'fill-translate': [6, 6],
                    'fill-translate-anchor': 'viewport'
                }
            });

            // 6b. Lớp mô hình 3D Three.js (tòa nhà chi tiết + cỏ 3D + hoa & cây xanh)
            this.custom3DLayer = (window.Campus3DLayer && typeof THREE !== 'undefined')
                ? window.Campus3DLayer.create(geojsonData, [106.0991531, 21.0414926])
                : null;
            const has3DWorld = Boolean(this.custom3DLayer);

            // 6c. Thân tòa nhà 3D (làm lớp bắt click/hover vô hình khi đã có mô hình Three.js)
            this.map.addLayer({
                id: 'campus-buildings-3d',
                type: 'fill-extrusion',
                source: 'campus',
                filter: ['==', ['get', 'category'], 'building'],
                paint: (hasTextures && !has3DWorld)
                    ? {
                        'fill-extrusion-pattern': [
                            'match', ['get', 'subCategory'],
                            'admin', 'facade-admin',
                            'academic', 'facade-academic',
                            'dining', 'facade-dining',
                            'medical', 'facade-medical',
                            'sports', 'facade-sports',
                            'parking', 'facade-parking',
                            'monument', 'facade-monument',
                            'facade-default'
                        ],
                        'fill-extrusion-height': ['coalesce', ['get', 'height'], 8],
                        'fill-extrusion-base': 0,
                        'fill-extrusion-opacity': 0.96,
                        'fill-extrusion-vertical-gradient': true
                    }
                    : {
                        'fill-extrusion-color': ['coalesce', ['get', 'color'], '#3b82f6'],
                        'fill-extrusion-height': ['coalesce', ['get', 'height'], 8],
                        'fill-extrusion-base': 0,
                        'fill-extrusion-opacity': has3DWorld ? 0 : 0.94,
                        'fill-extrusion-vertical-gradient': true
                    }
            });

            // 6d. Mái nhà (giữ lại làm vùng bắt chuột/hover, ẩn khi đã có mái Three.js)
            this.map.addLayer({
                id: 'campus-building-roofs',
                type: 'fill-extrusion',
                source: 'campus',
                filter: ['==', ['get', 'category'], 'building'],
                paint: {
                    'fill-extrusion-color': [
                        'case',
                        ['boolean', ['feature-state', 'hover'], false],
                        '#facc15',
                        [
                            'match', ['get', 'subCategory'],
                            'admin', '#1e3a8a',
                            'dining', '#b91c1c',
                            'medical', '#991b1b',
                            'sports', '#0e7490',
                            'monument', '#b45309',
                            'parking', '#5b21b6',
                            '#e2e8f0'
                        ]
                    ],
                    'fill-extrusion-base': ['coalesce', ['get', 'height'], 8],
                    'fill-extrusion-height': ['+', ['coalesce', ['get', 'height'], 8], 0.9],
                    'fill-extrusion-opacity': has3DWorld ? 0 : 0.98
                }
            });

            if (has3DWorld) {
                this.map.addLayer(this.custom3DLayer);
            }

            // 7. Lớp Cổng ra vào
            this.map.addLayer({
                id: 'campus-gates',
                type: 'circle',
                source: 'campus',
                filter: ['==', ['get', 'category'], 'gate'],
                paint: {
                    'circle-radius': ['interpolate', ['linear'], ['zoom'], 16, 7, 20, 12],
                    'circle-color': '#16a34a',
                    'circle-stroke-width': 2.5,
                    'circle-stroke-color': '#ffffff'
                }
            });

            // 8. Gắn nhãn tên cho tòa nhà, cổng và các khu vực tiêu biểu
            this._renderMarkers(geojsonData);

            // 9. Khóa khung nhìn vào khuôn viên & phóng vừa khít
            if (geojsonData.metadata?.bounds) {
                const [[minLng, minLat], [maxLng, maxLat]] = geojsonData.metadata.bounds;
                const pad = 0.0012;

                this.map.setMaxBounds([
                    [minLng - pad, minLat - pad],
                    [maxLng + pad, maxLat + pad]
                ]);

                this.map.fitBounds(geojsonData.metadata.bounds, {
                    padding: 12,
                    pitch: 50,
                    bearing: this.defaultBearing,
                    duration: 0
                });
            }

            this.mapLoaded = true;
            this._attachDeclutterListeners();
            this._syncBlockedRoadsLayer();
            this._syncParkingLayer();
            this._applyTravelModeStyle(this.currentTravelMode);
            this._scheduleDeclutter();
            if (this.isRoadPickMode) {
                this.map.getCanvas().style.cursor = 'crosshair';
            }

            // 10. Tương tác click: chọn đường chặn (khi bật chế độ) HOẶC mở chi tiết tòa nhà
            const interactiveLayers = ['campus-building-roofs', 'campus-buildings-3d', 'campus-gates', 'campus-yards', 'campus-water'];
            const roadPickLayers = ['campus-blocked-line', 'campus-roads', 'campus-roads-casing'];

            this.map.on('click', (e) => {
                if (this.isRoadPickMode) {
                    const roadHits = this.map.queryRenderedFeatures(e.point, { layers: roadPickLayers });
                    const hit = roadHits.find(f => f.properties?.id);
                    if (hit && this.dotNetHelper) {
                        this.dotNetHelper.invokeMethodAsync('OnRoadClicked', hit.properties.id);
                    }
                    return;
                }

                const features = this.map.queryRenderedFeatures(e.point, { layers: interactiveLayers });
                const target = features.find(f => !this.ignoredYardIds.has(f.properties?.id));
                if (!target) return;

                if (this.dotNetHelper) {
                    this.dotNetHelper.invokeMethodAsync('OnLocationSelected', target.properties.id);
                }
            });

            // Hiệu ứng con trỏ & làm sáng đường/mái tòa nhà khi hover
            this.map.on('mousemove', (e) => {
                if (this.isRoadPickMode) {
                    const roadHits = this.map.queryRenderedFeatures(e.point, { layers: roadPickLayers });
                    const hit = roadHits.find(f => f.properties?.id);
                    const nextRoadId = hit ? hit.properties.id : null;
                    this.map.getCanvas().style.cursor = nextRoadId ? 'pointer' : 'crosshair';

                    if (this.hoveredRoadId !== nextRoadId) {
                        this.hoveredRoadId = nextRoadId;
                        const hoverFeatures = nextRoadId
                            ? (this.geojsonData?.features || []).filter(f => f.properties?.category === 'road' && f.properties?.id === nextRoadId)
                            : [];
                        if (this.map.getSource('road-hover')) {
                            this.map.getSource('road-hover').setData({
                                type: 'FeatureCollection',
                                features: hoverFeatures
                            });
                        }
                    }
                    return;
                }

                const features = this.map.queryRenderedFeatures(e.point, { layers: interactiveLayers });
                const target = features.find(f => !this.ignoredYardIds.has(f.properties?.id));
                this.map.getCanvas().style.cursor = target ? 'pointer' : '';

                const buildingHit = features.find(f => f.properties?.category === 'building');
                const nextHoverId = buildingHit ? buildingHit.properties.id : null;

                if (this.hoveredBuildingId !== nextHoverId) {
                    if (this.hoveredBuildingId) {
                        this.map.setFeatureState({ source: 'campus', id: this.hoveredBuildingId }, { hover: false });
                    }
                    if (nextHoverId) {
                        this.map.setFeatureState({ source: 'campus', id: nextHoverId }, { hover: true });
                    }
                    this.custom3DLayer?.setHoveredBuilding(nextHoverId);
                    this.hoveredBuildingId = nextHoverId;
                    this._scheduleDeclutter();
                }
            });
        });
    },

    // ==================== CHẶN ĐƯỜNG & CHẾ ĐỘ PHƯƠNG TIỆN ====================
    setRoadPickMode: function (enabled) {
        this.isRoadPickMode = Boolean(enabled);
        if (!this.map) return;

        this.map.getCanvas().style.cursor = this.isRoadPickMode ? 'crosshair' : '';
        if (!this.isRoadPickMode) {
            this.hoveredRoadId = null;
            if (this.map.getSource('road-hover')) {
                this.map.getSource('road-hover').setData({ type: 'FeatureCollection', features: [] });
            }
        }
    },

    setBlockedRoads: function (...args) {
        const items = (args.length === 1 && Array.isArray(args[0])) ? args[0] : args.flat();
        this.blockedRoadIds = new Set();
        this.blockedRoadDetails = new Map();
        this.previewRoadIds = new Set();
        this.previewRoadDetails = new Map();
        items.forEach(item => {
            if (typeof item === 'string') {
                this.blockedRoadIds.add(item);
            } else if (item && (item.roadId || item.RoadId)) {
                const id = item.roadId || item.RoadId;
                const isPreview = Boolean(item.isPreview || item.IsPreview);
                const detail = {
                    statusType: item.statusType || item.StatusType || 'maintenance',
                    statusLabel: item.statusLabel || item.StatusLabel || '',
                    reason: item.reason || item.Reason || '',
                    isScheduled: Boolean(item.isScheduled || item.IsScheduled),
                    scheduleWindow: item.scheduleWindow || item.ScheduleWindow || '',
                    scheduleName: item.scheduleName || item.ScheduleName || '',
                    isPreview
                };
                if (isPreview) {
                    if (!this.blockedRoadIds.has(id)) {
                        this.previewRoadIds.add(id);
                        this.previewRoadDetails.set(id, detail);
                    }
                } else {
                    this.blockedRoadIds.add(id);
                    this.blockedRoadDetails.set(id, detail);
                    this.previewRoadIds.delete(id);
                    this.previewRoadDetails.delete(id);
                }
            }
        });
        this._syncBlockedRoadsLayer();
    },

    flyToRoad: function (roadId) {
        if (!this.map || !this.geojsonData) return;
        const f = (this.geojsonData.features || []).find(
            x => x.properties?.category === 'road' && x.properties?.id === roadId
        );
        const coords = f?.geometry?.coordinates;
        if (!Array.isArray(coords) || coords.length < 2) return;
        const mid = [
            (coords[0][0] + coords[coords.length - 1][0]) / 2,
            (coords[0][1] + coords[coords.length - 1][1]) / 2
        ];
        this.map.flyTo({ center: mid, zoom: 19.3, pitch: this.map.getPitch() > 5 ? 45 : 0, duration: 750 });
    },

    _syncBlockedRoadsLayer: function () {
        if (!this.map || !this.mapLoaded || !this.geojsonData) return;

        const blockedFeatures = (this.geojsonData.features || []).filter(
            f => f.properties?.category === 'road' && this.blockedRoadIds.has(f.properties?.id)
        );
        const previewFeatures = (this.geojsonData.features || []).filter(
            f => f.properties?.category === 'road' && this.previewRoadIds.has(f.properties?.id)
        );

        if (this.map.getSource('blocked-roads')) {
            this.map.getSource('blocked-roads').setData({
                type: 'FeatureCollection',
                features: blockedFeatures
            });
        }

        if (this.map.getSource('scheduled-preview-roads')) {
            this.map.getSource('scheduled-preview-roads').setData({
                type: 'FeatureCollection',
                features: previewFeatures
            });
        }

        if (this.blockedPopup) {
            this.blockedPopup.remove();
            this.blockedPopup = null;
        }
        this.blockedMarkers.forEach(m => m.remove());
        this.blockedMarkers = [];
        this.previewMarkers.forEach(m => m.remove());
        this.previewMarkers = [];
        this.roadAlertEntries = [];

        const getRoadMidpoint = (f) => {
            const coords = f.geometry?.coordinates;
            if (!Array.isArray(coords) || coords.length < 2) return null;
            const midIdx = Math.floor(coords.length / 2);
            if (coords.length === 2) {
                return [
                    (coords[0][0] + coords[1][0]) / 2,
                    (coords[0][1] + coords[1][1]) / 2
                ];
            }
            return coords[midIdx];
        };

        // Gom cụm các đoạn đường cùng sự kiện/lịch hoặc chặn thủ công kề nhau để chỉ hiện 1 badge gọn gàng
        const buildAlertGroups = (features, detailsMap, isPreview) => {
            const groupedByKey = new Map();
            const manualItems = [];

            features.forEach(f => {
                const mid = getRoadMidpoint(f);
                if (!mid) return;
                const detail = detailsMap.get(f.properties.id) || {};
                const item = { feature: f, detail, mid };

                if (isPreview || detail.isScheduled) {
                    const key = `${isPreview ? 'prev' : 'sched'}|${detail.scheduleName || detail.statusLabel || ''}|${detail.scheduleWindow || ''}`;
                    if (!groupedByKey.has(key)) {
                        groupedByKey.set(key, { isPreview, detail, items: [] });
                    }
                    groupedByKey.get(key).items.push(item);
                } else {
                    manualItems.push(item);
                }
            });

            const groups = Array.from(groupedByKey.values());

            // Gom thêm các đoạn chặn thủ công cùng loại + cùng lý do nằm gần nhau (<= 65m)
            const visited = new Array(manualItems.length).fill(false);
            for (let i = 0; i < manualItems.length; i++) {
                if (visited[i]) continue;
                visited[i] = true;
                const seed = manualItems[i];
                const cluster = [seed];
                for (let j = i + 1; j < manualItems.length; j++) {
                    if (visited[j]) continue;
                    const cand = manualItems[j];
                    if ((cand.detail.statusType || 'maintenance') === (seed.detail.statusType || 'maintenance')
                        && (cand.detail.reason || '') === (seed.detail.reason || '')
                        && this._approxMeters(seed.mid, cand.mid) <= 65) {
                        visited[j] = true;
                        cluster.push(cand);
                    }
                }
                groups.push({ isPreview: false, detail: seed.detail, items: cluster });
            }

            return groups;
        };

        const pickClusterAnchor = (items) => {
            if (items.length === 1) return items[0].mid;
            let sumLng = 0;
            let sumLat = 0;
            items.forEach(it => {
                sumLng += it.mid[0];
                sumLat += it.mid[1];
            });
            const centroid = [sumLng / items.length, sumLat / items.length];
            // Chọn trung điểm của đoạn đường gần tâm cụm nhất để badge nằm ngay trên tuyến đường
            let best = items[0].mid;
            let bestDist = Infinity;
            items.forEach(it => {
                const d = this._approxMeters(centroid, it.mid);
                if (d < bestDist) {
                    bestDist = d;
                    best = it.mid;
                }
            });
            return best;
        };

        const renderGroupMarker = (group) => {
            const { isPreview, detail, items } = group;
            if (!items || items.length === 0) return;

            const anchor = pickClusterAnchor(items);
            const count = items.length;
            const label = detail?.statusLabel || 'Đường đang chặn';
            const reason = detail?.reason || '';
            const type = detail?.statusType || 'maintenance';
            const isScheduled = Boolean(detail?.isScheduled);
            const scheduleWindow = detail?.scheduleWindow || '';
            const scheduleName = detail?.scheduleName || '';

            let badge;
            if (isPreview) {
                const textParts = [scheduleName, scheduleWindow].filter(Boolean);
                const baseText = textParts.length ? textParts.join(' • ') : 'Lịch chặn đường';
                badge = {
                    text: `🗓️ ${baseText}${count > 1 ? ` (${count} đoạn)` : ''}`,
                    bg: '#F5F3FF',
                    color: '#5B21B6',
                    border: '#7C3AED'
                };
            } else if (isScheduled) {
                const schedText = scheduleName && scheduleWindow
                    ? `⏰ ${scheduleName} (${scheduleWindow})`
                    : (scheduleName ? `⏰ ${scheduleName}` : (scheduleWindow ? `⏰ ${scheduleWindow}` : '⏰ Cấm theo lịch'));
                badge = {
                    text: `${schedText}${count > 1 ? ` • ${count} đoạn` : ''}`,
                    bg: '#6D28D9',
                    color: '#FFFFFF',
                    border: '#DDD6FE'
                };
            } else if (type === 'damaged') {
                badge = { text: `⚠️ Đường hỏng${count > 1 ? ` (${count})` : ''}`, bg: '#DC2626', color: '#FFFFFF', border: '#FFFFFF' };
            } else if (type === 'closed') {
                badge = { text: `⛔ Cấm đường${count > 1 ? ` (${count})` : ''}`, bg: '#991B1B', color: '#FFFFFF', border: '#FCA5A5' };
            } else {
                badge = { text: `🚧 Đang sửa${count > 1 ? ` (${count})` : ''}`, bg: '#FEF08A', color: '#B91C1C', border: '#DC2626' };
            }

            const wrapper = document.createElement('div');
            wrapper.className = 'cm-marker-wrap is-interactive';

            const inner = document.createElement('div');
            inner.className = 'cm-marker-inner';
            inner.textContent = badge.text;
            inner.style.cssText =
                `background:${badge.bg};color:${badge.color};border:2px solid ${badge.border};` +
                'padding:3px 10px;border-radius:999px;font-size:11.5px;font-weight:700;white-space:nowrap;' +
                'max-width:240px;overflow:hidden;text-overflow:ellipsis;display:inline-block;' +
                `box-shadow:0 3px 10px ${isPreview ? 'rgba(124,58,237,0.28)' : 'rgba(185,19,28,0.45)'};` +
                'cursor:' + (this.isRoadPickMode ? 'pointer' : 'help') + ';';

            const roadNames = items.map(it => it.feature.properties.name || it.feature.properties.id);
            inner.title = `${isPreview ? '🗓️ Lịch sắp tới - ' : (isScheduled ? '⏰ Đang chặn theo lịch - ' : '')}${scheduleName || label}: ` +
                `${count > 1 ? `${count} đoạn đường (${roadNames.join(', ')})` : roadNames[0]}` +
                `${scheduleWindow ? ' [' + scheduleWindow + ']' : ''}${reason ? ' — ' + reason : ''}`;

            inner.addEventListener('click', (ev) => {
                ev.stopPropagation();
                if (this.isRoadPickMode && count === 1) {
                    if (this.dotNetHelper) {
                        this.dotNetHelper.invokeMethodAsync('OnRoadClicked', items[0].feature.properties.id);
                    }
                    return;
                }

                if (this.blockedPopup) this.blockedPopup.remove();
                const box = document.createElement('div');
                box.style.cssText = 'font-size:12.5px;line-height:1.45;max-width:270px;';

                const titleEl = document.createElement('div');
                titleEl.style.cssText = (isScheduled || isPreview)
                    ? 'font-weight:700;color:#6D28D9;margin-bottom:2px;'
                    : 'font-weight:700;color:#B91C1C;margin-bottom:2px;';
                titleEl.textContent = isPreview
                    ? `🗓️ ${scheduleName || 'Lịch chặn đường'} (sắp tới)`
                    : isScheduled
                        ? `⏰ ${scheduleName || label}`
                        : label;
                box.appendChild(titleEl);

                if (scheduleWindow) {
                    const schedEl = document.createElement('div');
                    schedEl.style.cssText = 'color:#5B21B6;font-weight:600;font-size:11.5px;margin-bottom:3px;';
                    schedEl.textContent = `Khung giờ: ${scheduleWindow}`;
                    box.appendChild(schedEl);
                }

                if (reason) {
                    const noteEl = document.createElement('div');
                    noteEl.style.cssText = 'color:#475569;font-size:11.5px;margin-bottom:4px;';
                    noteEl.textContent = `Ghi chú: ${reason}`;
                    box.appendChild(noteEl);
                }

                const listTitle = document.createElement('div');
                listTitle.style.cssText = 'font-size:11px;font-weight:700;color:#334155;margin-top:4px;';
                listTitle.textContent = count > 1 ? `Phạm vi (${count} đoạn đường):` : 'Đoạn đường:';
                box.appendChild(listTitle);

                const listEl = document.createElement('div');
                listEl.style.cssText = 'display:flex;flex-direction:column;gap:3px;margin-top:3px;max-height:120px;overflow-y:auto;';
                items.forEach(it => {
                    const rId = it.feature.properties.id;
                    const rName = it.feature.properties.name || rId;
                    if (this.isRoadPickMode) {
                        const btn = document.createElement('button');
                        btn.type = 'button';
                        btn.textContent = `• ${rName}`;
                        btn.style.cssText = 'text-align:left;border:1px solid #E2E8F0;background:#F8FAFC;border-radius:6px;padding:3px 7px;font-size:11.5px;color:#0F2942;cursor:pointer;';
                        btn.addEventListener('click', () => {
                            if (this.dotNetHelper) {
                                this.dotNetHelper.invokeMethodAsync('OnRoadClicked', rId);
                            }
                            if (this.blockedPopup) this.blockedPopup.remove();
                        });
                        listEl.appendChild(btn);
                    } else {
                        const row = document.createElement('div');
                        row.style.cssText = 'font-size:11.5px;color:#334155;';
                        row.textContent = `• ${rName}`;
                        listEl.appendChild(row);
                    }
                });
                box.appendChild(listEl);

                this.blockedPopup = new maplibregl.Popup({ offset: 14, closeButton: true })
                    .setLngLat(anchor)
                    .setDOMContent(box)
                    .addTo(this.map);
            });

            wrapper.appendChild(inner);
            const marker = new maplibregl.Marker({ element: wrapper, anchor: 'center' })
                .setLngLat(anchor)
                .addTo(this.map);
            wrapper.style.zIndex = isPreview ? '14' : '16';

            if (isPreview) this.previewMarkers.push(marker);
            else this.blockedMarkers.push(marker);

            this.roadAlertEntries.push({
                marker,
                wrapper,
                inner,
                coord: anchor,
                isPreview,
                priority: isPreview ? 108 : 116,
                size: null
            });
        };

        const activeGroups = buildAlertGroups(blockedFeatures, this.blockedRoadDetails, false);
        const previewGroups = buildAlertGroups(previewFeatures, this.previewRoadDetails, true);
        activeGroups.forEach(renderGroupMarker);
        previewGroups.forEach(renderGroupMarker);

        this._scheduleDeclutter();
    },

    setTravelMode: function (mode) {
        this.currentTravelMode = mode || 'walk';
        this._applyTravelModeStyle(this.currentTravelMode);
    },

    _applyTravelModeStyle: function (mode) {
        if (!this.map || !this.mapLoaded) return;

        // Làm nổi bật mạng đường khả dụng tương ứng phương tiện đang chọn
        if (this.map.getLayer('campus-roads')) {
            if (mode === 'car') {
                this.map.setPaintProperty('campus-roads', 'line-color', [
                    'match', ['get', 'accessClass'],
                    'car', '#334155',
                    '#cbd5e1'
                ]);
                this.map.setPaintProperty('campus-roads', 'line-opacity', [
                    'match', ['get', 'accessClass'],
                    'car', 0.96,
                    0.45
                ]);
            } else if (mode === 'motorbike') {
                this.map.setPaintProperty('campus-roads', 'line-color', [
                    'match', ['get', 'accessClass'],
                    'car', '#475569',
                    'motorbike', '#64748b',
                    '#cbd5e1'
                ]);
                this.map.setPaintProperty('campus-roads', 'line-opacity', [
                    'match', ['get', 'accessClass'],
                    'walk', 0.48,
                    0.95
                ]);
            } else {
                this.map.setPaintProperty('campus-roads', 'line-color', [
                    'match', ['get', 'subCategory'],
                    'external_road', '#475569',
                    'main_road', '#64748b',
                    '#94a3b8'
                ]);
                this.map.setPaintProperty('campus-roads', 'line-opacity', 1);
            }
        }

        // Đồng bộ kiểu nét & màu tuyến đường theo phương tiện
        if (this.map.getLayer('campus-route-line-dashed') && this.map.getLayer('campus-route-line-solid')) {
            if (mode === 'walk') {
                this.map.setLayoutProperty('campus-route-line-dashed', 'visibility', 'visible');
                this.map.setLayoutProperty('campus-route-line-solid', 'visibility', 'none');
            } else {
                const solidColor = mode === 'car' ? '#0076BE' : '#D97706';
                this.map.setPaintProperty('campus-route-line-solid', 'line-color', solidColor);
                this.map.setLayoutProperty('campus-route-line-dashed', 'visibility', 'none');
                this.map.setLayoutProperty('campus-route-line-solid', 'visibility', 'visible');
            }
        }
    },

    setSelectedLocation: function (locationId) {
        this.selectedLocationId = locationId || null;
        this._scheduleDeclutter();
    },

    _attachDeclutterListeners: function () {
        if (!this.map || this._declutterListenersAttached) return;
        const trigger = () => this._scheduleDeclutter();
        this.map.on('move', trigger);
        this.map.on('zoom', trigger);
        this.map.on('rotate', trigger);
        this.map.on('pitch', trigger);
        this.map.on('resize', trigger);
        this._declutterListenersAttached = true;
    },

    _scheduleDeclutter: function () {
        if (!this.map || !this.mapLoaded) return;
        if (this._declutterRaf !== null) return;
        this._declutterRaf = requestAnimationFrame(() => {
            this._declutterRaf = null;
            this._updateMarkerDeclutter();
        });
    },

    _getLabelMeta: function (p) {
        const majorIds = new Set(['nha-hieu-bo', 'hoi-truong-lon', 'nha-an', 'benh-xa', 'thu-vien', 'nha-the-chat']);
        const minorIds = new Set(['kho', 'cang-tin', 'nha-bom', 'be-boi', 'tuong-dai-bac']);

        if (p.category === 'gate') {
            return { tier: 1, minZoom: 0, priority: 95 };
        }
        if (majorIds.has(p.id)) {
            return { tier: 1, minZoom: 0, priority: 85 };
        }
        if (minorIds.has(p.id)) {
            return { tier: 3, minZoom: 17.8, priority: 42 };
        }
        if (p.category === 'building') {
            return {
                tier: 2,
                minZoom: 16.0,
                priority: p.subCategory === 'parking' ? 62 : 70
            };
        }
        return { tier: 2, minZoom: 16.4, priority: 56 };
    },

    _renderMarkers: function (geojsonData) {
        this.markers.forEach(m => m.remove());
        this.markers = [];
        this.labelEntries = [];

        const highlightIds = new Set(['san-chao-co', 'san-dieu-lenh-can-bo', 'vuon-hoa', 'be-boi', 'san-tap-lai-xe-t3']);

        geojsonData.features
            .filter(f => {
                const p = f.properties;
                if (!p || !p.name) return false;
                if (this.ignoredYardIds.has(p.id)) return false;
                return p.category === 'building' || p.category === 'gate' || highlightIds.has(p.id);
            })
            .forEach(f => {
                const p = f.properties;
                const coord = p.center || (f.geometry.type === 'Point' ? f.geometry.coordinates : null);
                if (!coord) return;

                const isGate = p.category === 'gate';
                const isBuilding = p.category === 'building';
                const accent = p.color || '#0076BE';
                const meta = this._getLabelMeta(p);

                const wrapper = document.createElement('div');
                wrapper.className = 'cm-marker-wrap';

                const inner = document.createElement('div');
                inner.className = 'cm-marker-inner';
                inner.textContent = p.name;
                inner.style.cssText = isGate
                    ? 'background:#16a34a;color:#fff;padding:2px 8px;border-radius:999px;font-size:11px;font-weight:700;pointer-events:none;white-space:nowrap;border:1.5px solid #fff;box-shadow:0 2px 6px rgba(0,0,0,0.3);'
                    : isBuilding
                        ? `background:rgba(0,42,74,0.88);color:#fff;padding:2px 6px;border-radius:4px;border-left:3px solid ${accent};font-size:11px;font-weight:600;pointer-events:none;white-space:nowrap;box-shadow:0 2px 5px rgba(0,0,0,0.28);`
                        : 'background:rgba(255,255,255,0.92);color:#0B2540;padding:1px 6px;border-radius:4px;font-size:10px;font-weight:600;pointer-events:none;white-space:nowrap;border:1px solid #C4D5E6;box-shadow:0 1px 3px rgba(0,0,0,0.12);';

                wrapper.appendChild(inner);

                const marker = new maplibregl.Marker({ element: wrapper, anchor: 'center' })
                    .setLngLat(coord)
                    .addTo(this.map);

                wrapper.style.zIndex = isGate ? '9' : (meta.tier === 1 ? '7' : '5');
                this.markers.push(marker);
                this.labelEntries.push({
                    id: p.id,
                    marker,
                    wrapper,
                    inner,
                    coord,
                    isGate,
                    isParkingBuilding: p.subCategory === 'parking',
                    tier: meta.tier,
                    minZoom: meta.minZoom,
                    priority: meta.priority,
                    size: null
                });
            });

        this._scheduleDeclutter();
    },

    _updateMarkerDeclutter: function () {
        if (!this.map || !this.mapLoaded) return;

        const zoom = this.map.getZoom();
        const activeParkingIds = new Set((this.parkingEntries || []).map(e => e.lotId));

        const acceptedBoxes = [];
        const pad = 4;

        const overlaps = (box) => {
            for (let i = 0; i < acceptedBoxes.length; i++) {
                const b = acceptedBoxes[i];
                if (box.x1 < b.x2 && box.x2 > b.x1 && box.y1 < b.y2 && box.y2 > b.y1) {
                    return true;
                }
            }
            return false;
        };

        const measureBox = (entry, fallbackW, fallbackH) => {
            if (!entry.size) {
                const w = entry.inner.offsetWidth || fallbackW;
                const h = entry.inner.offsetHeight || fallbackH;
                entry.size = { w, h };
            }
            const pt = this.map.project(entry.coord);
            const hw = entry.size.w / 2 + pad;
            const hh = entry.size.h / 2 + pad;
            return { x1: pt.x - hw, y1: pt.y - hh, x2: pt.x + hw, y2: pt.y + hh };
        };

        // 0. Dự trữ vùng cho ghim chỉ đường A / P / B
        (this.routeMarkers || []).forEach(m => {
            const lngLat = m.getLngLat?.();
            if (!lngLat) return;
            const pt = this.map.project([lngLat.lng, lngLat.lat]);
            acceptedBoxes.push({ x1: pt.x - 18, y1: pt.y - 18, x2: pt.x + 18, y2: pt.y + 18 });
        });

        const candidates = [];

        // 1. Cảnh báo / Lịch chặn đường (đã gom cụm)
        (this.roadAlertEntries || []).forEach(entry => {
            candidates.push({
                entry,
                priority: entry.priority,
                forceShow: false,
                fallbackW: 140,
                fallbackH: 24
            });
        });

        // 2. Bãi đỗ xe (giữ nguyên style pill cũ, đặt ngay tâm để thay nhãn tòa nhà trùng)
        (this.parkingEntries || []).forEach(entry => {
            const isLocSelected = Boolean(this.selectedLocationId && entry.lotId === this.selectedLocationId);
            const isHighlighted = entry.isSelected || isLocSelected;
            entry.wrapper.style.zIndex = isHighlighted ? '20' : '12';
            candidates.push({
                entry,
                priority: isHighlighted ? 132 : 92,
                forceShow: isHighlighted,
                fallbackW: 110,
                fallbackH: 24
            });
        });

        // 3. Nhãn tòa nhà / cổng / khu vực (ẩn nhãn bãi xe trùng + phân cấp theo zoom)
        (this.labelEntries || []).forEach(entry => {
            const isSelected = Boolean(this.selectedLocationId && entry.id === this.selectedLocationId);
            const isHovered = Boolean(this.hoveredBuildingId && entry.id === this.hoveredBuildingId);

            // Gộp nhãn trùng: đã có pill bãi xe thì ẩn nhãn tòa nhà mặc định của bãi xe đó
            if (entry.isParkingBuilding && activeParkingIds.has(entry.id)) {
                entry.inner.classList.add('is-hidden');
                return;
            }

            if (zoom < entry.minZoom && !isSelected && !isHovered) {
                entry.inner.classList.add('is-hidden');
                return;
            }

            if (isSelected) entry.wrapper.style.zIndex = '22';
            else if (isHovered) entry.wrapper.style.zIndex = '21';
            else entry.wrapper.style.zIndex = entry.isGate ? '9' : (entry.tier === 1 ? '7' : '5');

            candidates.push({
                entry,
                priority: isSelected ? 135 : (isHovered ? 130 : entry.priority),
                forceShow: isSelected || isHovered,
                fallbackW: 72,
                fallbackH: 22
            });
        });

        candidates.sort((a, b) => b.priority - a.priority);

        candidates.forEach(c => {
            const box = measureBox(c.entry, c.fallbackW, c.fallbackH);
            if (c.forceShow || !overlaps(box)) {
                c.entry.inner.classList.remove('is-hidden');
                acceptedBoxes.push(box);
            } else {
                c.entry.inner.classList.add('is-hidden');
            }
        });
    },

    flyTo: function (lng, lat) {
        if (!this.map) return;
        this.map.flyTo({ center: [lng, lat], zoom: 19.6, pitch: 55, duration: 900 });
    },

    setPitch: function (pitch) {
        if (!this.map) return;
        if (pitch === 0) this.isStreetView = false;
        this.map.easeTo({ pitch: pitch, duration: 500 });
    },

    _setLineSource: function (sourceId, coordinates) {
        const src = this.map?.getSource(sourceId);
        if (!src) return;
        const features = Array.isArray(coordinates) && coordinates.length >= 2
            ? [{ type: 'Feature', properties: {}, geometry: { type: 'LineString', coordinates } }]
            : [];
        src.setData({ type: 'FeatureCollection', features });
    },

    _createRoutePin: function (coord, text, bg, title = '', size = 26) {
        const el = document.createElement('div');
        el.textContent = text;
        if (title) el.title = title;
        el.style.cssText =
            `width:${size}px;height:${size}px;border-radius:50%;background:${bg};color:#fff;` +
            'font-weight:800;font-size:12px;display:flex;align-items:center;' +
            'justify-content:center;border:2px solid #fff;box-shadow:0 3px 8px rgba(0,0,0,.38);z-index:25;';
        return new maplibregl.Marker({ element: el }).setLngLat(coord).addTo(this.map);
    },

    _fitRouteBounds: function (coords, padding = 70) {
        if (!this.map || !Array.isArray(coords) || coords.length < 2) return;
        const bounds = coords.reduce(
            (b, c) => b.extend(c),
            new maplibregl.LngLatBounds(coords[0], coords[0])
        );
        this.map.fitBounds(bounds, { padding, maxZoom: 19.5, bearing: this.defaultBearing, duration: 750 });
    },

    drawRoute: function (coordinates, mode, fitView = true) {
        this.clearRoute();
        if (!this.map || !coordinates || coordinates.length < 2) return;
        this.lastRouteCoords = coordinates;
        this.isParkingMultiLegRoute = false;

        if (mode) {
            this.currentTravelMode = mode;
            this._applyTravelModeStyle(mode);
        }

        this._setLineSource('route', coordinates);

        const start = coordinates[0];
        const end = coordinates[coordinates.length - 1];
        if (this.isGpsNavigating) {
            // Khi đang dẫn đường GPS live, ẩn ghim A tĩnh để chấm xanh GPS nổi bật
            this.routeMarkers.push(this._createRoutePin(end, 'B', '#E01A24'));
        } else {
            this.routeMarkers.push(
                this._createRoutePin(start, 'A', '#16a34a'),
                this._createRoutePin(end, 'B', '#E01A24')
            );
        }

        if (fitView && !this.isGpsNavigating) {
            this._fitRouteBounds(coordinates, 70);
        }
        this._scheduleDeclutter();
    },

    clearRoute: function () {
        this.stopNavigation(false);
        this.lastRouteCoords = [];
        this._setLineSource('route', null);
        this._setLineSource('route-walk', null);
        this.routeMarkers.forEach(m => m.remove());
        this.routeMarkers = [];
        this._scheduleDeclutter();
    },

    // ==================== GÓC NHÌN PHỐ (STREET VIEW 3D) ====================
    toggleStreetView: function () {
        if (!this.map) return false;
        this.isStreetView = !this.isStreetView;

        if (this.isStreetView) {
            this.map.easeTo({
                pitch: 80,
                zoom: Math.max(this.map.getZoom(), 20.3),
                duration: 700
            });
        } else {
            this.map.easeTo({
                pitch: 50,
                bearing: this.defaultBearing,
                zoom: 18.0,
                duration: 700
            });
        }
        return this.isStreetView;
    },

    rotateBy: function (deltaDeg) {
        if (!this.map) return;
        this.map.easeTo({
            bearing: this.map.getBearing() + deltaDeg,
            duration: 350
        });
    },

    zoomBy: function (deltaZoom) {
        if (!this.map) return;
        const target = Math.min(22, Math.max(15.5, this.map.getZoom() + deltaZoom));
        this.map.easeTo({ zoom: target, duration: 250 });
    },

    resetView: function (is3D = true) {
        if (!this.map) return;
        this.isStreetView = false;
        const targetPitch = is3D ? 50 : 0;
        const bounds = this.geojsonData?.metadata?.bounds;
        if (bounds) {
            this.map.fitBounds(bounds, { padding: 12, pitch: targetPitch, bearing: this.defaultBearing, duration: 550 });
        } else {
            this.map.easeTo({ center: [106.0991531, 21.0414926], zoom: 17.0, bearing: this.defaultBearing, pitch: targetPitch, duration: 550 });
        }
    },

    resetNorth: function () {
        if (!this.map) return;
        this.isStreetView = false;
        this.map.easeTo({ bearing: this.defaultBearing, pitch: 50, duration: 500 });
    },

    // ==================== NAVIGATOR (DẪN ĐƯỜNG KIỂU GOOGLE MAPS) ====================
    _calcBearing: function (p1, p2) {
        const toRad = d => d * Math.PI / 180;
        const toDeg = r => r * 180 / Math.PI;
        const dLon = toRad(p2[0] - p1[0]);
        const lat1 = toRad(p1[1]);
        const lat2 = toRad(p2[1]);
        const y = Math.sin(dLon) * Math.cos(lat2);
        const x = Math.cos(lat1) * Math.sin(lat2) - Math.sin(lat1) * Math.cos(lat2) * Math.cos(dLon);
        return (toDeg(Math.atan2(y, x)) + 360) % 360;
    },

    _approxMeters: function (p1, p2) {
        const dx = (p2[0] - p1[0]) * 111320 * Math.cos(p1[1] * Math.PI / 180);
        const dy = (p2[1] - p1[1]) * 110720;
        return Math.hypot(dx, dy);
    },

    _lerpAngle: function (a, b, t) {
        const diff = ((b - a + 540) % 360) - 180;
        return (a + diff * t + 360) % 360;
    },

    startNavigation: function (speedMps = 14, mode = 'walk') {
        if (!this.map || !this.lastRouteCoords || this.lastRouteCoords.length < 2) return false;
        this.stopNavigation(false);

        const coords = this.lastRouteCoords;
        const segments = [];
        let totalMeters = 0;

        for (let i = 0; i < coords.length - 1; i++) {
            const len = this._approxMeters(coords[i], coords[i + 1]);
            if (len < 0.2) continue;
            segments.push({
                from: coords[i],
                to: coords[i + 1],
                startDist: totalMeters,
                length: len,
                bearing: this._calcBearing(coords[i], coords[i + 1])
            });
            totalMeters += len;
        }
        if (segments.length === 0) return false;

        const navFill = mode === 'car' ? '#0076BE' : mode === 'motorbike' ? '#D97706' : '#E01A24';
        const navHalo = mode === 'car' ? 'rgba(0,118,190,0.26)' : mode === 'motorbike' ? 'rgba(217,119,6,0.26)' : 'rgba(224,26,36,0.24)';

        const el = document.createElement('div');
        el.innerHTML = `<svg width="34" height="34" viewBox="0 0 36 36">
            <circle cx="18" cy="18" r="16" fill="${navHalo}"/>
            <polygon points="18,4 28,28 18,22 8,28" fill="${navFill}" stroke="#FFFFFF" stroke-width="2.5" stroke-linejoin="round"/>
        </svg>`;

        this.navMarker = new maplibregl.Marker({
            element: el,
            rotationAlignment: 'map',
            pitchAlignment: 'map'
        })
            .setLngLat(segments[0].from)
            .setRotation(segments[0].bearing)
            .addTo(this.map);

        this.isNavigating = true;
        let traveled = 0;
        let currentBearing = segments[0].bearing;
        let lastTime = performance.now();

        const step = (now) => {
            if (!this.isNavigating || !this.map) return;
            const dt = Math.min(0.1, (now - lastTime) / 1000);
            lastTime = now;
            traveled += speedMps * dt;

            if (traveled >= totalMeters) {
                const lastSeg = segments[segments.length - 1];
                this.navMarker.setLngLat(lastSeg.to);
                this.stopNavigation(true);
                return;
            }

            const seg = segments.find(s => traveled <= s.startDist + s.length) || segments[segments.length - 1];
            const ratio = Math.min(1, Math.max(0, (traveled - seg.startDist) / seg.length));

            const lng = seg.from[0] + (seg.to[0] - seg.from[0]) * ratio;
            const lat = seg.from[1] + (seg.to[1] - seg.from[1]) * ratio;

            currentBearing = this._lerpAngle(currentBearing, seg.bearing, 0.12);

            this.navMarker.setLngLat([lng, lat]);
            this.navMarker.setRotation(seg.bearing);
            this.map.jumpTo({
                center: [lng, lat],
                bearing: currentBearing,
                pitch: 76,
                zoom: 20.2
            });

            this.navAnimId = requestAnimationFrame(step);
        };

        this.navAnimId = requestAnimationFrame(step);
        return true;
    },

    stopNavigation: function (notifyBlazor = true) {
        this.isNavigating = false;
        if (this.navAnimId) {
            cancelAnimationFrame(this.navAnimId);
            this.navAnimId = null;
        }
        if (this.navMarker) {
            this.navMarker.remove();
            this.navMarker = null;
        }
        if (notifyBlazor && this.map) {
            this.map.easeTo({ pitch: 50, bearing: this.defaultBearing, zoom: 18.2, duration: 700 });
        }
        if (notifyBlazor && this.dotNetHelper) {
            this.dotNetHelper.invokeMethodAsync('OnNavigationEnded');
        }
    },

    dispose: function (elementId) {
        if (elementId && this.containerId && this.containerId !== elementId) return;
        this.containerId = null;
        if (this.blockedPopup) {
            this.blockedPopup.remove();
            this.blockedPopup = null;
        }
        this.blockedRoadIds = new Set();
        this.blockedRoadDetails = new Map();
        this.previewRoadIds = new Set();
        this.previewRoadDetails = new Map();
        this.stopGpsTracking(false);
        this.stopNavigation(false);
        this.gpsDragListenerAttached = false;
        this.lastRouteCoords = [];
        this.isStreetView = false;
        this.isRoadPickMode = false;
        this.mapLoaded = false;
        this.hoveredBuildingId = null;
        this.hoveredRoadId = null;
        this.custom3DLayer = null;
        if (this._declutterRaf !== null) {
            cancelAnimationFrame(this._declutterRaf);
            this._declutterRaf = null;
        }
        this._declutterListenersAttached = false;
        this.selectedLocationId = null;
        this.markers.forEach(m => m.remove());
        this.markers = [];
        this.labelEntries = [];
        this.routeMarkers.forEach(m => m.remove());
        this.routeMarkers = [];
        this.blockedMarkers.forEach(m => m.remove());
        this.blockedMarkers = [];
        this.previewMarkers.forEach(m => m.remove());
        this.previewMarkers = [];
        this.roadAlertEntries = [];
        this.parkingMarkers.forEach(m => m.remove());
        this.parkingMarkers = [];
        this.parkingEntries = [];
        this.parkingStatuses = [];
        if (this.map) {
            this.map.remove();
            this.map = null;
        }
    },

    setParkingStatuses: function (items) {
        this.parkingStatuses = Array.isArray(items) ? items : [];
        this._syncParkingLayer();
    },

    _syncParkingLayer: function () {
        if (!this.map || !this.mapLoaded || !this.geojsonData) return;
        this.parkingMarkers.forEach(m => m.remove());
        this.parkingMarkers = [];
        this.parkingEntries = [];

        (this.parkingStatuses || []).forEach(p => {
            const id = p.lotId || p.LotId;
            const feature = (this.geojsonData.features || []).find(f => f.properties?.id === id);
            const center = feature?.properties?.center;
            if (!center) return;

            const level = p.statusLevel || p.StatusLevel || 'open';
            const badgeText = p.badgeText || p.BadgeText || '';
            const detailText = p.detailText || p.DetailText || '';
            const isSelected = Boolean(p.isSelected || p.IsSelected);

            const colors = level === 'closed'
                ? { bg: '#334155', border: '#94A3B8' }
                : level === 'unsupported'
                    ? { bg: '#64748B', border: '#CBD5E1' }
                    : level === 'full'
                        ? { bg: '#DC2626', border: '#FECACA' }
                        : level === 'nearly_full'
                            ? { bg: '#D97706', border: '#FEF08A' }
                            : { bg: '#16A34A', border: '#BBF7D0' };

            const selectedStyle = isSelected
                ? 'border:2.5px solid #FFFFFF;box-shadow:0 0 0 3px rgba(22,163,74,0.45),0 4px 14px rgba(0,0,0,0.38);'
                : 'box-shadow:0 3px 10px rgba(0,0,0,0.3);';

            const wrapper = document.createElement('div');
            wrapper.className = 'cm-marker-wrap is-interactive';

            const inner = document.createElement('div');
            inner.className = 'cm-marker-inner';
            inner.textContent = badgeText;
            inner.title = detailText;
            inner.style.cssText =
                `background:${colors.bg};color:#fff;border:2px solid ${colors.border};` +
                'padding:3px 10px;border-radius:999px;font-size:11px;font-weight:700;' +
                `white-space:nowrap;cursor:pointer;${selectedStyle}`;

            wrapper.appendChild(inner);

            inner.addEventListener('click', (e) => {
                e.stopPropagation();
                if (this.dotNetHelper) {
                    this.dotNetHelper.invokeMethodAsync('OnLocationSelected', id);
                }
            });

            const marker = new maplibregl.Marker({ element: wrapper, anchor: 'center' })
                .setLngLat(center)
                .addTo(this.map);
            wrapper.style.zIndex = isSelected ? '20' : '12';

            this.parkingMarkers.push(marker);
            this.parkingEntries.push({
                lotId: id,
                marker,
                wrapper,
                inner,
                coord: center,
                isSelected,
                size: null
            });
        });

        this._scheduleDeclutter();
    },

    drawParkingRoute: function (driveCoords, walkCoords, mode, lotLabel, fitView = true) {
        this.clearRoute();
        if (!this.map) return;

        const hasDrive = Array.isArray(driveCoords) && driveCoords.length >= 2;
        const hasWalk = Array.isArray(walkCoords) && walkCoords.length >= 2;
        if (!hasDrive && !hasWalk) return;
        this.isParkingMultiLegRoute = true;

        const driveMode = mode || 'motorbike';
        this.currentTravelMode = driveMode;
        this._applyTravelModeStyle(driveMode);

        if (hasDrive) this._setLineSource('route', driveCoords);
        if (hasWalk) this._setLineSource('route-walk', walkCoords);

        const allCoords = [];
        if (hasDrive) {
            const start = driveCoords[0];
            const parkEnd = driveCoords[driveCoords.length - 1];
            if (!this.isGpsNavigating) {
                this.routeMarkers.push(this._createRoutePin(start, 'A', '#16a34a', 'Điểm xuất phát', 28));
            }
            this.routeMarkers.push(this._createRoutePin(parkEnd, 'P', '#0076BE', lotLabel || 'Bãi đỗ xe', 28));
            allCoords.push(...driveCoords);
        }

        if (hasWalk) {
            if (!hasDrive) {
                this.routeMarkers.push(this._createRoutePin(walkCoords[0], 'P', '#0076BE', lotLabel || 'Bãi đỗ xe', 28));
            }
            const walkEnd = walkCoords[walkCoords.length - 1];
            this.routeMarkers.push(this._createRoutePin(walkEnd, 'B', '#E01A24', 'Điểm đến', 28));
            allCoords.push(...(hasDrive ? walkCoords.slice(1) : walkCoords));
        }

        this.lastRouteCoords = allCoords;

        if (fitView && !this.isGpsNavigating) {
            this._fitRouteBounds(allCoords, 75);
        }
        this._scheduleDeclutter();
    },

    // ==================== GPS TRACKING (WEB GEOLOCATION API) ====================
    _ensureGpsAccuracyLayer: function () {
        if (!this.map || !this.mapLoaded) return false;
        if (!this.map.getSource('gps-accuracy')) {
            this.map.addSource('gps-accuracy', {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            });
        }
        if (!this.map.getLayer('gps-accuracy-fill')) {
            this.map.addLayer({
                id: 'gps-accuracy-fill',
                type: 'fill',
                source: 'gps-accuracy',
                paint: {
                    'fill-color': '#2563EB',
                    'fill-opacity': 0.14
                }
            });
        }
        if (!this.map.getLayer('gps-accuracy-stroke')) {
            this.map.addLayer({
                id: 'gps-accuracy-stroke',
                type: 'line',
                source: 'gps-accuracy',
                paint: {
                    'line-color': '#2563EB',
                    'line-opacity': 0.45,
                    'line-width': 1.5
                }
            });
        }
        return true;
    },

    _createAccuracyCircleFeature: function (lng, lat, radiusMeters) {
        const clamped = Math.max(3, Math.min(radiusMeters || 15, 250));
        const steps = 48;
        const coords = [];
        const dLat = clamped / 111132;
        const dLng = clamped / (111320 * Math.cos(lat * Math.PI / 180));
        for (let i = 0; i <= steps; i++) {
            const angle = (i / steps) * Math.PI * 2;
            coords.push([
                lng + dLng * Math.cos(angle),
                lat + dLat * Math.sin(angle)
            ]);
        }
        return {
            type: 'Feature',
            geometry: { type: 'Polygon', coordinates: [coords] },
            properties: {}
        };
    },

    _checkCampusProximity: function (lng, lat) {
        const bounds = this.geojsonData?.metadata?.bounds;
        const center = this.geojsonData?.metadata?.defaultCenter || [106.0991531, 21.0414926];
        const distToCenter = this._approxMeters([lng, lat], center);

        if (!bounds) {
            return { isInside: distToCenter <= 500, distanceMeters: distToCenter };
        }
        const [[minLng, minLat], [maxLng, maxLat]] = bounds;
        // Cho phép biên ngoài ~250m quanh ranh giới khuôn viên
        const margin = 0.0023;
        const isInside =
            lng >= (minLng - margin) && lng <= (maxLng + margin) &&
            lat >= (minLat - margin) && lat <= (maxLat + margin);
        return { isInside, distanceMeters: distToCenter };
    },

    _updateGpsVisuals: function (lng, lat, accuracy, heading, isInside) {
        if (!this.map) return;

        // 1. Vòng tròn sai số GPS
        if (this._ensureGpsAccuracyLayer()) {
            const src = this.map.getSource('gps-accuracy');
            if (src) {
                src.setData({
                    type: 'FeatureCollection',
                    features: isInside ? [this._createAccuracyCircleFeature(lng, lat, accuracy)] : []
                });
            }
        }

        // 2. Chấm xanh GPS có hiệu ứng sóng pulse (+ mũi tên hướng nếu có heading)
        if (!this.gpsMarker) {
            const el = document.createElement('div');
            el.className = 'gps-user-marker';
            el.innerHTML =
                '<div class="gps-pulse-ring"></div>' +
                '<div class="gps-heading-cone" style="display:none;"></div>' +
                '<div class="gps-core-dot"></div>';
            this.gpsMarker = new maplibregl.Marker({
                element: el,
                anchor: 'center',
                rotationAlignment: 'map'
            }).setLngLat([lng, lat]).addTo(this.map);
        } else {
            this.gpsMarker.setLngLat([lng, lat]);
        }

        const cone = this.gpsMarker.getElement().querySelector('.gps-heading-cone');
        if (cone) {
            if (typeof heading === 'number' && !Number.isNaN(heading)) {
                cone.style.display = 'block';
                cone.style.transform = `translate(-50%, -100%) rotate(${heading}deg)`;
            } else {
                cone.style.display = 'none';
            }
        }
    },

    startGpsTracking: function () {
        if (!this.map) return false;

        if (!('geolocation' in navigator)) {
            if (this.dotNetHelper) {
                this.dotNetHelper.invokeMethodAsync('OnGpsError', 'Trình duyệt hiện tại không hỗ trợ Web Geolocation API.', true);
            }
            return false;
        }

        const isLocal = location.hostname === 'localhost' || location.hostname === '127.0.0.1';
        if (!window.isSecureContext && !isLocal) {
            if (this.dotNetHelper) {
                this.dotNetHelper.invokeMethodAsync('OnGpsError', 'GPS yêu cầu kết nối bảo mật HTTPS (hoặc localhost khi chạy thử nghiệm).', true);
            }
            return false;
        }

        if (this.gpsWatchId !== null) {
            navigator.geolocation.clearWatch(this.gpsWatchId);
            this.gpsWatchId = null;
        }

        if (!this.gpsDragListenerAttached) {
            this.map.on('dragstart', () => {
                if (this.isGpsTracking) {
                    this.gpsFollowCamera = false;
                }
            });
            this.gpsDragListenerAttached = true;
        }

        this.isGpsTracking = true;
        this.gpsFollowCamera = true;
        this._gpsKalman = null;
        let isFirstFix = true;
        let usingHighAccuracy = true;

        const onSuccess = (pos) => {
            if (!this.isGpsTracking || !this.map) return;

            const rawLat = pos.coords.latitude;
            const rawLng = pos.coords.longitude;
            const rawAccuracy = typeof pos.coords.accuracy === 'number' ? pos.coords.accuracy : 20;
            const heading = (typeof pos.coords.heading === 'number' && !Number.isNaN(pos.coords.heading))
                ? pos.coords.heading : null;
            const speed = (typeof pos.coords.speed === 'number' && !Number.isNaN(pos.coords.speed))
                ? pos.coords.speed : null;
            const timestampMs = pos.timestamp || Date.now();

            // TẦNG 1: Lọc nhiễu đột biến + Bộ lọc Kalman 2D
            const filtered = this._filterGpsWithKalman(rawLat, rawLng, rawAccuracy, speed, timestampMs);
            if (!filtered) return;

            const kalmanLat = filtered.lat;
            const kalmanLng = filtered.lng;
            const accuracy = filtered.smoothedAccuracy;

            const { isInside, distanceMeters } = this._checkCampusProximity(kalmanLng, kalmanLat);

            // TẦNG 2: Snap-to-Road thông minh theo ngữ cảnh
            let displayLng = kalmanLng;
            let displayLat = kalmanLat;
            let snapSource = 'kalman';
            let routeProj = null;

            if (isInside) {
                const snapped = this._applySmartSnapToRoad(kalmanLng, kalmanLat, speed);
                displayLng = snapped.lng;
                displayLat = snapped.lat;
                snapSource = snapped.source;
                routeProj = snapped.routeProj || null;
            }

            this.gpsLastPos = {
                lng: displayLng,
                lat: displayLat,
                kalmanLng,
                kalmanLat,
                accuracy,
                rawAccuracy,
                heading,
                speed,
                isInside,
                distanceMeters,
                snapSource
            };

            this._updateGpsVisuals(displayLng, displayLat, accuracy, heading, isInside);

            if (this.isGpsNavigating && isInside && this.lastRouteCoords && this.lastRouteCoords.length >= 2) {
                // Dùng tọa độ Kalman để đo lệch tuyến (không che mất off-route), dùng tọa độ đã snap để đặt camera mượt
                this._applyGpsNavigationTick(kalmanLng, kalmanLat, heading, speed, displayLng, displayLat, routeProj);
            } else if (this.gpsFollowCamera && isInside) {
                if (isFirstFix) {
                    this.map.flyTo({
                        center: [displayLng, displayLat],
                        zoom: Math.max(this.map.getZoom(), 18.8),
                        bearing: this.defaultBearing,
                        duration: 900
                    });
                } else {
                    this.map.easeTo({
                        center: [displayLng, displayLat],
                        duration: 500
                    });
                }
            }
            isFirstFix = false;

            if (this.dotNetHelper) {
                this.dotNetHelper.invokeMethodAsync(
                    'OnGpsPositionUpdated',
                    displayLat, displayLng, accuracy, heading, speed, isInside, distanceMeters
                );
            }
        };

        const startWatch = (highAccuracy) => {
            usingHighAccuracy = highAccuracy;
            if (this.gpsWatchId !== null) {
                navigator.geolocation.clearWatch(this.gpsWatchId);
                this.gpsWatchId = null;
            }
            this.gpsWatchId = navigator.geolocation.watchPosition(onSuccess, onError, {
                enableHighAccuracy: highAccuracy,
                maximumAge: highAccuracy ? 3000 : 15000,
                timeout: highAccuracy ? 12000 : 20000
            });
        };

        const onError = (err) => {
            console.warn('[SmartMap GPS] Error:', err?.code, err?.message);
            // Trên PC/Laptop không có chip GPS, highAccuracy có thể timeout/unavailable -> tự chuyển sang chế độ định vị Wi-Fi/mạng
            if (usingHighAccuracy && err && (err.code === 2 || err.code === 3) && this.isGpsTracking) {
                startWatch(false);
                return;
            }

            let msg = 'Không thể xác định vị trí GPS.';
            if (err) {
                if (err.code === 1) {
                    msg = 'Bạn đã từ chối quyền truy cập vị trí. Hãy bấm biểu tượng ổ khóa trên thanh địa chỉ và bật Location.';
                    this.stopGpsTracking(false);
                } else if (err.code === 2) {
                    msg = 'Không nhận được tín hiệu vị trí từ thiết bị. Trên Windows, hãy bật Settings → Privacy & security → Location (hoặc dùng DevTools → Sensors để test).';
                } else if (err.code === 3) {
                    msg = 'Quá thời gian chờ tín hiệu GPS. Vui lòng thử lại hoặc kiểm tra dịch vụ Location trên thiết bị.';
                }
            }
            if (this.dotNetHelper) {
                this.dotNetHelper.invokeMethodAsync('OnGpsError', msg, err?.code === 1);
            }
        };

        startWatch(true);
        return true;
    },

    stopGpsTracking: function (notifyBlazor = false) {
        if (this.gpsWatchId !== null && 'geolocation' in navigator) {
            navigator.geolocation.clearWatch(this.gpsWatchId);
            this.gpsWatchId = null;
        }
        this.isGpsTracking = false;
        this.isGpsNavigating = false;
        this.gpsNavBearing = null;
        this.gpsFollowCamera = true;
        this.gpsLastPos = null;
        this._gpsKalman = null;

        if (this.gpsMarker) {
            this.gpsMarker.remove();
            this.gpsMarker = null;
        }
        if (this.map && this.map.getSource('gps-accuracy')) {
            this.map.getSource('gps-accuracy').setData({ type: 'FeatureCollection', features: [] });
        }
        if (notifyBlazor && this.dotNetHelper) {
            this.dotNetHelper.invokeMethodAsync('OnGpsStopped');
        }
    },

    // ==================== BỘ LỌC KALMAN 2D + SNAP-TO-ROAD ====================
    _filterGpsWithKalman: function (rawLat, rawLng, rawAccuracy, speed, timestampMs) {
        const clampedAcc = Math.max(3, rawAccuracy || 20);
        const nowMs = timestampMs || Date.now();

        if (!this._gpsKalman) {
            this._gpsKalman = {
                lat: rawLat,
                lng: rawLng,
                variance: clampedAcc * clampedAcc,
                lastRawAcc: clampedAcc,
                timestampMs: nowMs,
                rejectedStreak: 0
            };
            return { lat: rawLat, lng: rawLng, smoothedAccuracy: clampedAcc };
        }

        const st = this._gpsKalman;
        const dtSec = Math.max(0.5, (nowMs - st.timestampMs) / 1000);
        const jumpMeters = this._approxMeters([st.lng, st.lat], [rawLng, rawLat]);

        // 1. Loại bỏ gói nhiễu đột biến (outlier rejection)
        const isSeverelyNoisy = clampedAcc > 60 && st.lastRawAcc < 25 && st.rejectedStreak < 2;
        const isImpossibleSpike = jumpMeters > 35 && (jumpMeters / dtSec) > 22 && clampedAcc > 15 && st.rejectedStreak < 2;

        if (isSeverelyNoisy || isImpossibleSpike) {
            st.rejectedStreak += 1;
            return null;
        }
        st.rejectedStreak = 0;

        // 2. Bước dự đoán (Predict): độ bất định tăng dần theo thời gian & tốc độ phương tiện
        const activeMode = this.isGpsNavigating ? this.gpsNavMode : this.currentTravelMode;
        const qMps = (activeMode === 'car' || activeMode === 'motorbike') ? 7.0 : 2.2;
        st.variance += dtSec * qMps * qMps;

        // 3. Bước cập nhật (Update): tính hệ số Kalman Gain K dựa trên accuracy^2
        const measVar = clampedAcc * clampedAcc;
        let k = st.variance / (st.variance + measVar);
        // Nếu người dùng test đổi tọa độ chủ động hoặc đi xa, giữ K tối thiểu 0.15 để không bị trễ quá lâu
        k = Math.max(0.15, Math.min(1.0, k));

        const nextLat = st.lat + k * (rawLat - st.lat);
        const nextLng = st.lng + k * (rawLng - st.lng);
        const stepMeters = this._approxMeters([st.lng, st.lat], [nextLng, nextLat]);

        st.variance = (1 - k) * st.variance;
        st.timestampMs = nowMs;
        st.lastRawAcc = clampedAcc;

        // 4. Vùng chết chống trôi khi đứng yên (Stationary deadband < 1.2m)
        const isStandingStill = (speed === null || speed < 0.4) && stepMeters < 1.2;
        if (!isStandingStill) {
            st.lat = nextLat;
            st.lng = nextLng;
        }

        const smoothedAcc = Math.max(3, Math.min(clampedAcc, Math.sqrt(st.variance)));
        return {
            lat: st.lat,
            lng: st.lng,
            smoothedAccuracy: smoothedAcc
        };
    },

    _projectPointToSegment: function (lng, lat, p1, p2, cosLat) {
        const ax = (p1[0] - lng) * 111320 * cosLat;
        const ay = (p1[1] - lat) * 110720;
        const bx = (p2[0] - lng) * 111320 * cosLat;
        const by = (p2[1] - lat) * 110720;
        const dx = bx - ax;
        const dy = by - ay;
        const lenSq = dx * dx + dy * dy;
        const t = lenSq > 1e-6 ? Math.max(0, Math.min(1, -(ax * dx + ay * dy) / lenSq)) : 0;
        return {
            dist: Math.hypot(ax + t * dx, ay + t * dy),
            t,
            coord: [
                p1[0] + t * (p2[0] - p1[0]),
                p1[1] + t * (p2[1] - p1[1])
            ]
        };
    },

    _snapToNearestCampusRoad: function (lng, lat, maxSnapMeters) {
        const features = this.geojsonData?.features;
        if (!Array.isArray(features)) return null;

        const cosLat = Math.cos(lat * Math.PI / 180);
        const activeMode = this.isGpsNavigating ? this.gpsNavMode : this.currentTravelMode;
        let bestDist = maxSnapMeters;
        let bestCoord = null;

        for (let fIdx = 0; fIdx < features.length; fIdx++) {
            const f = features[fIdx];
            if (f?.geometry?.type !== 'LineString' || f?.properties?.category !== 'road') continue;
            const roadId = f.properties.id;
            if (roadId && this.blockedRoadIds.has(roadId)) continue;
            const modes = f.properties.allowedModes;
            if (Array.isArray(modes) && activeMode && !modes.includes(activeMode)) continue;

            const coords = f.geometry.coordinates;
            for (let i = 0; i < coords.length - 1; i++) {
                const seg = this._projectPointToSegment(lng, lat, coords[i], coords[i + 1], cosLat);
                if (seg.dist < bestDist) {
                    bestDist = seg.dist;
                    bestCoord = seg.coord;
                }
            }
        }

        return bestCoord ? { lng: bestCoord[0], lat: bestCoord[1], dist: bestDist } : null;
    },

    _applySmartSnapToRoad: function (kalmanLng, kalmanLat, speed) {
        // 1. Khi đang dẫn đường GPS: ưu tiên hút mượt lên tuyến đường đang đi (trong bán kính 22m)
        if (this.isGpsNavigating && this.lastRouteCoords && this.lastRouteCoords.length >= 2) {
            const proj = this._projectOntoRoute(kalmanLng, kalmanLat, this.lastRouteCoords);
            if (proj.offRouteMeters <= 15) {
                return { lng: proj.snapCoord[0], lat: proj.snapCoord[1], source: 'snap-route', routeProj: proj };
            }
            if (proj.offRouteMeters <= 22) {
                // Chuyển tiếp mềm giữa 15m..22m để chấm xanh không bị giật khi rẽ lệch tuyến
                const alpha = (22 - proj.offRouteMeters) / 7;
                return {
                    lng: kalmanLng + alpha * (proj.snapCoord[0] - kalmanLng),
                    lat: kalmanLat + alpha * (proj.snapCoord[1] - kalmanLat),
                    source: 'snap-route-soft',
                    routeProj: proj
                };
            }
            // Nếu đã rời khỏi tuyến đang đi, tạm hút vào đoạn đường khuôn viên gần nhất trong 18m trong lúc chờ reroute
            const roadSnap = this._snapToNearestCampusRoad(kalmanLng, kalmanLat, 18);
            if (roadSnap) {
                return { lng: roadSnap.lng, lat: roadSnap.lat, source: 'snap-road', routeProj: proj };
            }
            return { lng: kalmanLng, lat: kalmanLat, source: 'kalman', routeProj: proj };
        }

        // 2. Khi xem bản đồ bình thường (không dẫn đường):
        // Chỉ hút nhẹ vào đường khi đang di chuyển rõ ràng (>= 0.8 m/s) & sát đường (<= 12m).
        // Nếu đang đứng trong phòng/tòa nhà/sân chào cờ -> giữ nguyên tọa độ Kalman!
        if (typeof speed === 'number' && speed >= 0.8) {
            const roadSnap = this._snapToNearestCampusRoad(kalmanLng, kalmanLat, 12);
            if (roadSnap) {
                return { lng: roadSnap.lng, lat: roadSnap.lat, source: 'snap-road-moving' };
            }
        }

        return { lng: kalmanLng, lat: kalmanLat, source: 'kalman' };
    },

    // ==================== DẪN ĐƯỜNG GPS THỰC TẾ KIỂU GOOGLE MAPS ====================
    _projectOntoRoute: function (lng, lat, coords) {
        const cosLat = Math.cos(lat * Math.PI / 180);
        let bestDist = Infinity;
        let bestSegIdx = 0;
        let bestSnap = coords[0];

        for (let i = 0; i < coords.length - 1; i++) {
            const seg = this._projectPointToSegment(lng, lat, coords[i], coords[i + 1], cosLat);
            if (seg.dist < bestDist) {
                bestDist = seg.dist;
                bestSegIdx = i;
                bestSnap = seg.coord;
            }
        }

        // Quãng đường còn lại từ điểm chiếu đến đích
        let remainingMeters = this._approxMeters(bestSnap, coords[bestSegIdx + 1]);
        for (let i = bestSegIdx + 1; i < coords.length - 1; i++) {
            remainingMeters += this._approxMeters(coords[i], coords[i + 1]);
        }

        // Hướng đoạn đường hiện tại & hướng rẽ tiếp theo
        const segBearing = this._calcBearing(coords[bestSegIdx], coords[bestSegIdx + 1]);
        let nextTurnType = 'arrive';
        let distToTurnMeters = remainingMeters;
        let accum = this._approxMeters(bestSnap, coords[bestSegIdx + 1]);

        for (let i = bestSegIdx + 1; i < coords.length - 1; i++) {
            const bPrev = this._calcBearing(coords[i - 1], coords[i]);
            const bNext = this._calcBearing(coords[i], coords[i + 1]);
            const diff = ((bNext - bPrev + 540) % 360) - 180; // -180..180 (+ phải, - trái)
            if (Math.abs(diff) >= 28) {
                distToTurnMeters = accum;
                if (Math.abs(diff) >= 135) nextTurnType = 'uturn';
                else if (diff > 0) nextTurnType = 'right';
                else nextTurnType = 'left';
                break;
            }
            accum += this._approxMeters(coords[i], coords[i + 1]);
        }

        return {
            snapCoord: bestSnap,
            offRouteMeters: bestDist,
            segIdx: bestSegIdx,
            segBearing: segBearing,
            remainingMeters: remainingMeters,
            nextTurnType: nextTurnType,
            distToTurnMeters: distToTurnMeters
        };
    },

    _applyGpsNavigationTick: function (kalmanLng, kalmanLat, heading, speed, displayLng = null, displayLat = null, precomputedProj = null) {
        const coords = this.lastRouteCoords;
        if (!coords || coords.length < 2) return;

        const camLng = displayLng !== null ? displayLng : kalmanLng;
        const camLat = displayLat !== null ? displayLat : kalmanLat;
        const info = precomputedProj || this._projectOntoRoute(kalmanLng, kalmanLat, coords);

        // Cắt bớt đoạn đường đã đi qua để đường phía trước co dần giống Google Maps
        if (!this.isParkingMultiLegRoute && info.offRouteMeters <= 22) {
            const trimmed = [info.snapCoord, ...coords.slice(info.segIdx + 1)];
            if (trimmed.length >= 2) {
                this._setLineSource('route', trimmed);
            }
        }

        // Hướng xoay camera: ưu tiên heading thiết bị khi đang di chuyển, nếu đứng yên/đi chậm dùng hướng tuyến đường phía trước
        const desiredBearing = (typeof heading === 'number' && !Number.isNaN(heading) && typeof speed === 'number' && speed > 0.6)
            ? heading
            : info.segBearing;

        if (this.gpsNavBearing === null) {
            this.gpsNavBearing = desiredBearing;
        } else {
            this.gpsNavBearing = this._lerpAngle(this.gpsNavBearing, desiredBearing, 0.35);
        }

        // Cập nhật mũi tên hướng của chấm GPS theo hướng di chuyển / tuyến đường
        const cone = this.gpsMarker?.getElement()?.querySelector('.gps-heading-cone');
        if (cone) {
            cone.style.display = 'block';
            cone.style.transform = `translate(-50%, -100%) rotate(${this.gpsNavBearing}deg)`;
        }

        if (this.gpsFollowCamera) {
            this.map.easeTo({
                center: [camLng, camLat],
                zoom: 19.6,
                pitch: 60,
                bearing: this.gpsNavBearing,
                duration: 550
            });
        }

        const hasArrived = info.remainingMeters <= 14 && info.offRouteMeters <= 25;
        if (this.dotNetHelper) {
            this.dotNetHelper.invokeMethodAsync(
                'OnGpsNavProgress',
                info.remainingMeters,
                info.offRouteMeters,
                info.nextTurnType,
                info.distToTurnMeters,
                hasArrived
            );
        }
    },

    startGpsNavigation: function (mode = 'walk') {
        if (!this.map) return false;
        this.stopNavigation(false);
        this.isGpsNavigating = true;
        this.gpsNavMode = mode || 'walk';
        this.gpsFollowCamera = true;
        this.gpsNavBearing = null;

        if (!this.isGpsTracking) {
            const ok = this.startGpsTracking();
            if (!ok) {
                this.isGpsNavigating = false;
                return false;
            }
        }

        if (this.gpsLastPos && this.gpsLastPos.isInside && this.lastRouteCoords && this.lastRouteCoords.length >= 2) {
            const kLng = this.gpsLastPos.kalmanLng ?? this.gpsLastPos.lng;
            const kLat = this.gpsLastPos.kalmanLat ?? this.gpsLastPos.lat;
            const snapped = this._applySmartSnapToRoad(kLng, kLat, this.gpsLastPos.speed);
            this._updateGpsVisuals(snapped.lng, snapped.lat, this.gpsLastPos.accuracy, this.gpsLastPos.heading, true);
            this._applyGpsNavigationTick(kLng, kLat, this.gpsLastPos.heading, this.gpsLastPos.speed, snapped.lng, snapped.lat, snapped.routeProj || null);
        }
        return true;
    },

    stopGpsNavigation: function (resetCamera = true) {
        this.isGpsNavigating = false;
        this.gpsNavBearing = null;
        if (resetCamera && this.map) {
            this.map.easeTo({
                pitch: 50,
                bearing: this.defaultBearing,
                zoom: 18.0,
                duration: 650
            });
        }
    },

    recenterGps: function () {
        if (!this.map || !this.gpsLastPos) return false;
        this.gpsFollowCamera = true;
        if (!this.gpsLastPos.isInside) return false;

        if (this.isGpsNavigating && this.lastRouteCoords && this.lastRouteCoords.length >= 2) {
            this._applyGpsNavigationTick(
                this.gpsLastPos.kalmanLng ?? this.gpsLastPos.lng,
                this.gpsLastPos.kalmanLat ?? this.gpsLastPos.lat,
                this.gpsLastPos.heading,
                this.gpsLastPos.speed,
                this.gpsLastPos.lng,
                this.gpsLastPos.lat
            );
            return true;
        }

        this.map.flyTo({
            center: [this.gpsLastPos.lng, this.gpsLastPos.lat],
            zoom: Math.max(this.map.getZoom(), 19.0),
            bearing: this.defaultBearing,
            duration: 700
        });
        return true;
    }
};

// Tải trước campus-smart-map.json ngay khi script nạp xong (song song với SignalR)
if (typeof window !== 'undefined' && window.campusMapLibre) {
    window.campusMapLibre._getGeoJson();
}
