/* ============================================================================
 * [NOTE] wwwroot/js/Texture.js - Bộ sinh Procedural Canvas Textures (2D MapLibre & 3D Three.js)
 * - Gắn vào global `window.campusTextures`, phải nạp TRƯỚC Campus3DLayer.js & MapLibre.js.
 * - Dùng bộ sinh số ngẫu nhiên giả lập `_seededRandom` (Park-Miller LCG) để vân bề mặt
 *   đồng nhất mỗi lần tải trang.
 * - `register(map)`: Tạo ImageData @2x pixelRatio đăng ký vào MapLibre cho:
 *   + pattern-grass (256px), pattern-flowers (192px), pattern-yard (128px),
 *     pattern-water (192px, có sóng caustics), và 8 pattern mặt tiền facade-* dự phòng.
 * - `createArchitecturalTextures(THREE)`: Sinh CanvasTexture độ phân giải cao (512px/256px)
 *   có anisotropy=8 & sRGB cho Three.js: 8 mặt tiền tòa nhà (cửa sổ, đố cửa, ánh đèn ấm)
 *   và 4 vật liệu mái (terracotta, slate, cobalt, concrete).
 * ============================================================================ */
window.campusTextures = {
    // Bộ sinh số ngẫu nhiên giả lập có hạt giống để vân bề mặt đồng nhất
    _seededRandom: function (seed) {
        let s = seed % 2147483647;
        if (s <= 0) s += 2147483646;
        return () => {
            s = (s * 16807) % 2147483647;
            return (s - 1) / 2147483646;
        };
    },

    register: function (map) {
        const rand = this._seededRandom(202612);

        const addCanvas = (name, size, drawFn) => {
            if (map.hasImage(name)) return;
            const canvas = document.createElement('canvas');
            canvas.width = size;
            canvas.height = size;
            const ctx = canvas.getContext('2d');
            drawFn(ctx, size);
            const imgData = ctx.getImageData(0, 0, size, size);
            map.addImage(
                name,
                {
                    width: size,
                    height: size,
                    data: new Uint8Array(imgData.data.buffer)
                },
                { pixelRatio: 2 } // Giữ vân sắc nét khi zoom sâu
            );
        };

        // 1. Vân thảm cỏ tự nhiên liền mạch (256px @2x, không còn sọc vuông lặp)
        addCanvas('pattern-grass', 256, (ctx, s) => {
            ctx.fillStyle = '#4e9f45';
            ctx.fillRect(0, 0, s, s);

            // Các mảng sáng tối hữu cơ (soft patches) quấn biên liền mạch
            const patches = [
                'rgba(104, 184, 78, 0.24)',
                'rgba(58, 132, 52, 0.22)',
                'rgba(134, 208, 96, 0.16)'
            ];
            for (let i = 0; i < 42; i++) {
                const x = rand() * s;
                const y = rand() * s;
                const r = 18 + rand() * 28;
                ctx.fillStyle = patches[i % patches.length];
                for (let ox = -s; ox <= s; ox += s) {
                    for (let oy = -s; oy <= s; oy += s) {
                        ctx.beginPath();
                        ctx.arc(x + ox, y + oy, r, 0, Math.PI * 2);
                        ctx.fill();
                    }
                }
            }

            // Các nét lá cỏ nhỏ đan xen nhiều hướng
            const bladeColors = ['#3c8336', '#5eb34f', '#7bcf63', '#46923f', '#8de072'];
            for (let i = 0; i < 1100; i++) {
                const x = rand() * s;
                const y = rand() * s;
                const len = 3 + rand() * 5;
                const angle = -Math.PI / 2 + (rand() - 0.5) * 0.9;
                ctx.strokeStyle = bladeColors[Math.floor(rand() * bladeColors.length)];
                ctx.lineWidth = 1.1;
                ctx.beginPath();
                ctx.moveTo(x, y);
                ctx.lineTo(x + Math.cos(angle) * len, y + Math.sin(angle) * len);
                ctx.stroke();
            }
        });

        // 2. Vân Vườn hoa (192px @2x) - nền cỏ đậm + cụm lá và cánh hoa tự nhiên
        addCanvas('pattern-flowers', 192, (ctx, s) => {
            ctx.fillStyle = '#3f8f3b';
            ctx.fillRect(0, 0, s, s);

            for (let i = 0; i < 240; i++) {
                ctx.fillStyle = i % 2 === 0 ? 'rgba(88, 172, 74, 0.35)' : 'rgba(38, 102, 36, 0.3)';
                ctx.beginPath();
                ctx.arc(rand() * s, rand() * s, 4 + rand() * 6, 0, Math.PI * 2);
                ctx.fill();
            }

            const flowerPalettes = [
                ['#f43f5e', '#fda4af'],
                ['#ec4899', '#fbcfe8'],
                ['#facc15', '#fef08a'],
                ['#fb923c', '#fed7aa'],
                ['#f8fafc', '#fde047']
            ];
            for (let i = 0; i < 85; i++) {
                const cx = rand() * s;
                const cy = rand() * s;
                const pal = flowerPalettes[Math.floor(rand() * flowerPalettes.length)];
                const r = 2.6 + rand() * 2.2;
                ctx.fillStyle = pal[0];
                ctx.beginPath();
                ctx.arc(cx, cy, r, 0, Math.PI * 2);
                ctx.fill();
                ctx.fillStyle = pal[1];
                ctx.beginPath();
                ctx.arc(cx, cy, r * 0.42, 0, Math.PI * 2);
                ctx.fill();
            }
        });

        // 3. Vân lát gạch sân chào cờ / sân điều lệnh (128px @2x)
        addCanvas('pattern-yard', 128, (ctx, s) => {
            ctx.fillStyle = '#e6e0d4';
            ctx.fillRect(0, 0, s, s);

            const tileSize = 32;
            const tones = ['#eae4d8', '#e3ddd0', '#ded7c9', '#ece7dc'];
            for (let gx = 0; gx < s; gx += tileSize) {
                for (let gy = 0; gy < s; gy += tileSize) {
                    ctx.fillStyle = tones[Math.floor(rand() * tones.length)];
                    ctx.fillRect(gx + 1, gy + 1, tileSize - 2, tileSize - 2);
                    // Chấm nhiễu đá nhẹ
                    ctx.fillStyle = 'rgba(120, 113, 108, 0.08)';
                    for (let k = 0; k < 6; k++) {
                        ctx.fillRect(gx + 2 + rand() * (tileSize - 4), gy + 2 + rand() * (tileSize - 4), 1.5, 1.5);
                    }
                }
            }
            // Mạch vữa gạch tinh tế
            ctx.strokeStyle = 'rgba(168, 162, 152, 0.55)';
            ctx.lineWidth = 1;
            for (let g = 0; g <= s; g += tileSize) {
                ctx.beginPath();
                ctx.moveTo(g + 0.5, 0);
                ctx.lineTo(g + 0.5, s);
                ctx.stroke();
                ctx.beginPath();
                ctx.moveTo(0, g + 0.5);
                ctx.lineTo(s, g + 0.5);
                ctx.stroke();
            }
        });

        // 4. Vân sóng nước bể bơi / hồ (192px @2x)
        addCanvas('pattern-water', 192, (ctx, s) => {
            const grad = ctx.createLinearGradient(0, 0, s, s);
            grad.addColorStop(0, '#0ea5e9');
            grad.addColorStop(0.5, '#38bdf8');
            grad.addColorStop(1, '#0284c7');
            ctx.fillStyle = grad;
            ctx.fillRect(0, 0, s, s);

            // Hiệu ứng khúc xạ ánh sáng dưới nước (caustics)
            ctx.strokeStyle = 'rgba(224, 242, 254, 0.34)';
            ctx.lineWidth = 2;
            for (let y = 16; y < s; y += 32) {
                ctx.beginPath();
                ctx.moveTo(0, y);
                for (let x = 0; x <= s; x += 24) {
                    const dy = Math.sin((x / s) * Math.PI * 2 + y * 0.1) * 5;
                    ctx.lineTo(x, y + dy);
                }
                ctx.stroke();
            }
            ctx.strokeStyle = 'rgba(255, 255, 255, 0.18)';
            ctx.lineWidth = 1.2;
            for (let y = 32; y < s; y += 32) {
                ctx.beginPath();
                ctx.moveTo(0, y);
                for (let x = 0; x <= s; x += 24) {
                    const dy = Math.cos((x / s) * Math.PI * 2 + y * 0.12) * 4;
                    ctx.lineTo(x, y + dy);
                }
                ctx.stroke();
            }
        });

        // 5. Vân mặt tiền tòa nhà dự phòng cho MapLibre (256px @2x)
        const addFacade = (name, wallColor, wallShade, windowTop, windowBottom, bandColor) => {
            addCanvas(name, 256, (ctx, s) => {
                ctx.fillStyle = wallColor;
                ctx.fillRect(0, 0, s, s);

                // Nhiễu bề mặt sơn / bê tông nhẹ
                for (let i = 0; i < 600; i++) {
                    ctx.fillStyle = i % 2 === 0 ? 'rgba(255,255,255,0.04)' : 'rgba(0,0,0,0.04)';
                    ctx.fillRect(rand() * s, rand() * s, 2, 2);
                }

                const rows = 4;
                const rowH = s / rows;
                const cols = 4;
                const colW = s / cols;

                for (let row = 0; row < rows; row++) {
                    const y = row * rowH;
                    // Gờ phân tầng & bóng đổ dưới gờ
                    ctx.fillStyle = bandColor;
                    ctx.fillRect(0, y, s, 6);
                    ctx.fillStyle = wallShade;
                    ctx.fillRect(0, y + 6, s, 3);

                    for (let col = 0; col < cols; col++) {
                        const x = col * colW + 10;
                        const w = colW - 20;
                        const h = rowH - 22;
                        const wy = y + 13;

                        // Khung cửa ngoài
                        ctx.fillStyle = bandColor;
                        ctx.fillRect(x - 2, wy - 2, w + 4, h + 4);

                        // Kính phản chiếu bầu trời
                        const wGrad = ctx.createLinearGradient(x, wy, x, wy + h);
                        wGrad.addColorStop(0, windowTop);
                        wGrad.addColorStop(1, windowBottom);
                        ctx.fillStyle = wGrad;
                        ctx.fillRect(x, wy, w, h);

                        // Ánh sáng chéo trên kính
                        ctx.fillStyle = 'rgba(255,255,255,0.28)';
                        ctx.beginPath();
                        ctx.moveTo(x + 2, wy + 2);
                        ctx.lineTo(x + w * 0.55, wy + 2);
                        ctx.lineTo(x + w * 0.25, wy + h - 2);
                        ctx.lineTo(x + 2, wy + h - 2);
                        ctx.closePath();
                        ctx.fill();

                        // Đố cửa giữa
                        ctx.fillStyle = bandColor;
                        ctx.fillRect(x + w / 2 - 1.2, wy, 2.4, h);
                        ctx.fillRect(x, wy + h * 0.52, w, 2);
                    }
                }
            });
        };

        addFacade('facade-admin', '#e2e8f0', '#cbd5e1', '#1e3a8a', '#60a5fa', '#94a3b8');
        addFacade('facade-academic', '#f1f5f9', '#cbd5e1', '#0369a1', '#7dd3fc', '#64748b');
        addFacade('facade-dining', '#fef3c7', '#fde68a', '#9a3412', '#fb923c', '#b45309');
        addFacade('facade-medical', '#fef2f2', '#fecaca', '#7f1d1d', '#fca5a5', '#b91c1c');
        addFacade('facade-sports', '#ecfeff', '#cffafe', '#155e75', '#22d3ee', '#0e7490');
        addFacade('facade-parking', '#ede9fe', '#ddd6fe', '#4c1d95', '#a78bfa', '#6d28d9');
        addFacade('facade-monument', '#fef3c7', '#fde68a', '#78350f', '#fbbf24', '#b45309');
        addFacade('facade-default', '#e2e8f0', '#cbd5e1', '#334155', '#94a3b8', '#475569');
    },

    // Sinh CanvasTexture chất lượng cao cho mô hình 3D Three.js
    createArchitecturalTextures: function (THREE) {
        if (!THREE) return null;
        const rand = this._seededRandom(998877);

        const makeTexture = (size, drawFn, repeatX = 1, repeatY = 1) => {
            const canvas = document.createElement('canvas');
            canvas.width = size;
            canvas.height = size;
            const ctx = canvas.getContext('2d');
            drawFn(ctx, size);
            const tex = new THREE.CanvasTexture(canvas);
            tex.wrapS = THREE.RepeatWrapping;
            tex.wrapT = THREE.RepeatWrapping;
            tex.repeat.set(repeatX, repeatY);
            tex.anisotropy = 8;
            if (THREE.SRGBColorSpace) {
                tex.colorSpace = THREE.SRGBColorSpace;
            } else if (THREE.sRGBEncoding) {
                tex.encoding = THREE.sRGBEncoding;
            }
            tex.needsUpdate = true;
            return tex;
        };

        const buildFacade = (wallHex, accentHex, glassTop, glassBot, mullionHex, warmLights) => {
            return makeTexture(512, (ctx, s) => {
                ctx.fillStyle = wallHex;
                ctx.fillRect(0, 0, s, s);

                // Kết cấu vữa/tường mịn
                for (let i = 0; i < 2400; i++) {
                    ctx.fillStyle = i % 2 === 0 ? 'rgba(255,255,255,0.045)' : 'rgba(15,23,42,0.035)';
                    ctx.fillRect(rand() * s, rand() * s, 2, 2);
                }

                const floors = 4;
                const floorH = s / floors;
                const bays = 4;
                const bayW = s / bays;

                for (let f = 0; f < floors; f++) {
                    const y = f * floorH;
                    // Dải gờ phân tầng
                    ctx.fillStyle = accentHex;
                    ctx.fillRect(0, y, s, 10);
                    ctx.fillStyle = 'rgba(15, 23, 42, 0.14)';
                    ctx.fillRect(0, y + 10, s, 4);

                    for (let b = 0; b < bays; b++) {
                        const wx = b * bayW + 18;
                        const wy = y + 24;
                        const ww = bayW - 36;
                        const wh = floorH - 42;

                        // Bóng hốc cửa sổ
                        ctx.fillStyle = 'rgba(15, 23, 42, 0.22)';
                        ctx.fillRect(wx - 3, wy - 3, ww + 6, wh + 8);

                        // Khung nhôm
                        ctx.fillStyle = mullionHex;
                        ctx.fillRect(wx - 2, wy - 2, ww + 4, wh + 4);

                        // Kính cửa sổ
                        const isLit = warmLights && rand() > 0.62;
                        const grad = ctx.createLinearGradient(wx, wy, wx, wy + wh);
                        if (isLit) {
                            grad.addColorStop(0, '#fef08a');
                            grad.addColorStop(1, '#f59e0b');
                        } else {
                            grad.addColorStop(0, glassTop);
                            grad.addColorStop(1, glassBot);
                        }
                        ctx.fillStyle = grad;
                        ctx.fillRect(wx, wy, ww, wh);

                        // Phản chiếu trời chéo
                        ctx.fillStyle = 'rgba(255,255,255,0.22)';
                        ctx.beginPath();
                        ctx.moveTo(wx + 2, wy + 2);
                        ctx.lineTo(wx + ww * 0.6, wy + 2);
                        ctx.lineTo(wx + ww * 0.22, wy + wh - 2);
                        ctx.lineTo(wx + 2, wy + wh - 2);
                        ctx.closePath();
                        ctx.fill();

                        // Đố dọc + đố ngang
                        ctx.fillStyle = mullionHex;
                        ctx.fillRect(wx + ww * 0.5 - 1.5, wy, 3, wh);
                        ctx.fillRect(wx, wy + wh * 0.58, ww, 2.5);

                        // Bệ cửa sổ nhô nhẹ
                        ctx.fillStyle = accentHex;
                        ctx.fillRect(wx - 4, wy + wh + 1, ww + 8, 5);
                    }
                }
            });
        };

        const buildRoofTiles = (baseHex, ridgeHex) => {
            return makeTexture(256, (ctx, s) => {
                ctx.fillStyle = baseHex;
                ctx.fillRect(0, 0, s, s);
                const rows = 12;
                const cols = 12;
                const rh = s / rows;
                const cw = s / cols;
                for (let r = 0; r < rows; r++) {
                    ctx.fillStyle = r % 2 === 0 ? 'rgba(255,255,255,0.06)' : 'rgba(0,0,0,0.08)';
                    ctx.fillRect(0, r * rh, s, rh * 0.45);
                    ctx.fillStyle = ridgeHex;
                    ctx.fillRect(0, (r + 1) * rh - 2, s, 2);
                    for (let c = 0; c < cols; c++) {
                        ctx.fillRect(c * cw, r * rh, 1.5, rh);
                    }
                }
            });
        };

        return {
            facades: {
                admin: buildFacade('#f1ece1', '#cbd5e1', '#1e3a8a', '#60a5fa', '#334155', true),
                academic: buildFacade('#f4f6f8', '#cbd5e1', '#0c4a6e', '#38bdf8', '#475569', true),
                dining: buildFacade('#f8efe4', '#e7d5be', '#7c2d12', '#fb923c', '#57534e', true),
                medical: buildFacade('#f8fafc', '#fca5a5', '#0f766e', '#5eead4', '#475569', true),
                sports: buildFacade('#e2e8f0', '#94a3b8', '#155e75', '#22d3ee', '#334155', false),
                parking: buildFacade('#e5e7eb', '#9ca3af', '#4b5563', '#9ca3af', '#374151', false),
                monument: buildFacade('#f5e6c8', '#d97706', '#92400e', '#fbbf24', '#78350f', false),
                service: buildFacade('#e2e8f0', '#94a3b8', '#334155', '#64748b', '#475569', false)
            },
            roofs: {
                terracotta: buildRoofTiles('#b4432c', '#7c2d12'),
                slate: buildRoofTiles('#334155', '#1e293b'),
                cobalt: buildRoofTiles('#1e40af', '#172554'),
                concrete: makeTexture(256, (ctx, s) => {
                    ctx.fillStyle = '#cbd5e1';
                    ctx.fillRect(0, 0, s, s);
                    for (let i = 0; i < 900; i++) {
                        ctx.fillStyle = i % 2 === 0 ? 'rgba(255,255,255,0.08)' : 'rgba(15,23,42,0.06)';
                        ctx.fillRect(rand() * s, rand() * s, 3, 3);
                    }
                    ctx.strokeStyle = 'rgba(100,116,139,0.22)';
                    ctx.lineWidth = 1;
                    for (let g = 0; g <= s; g += 64) {
                        ctx.beginPath(); ctx.moveTo(g, 0); ctx.lineTo(g, s); ctx.stroke();
                        ctx.beginPath(); ctx.moveTo(0, g); ctx.lineTo(s, g); ctx.stroke();
                    }
                })
            }
        };
    }
};
