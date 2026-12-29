/* ============================================================================
 * [NOTE] wwwroot/js/Campus3DLayer.js - Custom WebGL 3D Layer (Three.js tích hợp MapLibre GL)
 * - Gắn vào global `window.Campus3DLayer.create(geojsonData, centerLngLat)`.
 * - Chuyển tọa độ GPS [lng, lat] sang hệ mét cục bộ (X: Đông, Y: Bắc, Z: Cao) quanh tâm trường
 *   qua `maplibregl.MercatorCoordinate` và dựng `modelMatrix` đồng bộ camera với MapLibre.
 * - Hệ ánh sáng 3 nguồn: HemisphereLight (bầu trời/cỏ) + DirectionalLight nắng ấm + fillLight.
 * - 2 cụm đối tượng 3D chính:
 *   1. `buildBuildings()`: Dựng từng tòa nhà gồm bệ đá (0.45m), thân ExtrudeGeometry dán
 *      texture mặt tiền từ Texture.js, gờ chỉ mái (bevel), và mái kiến trúc (hipped roof
 *      vát nghiêng theo subCategory hoặc cụm HVAC trên mái bằng; riêng Tượng đài Bác dựng
 *      bậc thang + trụ obelisk mạ vàng). Hỗ trợ highlight emissive khi hover (`setHoveredBuilding`).
 *   2. `buildGrassAndFoliage()`: Dùng Three.js InstancedMesh vẽ hiệu năng cao ~22.000 sợi cỏ 3D
 *      với custom GLSL ShaderMaterial đung đưa theo gió (`uTime`), tới 900 bông hoa 3D
 *      (DodecahedronGeometry), và cây xanh 3D (thân + tán 2 tầng).
 * - LƯU Ý HIỆU NĂNG: `render()` gọi `mapRef.triggerRepaint()` liên tục để cỏ đung đưa mượt.
 * ============================================================================ */
window.Campus3DLayer = {
    create: function (geojsonData, centerLngLat) {
        if (typeof THREE === 'undefined') {
            console.warn('Three.js chưa được nạp — bỏ qua lớp 3D nâng cao.');
            return null;
        }

        const origin = maplibregl.MercatorCoordinate.fromLngLat(centerLngLat, 0);
        const meterScale = origin.meterInMercatorCoordinateUnits();

        // Chuyển tọa độ [lng, lat] sang hệ mét cục bộ (X: Đông, Y: Bắc, Z: Cao)
        const toLocal = (lng, lat) => {
            const mc = maplibregl.MercatorCoordinate.fromLngLat([lng, lat], 0);
            return [
                (mc.x - origin.x) / meterScale,
                -(mc.y - origin.y) / meterScale
            ];
        };

        const seededRandom = (seed) => {
            let s = seed % 2147483647;
            if (s <= 0) s += 2147483646;
            return () => {
                s = (s * 16807) % 2147483647;
                return (s - 1) / 2147483646;
            };
        };

        const pointInRing = (px, py, ring) => {
            let inside = false;
            for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
                const xi = ring[i][0], yi = ring[i][1];
                const xj = ring[j][0], yj = ring[j][1];
                const intersect = ((yi > py) !== (yj > py)) &&
                    (px < (xj - xi) * (py - yi) / ((yj - yi) || 1e-12) + xi);
                if (intersect) inside = !inside;
            }
            return inside;
        };

        const pointInPolygon = (px, py, rings) => {
            if (!rings || !rings.length || !pointInRing(px, py, rings[0])) return false;
            for (let h = 1; h < rings.length; h++) {
                if (pointInRing(px, py, rings[h])) return false;
            }
            return true;
        };

        const ringArea = (ring) => {
            let area = 0;
            for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
                area += (ring[j][0] * ring[i][1]) - (ring[i][0] * ring[j][1]);
            }
            return Math.abs(area) * 0.5;
        };

        const ringCentroid = (ring) => {
            let cx = 0, cy = 0;
            const n = ring.length > 1 && ring[0][0] === ring[ring.length - 1][0] && ring[0][1] === ring[ring.length - 1][1]
                ? ring.length - 1
                : ring.length;
            for (let i = 0; i < n; i++) {
                cx += ring[i][0];
                cy += ring[i][1];
            }
            return [cx / Math.max(1, n), cy / Math.max(1, n)];
        };

        const createShapeFromRings = (localRings) => {
            const outer = localRings[0];
            if (!outer || outer.length < 3) return null;
            const shape = new THREE.Shape();
            shape.moveTo(outer[0][0], outer[0][1]);
            for (let i = 1; i < outer.length; i++) {
                shape.lineTo(outer[i][0], outer[i][1]);
            }
            shape.closePath();

            for (let h = 1; h < localRings.length; h++) {
                const holeRing = localRings[h];
                if (!holeRing || holeRing.length < 3) continue;
                const hole = new THREE.Path();
                hole.moveTo(holeRing[0][0], holeRing[0][1]);
                for (let i = 1; i < holeRing.length; i++) {
                    hole.lineTo(holeRing[i][0], holeRing[i][1]);
                }
                hole.closePath();
                shape.holes.push(hole);
            }
            return shape;
        };

        // Tạo khối mái vát (frustum) từ đa giác ngoài thu nhỏ về tâm
        const createHippedRoofGeometry = (outerRing, baseZ, roofHeight, insetRatio) => {
            const rawLen = outerRing.length > 1 &&
                outerRing[0][0] === outerRing[outerRing.length - 1][0] &&
                outerRing[0][1] === outerRing[outerRing.length - 1][1]
                ? outerRing.length - 1
                : outerRing.length;
            if (rawLen < 3) return null;

            const ringPts = outerRing.slice(0, rawLen).map(([x, y]) => new THREE.Vector2(x, y));
            const isCW = THREE.ShapeUtils.isClockWise(ringPts);
            const ordered = isCW
                ? outerRing.slice(0, rawLen).reverse()
                : outerRing.slice(0, rawLen);

            const [cx, cy] = ringCentroid(ordered);
            const positions = [];
            const uvs = [];
            const topRing = [];

            for (let i = 0; i < rawLen; i++) {
                const [x, y] = ordered[i];
                topRing.push([
                    cx + (x - cx) * insetRatio,
                    cy + (y - cy) * insetRatio
                ]);
            }

            // Các mặt mái nghiêng xung quanh (ngược chiều kim đồng hồ nhìn từ ngoài)
            for (let i = 0; i < rawLen; i++) {
                const next = (i + 1) % rawLen;
                const b0 = ordered[i];
                const b1 = ordered[next];
                const t0 = topRing[i];
                const t1 = topRing[next];
                const segLen = Math.hypot(b1[0] - b0[0], b1[1] - b0[1]);

                positions.push(
                    b0[0], b0[1], baseZ,
                    b1[0], b1[1], baseZ,
                    t1[0], t1[1], baseZ + roofHeight,

                    b0[0], b0[1], baseZ,
                    t1[0], t1[1], baseZ + roofHeight,
                    t0[0], t0[1], baseZ + roofHeight
                );

                const uScale = segLen / 4;
                uvs.push(
                    0, 0, uScale, 0, uScale * 0.85, 1,
                    0, 0, uScale * 0.85, 1, uScale * 0.15, 1
                );
            }

            // Nắp đỉnh mái bằng tam giác quạt từ tâm
            for (let i = 0; i < rawLen; i++) {
                const next = (i + 1) % rawLen;
                const t0 = topRing[i];
                const t1 = topRing[next];
                positions.push(
                    cx, cy, baseZ + roofHeight,
                    t0[0], t0[1], baseZ + roofHeight,
                    t1[0], t1[1], baseZ + roofHeight
                );
                uvs.push(0.5, 0.5, 0, 0, 1, 0);
            }

            const geom = new THREE.BufferGeometry();
            geom.setAttribute('position', new THREE.Float32BufferAttribute(positions, 3));
            geom.setAttribute('uv', new THREE.Float32BufferAttribute(uvs, 2));
            geom.computeVertexNormals();
            return geom;
        };

        const scene = new THREE.Scene();
        const camera = new THREE.Camera();
        let renderer = null;
        let mapRef = null;
        let hoveredBuildingId = null;
        let grassMaterial = null;
        let flowerMaterial = null;
        let isRemoved = false;
        let foliageTimerId = null;
        let repaintTimerId = null;
        const startTime = performance.now();

        // Ánh sáng tự nhiên: bầu trời xanh + mặt đất cỏ + nắng ấm hướng Tây Nam
        const hemiLight = new THREE.HemisphereLight(0xe0f2fe, 0x4d7c0f, 0.9);
        scene.add(hemiLight);

        const sunLight = new THREE.DirectionalLight(0xfffbeb, 1.15);
        sunLight.position.set(80, -110, 140);
        scene.add(sunLight);

        const fillLight = new THREE.DirectionalLight(0xbae6fd, 0.35);
        fillLight.position.set(-90, 80, 60);
        scene.add(fillLight);

        // Nạp texture kiến trúc chất lượng cao từ Texture.js
        const archTextures = window.campusTextures?.createArchitecturalTextures
            ? window.campusTextures.createArchitecturalTextures(THREE)
            : null;

        // Điều chỉnh repeat theo đơn vị mét thực tế của ExtrudeGeometry (mỗi ô texture ~ 12m x 12m)
        const facadeMaterials = {};
        const configureFacadeMat = (key, tex, fallbackColor) => {
            if (tex) {
                tex.repeat.set(1 / 12, 1 / 12);
                tex.needsUpdate = true;
            }
            facadeMaterials[key] = new THREE.MeshStandardMaterial({
                map: tex || null,
                color: tex ? 0xffffff : fallbackColor,
                roughness: 0.58,
                metalness: 0.12
            });
        };

        configureFacadeMat('admin', archTextures?.facades?.admin, 0x3b82f6);
        configureFacadeMat('academic', archTextures?.facades?.academic, 0x60a5fa);
        configureFacadeMat('dining', archTextures?.facades?.dining, 0xf97316);
        configureFacadeMat('medical', archTextures?.facades?.medical, 0xef4444);
        configureFacadeMat('sports', archTextures?.facades?.sports, 0x06b6d4);
        configureFacadeMat('parking', archTextures?.facades?.parking, 0x8b5cf6);
        configureFacadeMat('monument', archTextures?.facades?.monument, 0xf59e0b);
        configureFacadeMat('service', archTextures?.facades?.service, 0x94a3b8);

        const plinthMat = new THREE.MeshStandardMaterial({
            color: 0x475569,
            roughness: 0.85,
            metalness: 0.05
        });

        const trimMat = new THREE.MeshStandardMaterial({
            color: 0xe2e8f0,
            roughness: 0.5,
            metalness: 0.1
        });

        const hvacMat = new THREE.MeshStandardMaterial({
            color: 0x94a3b8,
            roughness: 0.45,
            metalness: 0.35
        });

        const goldMat = new THREE.MeshStandardMaterial({
            color: 0xfbbf24,
            roughness: 0.3,
            metalness: 0.75
        });

        const roofMaterials = {
            terracotta: new THREE.MeshStandardMaterial({
                map: archTextures?.roofs?.terracotta || null,
                color: archTextures?.roofs?.terracotta ? 0xffffff : 0xb4432c,
                roughness: 0.72,
                metalness: 0.05,
                side: THREE.DoubleSide
            }),
            cobalt: new THREE.MeshStandardMaterial({
                map: archTextures?.roofs?.cobalt || null,
                color: archTextures?.roofs?.cobalt ? 0xffffff : 0x1e40af,
                roughness: 0.55,
                metalness: 0.18,
                side: THREE.DoubleSide
            }),
            slate: new THREE.MeshStandardMaterial({
                map: archTextures?.roofs?.slate || null,
                color: archTextures?.roofs?.slate ? 0xffffff : 0x334155,
                roughness: 0.65,
                metalness: 0.15,
                side: THREE.DoubleSide
            }),
            concrete: new THREE.MeshStandardMaterial({
                map: archTextures?.roofs?.concrete || null,
                color: archTextures?.roofs?.concrete ? 0xffffff : 0xcbd5e1,
                roughness: 0.85,
                metalness: 0.05
            })
        };

        // ==================== 1. DỰNG MÔ HÌNH TÒA NHÀ 3D ====================
        const buildingGroups = new Map();
        const rand = seededRandom(424242);

        const buildBuildings = () => {
            const features = geojsonData?.features || [];
            for (const f of features) {
                if (f.properties?.category !== 'building' || f.geometry?.type !== 'Polygon') continue;
                const id = f.properties.id;
                const sub = f.properties.subCategory || 'service';
                const height = Math.max(2.5, Number(f.properties.height) || 8);
                const localRings = f.geometry.coordinates.map(r => r.map(([lng, lat]) => toLocal(lng, lat)));
                const shape = createShapeFromRings(localRings);
                if (!shape) continue;

                const group = new THREE.Group();
                const outer = localRings[0];
                const [cx, cy] = ringCentroid(outer);

                // Trường hợp đặc biệt: Tượng đài Bác (đài bậc thang + trụ đài)
                if (sub === 'monument') {
                    const step1 = new THREE.Mesh(
                        new THREE.ExtrudeGeometry(shape, { depth: 1.2, bevelEnabled: false }),
                        plinthMat
                    );
                    group.add(step1);

                    const step2Shape = createShapeFromRings([
                        outer.map(([x, y]) => [cx + (x - cx) * 0.72, cy + (y - cy) * 0.72])
                    ]);
                    if (step2Shape) {
                        const step2 = new THREE.Mesh(
                            new THREE.ExtrudeGeometry(step2Shape, { depth: 1.4, bevelEnabled: false }),
                            trimMat
                        );
                        step2.position.z = 1.2;
                        group.add(step2);
                    }

                    const obelisk = new THREE.Mesh(
                        new THREE.CylinderGeometry(0.65, 1.35, height - 1.5, 4),
                        goldMat
                    );
                    obelisk.rotation.x = Math.PI / 2;
                    obelisk.rotation.y = Math.PI / 4;
                    obelisk.position.set(cx, cy, 2.6 + (height - 1.5) * 0.5);
                    group.add(obelisk);

                    scene.add(group);
                    buildingGroups.set(id, group);
                    continue;
                }

                // Bệ đá chân tường (0 -> 0.45m)
                const plinthH = 0.45;
                const plinthGeom = new THREE.ExtrudeGeometry(shape, { depth: plinthH, bevelEnabled: false });
                const plinthMesh = new THREE.Mesh(plinthGeom, plinthMat);
                group.add(plinthMesh);

                // Thân tòa nhà chính với mặt tiền cửa sổ & tầng (dùng chung material để giảm shader compile)
                const bodyH = Math.max(1.8, height - plinthH);
                const bodyGeom = new THREE.ExtrudeGeometry(shape, {
                    depth: bodyH,
                    bevelEnabled: false
                });
                const baseFacadeMat = facadeMaterials[sub] || facadeMaterials.service;
                // ExtrudeGeometry: materialIndex 0 = nắp trên/dưới, 1 = các mặt tường xung quanh
                const bodyMesh = new THREE.Mesh(bodyGeom, [roofMaterials.concrete, baseFacadeMat]);
                bodyMesh.position.z = plinthH;
                group.add(bodyMesh);

                // Gờ chỉ mái / lan can sân thượng
                const corniceH = 0.4;
                const corniceGeom = new THREE.ExtrudeGeometry(shape, {
                    depth: corniceH,
                    bevelEnabled: true,
                    bevelThickness: 0.12,
                    bevelSize: 0.18,
                    bevelSegments: 1
                });
                const corniceMesh = new THREE.Mesh(corniceGeom, trimMat);
                corniceMesh.position.z = height;
                group.add(corniceMesh);

                // Mái kiến trúc theo loại công trình
                const roofBaseZ = height + corniceH + 0.12;
                if (sub === 'admin') {
                    const hipGeom = createHippedRoofGeometry(outer, roofBaseZ, 2.6, 0.38);
                    if (hipGeom) group.add(new THREE.Mesh(hipGeom, roofMaterials.cobalt));
                } else if (sub === 'academic' || sub === 'dining' || sub === 'medical') {
                    const hipGeom = createHippedRoofGeometry(outer, roofBaseZ, 1.9, 0.42);
                    if (hipGeom) group.add(new THREE.Mesh(hipGeom, roofMaterials.terracotta));
                } else if (sub === 'sports') {
                    const hipGeom = createHippedRoofGeometry(outer, roofBaseZ, 2.8, 0.25);
                    if (hipGeom) group.add(new THREE.Mesh(hipGeom, roofMaterials.slate));
                } else if (sub === 'parking') {
                    const hipGeom = createHippedRoofGeometry(outer, roofBaseZ, 0.9, 0.65);
                    if (hipGeom) group.add(new THREE.Mesh(hipGeom, roofMaterials.slate));
                } else {
                    // Công trình phụ trợ: mái bằng + cụm điều hòa / bồn nước kỹ thuật
                    const unitCount = 2;
                    for (let u = 0; u < unitCount; u++) {
                        const unit = new THREE.Mesh(
                            new THREE.BoxGeometry(1.6, 1.2, 0.9),
                            hvacMat
                        );
                        unit.position.set(cx + (u - 0.5) * 2.5, cy, roofBaseZ + 0.45);
                        group.add(unit);
                    }
                }

                scene.add(group);
                buildingGroups.set(id, group);
            }
        };

        // ==================== 2. SỢI CỎ 3D & HOA & CÂY XANH ====================
        const buildGrassAndFoliage = () => {
            const features = geojsonData?.features || [];
            const greenPolys = [];
            let totalArea = 0;

            for (const f of features) {
                if (f.properties?.category !== 'green' || f.geometry?.type !== 'Polygon') continue;
                const sub = f.properties.subCategory || 'grass';
                const localRings = f.geometry.coordinates.map(r => r.map(([lng, lat]) => toLocal(lng, lat)));
                const area = ringArea(localRings[0]);
                if (area < 4) continue;

                let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
                for (const [x, y] of localRings[0]) {
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }

                greenPolys.push({
                    id: f.properties.id,
                    sub,
                    rings: localRings,
                    area,
                    minX, minY, maxX, maxY
                });
                totalArea += area;
            }

            if (greenPolys.length === 0) return;

            // Tạo hình học 1 sợi cỏ 3D vát nhọn 2 đốt (bản lá hơi rộng để thảm cỏ dày dù giảm số sợi)
            const createBladeGeometry = () => {
                const positions = new Float32Array([
                    // Đốt dưới
                    -0.085, 0.0, 0.0,
                     0.085, 0.0, 0.0,
                    -0.052, 0.02, 0.52,

                    -0.052, 0.02, 0.52,
                     0.085, 0.0, 0.0,
                     0.052, 0.02, 0.52,

                    // Đốt ngọn vát nhọn
                    -0.052, 0.02, 0.52,
                     0.052, 0.02, 0.52,
                     0.0, 0.08, 1.0
                ]);
                const geom = new THREE.BufferGeometry();
                geom.setAttribute('position', new THREE.BufferAttribute(positions, 3));
                geom.computeVertexNormals();
                return geom;
            };

            const targetTotalBlades = 7500;
            const maxBlades = targetTotalBlades + greenPolys.length * 250;
            const grassTransformBuf = new Float32Array(maxBlades * 6); // x, y, wScale, hScale, tiltX, rotZ
            const grassColorBuf = new Float32Array(maxBlades * 3);     // r, g, b
            let grassCount = 0;

            const flowerMatrices = [];
            const flowerColors = [];
            const treePositions = [];

            const flowerPalette = [
                new THREE.Color(0xf43f5e),
                new THREE.Color(0xec4899),
                new THREE.Color(0xfacc15),
                new THREE.Color(0xfb923c),
                new THREE.Color(0xf8fafc)
            ];

            const dummy = new THREE.Object3D();
            const tmpColor = new THREE.Color();

            for (const poly of greenPolys) {
                const share = Math.max(120, Math.round((poly.area / totalArea) * targetTotalBlades));
                const isSportsField = poly.sub === 'sports_field';
                const isFlowerGarden = poly.sub === 'flower_garden';
                const isOrchard = poly.sub === 'orchard';

                let placed = 0;
                let attempts = 0;
                const maxAttempts = share * 5;

                while (placed < share && attempts < maxAttempts && grassCount < maxBlades) {
                    attempts++;
                    const x = poly.minX + rand() * (poly.maxX - poly.minX);
                    const y = poly.minY + rand() * (poly.maxY - poly.minY);
                    if (!pointInPolygon(x, y, poly.rings)) continue;

                    const hScale = isSportsField ? (0.22 + rand() * 0.14) : (0.32 + rand() * 0.34);
                    const wScale = 0.85 + rand() * 0.65;
                    const rotZ = rand() * Math.PI * 2;
                    const tiltX = (rand() - 0.5) * 0.32;

                    const tOff = grassCount * 6;
                    grassTransformBuf[tOff] = x;
                    grassTransformBuf[tOff + 1] = y;
                    grassTransformBuf[tOff + 2] = wScale;
                    grassTransformBuf[tOff + 3] = hScale;
                    grassTransformBuf[tOff + 4] = tiltX;
                    grassTransformBuf[tOff + 5] = rotZ;

                    tmpColor.setHSL(
                        0.26 + (rand() - 0.5) * 0.05,
                        0.58 + rand() * 0.18,
                        0.36 + rand() * 0.16
                    );
                    const cOff = grassCount * 3;
                    grassColorBuf[cOff] = tmpColor.r;
                    grassColorBuf[cOff + 1] = tmpColor.g;
                    grassColorBuf[cOff + 2] = tmpColor.b;
                    grassCount++;
                    placed++;

                    // Bông hoa 3D trong Vườn hoa
                    if (isFlowerGarden && rand() < 0.25 && flowerMatrices.length < 500) {
                        dummy.position.set(x, y, hScale * 0.88 + 0.04);
                        dummy.rotation.set((rand() - 0.5) * 0.3, (rand() - 0.5) * 0.3, rand() * Math.PI * 2);
                        const fs = 0.16 + rand() * 0.12;
                        dummy.scale.set(fs, fs, fs);
                        dummy.updateMatrix();
                        flowerMatrices.push(dummy.matrix.clone());
                        flowerColors.push(flowerPalette[Math.floor(rand() * flowerPalette.length)]);
                    }
                }

                // Cây xanh 3D trong Vườn bưởi & ven bãi cỏ
                const treeTarget = isOrchard ? 34 : (isSportsField ? 0 : Math.min(18, Math.max(4, Math.floor(poly.area / 180))));
                let tPlaced = 0;
                let tAttempts = 0;
                while (tPlaced < treeTarget && tAttempts < treeTarget * 12) {
                    tAttempts++;
                    const tx = poly.minX + rand() * (poly.maxX - poly.minX);
                    const ty = poly.minY + rand() * (poly.maxY - poly.minY);
                    if (!pointInPolygon(tx, ty, poly.rings)) continue;
                    // Giữ khoảng cách giữa các cây
                    const tooClose = treePositions.some(p => Math.hypot(p.x - tx, p.y - ty) < 4.8);
                    if (tooClose) continue;
                    treePositions.push({
                        x: tx,
                        y: ty,
                        scale: isOrchard ? (0.75 + rand() * 0.35) : (0.95 + rand() * 0.55)
                    });
                    tPlaced++;
                }
            }

            // InstancedMesh cho toàn bộ sợi cỏ 3D kèm shader gió đung đưa
            if (grassCount > 0) {
                const bladeGeom = createBladeGeometry();
                grassMaterial = new THREE.ShaderMaterial({
                    uniforms: {
                        uTime: { value: 0 }
                    },
                    vertexShader: `
                        uniform float uTime;
                        varying float vHeight;
                        varying vec3 vColor;
                        void main() {
                            vHeight = clamp(position.z, 0.0, 1.0);
                            #ifdef USE_INSTANCING_COLOR
                                vColor = instanceColor;
                            #else
                                vColor = vec3(0.35, 0.72, 0.25);
                            #endif
                            vec4 localPos = vec4(position, 1.0);
                            vec4 worldPos = instanceMatrix * localPos;
                            float sway = sin(worldPos.x * 0.45 + worldPos.y * 0.35 + uTime * 2.1) * 0.14
                                       + cos(worldPos.x * 0.9 - uTime * 1.4) * 0.05;
                            worldPos.x += sway * vHeight * vHeight;
                            worldPos.y += sway * 0.45 * vHeight * vHeight;
                            gl_Position = projectionMatrix * modelViewMatrix * worldPos;
                        }
                    `,
                    fragmentShader: `
                        varying float vHeight;
                        varying vec3 vColor;
                        void main() {
                            vec3 rootCol = vColor * 0.52;
                            vec3 tipCol = mix(vColor * 1.35, vec3(0.72, 0.92, 0.32), 0.32);
                            vec3 col = mix(rootCol, tipCol, smoothstep(0.0, 1.0, vHeight));
                            gl_FragColor = vec4(col, 1.0);
                        }
                    `,
                    side: THREE.DoubleSide
                });

                const grassMesh = new THREE.InstancedMesh(bladeGeom, grassMaterial, grassCount);
                grassMesh.frustumCulled = false;
                for (let i = 0; i < grassCount; i++) {
                    const tOff = i * 6;
                    dummy.position.set(grassTransformBuf[tOff], grassTransformBuf[tOff + 1], 0.02);
                    dummy.rotation.set(grassTransformBuf[tOff + 4], 0, grassTransformBuf[tOff + 5]);
                    dummy.scale.set(grassTransformBuf[tOff + 2], grassTransformBuf[tOff + 2], grassTransformBuf[tOff + 3]);
                    dummy.updateMatrix();
                    grassMesh.setMatrixAt(i, dummy.matrix);

                    const cOff = i * 3;
                    tmpColor.setRGB(grassColorBuf[cOff], grassColorBuf[cOff + 1], grassColorBuf[cOff + 2]);
                    grassMesh.setColorAt(i, tmpColor);
                }
                grassMesh.instanceMatrix.needsUpdate = true;
                if (grassMesh.instanceColor) grassMesh.instanceColor.needsUpdate = true;
                scene.add(grassMesh);
            }

            // InstancedMesh cho hoa 3D
            if (flowerMatrices.length > 0) {
                const flowerGeom = new THREE.DodecahedronGeometry(1, 0);
                flowerMaterial = new THREE.MeshStandardMaterial({
                    roughness: 0.5,
                    metalness: 0.05
                });
                const flowerMesh = new THREE.InstancedMesh(flowerGeom, flowerMaterial, flowerMatrices.length);
                flowerMesh.frustumCulled = false;
                for (let i = 0; i < flowerMatrices.length; i++) {
                    flowerMesh.setMatrixAt(i, flowerMatrices[i]);
                    flowerMesh.setColorAt(i, flowerColors[i]);
                }
                flowerMesh.instanceMatrix.needsUpdate = true;
                if (flowerMesh.instanceColor) flowerMesh.instanceColor.needsUpdate = true;
                scene.add(flowerMesh);
            }

            // InstancedMesh cho cây xanh 3D (thân + tán lá 2 tầng)
            if (treePositions.length > 0) {
                const trunkGeom = new THREE.CylinderGeometry(0.16, 0.24, 2.2, 7);
                trunkGeom.rotateX(Math.PI / 2);
                const trunkMat = new THREE.MeshStandardMaterial({ color: 0x6b4423, roughness: 0.9 });
                const trunkMesh = new THREE.InstancedMesh(trunkGeom, trunkMat, treePositions.length);
                trunkMesh.frustumCulled = false;

                const crownGeom = new THREE.IcosahedronGeometry(1.45, 1);
                const crownMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.78 });
                const crownMesh = new THREE.InstancedMesh(crownGeom, crownMat, treePositions.length * 2);
                crownMesh.frustumCulled = false;

                treePositions.forEach((t, idx) => {
                    const s = t.scale;
                    dummy.position.set(t.x, t.y, 1.1 * s);
                    dummy.rotation.set(0, 0, rand() * Math.PI);
                    dummy.scale.set(s, s, s);
                    dummy.updateMatrix();
                    trunkMesh.setMatrixAt(idx, dummy.matrix);

                    // Tán dưới
                    dummy.position.set(t.x, t.y, 2.6 * s);
                    dummy.scale.set(s * 1.05, s * 1.05, s * 0.85);
                    dummy.updateMatrix();
                    crownMesh.setMatrixAt(idx * 2, dummy.matrix);
                    crownMesh.setColorAt(idx * 2, new THREE.Color().setHSL(0.28 + (rand() - 0.5) * 0.04, 0.55, 0.34));

                    // Tán trên
                    dummy.position.set(t.x + 0.15 * s, t.y - 0.1 * s, 3.7 * s);
                    dummy.scale.set(s * 0.78, s * 0.78, s * 0.72);
                    dummy.updateMatrix();
                    crownMesh.setMatrixAt(idx * 2 + 1, dummy.matrix);
                    crownMesh.setColorAt(idx * 2 + 1, new THREE.Color().setHSL(0.26 + (rand() - 0.5) * 0.04, 0.62, 0.42));
                });

                trunkMesh.instanceMatrix.needsUpdate = true;
                crownMesh.instanceMatrix.needsUpdate = true;
                if (crownMesh.instanceColor) crownMesh.instanceColor.needsUpdate = true;
                scene.add(trunkMesh);
                scene.add(crownMesh);
            }
        };

        // Dựng tòa nhà trước để hiện khung hình đầu tức thì; cỏ/hoa/cây dựng nối tiếp ở idle frame
        buildBuildings();

        const scheduleFoliage = () => {
            const run = () => {
                foliageTimerId = null;
                if (isRemoved) return;
                buildGrassAndFoliage();
                if (mapRef) mapRef.triggerRepaint();
            };
            if (typeof window.requestIdleCallback === 'function') {
                foliageTimerId = window.requestIdleCallback(run, { timeout: 250 });
            } else {
                foliageTimerId = setTimeout(run, 16);
            }
        };

        // Ma trận chuyển từ hệ mét cục bộ (Đông, Bắc, Cao) sang Mercator
        // Kết hợp với phép chiếu Y-xuống của MapLibre sẽ cho định thức dương (mặt ngoài hướng ra đúng)
        const modelMatrix = new THREE.Matrix4()
            .makeTranslation(origin.x, origin.y, origin.z)
            .scale(new THREE.Vector3(meterScale, -meterScale, meterScale));

        const restoreHover = (bId) => {
            const grp = buildingGroups.get(bId);
            if (!grp) return;
            grp.traverse(obj => {
                if (!obj.isMesh || !obj.userData._origMat) return;
                const activeMats = Array.isArray(obj.material) ? obj.material : [obj.material];
                activeMats.forEach(m => { if (m && typeof m.dispose === 'function') m.dispose(); });
                obj.material = obj.userData._origMat;
                delete obj.userData._origMat;
            });
        };

        const applyHover = (bId) => {
            const grp = buildingGroups.get(bId);
            if (!grp) return;
            grp.traverse(obj => {
                if (!obj.isMesh || !obj.material) return;
                obj.userData._origMat = obj.material;
                if (Array.isArray(obj.material)) {
                    obj.material = obj.material.map(m => {
                        const c = m.clone();
                        if (c.emissive) c.emissive.setHex(0x3b2f00);
                        return c;
                    });
                } else {
                    const c = obj.material.clone();
                    if (c.emissive) c.emissive.setHex(0x3b2f00);
                    obj.material = c;
                }
            });
        };

        return {
            id: 'campus-3d-world',
            type: 'custom',
            renderingMode: '3d',

            setHoveredBuilding: function (nextId) {
                if (hoveredBuildingId === nextId) return;
                if (hoveredBuildingId) restoreHover(hoveredBuildingId);
                if (nextId) applyHover(nextId);
                hoveredBuildingId = nextId;
                if (mapRef) mapRef.triggerRepaint();
            },

            onAdd: function (map, gl) {
                mapRef = map;
                renderer = new THREE.WebGLRenderer({
                    canvas: map.getCanvas(),
                    context: gl,
                    antialias: true
                });
                renderer.autoClear = false;
                if (THREE.SRGBColorSpace) {
                    renderer.outputColorSpace = THREE.SRGBColorSpace;
                } else if (THREE.sRGBEncoding) {
                    renderer.outputEncoding = THREE.sRGBEncoding;
                }
                scheduleFoliage();
            },

            render: function (gl, matrix) {
                if (!renderer) return;
                if (grassMaterial) {
                    grassMaterial.uniforms.uTime.value = (performance.now() - startTime) * 0.001;
                }

                const m = new THREE.Matrix4().fromArray(matrix);
                camera.projectionMatrix = m.multiply(modelMatrix);

                renderer.resetState();
                gl.enable(gl.DEPTH_TEST);
                gl.depthFunc(gl.LEQUAL);
                gl.depthMask(true);
                gl.disable(gl.BLEND);
                gl.clear(gl.DEPTH_BUFFER_BIT);
                renderer.render(scene, camera);

                // Chỉ chạy animation cỏ đung đưa ở ~24fps khi tab đang mở và zoom đủ gần
                if (grassMaterial && mapRef && !isRemoved
                    && document.visibilityState === 'visible'
                    && mapRef.getZoom() >= 17.5
                    && repaintTimerId === null) {
                    repaintTimerId = setTimeout(() => {
                        repaintTimerId = null;
                        if (!isRemoved && mapRef) mapRef.triggerRepaint();
                    }, 42);
                }
            },

            onRemove: function () {
                isRemoved = true;
                if (foliageTimerId !== null) {
                    if (typeof window.cancelIdleCallback === 'function') {
                        window.cancelIdleCallback(foliageTimerId);
                    } else {
                        clearTimeout(foliageTimerId);
                    }
                    foliageTimerId = null;
                }
                if (repaintTimerId !== null) {
                    clearTimeout(repaintTimerId);
                    repaintTimerId = null;
                }
                if (hoveredBuildingId) {
                    restoreHover(hoveredBuildingId);
                    hoveredBuildingId = null;
                }
                if (renderer) {
                    renderer.dispose();
                    renderer = null;
                }
                mapRef = null;
            }
        };
    }
};
