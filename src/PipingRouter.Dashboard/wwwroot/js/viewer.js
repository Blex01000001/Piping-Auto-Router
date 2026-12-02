// 3D 檢視器（Three.js r170，wwwroot/lib/three）。座標與場景相同：mm、Z 向上。
// 資料格式見 Services/ViewModel.cs（camelCase）。
//  • 每個場景物件包成一個 THREE.Group，userData = { groups, info }：
//    groups 給顯示開關用（任一群組被隱藏就隱藏）；info 是點選時顯示的文字（null 表示不能點選）。
//  • 點選（滑鼠按下與放開位置相差 < 5 px）：射線上可見、可點選的物件中，優先度最高者裡最近的一個。
//    優先度：吸附誤差 2（畫在最上層，常被管端包住）＞ 一般物件 1 ＞ 區域類（維修區、手輪淨空區）0。
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';

const OBSTACLE_COLORS = { Equipment: 0x8a9bb0, Steel: 0x6b7a8c, Wall: 0xb5ada3, Vessel: 0x9fb3a8 };
const ZONE_COLORS = { Maintenance: 0x2e9e5b, Operation: 0xd9a400, HandwheelZone: 0xd62728 };
const PIPE_COLORS = [0x1f77b4, 0xd62728, 0x2ca02c, 0x9467bd, 0xff7f0e, 0x17becf, 0x8c564b, 0xe377c2];
const MANUAL_COLORS = [0x6a3d9a, 0xb15928, 0x33a02c, 0x1f78b4];

const v3 = (a) => new THREE.Vector3(a[0], a[1], a[2]);
const PRIORITY = { zone: 0, normal: 1, overlay: 2 };

export function create(host) {
    const renderer = new THREE.WebGLRenderer({ antialias: true });
    renderer.setPixelRatio(window.devicePixelRatio);
    renderer.setClearColor(0xf4f6f8);
    host.appendChild(renderer.domElement);

    const panel = document.createElement('div');
    panel.className = 'pick-info';
    panel.hidden = true;
    host.appendChild(panel);

    const scene = new THREE.Scene();
    const camera = new THREE.PerspectiveCamera(45, 1, 10, 1e6);
    camera.up.set(0, 0, 1);
    const controls = new OrbitControls(camera, renderer.domElement);
    controls.enableDamping = true;

    scene.add(new THREE.HemisphereLight(0xffffff, 0x667788, 1.6));
    const sun = new THREE.DirectionalLight(0xffffff, 1.4);
    sun.position.set(1, -2, 3);
    scene.add(sun);

    let content = null;      // 目前場景的所有物件
    let items = [];          // 可開關／可點選的物件（THREE.Group）
    let hidden = new Set();  // 被隱藏的群組
    let selected = null;     // 目前點選的物件
    let selectBox = null;    // 點選外框
    let focusMarker = null;  // 點選規則時的閃爍標示
    let focusUntil = 0;
    let home = null;         // { target, position }：重設視角用
    let disposed = false;

    function resize() {
        const w = Math.max(1, host.clientWidth), h = Math.max(1, host.clientHeight);
        renderer.setSize(w, h, false);
        camera.aspect = w / h;
        camera.updateProjectionMatrix();
    }
    const observer = new ResizeObserver(resize);
    observer.observe(host);
    resize();

    function animate(t) {
        if (disposed) return;
        requestAnimationFrame(animate);
        controls.update();
        if (focusMarker) focusMarker.visible = t < focusUntil && Math.floor(t / 250) % 2 === 0;
        renderer.render(scene, camera);
    }
    requestAnimationFrame(animate);

    function disposeObject(obj) {
        obj.traverse((o) => {
            if (o.geometry) o.geometry.dispose();
            if (o.material) (Array.isArray(o.material) ? o.material : [o.material]).forEach((m) => m.dispose());
        });
    }

    function clear() {
        select(null);
        if (content) { scene.remove(content); disposeObject(content); content = null; }
        if (focusMarker) { scene.remove(focusMarker); disposeObject(focusMarker); focusMarker = null; }
        items = [];
    }

    // 把一組 mesh 包成可開關／可點選的物件
    function item(objects, data, priority = PRIORITY.normal) {
        const g = new THREE.Group();
        g.add(...objects);
        g.userData = { groups: data.groups ?? [], info: data.info ?? null, priority };
        g.visible = isShown(g);
        items.push(g);
        content.add(g);
        return g;
    }

    const isShown = (g) => !g.userData.groups.some((x) => hidden.has(x));

    function boxMesh(min, max, material) {
        const size = v3(max).sub(v3(min));
        const mesh = new THREE.Mesh(new THREE.BoxGeometry(size.x, size.y, size.z), material);
        mesh.position.copy(v3(min).add(v3(max)).multiplyScalar(0.5));
        return mesh;
    }

    function edges(mesh, color, opacity = 1) {
        const line = new THREE.LineSegments(new THREE.EdgesGeometry(mesh.geometry),
            new THREE.LineBasicMaterial({ color, transparent: opacity < 1, opacity }));
        line.position.copy(mesh.position);
        line.quaternion.copy(mesh.quaternion);
        return line;
    }

    // 沿 a→b 的圓柱（CylinderGeometry 預設沿 Y 軸）
    function tube(a, b, radius, material, segments = 24) {
        const dir = new THREE.Vector3().subVectors(b, a);
        const len = dir.length();
        const mesh = new THREE.Mesh(new THREE.CylinderGeometry(radius, radius, len, segments), material);
        mesh.position.copy(a).addScaledVector(dir, 0.5);
        mesh.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), dir.normalize());
        return mesh;
    }

    const axisVector = (axis) => axis === 'X' ? new THREE.Vector3(1, 0, 0) : axis === 'Y' ? new THREE.Vector3(0, 1, 0) : new THREE.Vector3(0, 0, 1);

    function zoneBox(b) {
        const color = ZONE_COLORS[b.kind] ?? 0x2e9e5b;
        const mesh = boxMesh(b.min, b.max, new THREE.MeshBasicMaterial({ color, transparent: true, opacity: 0.12, depthWrite: false }));
        return [mesh, edges(mesh, color)];
    }

    function setScene(model) {
        clear();
        if (!model) return;
        content = new THREE.Group();
        const bmin = v3(model.boundsMin), bmax = v3(model.boundsMax);
        const size = new THREE.Vector3().subVectors(bmax, bmin);
        const diag = size.length();
        const center = new THREE.Vector3().addVectors(bmin, bmax).multiplyScalar(0.5);

        // 場景範圍（線框）與地面格線（GridHelper 在 XZ 平面，轉到 XY）
        const bounds = boxMesh(model.boundsMin, model.boundsMax, new THREE.MeshBasicMaterial());
        content.add(edges(bounds, 0x9aa5b1, 0.6));
        bounds.geometry.dispose(); bounds.material.dispose();
        const gridSize = Math.max(size.x, size.y);
        const step = 1000; // 1 m 一格
        const grid = new THREE.GridHelper(Math.ceil(gridSize / step) * step, Math.ceil(gridSize / step), 0xb8c0c8, 0xd8dde2);
        grid.rotation.x = Math.PI / 2;
        grid.position.set(center.x, center.y, model.floorZ);
        content.add(grid);

        for (const b of model.boxes) {
            if (b.kind === 'HandwheelZone') { item(zoneBox(b), b, PRIORITY.zone); continue; }
            const mat = new THREE.MeshStandardMaterial({ color: OBSTACLE_COLORS[b.kind] ?? 0x8899aa, roughness: 0.8 });
            const mesh = boxMesh(b.min, b.max, mat);
            item([mesh, edges(mesh, 0x4a5563)], b);
        }
        for (const c of model.cylinders) {
            const a = v3(c.base), b = a.clone().addScaledVector(axisVector(c.axis), c.height);
            if (c.kind === 'HandwheelZone') {
                const color = ZONE_COLORS.HandwheelZone;
                const mesh = tube(a, b, c.radius, new THREE.MeshBasicMaterial({ color, transparent: true, opacity: 0.12, depthWrite: false }), 32);
                item([mesh, edges(mesh, color, 0.5)], c, PRIORITY.zone);
                continue;
            }
            const mat = new THREE.MeshStandardMaterial({ color: OBSTACLE_COLORS[c.kind] ?? 0x8899aa, roughness: 0.7 });
            item([tube(a, b, c.radius, mat, 48)], c);
        }
        for (const z of model.zones) item(zoneBox(z), z, PRIORITY.zone);

        const arrowLen = Math.max(300, diag / 25);
        for (const p of model.ports) {
            const color = PIPE_COLORS[p.lineIndex % PIPE_COLORS.length];
            const pos = v3(p.position);
            const ball = new THREE.Mesh(new THREE.SphereGeometry(arrowLen * 0.15, 16, 12),
                new THREE.MeshStandardMaterial({ color: p.role === 'start' ? 0x22aa44 : 0xcc3333 }));
            ball.position.copy(pos);
            item([ball, new THREE.ArrowHelper(v3(p.direction), pos, arrowLen, color, arrowLen * 0.3, arrowLen * 0.15)], p);
        }

        for (const p of model.pipes) {
            const palette = p.source === 'manual' ? MANUAL_COLORS : PIPE_COLORS;
            const color = palette[p.colorIndex % palette.length];
            const solid = new THREE.MeshStandardMaterial({ color, roughness: 0.4, metalness: 0.2 });
            const shell = new THREE.MeshStandardMaterial({ color, transparent: true, opacity: 0.18, depthWrite: false });
            const pts = p.points.map(v3);
            const meshes = [];
            for (let i = 0; i + 1 < pts.length; i++) {
                meshes.push(tube(pts[i], pts[i + 1], p.outerRadius, solid));
                if (p.insulatedRadius > p.outerRadius + 1e-9) meshes.push(tube(pts[i], pts[i + 1], p.insulatedRadius, shell));
            }
            for (let i = 1; i + 1 < pts.length; i++) {      // 彎頭處補球，接縫才不會缺角
                const joint = new THREE.Mesh(new THREE.SphereGeometry(p.outerRadius, 16, 12), solid);
                joint.position.copy(pts[i]);
                meshes.push(joint);
            }
            item(meshes, p);
        }

        for (const c of model.components) {
            const s = c.size ?? [200, 200, 200];
            const mesh = new THREE.Mesh(new THREE.BoxGeometry(s[0], s[1], s[2]),
                new THREE.MeshStandardMaterial({ color: 0x444444, roughness: 0.5 }));
            mesh.position.copy(v3(c.center));
            mesh.quaternion.setFromUnitVectors(new THREE.Vector3(1, 0, 0), v3(c.axis).normalize());
            const objs = [mesh];
            if (c.handwheel) {
                const wheel = new THREE.Mesh(new THREE.TorusGeometry(Math.max(80, s[1] * 0.6), 15, 8, 32),
                    new THREE.MeshStandardMaterial({ color: 0xd62728 }));
                wheel.position.copy(v3(c.handwheel));
                const stem = new THREE.Line(new THREE.BufferGeometry().setFromPoints([v3(c.center), v3(c.handwheel)]),
                    new THREE.LineBasicMaterial({ color: 0x444444 }));
                objs.push(wheel, stem);
            }
            item(objs, c);
        }

        // 吸附誤差：接口原座標 → 格子中心的虛線與小球。格子中心就是管端，會被管子包住，
        // 所以關掉深度測試、最後才畫（永遠在最上層），點選優先度也最高。
        const snapR = Math.max(25, diag / 400);
        for (const s of model.snaps) {
            const a = v3(s.port), b = v3(s.cell);
            const line = new THREE.Line(new THREE.BufferGeometry().setFromPoints([a, b]),
                new THREE.LineDashedMaterial({ color: 0x111111, dashSize: snapR, gapSize: snapR * 0.6, depthTest: false }));
            line.computeLineDistances();
            const ball = new THREE.Mesh(new THREE.SphereGeometry(snapR, 12, 8),
                new THREE.MeshBasicMaterial({ color: 0x111111, depthTest: false }));
            ball.position.copy(b);
            line.renderOrder = ball.renderOrder = 10;
            line.raycast = () => {};   // 虛線從接口出發，會搶走接口的點選；只讓小球可點

            item([line, ball], s, PRIORITY.overlay);
        }

        const markerR = Math.max(60, diag / 120);
        for (const m of model.markers) {
            const mesh = new THREE.Mesh(new THREE.SphereGeometry(markerR, 16, 12),
                new THREE.MeshBasicMaterial({ color: m.severity === 'error' ? 0xff0000 : 0xff9900, transparent: true, opacity: 0.85 }));
            mesh.position.copy(v3(m.position));
            item([mesh], m);
        }

        scene.add(content);

        focusMarker = new THREE.Mesh(new THREE.SphereGeometry(markerR * 2.2, 24, 16),
            new THREE.MeshBasicMaterial({ color: 0xffff00, wireframe: true }));
        focusMarker.visible = false;
        scene.add(focusMarker);

        // 預設視角：從 -Y、+X 側斜上方看整個場景
        home = {
            target: center.clone(),
            position: center.clone().add(new THREE.Vector3(0.6, -1.1, 0.8).normalize().multiplyScalar(diag * 1.1)),
        };
        resetView();
    }

    function setHidden(groups) {
        hidden = new Set(groups ?? []);
        for (const g of items) g.visible = isShown(g);
        if (selected && !selected.visible) select(null);
    }

    // ---- 點選 ----
    const raycaster = new THREE.Raycaster();
    const pointer = new THREE.Vector2();
    let downAt = null;

    function visibleChain(o) {
        for (; o; o = o.parent) if (!o.visible) return false;
        return true;
    }

    function pickAt(clientX, clientY) {
        const rect = renderer.domElement.getBoundingClientRect();
        pointer.set(((clientX - rect.left) / rect.width) * 2 - 1, -((clientY - rect.top) / rect.height) * 2 + 1);
        raycaster.setFromCamera(pointer, camera);
        raycaster.params.Line.threshold = 20;
        const hits = raycaster.intersectObjects(items.filter((g) => g.visible && g.userData.info), true);
        let best = null;   // hits 已依距離排序：同優先度保留最近的
        for (const h of hits) {
            if (!visibleChain(h.object)) continue;
            let g = h.object;
            while (g && !items.includes(g)) g = g.parent;
            if (!g) continue;
            if (!best || g.userData.priority > best.userData.priority) best = g;
        }
        return best;
    }

    function select(g) {
        if (selectBox) { scene.remove(selectBox); disposeObject(selectBox); selectBox = null; }
        selected = g;
        if (!g) { panel.hidden = true; return; }
        selectBox = new THREE.Box3Helper(new THREE.Box3().setFromObject(g), 0xffcc00);
        scene.add(selectBox);
        panel.replaceChildren();
        const close = document.createElement('button');
        close.className = 'close';
        close.textContent = '×';
        close.title = '關閉';
        close.onclick = () => select(null);
        panel.appendChild(close);
        g.userData.info.forEach((text, i) => {
            const div = document.createElement('div');
            div.className = i === 0 ? 'title' : 'line';
            div.textContent = text;
            panel.appendChild(div);
        });
        panel.hidden = false;
    }

    const dom = renderer.domElement;
    const onDown = (e) => { downAt = { x: e.clientX, y: e.clientY }; };
    const onUp = (e) => {
        if (!downAt || e.button !== 0) { downAt = null; return; }
        const moved = Math.hypot(e.clientX - downAt.x, e.clientY - downAt.y);
        downAt = null;
        if (moved < 5) select(pickAt(e.clientX, e.clientY));
    };
    dom.addEventListener('pointerdown', onDown);
    dom.addEventListener('pointerup', onUp);

    function resetView() {
        if (!home) return;
        controls.target.copy(home.target);
        camera.position.copy(home.position);
        controls.update();
    }

    function focus(position) {
        if (!focusMarker) return;
        const p = v3(position);
        const offset = new THREE.Vector3().subVectors(camera.position, controls.target);
        controls.target.copy(p);
        camera.position.copy(p).add(offset);
        focusMarker.position.copy(p);
        focusUntil = performance.now() + 2500;
    }

    function dispose() {
        disposed = true;
        observer.disconnect();
        dom.removeEventListener('pointerdown', onDown);
        dom.removeEventListener('pointerup', onUp);
        clear();
        controls.dispose();
        renderer.dispose();
        dom.remove();
        panel.remove();
    }

    return { setScene, setHidden, focus, resetView, dispose };
}
