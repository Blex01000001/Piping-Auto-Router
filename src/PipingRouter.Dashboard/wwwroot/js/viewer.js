// 3D 檢視器（Three.js r170，wwwroot/lib/three）。座標與場景相同：mm、Z 向上。
// 資料格式見 Services/ViewModel.cs（camelCase）。
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';

const OBSTACLE_COLORS = { Equipment: 0x8a9bb0, Steel: 0x6b7a8c, Wall: 0xb5ada3, Vessel: 0x9fb3a8 };
const ZONE_COLORS = { Maintenance: 0x2e9e5b, Operation: 0xd9a400 };
const PIPE_COLORS = [0x1f77b4, 0xd62728, 0x2ca02c, 0x9467bd, 0xff7f0e, 0x17becf, 0x8c564b, 0xe377c2];
const MANUAL_COLORS = [0x6a3d9a, 0xb15928, 0x33a02c, 0x1f78b4];

const v3 = (a) => new THREE.Vector3(a[0], a[1], a[2]);

export function create(host) {
    const renderer = new THREE.WebGLRenderer({ antialias: true });
    renderer.setPixelRatio(window.devicePixelRatio);
    renderer.setClearColor(0xf4f6f8);
    host.appendChild(renderer.domElement);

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
        if (focusMarker) {
            const on = t < focusUntil;
            focusMarker.visible = on && Math.floor(t / 250) % 2 === 0;
        }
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
        if (content) { scene.remove(content); disposeObject(content); content = null; }
        if (focusMarker) { scene.remove(focusMarker); disposeObject(focusMarker); focusMarker = null; }
    }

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
    function tube(a, b, radius, material) {
        const dir = new THREE.Vector3().subVectors(b, a);
        const len = dir.length();
        const mesh = new THREE.Mesh(new THREE.CylinderGeometry(radius, radius, len, 24), material);
        mesh.position.copy(a).addScaledVector(dir, 0.5);
        mesh.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), dir.normalize());
        return mesh;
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
            const mat = new THREE.MeshStandardMaterial({ color: OBSTACLE_COLORS[b.kind] ?? 0x8899aa, roughness: 0.8 });
            const mesh = boxMesh(b.min, b.max, mat);
            content.add(mesh, edges(mesh, 0x4a5563));
        }
        for (const c of model.cylinders) {
            const mat = new THREE.MeshStandardMaterial({ color: OBSTACLE_COLORS[c.kind] ?? 0x8899aa, roughness: 0.7 });
            const axis = c.axis === 'X' ? new THREE.Vector3(1, 0, 0) : c.axis === 'Y' ? new THREE.Vector3(0, 1, 0) : new THREE.Vector3(0, 0, 1);
            const a = v3(c.base), b = a.clone().addScaledVector(axis, c.height);
            content.add(tube(a, b, c.radius, mat));
        }
        for (const z of model.zones) {
            const color = ZONE_COLORS[z.kind] ?? 0x2e9e5b;
            const mesh = boxMesh(z.min, z.max, new THREE.MeshBasicMaterial({ color, transparent: true, opacity: 0.12, depthWrite: false }));
            content.add(mesh, edges(mesh, color));
        }

        const arrowLen = Math.max(300, diag / 25);
        for (const p of model.ports) {
            const color = PIPE_COLORS[p.lineIndex % PIPE_COLORS.length];
            const pos = v3(p.position);
            const ball = new THREE.Mesh(new THREE.SphereGeometry(arrowLen * 0.15, 16, 12),
                new THREE.MeshStandardMaterial({ color: p.role === 'start' ? 0x22aa44 : 0xcc3333 }));
            ball.position.copy(pos);
            content.add(ball, new THREE.ArrowHelper(v3(p.direction), pos, arrowLen, color, arrowLen * 0.3, arrowLen * 0.15));
        }

        for (const p of model.pipes) {
            const palette = p.source === 'manual' ? MANUAL_COLORS : PIPE_COLORS;
            const color = palette[p.colorIndex % palette.length];
            const solid = new THREE.MeshStandardMaterial({ color, roughness: 0.4, metalness: 0.2 });
            const pts = p.points.map(v3);
            for (let i = 0; i + 1 < pts.length; i++) {
                content.add(tube(pts[i], pts[i + 1], p.outerRadius, solid));
                if (p.insulatedRadius > p.outerRadius + 1e-9) {
                    content.add(tube(pts[i], pts[i + 1], p.insulatedRadius,
                        new THREE.MeshStandardMaterial({ color, transparent: true, opacity: 0.18, depthWrite: false })));
                }
            }
            for (let i = 1; i + 1 < pts.length; i++) {      // 彎頭處補球，接縫才不會缺角
                const joint = new THREE.Mesh(new THREE.SphereGeometry(p.outerRadius, 16, 12), solid);
                joint.position.copy(pts[i]);
                content.add(joint);
            }
        }

        for (const c of model.components) {
            const mat = new THREE.MeshStandardMaterial({ color: 0x444444, roughness: 0.5 });
            const s = c.size ?? [200, 200, 200];
            const mesh = new THREE.Mesh(new THREE.BoxGeometry(s[0], s[1], s[2]), mat);
            mesh.position.copy(v3(c.center));
            mesh.quaternion.setFromUnitVectors(new THREE.Vector3(1, 0, 0), v3(c.axis).normalize());
            content.add(mesh);
            if (c.handwheel) {
                const wheel = new THREE.Mesh(new THREE.TorusGeometry(Math.max(80, s[1] * 0.6), 15, 8, 32),
                    new THREE.MeshStandardMaterial({ color: 0xd62728 }));
                wheel.position.copy(v3(c.handwheel));
                const stem = new THREE.Line(new THREE.BufferGeometry().setFromPoints([v3(c.center), v3(c.handwheel)]),
                    new THREE.LineBasicMaterial({ color: 0x444444 }));
                content.add(wheel, stem);
            }
        }

        const markerR = Math.max(60, diag / 120);
        for (const m of model.markers) {
            const mesh = new THREE.Mesh(new THREE.SphereGeometry(markerR, 16, 12),
                new THREE.MeshBasicMaterial({ color: m.severity === 'error' ? 0xff0000 : 0xff9900, transparent: true, opacity: 0.85 }));
            mesh.position.copy(v3(m.position));
            content.add(mesh);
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
        clear();
        controls.dispose();
        renderer.dispose();
        renderer.domElement.remove();
    }

    return { setScene, focus, resetView, dispose };
}
