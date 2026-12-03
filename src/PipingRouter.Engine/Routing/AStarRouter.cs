using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Scene;

namespace PipingRouter.Engine.Routing;

/// <summary>
/// 軸向 A*（±X、±Y、±Z 六個方向，只會有 90 度彎頭）。
///
/// 搜尋狀態 = (格子, 進入此格的方向, 上次轉彎後的連續直管格數 run ∈ [1, N])。
/// N = 兩彎頭之間的最小步數（<see cref="RouteConstraints.MinStraightCells"/>）；run 上限壓在 N，所以狀態數有界。
/// 轉彎只在 run ≥ N 時允許；轉彎後 run = 1。起點狀態的 run = N（起點接口段不受限）；
/// 抵達終點的判斷不看 run（最後一段是接口段，不受限）。因此約束只作用在「兩個彎頭之間」。
/// 起點狀態的方向是起點接口方向，且第一步必須沿該方向；
/// 抵達終點格時必須沿終點接口方向的反向（管線從終點接口外側直進）。禁止 180 度回頭。
/// 起點格與終點格是「端點專用」：不可回到起點格，也不可穿越終點格（只能以抵達方向進入一次）。
/// 其餘的自交（格子重複經過）無法在 (格子, 方向) 狀態空間中禁止，會以 SelfOverlap 警告標示。
///
/// 元件序列（<see cref="ComponentPlan"/>）：狀態多一維「進度」= 已放元件數 k ∈ [0, K] × 上一個事件的種類
/// （起點／彎頭／元件），run 改成「從上一個事件起算的直管格數」（起點事件下 run − 1 才是距離，因為起點狀態 run = 1）。
/// 放置元件 = 在目前格子放下第 k 個元件並沿同方向前進一步（元件因此一定在直管段內部，不會在起點、終點或彎頭頂點）；
/// 條件：與上一個事件的距離 ≥ 需求格數；手輪元件還要水平、高度合規、淨空區不碰障礙物；
/// 有尺寸的元件本體不碰障礙物與禁止的維修區、且與障礙物淨距足夠（<see cref="ComponentSite"/>）。
/// 轉彎條件依上一個事件而定：起點 → 不限；彎頭 → run ≥ N；元件 k → run ≥ ToBend(k)。
/// 抵達終點必須 k = K，且若上一個事件是元件，距離 ≥ ToEnd(K−1)。放置本身不加成本；
/// 放置偏好（RoutingConfig.ComponentPreferences）以「每走一步」的非負成本實作：NearStart 的元件放下前、NearEnd 的元件放下後才算，
/// 所以啟發函數（不含這項）仍可採納且一致。
/// 沒有元件序列時 K = 0：進度維度只有 1、起點 run = N、事件一律視為「彎頭」，狀態編碼與以前完全相同。
///
/// 成本（整數定點）= 長度權重 × 每步毫米數 + 彎頭權重 × 彎頭數 + 區域懲罰 × 進入 Penalized 格的次數。
/// 啟發函數 = 到終點的格數下界 × 每步成本 + 還需要的最少彎頭數 × 彎頭成本（可採納且一致）。
/// 格數下界 = 從終點出發對自由格做 BFS 的最短格數（<see cref="DistanceField"/>，會繞過障礙物；
/// 格子太大或到不了終點的格子退回曼哈頓距離）；彎頭下界見 <see cref="MinRemainingBends"/>（只用於 Axis6）。
///
/// 確定性：鄰居展開順序固定；優先佇列的鍵 (f, 較大的 g 優先, 插入序號)。
/// 種子只影響「同一個狀態有多個等成本前驅」時留哪一個：seed = 0 先發現者勝；
/// seed ≠ 0 取 splitmix64(seed, 前驅, 狀態) 最小者。前驅的 g 一定嚴格小於該狀態的 g，
/// 所以換前驅不會產生環、也不改變最佳成本，只會在多條等成本路徑之間做選擇——可用來產生備選方案。
/// 啟發函數越準，A* 越會沿一側直接走到終點、看不到另一側的等成本前驅；所以 seed ≠ 0 時找到終點後不立刻停，
/// 而是把 f 等於最佳成本的狀態全部展開完（「最佳平台」），讓每個狀態的等成本前驅都被比較過；
/// 等成本的終點狀態（抵達時直管格數或事件種類不同）也以同一個雜湊挑選。
/// seed = 0 不需要（先發現者勝），找到終點就停。
/// </summary>
public sealed class AStarRouter : IRouter
{
    private const long MaxStatesForArrays = 16_000_000;

    private readonly record struct OpenItem(int State, long G);

    private readonly record struct OpenKey(long F, long NegG, long Seq) : IComparable<OpenKey>
    {
        public int CompareTo(OpenKey o)
        {
            int c = F.CompareTo(o.F);
            if (c != 0) return c;
            c = NegG.CompareTo(o.NegG);
            return c != 0 ? c : Seq.CompareTo(o.Seq);
        }
    }

    /// <summary>沒有任何規則約束（最小直管 = 0）的便利多載。</summary>
    public RouteResult Route(VoxelGrid grid, LineRequest line, RoutingConfig config) =>
        Route(grid, line, config, RouteConstraints.None);

    public RouteResult Route(VoxelGrid grid, LineRequest line, RoutingConfig config, RouteConstraints constraints) =>
        RouteCore(grid, line, config, constraints, allowDiagnosis: true);

    private RouteResult RouteCore(VoxelGrid grid, LineRequest line, RoutingConfig config, RouteConstraints constraints,
        bool allowDiagnosis)
    {
        bool anyArrival = !constraints.EnforceArrivalDirection;
        long seed = config.Search.Seed;
        int minRun = constraints.MinStraightCells(grid.CellSize);
        var info0 = new RouteSearchInfo(0, seed, grid.CellSize, minRun);
        RouteResult Fail(string code, string msg, GridSnap? snap = null, long expanded = 0,
            CellIndex? closest = null, double? closestMm = null) =>
            RouteResult.Fail(line.Id, new RouteFailure(code, msg, expanded, closest, closestMm),
                info0 with { Expanded = expanded }, snap);

        // ---- 輸入檢查 ----
        var plan = ComponentPlan.Build(line, constraints, grid.CellSize, minRun, out string? planError);
        if (planError != null) return Fail("InvalidInput", planError);
        int compCount = plan?.Count ?? 0;

        long step = Scaled(config.Weights.Length * grid.CellSize);
        long bend = Scaled(config.Weights.Bend);
        long zone = Scaled(config.Weights.ZonePenaltyPerCell);
        if (step <= 0 || bend < 0 || zone < 0 || step > long.MaxValue / 4 / Math.Max(1, grid.Nx + grid.Ny + grid.Nz))
            return Fail("InvalidInput", "成本權重換算後無效（長度成本必須為正，且數值不可過大）。");

        if (!grid.TrySnap(line.Start.Position, out var startCell, out double startOffset))
            return Fail("StartOutOfBounds", $"起點 {line.Start.Position} 在格子範圍之外。");
        if (!grid.TrySnap(line.End.Position, out var goalCell, out double goalOffset))
            return Fail("GoalOutOfBounds", $"終點 {line.End.Position} 在格子範圍之外。");
        var snap = new GridSnap(line.Start.Position, startCell, startOffset, line.End.Position, goalCell, goalOffset);

        if (grid.IsBlocked(startCell))
            return Fail("StartBlocked", $"起點格子 {startCell} 被佔用（{Describe(grid.FlagsAt(startCell))}）；接口離障礙物太近或在障礙物內。", snap);
        if (grid.IsBlocked(goalCell))
            return Fail("GoalBlocked", $"終點格子 {goalCell} 被佔用（{Describe(grid.FlagsAt(goalCell))}）；接口離障礙物太近或在障礙物內。", snap);
        if (startCell == goalCell)
            return Fail("InvalidInput", "起點與終點落在同一個格子；請加大距離或縮小格子。", snap);

        int startDir = (int)line.Start.Direction;
        int arriveDir = (int)line.End.Direction.Opposite();       // 抵達終點時行進的方向

        // ---- A* ----
        var dset = DirectionSet.For(config.Directions);
        // 進度 phase = k × 3 + 事件種類（0 起點、1 彎頭、2 元件）；沒有元件時只有一種進度（phase 0，事件視為彎頭）
        int runCap = plan == null ? minRun : Math.Max(minRun, plan.MaxNeed) + 1;
        int phases = plan == null ? 1 : (compCount + 1) * 3;
        var layout = new StateLayout(dset.Count, runCap, phases);
        long stateCount = grid.CellCount * layout.StatesPerCell;
        if (stateCount > int.MaxValue)
            return Fail("GridTooLarge",
                $"搜尋狀態數 {stateCount}（格子 × 6 方向 × 直管格數上限 {runCap} × 元件進度 {phases}）過多；請加大格子或縮小場景。", snap);
        IStateStore store = stateCount <= MaxStatesForArrays
            ? new ArrayStateStore((int)stateCount)
            : new DictionaryStateStore();

        const int EvStart = 0, EvBend = 1, EvComp = 2;

        // 放置偏好（PlacementPreferences.Resolve：場景逐項指定優先，否則類型預設）：
        // 已放 p 個元件時每走一步的成本（NearStart 的元件放下前、NearEnd 的元件放下後才算）
        var prefStep = new long[compCount + 1];
        if (plan != null)
            for (int i = 0; i < compCount; i++)
            {
                var pref = PlacementPreferences.Resolve(line, i, config);
                if (pref.Prefer == PlacementPreference.None) continue;
                long perStep = Scaled(pref.WeightPerMm * grid.CellSize);
                for (int p = 0; p <= compCount; p++)
                    if (pref.Prefer == PlacementPreference.NearStart ? i >= p : i < p)
                        prefStep[p] += perStep;
            }
        int Phase(int k, int ev) => plan == null ? 0 : k * 3 + ev;
        int startState = plan == null
            ? layout.Encode(grid.LinearIndex(startCell), startDir, minRun)
            : layout.Encode(grid.LinearIndex(startCell), startDir, 1, Phase(0, EvStart));

        // 放置判斷的快取（每個元件 × 軸向、每個格子算一次）：0 未算、1 可放、2 不可放
        var siteCache = new Dictionary<int, byte[]>();
        bool SiteOk(int k, int linear, int dir)
        {
            var hw = plan!.Handwheel[k];
            var body = plan.Body[k];
            if (hw == null && body == null) return true;
            if (hw != null && dset.StepZ(dir) != 0) return false;           // 手輪閥只支援水平管
            int axis = dset.StepX(dir) != 0 ? 0 : dset.StepY(dir) != 0 ? 1 : 2;
            int key = k * 3 + axis;
            if (!siteCache.TryGetValue(key, out var arr)) siteCache[key] = arr = new byte[grid.CellCount];
            if (arr[linear] == 0)
            {
                var center = grid.CellCenter(new CellIndex(linear % grid.Nx, linear / grid.Nx % grid.Ny, linear / (grid.Nx * grid.Ny)));
                bool ok = (hw == null || constraints.Site!.Allows(center, hw))
                       && (body == null || constraints.Site!.BodyAllows(center, axis, body));
                arr[linear] = ok ? (byte)1 : (byte)2;
            }
            return arr[linear] == 1;
        }
        int goalLinear = grid.LinearIndex(goalCell);
        var open = new PriorityQueue<OpenItem, OpenKey>();
        long seq = 0;

        // 彎頭下界只對 Axis6（每個彎頭 BendClass = 1）證明過；其他方向集合先不用（日後 45 度要重新推導）。
        bool useBendBound = ReferenceEquals(dset, DirectionSet.Axis6);
        int[]? dist = grid.CellCount <= MaxStatesForArrays ? DistanceField(grid, dset, goalCell) : null;

        // 起點與終點在格子層面就不連通（忽略方向與最小直管都到不了）：不必展開整個可達區，直接判定無解。
        // 失敗代碼仍是 NoPathExists（診斷與結論照舊）；expanded = 0；closestCell 改用起點側格子洪水填充（見 ClosestReachable）。
        if (dist != null && dist[grid.LinearIndex(startCell)] < 0)
        {
            var (near, reachable) = ClosestReachable(grid, dset, startCell, goalCell);
            var disconnected = Fail("NoPathExists",
                $"起點與終點在格子上不連通（起點側可達 {reachable} 格，忽略方向與最小直管），沒有通往終點的路徑；最接近終點的格子為 {near}。",
                snap, 0, near, ManhattanMm(near, goalCell, grid));
            if (allowDiagnosis && config.DiagnoseOnFailure)
                disconnected = disconnected with { Failure = disconnected.Failure! with { Diagnosis = Diagnose(grid, line, config, constraints, minRun) } };
            return disconnected;
        }
        long H(int x, int y, int z, int dir)
        {
            int cells = dist?[x + grid.Nx * (y + grid.Ny * z)] ?? -1;
            if (cells < 0) cells = Math.Abs(x - goalCell.X) + Math.Abs(y - goalCell.Y) + Math.Abs(z - goalCell.Z);
            return cells * step + (useBendBound ? bend * MinRemainingBends(dset, goalCell.X - x, goalCell.Y - y, goalCell.Z - z, dir, anyArrival ? -1 : arriveDir) : 0);
        }

        store.Set(startState, 0, -1);
        open.Enqueue(new OpenItem(startState, 0),
            new OpenKey(H(startCell.X, startCell.Y, startCell.Z, startDir), 0, seq++));

        long expanded = 0;
        int bestManhattan = int.MaxValue;
        CellIndex? closest = null;
        int goalState = -1;

        while (open.TryDequeue(out var item, out var key))
        {
            int s = item.State;
            if (store.IsClosed(s) || item.G > store.G(s)) continue;

            // 最佳平台（seed ≠ 0）：f 超過最佳成本就停；上限到了也停（路徑已經有了，只是備選比較不完整）
            if (goalState >= 0 && (key.F > store.G(goalState) || expanded >= config.Search.MaxExpandedNodes)) break;

            if (expanded >= config.Search.MaxExpandedNodes)
                return Fail("SearchLimitExceeded",
                    $"已展開 {expanded} 個狀態仍未找到路徑，達到搜尋上限 {config.Search.MaxExpandedNodes}；" +
                    "請加大 voxelSizeMm（格子變粗、狀態變少）或提高 search.maxExpandedNodes。",
                    snap, expanded, closest, closest is { } cc ? ManhattanMm(cc, goalCell, grid) : null);

            store.Close(s);
            expanded++;

            layout.Decode(s, out int linear, out int d, out int run, out int phase);
            int placed = plan == null ? 0 : phase / 3;
            int ev = plan == null ? EvBend : phase % 3;
            int distFromEvent = ev == EvStart ? run - 1 : run;
            int cx = linear % grid.Nx;
            int cy = linear / grid.Nx % grid.Ny;
            int cz = linear / (grid.Nx * grid.Ny);

            int man = Math.Abs(cx - goalCell.X) + Math.Abs(cy - goalCell.Y) + Math.Abs(cz - goalCell.Z);
            if (man < bestManhattan) { bestManhattan = man; closest = new CellIndex(cx, cy, cz); }

            if (linear == goalLinear)
            {
                // 終點格是端點專用：不從終點往外展開。第一個抵達的終點狀態就是答案（成本最佳）。
                // 終點狀態可能不只一個（抵達時的直管格數、事件種類不同）：seed ≠ 0 時在最佳平台中
                // 比較所有等成本的終點狀態，以雜湊挑一個（與挑前驅同一套規則）。
                bool validGoal = (anyArrival || d == arriveDir) && placed == compCount
                    && (ev != EvComp || distFromEvent >= plan!.ToEnd[compCount - 1]);
                if (validGoal)
                {
                    if (goalState < 0)
                    {
                        goalState = s;
                        if (seed == 0) break;
                    }
                    else if (item.G == store.G(goalState) && Tie(seed, -1, s) < Tie(seed, -1, goalState))
                    {
                        goalState = s;
                    }
                }
                continue;
            }

            // 轉彎需要的直管格數依上一個事件而定
            int bendNeed = ev switch
            {
                EvStart => 0,
                EvBend => minRun,
                _ => plan!.ToBend[placed - 1],
            };
            // 能否在這一格放下第 placed 個元件（放下後沿原方向前進一步）
            bool canPlace = plan != null && placed < compCount && s != startState
                && distFromEvent >= (ev == EvComp ? plan.FromPrevious[placed] : plan.FromStartOrBend[placed])
                && SiteOk(placed, linear, d);

            for (int move = 0; move < dset.Count + 1; move++)
            {
                bool place = move == dset.Count;                       // 最後一個「移動」是放置元件 + 沿原方向前進
                if (place && !canPlace) continue;
                int nd = place ? d : move;
                if (s == startState && nd != startDir) continue;     // 起點第一步必須沿接口方向
                if (nd == dset.Opposite(d)) continue;                 // 不可 180 度回頭
                if (nd != d && run < bendNeed) continue;              // 直管還不夠長，不能轉彎

                var next = new CellIndex(cx + dset.StepX(nd), cy + dset.StepY(nd), cz + dset.StepZ(nd));
                if (grid.IsBlocked(next)) continue;
                if (next == startCell) continue;                       // 起點格是端點專用
                if (next == goalCell && nd != arriveDir && !anyArrival) continue;   // 終點格只能以抵達方向進入

                int ns;
                if (plan == null)
                {
                    int nrun = nd == d ? Math.Min(run + 1, minRun) : 1;
                    ns = layout.Encode(grid.LinearIndex(next), nd, nrun);
                }
                else if (place)
                {
                    ns = layout.Encode(grid.LinearIndex(next), nd, 1, Phase(placed + 1, EvComp));
                }
                else
                {
                    int nrun = nd == d ? Math.Min(run + 1, runCap) : 1;
                    ns = layout.Encode(grid.LinearIndex(next), nd, nrun, Phase(placed, nd == d ? ev : EvBend));
                }

                long cost = step;
                cost += bend * dset.BendClass(d, nd);
                if (grid.IsPenalized(next)) cost += zone;
                cost += prefStep[place ? placed + 1 : placed];

                long ng = item.G + cost;
                long old = store.G(ns);
                if (ng > old) continue;
                if (ng == old)
                {
                    // 等成本的另一個前驅：seed ≠ 0 時以雜湊決定留哪一個（seed = 0 先發現者勝）。
                    // 只換父指標、不改 g，也不重新入佇列（該狀態已在佇列中或已展開）。
                    if (seed != 0 && Tie(seed, s, ns) < Tie(seed, store.Parent(ns), ns))
                        store.Set(ns, old, s);
                    continue;
                }
                if (store.IsClosed(ns)) continue;
                store.Set(ns, ng, s);
                open.Enqueue(new OpenItem(ns, ng),
                    new OpenKey(ng + H(next.X, next.Y, next.Z, nd), -ng, seq++));
            }
        }

        if (goalState < 0)
        {
            var noPath = Fail("NoPathExists",
                $"起點可達區域已全部展開（{expanded} 個狀態），沒有通往終點的路徑；最接近終點的格子為 {closest}。",
                snap, expanded, closest, closest is { } c2 ? ManhattanMm(c2, goalCell, grid) : null);
            if (allowDiagnosis && config.DiagnoseOnFailure)
                noPath = noPath with { Failure = noPath.Failure! with { Diagnosis = Diagnose(grid, line, config, constraints, minRun) } };
            return noPath;
        }

        // ---- 還原路徑 ----
        var states = new List<int>();
        for (int s = goalState; s >= 0; s = store.Parent(s)) states.Add(s);
        states.Reverse();

        var cells = new List<CellIndex>(states.Count);
        var dirs = new List<int>(states.Count);
        var placedAt = new List<int>(states.Count);
        foreach (int s in states)
        {
            layout.Decode(s, out int linear, out int dir, out _, out int phase);
            cells.Add(new CellIndex(linear % grid.Nx, linear / grid.Nx % grid.Ny, linear / (grid.Nx * grid.Ny)));
            dirs.Add(dir);
            placedAt.Add(plan == null ? 0 : phase / 3);
        }

        // 折線：起點中心、每個轉彎的格子中心、終點中心（共線點合併）
        // 元件：進度在第 i 步遞增 → 元件放在 cells[i − 1]（直管段內部），位置 = 目前折線段的起點到該格中心
        var polyline = new List<Vec3> { grid.CellCenter(cells[0]) };
        var components = new List<PlacedComponent>();
        int bends = 0;
        long penalized = 0, placementCost = 0;
        for (int i = 1; i < cells.Count; i++)
        {
            placementCost += prefStep[placedAt[i]];
            if (dirs[i] != dirs[i - 1])
            {
                bends++;
                polyline.Add(grid.CellCenter(cells[i - 1]));
            }
            if (placedAt[i] > placedAt[i - 1])
            {
                int k = placedAt[i] - 1;
                double along = (grid.CellCenter(cells[i - 1]) - polyline[^1]).Length;
                components.Add(new PlacedComponent($"{line.Id}-C{k + 1}", plan!.Types[k], polyline.Count - 1, along));
            }
            if (grid.IsPenalized(cells[i])) penalized++;
        }
        polyline.Add(grid.CellCenter(cells[^1]));

        int steps = cells.Count - 1;
        var cost2 = new RouteCost(steps * step, bends * bend, penalized * zone, placementCost);
        var metrics = new RouteMetrics(steps * grid.CellSize, bends, cost2);

        var warnings = new List<RouteWarning>();
        int repeated = cells.Count - cells.Distinct().Count();
        if (repeated > 0)
        {
            var again = cells.GroupBy(c => c).First(g => g.Count() > 1).Key;
            warnings.Add(new RouteWarning("SelfOverlap",
                $"路徑重複經過 {repeated} 個格子（例如 {again}），管線與自己重疊；實體上無效。請調整接口方向或降低彎頭成本。"));
        }

        return new RouteResult(line.Id, RouteStatus.Success, null, polyline, cells, metrics, snap,
            info0 with { Expanded = expanded }) { Warnings = warnings, Components = components };
    }

    /// <summary>
    /// 失敗診斷（同一個格子上能做的放寬）：最小直管 = 0、不要求抵達方向；有元件序列時再加
    /// 元件直管段（直管段倍數當 0，只保留本體長度）與手輪條件（不檢查水平、高度、淨空）。每項各自從原條件單獨放寬、重跑一次搜尋，
    /// 重跑時不再診斷。需要重新體素化的放寬（淨距）由 <see cref="LineRouter"/> 補上。
    /// 條件本來就沒有的（例如最小直管本來就是 1 格）就不列出。
    /// </summary>
    private RouteDiagnosis Diagnose(VoxelGrid grid, LineRequest line, RoutingConfig config,
        RouteConstraints constraints, int minRun)
    {
        var outcomes = new List<RelaxationOutcome>();
        if (minRun > 1)
            outcomes.Add(Outcome("MinStraight", "最小直管長度",
                RouteCore(grid, line, config, constraints with { MinStraightBetweenBendsMm = 0 }, allowDiagnosis: false)));
        if (constraints.EnforceArrivalDirection)
            outcomes.Add(Outcome("ArrivalDirection", "終點抵達方向",
                RouteCore(grid, line, config, constraints with { EnforceArrivalDirection = false }, allowDiagnosis: false)));
        if (line.ComponentSequence.Count > 0 && constraints.ComponentTypes is { } types)
        {
            var plan = ComponentPlan.Build(line, constraints, grid.CellSize, minRun, out _);
            if (plan != null && !constraints.RelaxComponentStraightRun && plan.AnyStraightRunRequirement(types))
                outcomes.Add(Outcome("ComponentStraightRun", "元件直管段",
                    RouteCore(grid, line, config, constraints with { RelaxComponentStraightRun = true }, allowDiagnosis: false)));
            if (plan != null && !constraints.RelaxHandwheel && plan.AnyHandwheel(types))
                outcomes.Add(Outcome("Handwheel", "手輪條件",
                    RouteCore(grid, line, config, constraints with { RelaxHandwheel = true }, allowDiagnosis: false)));
            if (plan != null && !constraints.RelaxComponentBody && plan.AnyBody(types))
                outcomes.Add(Outcome("ComponentBody", "元件本體淨距",
                    RouteCore(grid, line, config, constraints with { RelaxComponentBody = true }, allowDiagnosis: false)));
        }
        return RouteDiagnosis.From(outcomes);
    }

    internal static RelaxationOutcome Outcome(string id, string name, RouteResult r) =>
        new(id, name, r.Success, r.Metrics?.BendCount, r.Metrics?.LengthMm, r.Search.Expanded, r.Failure?.Code);

    private static long Scaled(double v)
    {
        double x = Math.Round(v * CostUnits.Scale);
        return !double.IsFinite(x) || Math.Abs(x) > 1e15 ? -1 : (long)x;
    }

    /// <summary>
    /// 從終點格出發、只走自由格（<see cref="VoxelGrid.IsBlocked"/> 為 false）的 BFS 最短格數；到不了的格子為 -1。
    /// 這是忽略方向、彎頭、最小直管與端點規則的放寬問題，所以是真實步數的下界；相鄰自由格的值最多差 1，
    /// 自由格之間的相鄰關係是對稱的，到得了與到不了的格子不會相鄰（因此退回曼哈頓距離也不破壞一致性）。
    /// 展開順序固定（佇列 + 固定方向順序），結果與執行環境無關。
    /// </summary>
    internal static int[] DistanceField(VoxelGrid grid, DirectionSet dset, CellIndex goal)
    {
        var dist = new int[grid.CellCount];
        Array.Fill(dist, -1);
        var queue = new Queue<int>();
        int g = grid.LinearIndex(goal);
        dist[g] = 0;
        queue.Enqueue(g);
        while (queue.Count > 0)
        {
            int li = queue.Dequeue();
            int x = li % grid.Nx, y = li / grid.Nx % grid.Ny, z = li / (grid.Nx * grid.Ny);
            for (int k = 0; k < dset.Count; k++)
            {
                var n = new CellIndex(x + dset.StepX(k), y + dset.StepY(k), z + dset.StepZ(k));
                if (grid.IsBlocked(n)) continue;
                int nl = grid.LinearIndex(n);
                if (dist[nl] >= 0) continue;
                dist[nl] = dist[li] + 1;
                queue.Enqueue(nl);
            }
        }
        return dist;
    }

    /// <summary>
    /// 從起點格對自由格做洪水填充（只看格子，忽略方向、最小直管與「第一步沿接口方向」），
    /// 回傳到終點曼哈頓距離最小的格子（平手取填充順序中的第一個，順序固定所以結果確定）與可達格數。
    /// 只在起點與終點不連通時使用，作為失敗結果的 closestCell。
    /// </summary>
    internal static (CellIndex Closest, int Reachable) ClosestReachable(VoxelGrid grid, DirectionSet dset, CellIndex start, CellIndex goal)
    {
        var seen = new bool[grid.CellCount];
        var queue = new Queue<int>();
        int s0 = grid.LinearIndex(start);
        seen[s0] = true;
        queue.Enqueue(s0);
        var best = start;
        int bestMan = int.MaxValue, count = 0;
        while (queue.Count > 0)
        {
            int li = queue.Dequeue();
            count++;
            int x = li % grid.Nx, y = li / grid.Nx % grid.Ny, z = li / (grid.Nx * grid.Ny);
            int man = Math.Abs(x - goal.X) + Math.Abs(y - goal.Y) + Math.Abs(z - goal.Z);
            if (man < bestMan) { bestMan = man; best = new CellIndex(x, y, z); }
            for (int k = 0; k < dset.Count; k++)
            {
                var n = new CellIndex(x + dset.StepX(k), y + dset.StepY(k), z + dset.StepZ(k));
                if (grid.IsBlocked(n)) continue;
                int nl = grid.LinearIndex(n);
                if (seen[nl]) continue;
                seen[nl] = true;
                queue.Enqueue(nl);
            }
        }
        return (best, count);
    }

    /// <summary>
    /// 從「目前行進方向 dir、到終點的格數位移 (dx, dy, dz)」出發，還需要的最少彎頭數（Axis6，忽略障礙物與最小直管）。
    /// arrive = 抵達終點時必須的行進方向；-1 表示不要求。
    ///
    /// 設之後的移動方向序列為 m1..mL，F = 其中出現過的方向集合。彎頭數 = [m1 ≠ dir] + Σ[m(i+1) ≠ m(i)] ≥ |F ∪ {dir}| − 1
    /// （序列裡每出現一個新方向至少要換一次方向）。F 一定包含：
    ///  (1) 每個位移不為 0 的軸上、與位移同號的方向（否則到不了）；
    ///  (2) 抵達方向 arrive（最後一步）；
    ///  (3) 若 arrive 所在軸的位移為 0 或與 arrive 反號，還要有 −arrive（往 arrive 走過的要走回來，淨位移才對）。
    /// 所以下界 = |必要方向 ∪ {dir}| − 1；已在終點格時為 0。
    ///
    /// 一致性（h(s) ≤ c(s, s') + h(s')）：沿方向 nd 走一步到 s' 時，s 的必要方向 ⊆ s' 的必要方向 ∪ {nd}
    /// （逐項檢查 (1)(2)(3)；s' 是終點時 nd 必為抵達方向、位移恰為一步），
    /// 因此 B(s) ≤ |B'集合 ∪ {nd} ∪ {dir}| − 1 ≤ [nd ≠ dir] + B(s')。曼哈頓部分每步最多減 1，所以整體仍一致。
    /// </summary>
    internal static int MinRemainingBends(DirectionSet dset, int dx, int dy, int dz, int dir, int arrive)
    {
        if (dx == 0 && dy == 0 && dz == 0) return 0;
        int mask = 1 << dir;
        for (int k = 0; k < dset.Count; k++)
        {
            // 方向 k 在其軸上的步進與該軸位移同號 → 必要方向 (1)
            int along = dset.StepX(k) * dx + dset.StepY(k) * dy + dset.StepZ(k) * dz;
            if (along > 0) mask |= 1 << k;
        }
        if (arrive >= 0)
        {
            mask |= 1 << arrive;                                                         // (2)
            int along = dset.StepX(arrive) * dx + dset.StepY(arrive) * dy + dset.StepZ(arrive) * dz;
            if (along <= 0) mask |= 1 << dset.Opposite(arrive);                          // (3)
        }
        return System.Numerics.BitOperations.PopCount((uint)mask) - 1;
    }

    private static double ManhattanMm(CellIndex a, CellIndex b, VoxelGrid g) =>
        (Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Z - b.Z)) * g.CellSize;

    private static string Describe(CellFlags f)
    {
        var parts = new List<string>();
        if ((f & CellFlags.Obstacle) != 0) parts.Add("障礙物及其淨距範圍");
        if ((f & CellFlags.Zone) != 0) parts.Add("維修／操作區");
        if ((f & CellFlags.OutsideBounds) != 0) parts.Add("場景範圍外");
        if ((f & CellFlags.OtherPipe) != 0) parts.Add("其他管線及其管間淨距範圍");
        if ((f & CellFlags.OtherComponent) != 0) parts.Add("其他管線的元件本體或手輪淨空區");
        return parts.Count == 0 ? "未知" : string.Join("、", parts);
    }

    /// <summary>splitmix64(seed, state)：決定性的雜湊，不依賴 System.Random 的版本行為。</summary>
    private static ulong Tie(long seed, int parent, int state)
    {
        ulong x = unchecked((ulong)seed + ((ulong)(uint)parent << 32 | (uint)state) * 0x9E3779B97F4A7C15UL);
        x = unchecked((x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL);
        x = unchecked((x ^ (x >> 27)) * 0x94D049BB133111EBUL);
        return x ^ (x >> 31);
    }
}
