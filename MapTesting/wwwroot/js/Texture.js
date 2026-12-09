window.campusTextures = {
    register: function (map) {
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

        // 1. Vân thảm cỏ tự nhiên (128px @2x)
        addCanvas('pattern-grass', 128, (ctx, s) => {
            ctx.fillStyle = '#72C469';
            ctx.fillRect(0, 0, s, s);
            ctx.fillStyle = 'rgba(255, 255, 255, 0.08)';
            ctx.fillRect(0, 0, s / 2, s);
            for (let i = 0; i < 180; i++) {
                ctx.fillStyle = i % 3 === 0 ? '#55A84C' : (i % 3 === 1 ? '#8BD882' : '#63B65B');
                ctx.fillRect((i * 29) % s, (i * 53) % s, 3, 3);
            }
        });

        // 2. Vân Vườn hoa (96px @2x)
        addCanvas('pattern-flowers', 96, (ctx, s) => {
            ctx.fillStyle = '#5EB957';
            ctx.fillRect(0, 0, s, s);
            const colors = ['#F43F5E', '#EC4899', '#FACC15', '#FB923C', '#FFF1F2'];
            for (let i = 0; i < 48; i++) {
                ctx.fillStyle = colors[i % colors.length];
                ctx.beginPath();
                ctx.arc((i * 23 + 8) % s, (i * 41 + 10) % s, 3.5, 0, Math.PI * 2);
                ctx.fill();
            }
        });

        // 3. Vân lát gạch sân chào cờ / sân điều lệnh (64px @2x)
        addCanvas('pattern-yard', 64, (ctx, s) => {
            ctx.fillStyle = '#EAE6DC';
            ctx.fillRect(0, 0, s, s);
            ctx.fillStyle = '#E2DDD1';
            ctx.fillRect(0, 0, s / 2, s / 2);
            ctx.fillRect(s / 2, s / 2, s / 2, s / 2);
            ctx.strokeStyle = '#CFC9BC';
            ctx.lineWidth = 1.2;
            ctx.strokeRect(0.5, 0.5, s / 2 - 1, s / 2 - 1);
            ctx.strokeRect(s / 2 + 0.5, s / 2 + 0.5, s / 2 - 1, s / 2 - 1);
        });

        // 4. Vân sóng nước bể bơi / hồ (96px @2x)
        addCanvas('pattern-water', 96, (ctx, s) => {
            ctx.fillStyle = '#38BDF8';
            ctx.fillRect(0, 0, s, s);
            ctx.strokeStyle = 'rgba(255, 255, 255, 0.38)';
            ctx.lineWidth = 2.5;
            for (let y = 18; y < s; y += 32) {
                ctx.beginPath();
                ctx.moveTo(0, y);
                ctx.quadraticCurveTo(24, y - 7, 48, y);
                ctx.quadraticCurveTo(72, y + 7, 96, y);
                ctx.stroke();
            }
        });

        // 5. Vân mặt tiền tòa nhà độ nét cao (128px @2x, có chia đố cửa sổ)
        const addFacade = (name, wallColor, windowColor, bandColor) => {
            addCanvas(name, 128, (ctx, s) => {
                ctx.fillStyle = wallColor;
                ctx.fillRect(0, 0, s, s);

                for (let row = 0; row < 4; row++) {
                    const y = row * 32;
                    // Gờ phân tầng
                    ctx.fillStyle = bandColor;
                    ctx.fillRect(0, y, s, 4);

                    // 4 ô cửa sổ mỗi tầng có khung & thanh chia giữa
                    for (let col = 0; col < 4; col++) {
                        const x = col * 32 + 6;
                        ctx.fillStyle = bandColor;
                        ctx.fillRect(x - 1, y + 8, 22, 18);
                        ctx.fillStyle = windowColor;
                        ctx.fillRect(x + 1, y + 10, 18, 14);
                        ctx.fillStyle = bandColor;
                        ctx.fillRect(x + 9.5, y + 10, 1.5, 14);
                    }
                }
            });
        };

        addFacade('facade-admin', '#2563EB', '#DBEAFE', '#1E40AF');    // Nhà hiệu bộ, Hội trường, Thư viện
        addFacade('facade-academic', '#3B82F6', '#EFF6FF', '#1D4ED8'); // D1-D6, E1-E6, T1-T2
        addFacade('facade-dining', '#EA580C', '#FFEDD5', '#9A3412');   // Nhà ăn, Căng tin
        addFacade('facade-medical', '#DC2626', '#FEE2E2', '#991B1B');  // Bệnh xá
        addFacade('facade-sports', '#0891B2', '#CFFAFE', '#155E75');   // Nhà thể chất
        addFacade('facade-parking', '#7C3AED', '#EDE9FE', '#5B21B6');  // Nhà xe
        addFacade('facade-monument', '#D97706', '#FEF3C7', '#92400E'); // Tượng đài Bác
        addFacade('facade-default', '#64748B', '#E2E8F0', '#334155');  // Kho, Công vụ, Nhà bơm
    },

    buildTreesGeoJson: function () {
        return { type: 'FeatureCollection', features: [] };
    }
};