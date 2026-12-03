using PipingRouter.Engine;
using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Io;
using PipingRouter.Engine.Routing;
using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;
using Xunit;
using static PipingRouter.Tests.Rules.RuleTestKit;

namespace PipingRouter.Tests.Routing;

internal static class RouteTestKit
{
    /// <summary>範例佈線設定：格子 100、長度 1、彎頭 50、區域 20（皆為範例值）。</summary>
    public static RoutingConfig Config { get; } =
        RoutingConfigJson.Load(RepoPaths.Combine("config", "routing.example.json")).ValueOrThrow();

    public static SceneModel LoadScene(string name) =>
        SceneJson.Load(RepoPaths.Combine("samples", "scenes", name + ".json")).ValueOrThrow();

    public static VoxelGrid GridFor(SceneModel scene, LineRequest line, RoutingConfig? config = null,
        RuleConfig? rules = null, VoxelizeOptions? options = null)
    {
        var r = Voxelizer.Build(scene, rules ?? Example, (config ?? Config).VoxelSizeMm, line.CollisionRadiusMm, options);
        Assert.True(r.Ok, r.Message);
        return r.Grid!;
    }

    public static RouteResult Route(SceneModel scene, int lineIndex = 0, RoutingConfig? config = null, RuleConfig? rules = null) =>
        LineRouter.Route(scene, scene.Lines[lineIndex], rules ?? Example, config ?? Config);

    /// <summary>以預設權重換算期望成本：長度 mm × 長度權重 + 彎頭數 × 彎頭權重 + 區域格數 × 區域權重（皆 ×1000 定點）。</summary>
    public static long Units(double mm, int bends, int zoneCells = 0, RoutingConfig? config = null)
    {
        var w = (config ?? Config).Weights;
        return (long)Math.Round(mm * w.Length * CostUnits.Scale)
             + bends * (long)Math.Round(w.Bend * CostUnits.Scale)
             + zoneCells * (long)Math.Round(w.ZonePenaltyPerCell * CostUnits.Scale);
    }

    public static AxisDirection DirectionOf(CellIndex a, CellIndex b)
    {
        var d = (b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        return d switch
        {
            (1, 0, 0) => AxisDirection.PosX,
            (-1, 0, 0) => AxisDirection.NegX,
            (0, 1, 0) => AxisDirection.PosY,
            (0, -1, 0) => AxisDirection.NegY,
            (0, 0, 1) => AxisDirection.PosZ,
            (0, 0, -1) => AxisDirection.NegZ,
            _ => throw new Xunit.Sdk.XunitException($"{a}→{b} 不是相鄰的軸向一步"),
        };
    }

    /// <summary>
    /// 驗證一條成功的路徑：格子相鄰且全自由、起訖方向正確、不回頭、折線全為軸向且共線已合併、
    /// 彎頭數／長度／成本與重新計算一致，並且通過精確的規則檢查（不干涉、淨距、不穿越維修區）。
    /// </summary>
    public static void AssertValid(SceneModel scene, LineRequest line, RouteResult r, VoxelGrid grid,
        RoutingConfig? config = null, RuleConfig? rules = null, bool allowSelfOverlap = false)
    {
        config ??= Config;
        rules ??= Example;
        Assert.True(r.Success, r.Failure?.ToString());
        Assert.Null(r.Failure);
        var cells = r.Cells;
        Assert.True(cells.Count >= 2);
        Assert.Equal(r.Snap!.StartCell, cells[0]);
        Assert.Equal(r.Snap.EndCell, cells[^1]);

        var dirs = new List<AxisDirection>();
        for (int i = 1; i < cells.Count; i++) dirs.Add(DirectionOf(cells[i - 1], cells[i]));
        Assert.Equal(line.Start.Direction, dirs[0]);                       // 第一步沿起點接口方向
        Assert.Equal(line.End.Direction.Opposite(), dirs[^1]);             // 最後一步沿終點接口方向的反向
        for (int i = 1; i < dirs.Count; i++) Assert.NotEqual(dirs[i - 1].Opposite(), dirs[i]);   // 不回頭
        foreach (var c in cells) Assert.False(grid.IsBlocked(c), $"路徑穿過被擋的格子 {c}");
        // 自交只能以警告標示：有重複格子 ⇔ 有 SelfOverlap 警告（若 allowSelfOverlap 為 false 則不得自交）
        bool overlaps = cells.Distinct().Count() != cells.Count;
        Assert.Equal(overlaps, r.Warnings.Any(w => w.Code == "SelfOverlap"));
        if (!allowSelfOverlap) Assert.False(overlaps, "路徑自己和自己重疊");
        Assert.DoesNotContain(cells.Skip(1), c => c == cells[0]);          // 起點格是端點專用，不會再經過

        // 折線
        var poly = r.Polyline;
        Assert.Equal(grid.CellCenter(cells[0]), poly[0]);
        Assert.Equal(grid.CellCenter(cells[^1]), poly[^1]);
        double length = 0;
        for (int i = 0; i + 1 < poly.Count; i++)
        {
            var seg = new Segment(poly[i], poly[i + 1]);
            Assert.False(seg.IsDegenerate);
            Assert.True(seg.IsAxisAligned(), $"線段 {i} 不是軸向");
            length += seg.Length;
            if (i + 2 < poly.Count)                                        // 相鄰兩段不共線（共線點已合併）
            {
                var d1 = seg.Direction;
                var d2 = poly[i + 2] - poly[i + 1];
                Assert.True(Math.Abs(d1.Dot(d2)) < 1e-9, $"頂點 {i + 1} 不是 90 度彎頭");
            }
        }
        // 兩彎頭之間（不含起點接口段與終點最後一段）的每一段直管 ≥ 最小直管
        double minMm = rules.MinStraightBetweenBendsMm;
        for (int i = 1; i + 2 < poly.Count; i++)
        {
            double len = poly[i].DistanceTo(poly[i + 1]);
            Assert.True(len >= minMm - rules.EpsilonMm, $"第 {i} 段（兩彎頭之間）只有 {len} mm，小於最小直管 {minMm} mm");
        }

        int bends = dirs.Zip(dirs.Skip(1), (a, b) => a != b).Count(x => x);
        Assert.Equal(bends, r.Metrics!.BendCount);
        Assert.Equal(poly.Count - 2, bends);
        Assert.Equal(length, r.Metrics.LengthMm, 6);
        Assert.Equal((cells.Count - 1) * grid.CellSize, r.Metrics.LengthMm, 6);

        // 成本重算
        long step = (long)Math.Round(config.Weights.Length * grid.CellSize * CostUnits.Scale);
        long zoneEntered = cells.Skip(1).Count(c => grid.IsPenalized(c));
        Assert.Equal((cells.Count - 1) * step, r.Metrics.Cost.Length);
        Assert.Equal(bends * (long)Math.Round(config.Weights.Bend * CostUnits.Scale), r.Metrics.Cost.Bend);
        Assert.Equal(zoneEntered * (long)Math.Round(config.Weights.ZonePenaltyPerCell * CostUnits.Scale), r.Metrics.Cost.Zone);

        // 放置偏好成本：nearStart = 權重 × 起點到元件的距離；nearEnd = 權重 × 元件到終點的距離（以格為單位四捨五入，與定點一致）
        long expectPlacement = 0;
        for (int k = 0; k < r.Components.Count; k++)
        {
            var c = r.Components[k];
            var (prefer, weight) = ExpectedPreference(line, k, config);
            if (prefer == PlacementPreference.None) continue;
            double sAt = Enumerable.Range(0, c.SegmentIndex).Sum(i => poly[i].DistanceTo(poly[i + 1])) + c.DistanceFromStartMm;
            long stepsBefore = (long)Math.Round(sAt / grid.CellSize);
            long steps = prefer == PlacementPreference.NearStart ? stepsBefore : cells.Count - 1 - stepsBefore;
            expectPlacement += steps * (long)Math.Round(weight * grid.CellSize * CostUnits.Scale);
        }
        Assert.Equal(expectPlacement, r.Metrics.Cost.Placement);

        // 元件：數量、類型、id 依序列；沿流向位置遞增；每個都在某段內部（不在頂點或端點）
        Assert.Equal(line.ComponentSequence, r.Components.Select(c => c.Type));
        Assert.Equal(Enumerable.Range(1, r.Components.Count).Select(k => $"{line.Id}-C{k}"), r.Components.Select(c => c.Id));
        double prevS = -1;
        foreach (var c in r.Components)
        {
            Assert.InRange(c.SegmentIndex, 0, poly.Count - 2);
            double segLen = poly[c.SegmentIndex].DistanceTo(poly[c.SegmentIndex + 1]);
            Assert.True(c.DistanceFromStartMm > 1e-9 && c.DistanceFromStartMm < segLen - 1e-9, $"元件 {c.Id} 不在線段內部");
            double sAlong = Enumerable.Range(0, c.SegmentIndex).Sum(i => poly[i].DistanceTo(poly[i + 1])) + c.DistanceFromStartMm;
            Assert.True(sAlong > prevS, $"元件 {c.Id} 沒有沿流向排列");
            prevS = sAlong;
        }

        // 精確規則檢查（連續座標）：格子層通過的路徑不應有干涉、淨距或維修區違規，元件也不應違反直管段與手輪規則
        var pipe = new PipeDef(line.Id, null, line.OuterDiameterMm, line.InsulationThicknessMm, poly, r.Components);
        var report = RuleChecker.Check(scene, rules, new[] { pipe });
        var ids = new List<string> { RuleIds.Collision, RuleIds.MinClearance, RuleIds.MinStraightBetweenBends,
            RuleIds.ComponentStraightRun, RuleIds.ControlValveStraightRun, RuleIds.FlowMeterStraightRun,
            RuleIds.HandwheelHeight, RuleIds.HandwheelClearance, RuleIds.UnsupportedComponent };
        if (rules.ServiceZonePolicy.Maintenance == ZonePolicy.Forbid && rules.ServiceZonePolicy.Operation == ZonePolicy.Forbid)
            ids.Add(RuleIds.ServiceZoneIntrusion);
        if (!allowSelfOverlap) ids.Add(RuleIds.SelfCollision);     // 允許自交（只有警告）的對照測試不檢查
        // 佈線器標了 SelfOverlap（重複經過同一格 → 兩段不相鄰的中心線相交）⇒ 規則檢查器必定報 SelfCollision
        if (overlaps) Assert.Contains(report.Violations, v => v.RuleId == RuleIds.SelfCollision);
        var bad = report.Violations.Where(v => ids.Contains(v.RuleId)).ToList();
        Assert.True(bad.Count == 0, "精確檢查發現違規：\n" + string.Join("\n", bad.Select(Line)));
    }

    /// <summary>
    /// 獨立的參考解：沒有啟發函數的 Dijkstra，與 A* 共用同一份規格（不是同一份程式）。回傳最佳成本，無解回傳 null。
    /// 規格：起點第一步沿接口方向；抵達終點沿接口方向的反向；不回頭；起點格與終點格是端點專用；
    /// 轉彎前必須已連續直行至少 minCells 步（起點接口段視為已滿足；終點前最後一段不受限）。
    /// </summary>
    public static long? ReferenceOptimum(VoxelGrid g, LineRequest line, RoutingConfig config, int minCells = 1,
        bool enforceArrival = true)
    {
        if (!g.TrySnap(line.Start.Position, out var s, out _) || !g.TrySnap(line.End.Position, out var e, out _)) return null;
        if (g.IsBlocked(s) || g.IsBlocked(e) || s == e) return null;

        long step = (long)Math.Round(config.Weights.Length * g.CellSize * CostUnits.Scale);
        long bend = (long)Math.Round(config.Weights.Bend * CostUnits.Scale);
        long zone = (long)Math.Round(config.Weights.ZonePenaltyPerCell * CostUnits.Scale);
        int startDir = (int)line.Start.Direction, arrive = (int)line.End.Direction.Opposite();
        minCells = Math.Max(1, minCells);

        int Encode(CellIndex c, int dir, int run) => (g.LinearIndex(c) * 6 + dir) * minCells + (run - 1);
        CellIndex CellOfLinear(int lin) => new(lin % g.Nx, lin / g.Nx % g.Ny, lin / (g.Nx * g.Ny));

        long[] dist = new long[g.CellCount * 6 * minCells];
        Array.Fill(dist, long.MaxValue);
        bool[] done = new bool[dist.Length];
        var pq = new PriorityQueue<int, long>();
        int startState = Encode(s, startDir, minCells);
        dist[startState] = 0;
        pq.Enqueue(startState, 0);
        while (pq.TryDequeue(out int cur, out long cd))
        {
            if (done[cur]) continue;
            done[cur] = true;
            int run = cur % minCells + 1;
            int rest = cur / minCells;
            int d = rest % 6;
            var c = CellOfLinear(rest / 6);
            if (c == e && (!enforceArrival || d == arrive)) return cd;
            for (int nd = 0; nd < 6; nd++)
            {
                if (cur == startState && nd != startDir) continue;
                if (nd == (d ^ 1)) continue;
                if (nd != d && run < minCells) continue;               // 兩彎頭之間的直管不夠長
                var v = ((AxisDirection)nd).ToVector();
                var n = new CellIndex(c.X + (int)v.X, c.Y + (int)v.Y, c.Z + (int)v.Z);
                if (g.IsBlocked(n)) continue;
                if (n == s) continue;                                  // 起點格是端點專用
                if (n == e && nd != arrive && enforceArrival) continue;   // 終點格只能以抵達方向進入
                long nc = cd + step + (nd != d ? bend : 0) + (g.IsPenalized(n) ? zone : 0);
                int ns = Encode(n, nd, nd == d ? Math.Min(run + 1, minCells) : 1);
                if (nc >= dist[ns]) continue;
                dist[ns] = nc;
                pq.Enqueue(ns, nc);
            }
        }
        return null;
    }

    /// <summary>
    /// 有元件序列時的獨立參考解（Dijkstra，照規格重寫，不呼叫 A* 或 ComponentPlan）。最佳成本，無解回傳 null。
    /// 規格：元件中心在格子中心、在直管段內部（放下後沿原方向前進一步）；相鄰事件（起點、彎頭、元件、終點）之間的格數需求：
    /// 起點／彎頭→元件 ceil(h+上游)、元件→元件 ceil(h1+h2+max(下游1, 上游2))、元件→終點 ceil(h+下游)、
    /// 元件→彎頭 max(ceil(h+下游), 最小直管格數)、彎頭→彎頭 最小直管格數（皆至少 1）；手輪元件只能在水平段，
    /// 高度與淨空區（只看障礙物）合規；有尺寸的元件本體（長沿管線、寬沿另一水平軸、高沿 Z；垂直管兩個水平方向取 max(寬, 高)）
    /// 不與障礙物重疊、到障礙物的距離 ≥ 管到障礙物淨距，也不與禁止的維修區重疊；終點要所有元件都已放置。
    /// </summary>
    public static long? ReferenceOptimumWithComponents(VoxelGrid g, LineRequest line, RoutingConfig config, int minCells,
        RuleConfig rules, SceneModel scene)
    {
        if (!g.TrySnap(line.Start.Position, out var s, out _) || !g.TrySnap(line.End.Position, out var e, out _)) return null;
        if (g.IsBlocked(s) || g.IsBlocked(e) || s == e) return null;
        minCells = Math.Max(1, minCells);
        int K = line.ComponentSequence.Count;
        var specs = line.ComponentSequence.Select(t => rules.ComponentTypes[t]).ToArray();
        double D = line.OuterDiameterMm;
        double H(int k) => (specs[k].Size?.LengthMm ?? 0) / 2;
        double Up(int k) => (specs[k].StraightRun?.UpstreamDiameters ?? 0) * D;
        double Down(int k) => (specs[k].StraightRun?.DownstreamDiameters ?? 0) * D;
        int C(double mm) => Math.Max(1, (int)Math.Ceiling(mm / g.CellSize - 1e-9));

        long step = (long)Math.Round(config.Weights.Length * g.CellSize * CostUnits.Scale);
        long bend = (long)Math.Round(config.Weights.Bend * CostUnits.Scale);
        long zone = (long)Math.Round(config.Weights.ZonePenaltyPerCell * CostUnits.Scale);
        int startDir = (int)line.Start.Direction, arrive = (int)line.End.Direction.Opposite();
        const int Start = 0, Bend = 1, Comp = 2;
        int cap = 2;
        for (int k = 0; k < K; k++)
            cap = Math.Max(cap, Math.Max(C(H(k) + Up(k)), C(H(k) + Down(k))) + 1);
        for (int k = 1; k < K; k++) cap = Math.Max(cap, C(H(k - 1) + H(k) + Math.Max(Down(k - 1), Up(k))) + 1);
        cap = Math.Max(cap, minCells + 1);

        bool WheelOk(int k, CellIndex c, int dir)
        {
            if (specs[k].Size is { } sz)
            {
                var ctr = g.CellCenter(c);
                double ex = dir < 2 ? sz.LengthMm : dir < 4 ? sz.WidthMm : Math.Max(sz.WidthMm, sz.HeightMm);
                double ey = dir < 2 ? sz.WidthMm : dir < 4 ? sz.LengthMm : Math.Max(sz.WidthMm, sz.HeightMm);
                double ez = dir < 4 ? sz.HeightMm : sz.LengthMm;
                var body = new Aabb(new Vec3(ctr.X - ex / 2, ctr.Y - ey / 2, ctr.Z - ez / 2), new Vec3(ctr.X + ex / 2, ctr.Y + ey / 2, ctr.Z + ez / 2));
                foreach (var o in scene.Obstacles)
                {
                    bool ov = o.Shape is BoxShape b ? ShapeOverlap.Overlaps(body, b.Box, rules.EpsilonMm)
                        : ShapeOverlap.Overlaps(body, ((CylinderShape)o.Shape).Cylinder, rules.EpsilonMm);
                    double dist = o.Shape is BoxShape b2 ? ShapeDistance.Between(body, b2.Box)
                        : ShapeDistance.Between(body, ((CylinderShape)o.Shape).Cylinder);
                    if (ov || dist < rules.Clearance.PipeToObstacleMinMm - rules.EpsilonMm) return false;
                }
                foreach (var z in scene.ServiceZones)
                {
                    var pol = z.Kind == ServiceZoneKind.Maintenance ? rules.ServiceZonePolicy.Maintenance : rules.ServiceZonePolicy.Operation;
                    if (pol == ZonePolicy.Forbid && ShapeOverlap.Overlaps(body, z.Box, rules.EpsilonMm)) return false;
                }
            }
            if (specs[k].Handwheel is not { } hw) return true;
            if (dir >= 4) return false;                                   // ±Z 不是水平
            var wheel = g.CellCenter(c) + hw.CenterOffsetFromAxisMm;
            double h = wheel.Z - scene.FloorZ;
            if (h < hw.HeightAboveFloorMm.Min - rules.EpsilonMm || h > hw.HeightAboveFloorMm.Max + rules.EpsilonMm) return false;
            var (box, cyl) = HandwheelGeometry.Zone(wheel, hw.ClearanceZone);
            return !scene.Obstacles.Any(o => HandwheelGeometry.Overlaps(box, cyl, o.Shape, rules.EpsilonMm));
        }

        // 放置偏好：這一步走完時已放 placed 個元件；nearStart 的元件還沒放、nearEnd 的元件已放 → 加 round(權重 × 格長 × 1000)
        long Pref(int placed)
        {
            long sum = 0;
            for (int i = 0; i < K; i++)
            {
                var (prefer, weight) = ExpectedPreference(line, i, config);
                if (prefer != PlacementPreference.None && (prefer == PlacementPreference.NearStart ? i >= placed : i < placed))
                    sum += (long)Math.Round(weight * g.CellSize * CostUnits.Scale);
            }
            return sum;
        }

        // 狀態 (格子, 方向, 距上一事件格數 dist, 已放 k, 事件 ev)
        long Key(CellIndex c, int dir, int dist, int k, int ev) =>
            ((((long)g.LinearIndex(c) * 6 + dir) * (cap + 1) + dist) * (K + 1) + k) * 3 + ev;
        var best = new Dictionary<long, long>();
        var done = new HashSet<long>();
        var pq = new PriorityQueue<(CellIndex C, int Dir, int Dist, int K, int Ev), long>();
        var start = (s, startDir, 0, 0, Start);
        best[Key(s, startDir, 0, 0, Start)] = 0;
        pq.Enqueue(start, 0);
        while (pq.TryDequeue(out var cur, out long cost))
        {
            long key = Key(cur.C, cur.Dir, cur.Dist, cur.K, cur.Ev);
            if (!done.Add(key)) continue;
            if (cur.C == e)
            {
                if (cur.Dir == arrive && cur.K == K && (cur.Ev != Comp || cur.Dist >= C(H(K - 1) + Down(K - 1)))) return cost;
                continue;
            }
            bool isStart = cur.C == s && cur.Dist == 0;
            int bendNeed = cur.Ev == Start ? 0 : cur.Ev == Bend ? minCells : Math.Max(C(H(cur.K - 1) + Down(cur.K - 1)), minCells);
            for (int move = 0; move < 7; move++)
            {
                bool place = move == 6;
                int nd = place ? cur.Dir : move;
                if (place)
                {
                    if (cur.K >= K || isStart) continue;
                    int need = cur.Ev == Comp ? C(H(cur.K - 1) + H(cur.K) + Math.Max(Down(cur.K - 1), Up(cur.K))) : C(H(cur.K) + Up(cur.K));
                    if (cur.Dist < need || !WheelOk(cur.K, cur.C, cur.Dir)) continue;
                }
                if (isStart && nd != startDir) continue;
                if (nd == (cur.Dir ^ 1)) continue;
                if (nd != cur.Dir && cur.Dist < bendNeed) continue;
                var v = ((AxisDirection)nd).ToVector();
                var n = new CellIndex(cur.C.X + (int)v.X, cur.C.Y + (int)v.Y, cur.C.Z + (int)v.Z);
                if (g.IsBlocked(n) || n == s) continue;
                if (n == e && nd != arrive) continue;
                var next = place ? (n, nd, 1, cur.K + 1, Comp)
                    : nd == cur.Dir ? (n, nd, Math.Min(cur.Dist + 1, cap), cur.K, cur.Ev)
                    : (n, nd, 1, cur.K, Bend);
                long nc = cost + step + (nd != cur.Dir ? bend : 0) + (g.IsPenalized(n) ? zone : 0) + Pref(next.Item4);
                long nk = Key(next.Item1, next.Item2, next.Item3, next.Item4, next.Item5);
                if (best.TryGetValue(nk, out long old) && old <= nc) continue;
                best[nk] = nc;
                pq.Enqueue(next, nc);
            }
        }
        return null;
    }

    /// <summary>
    /// 第 i 個元件的放置偏好（照規格獨立寫，不呼叫 Engine 的 PlacementPreferences）：
    /// 方向 = 場景逐項指定，否則佈線設定的類型預設；權重 = 類型設定的 weightPerMm，否則 weights.componentPlacementPerMm；沒有方向或 none 時不加成本。
    /// </summary>
    public static (PlacementPreference Prefer, double Weight) ExpectedPreference(LineRequest line, int i, RoutingConfig config)
    {
        string type = line.ComponentSequence[i];
        bool hasType = config.ComponentPreferences.TryGetValue(type, out var byType);
        PlacementPreference? fromScene = i < line.SequencePreferences.Count ? line.SequencePreferences[i] : null;
        PlacementPreference prefer = fromScene ?? (hasType ? byType!.Prefer : PlacementPreference.None);
        double weight = hasType ? byType!.WeightPerMm : config.Weights.ComponentPlacementPerMm;
        return (prefer, prefer == PlacementPreference.None ? 0 : weight);
    }

    private static readonly Dictionary<string, RouteResult> Cache = new();

    /// <summary>以預設設定佈線並快取（診斷測試會重複用到的昂貴案例，例如 s09 要跑好幾次搜尋）。</summary>
    public static RouteResult Cached(string scene, int lineIndex = 0)
    {
        string key = $"{scene}#{lineIndex}";
        lock (Cache)
        {
            if (!Cache.TryGetValue(key, out var r))
                Cache[key] = r = Route(LoadScene(scene), lineIndex);
            return r;
        }
    }

    public static int MinCells(RuleConfig rules, RoutingConfig config) =>
        RouteConstraints.From(rules).MinStraightCells(config.VoxelSizeMm);
}
