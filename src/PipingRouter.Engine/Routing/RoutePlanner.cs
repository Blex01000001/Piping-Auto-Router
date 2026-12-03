using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;

namespace PipingRouter.Engine.Routing;

/// <summary>
/// 多條管線依序佈線：每條管線從乾淨的基底格子複製出來，蓋上「前面已成功的管線」（管半徑和 + 管間最小淨距），
/// 再交給 <see cref="IRouter"/> 佈線。佈線器一次只佈一條，順序由 <see cref="IRouteOrderStrategy"/> 決定。
///
/// 約定：
///  • 前面失敗的管線不佔位置（沒有路徑可蓋）；後面的管線只會被「成功」的管線擋住。
///  • 對同一個順序的結果有快取（Evaluate 重複呼叫不重算），EvaluationCount 是實際佈線過的不同順序數。
///  • 失敗診斷（RoutingConfig.DiagnoseOnFailure）沿用設定；做順序搜尋時建議關掉以節省時間。
///    診斷項目與 LineRouter 相同（含需要另一份格子的障礙物淨距與全部放寬），前面有成功的管線時另加
///    OtherLines（忽略前面已佈的管線：有解代表被前面的管線擋住，換順序可能有解）。單條管線時結果與 LineRouter 逐位元相同。
///  • 不是執行緒安全的；同一個 planner 一次只給一個執行緒用。
/// </summary>
public sealed class RoutePlanner
{
    private readonly SceneModel _scene;
    private readonly RuleConfig _rules;
    private readonly RoutingConfig _config;
    private readonly IRouter _router;
    private readonly VoxelizeOptions? _options;
    private readonly RouteConstraints _constraints;
    private readonly long _penaltyUnits;
    private readonly Dictionary<double, VoxelizeResult> _baseGrids = new();
    private readonly Dictionary<(double Radius, int Kind), VoxelizeResult> _relaxedGrids = new();   // 失敗診斷用的放寬格子（0 淨距、1 維修區、2 兩者）
    private readonly Dictionary<string, PlanEvaluation> _memo = new(StringComparer.Ordinal);

    private readonly CancellationToken _cancellation;

    /// <param name="cancellation">
    /// 取消（例如 Dashboard 的「取消」按鈕）：在每條管線開始佈線前檢查，已取消就丟 <see cref="OperationCanceledException"/>。
    /// 取消是使用者的操作，不是「無解」，所以不混進佈線結果；這是「錯誤以結果回傳」的唯一例外。
    /// 被取消的順序不會進快取；順序策略（窮舉、退火）反覆呼叫 Evaluate，例外會一路傳出去讓它們一起停下。
    /// 不檢查 A* 迴圈內部，所以取消最多慢一條管線的佈線時間生效。
    /// </param>
    public RoutePlanner(SceneModel scene, RuleConfig rules, RoutingConfig config,
        IRouter? router = null, VoxelizeOptions? options = null, CancellationToken cancellation = default)
    {
        _cancellation = cancellation;
        _scene = scene;
        _rules = rules;
        _config = config;
        _router = router ?? new AStarRouter();
        _options = options;
        _constraints = RouteConstraints.From(rules, scene);
        _penaltyUnits = (long)Math.Round(config.Planning.FailurePenalty * CostUnits.Scale);
    }

    public int LineCount => _scene.Lines.Count;

    /// <summary>實際佈線過的不同順序數（快取命中不算）。</summary>
    public int EvaluationCount => _memo.Count;

    /// <summary>讓策略挑順序，回傳該順序的評估結果。</summary>
    public PlanEvaluation Plan(IRouteOrderStrategy strategy)
    {
        var order = strategy.Choose(LineCount, Evaluate);
        return Evaluate(order);
    }

    /// <summary>
    /// 依指定順序佈線並評估。order 必須是 0..LineCount-1 的排列，否則丟 ArgumentException
    /// （順序是程式產生的，不是使用者輸入）。
    /// </summary>
    public PlanEvaluation Evaluate(IReadOnlyList<int> order)
    {
        ValidateOrder(order);
        string key = string.Join(",", order);
        if (_memo.TryGetValue(key, out var cached)) return cached;

        var lines = _scene.Lines;
        var results = new RouteResult[lines.Count];
        var routed = new List<(LineRequest Line, RouteResult Result)>();
        int failed = 0;
        long routeCost = 0;

        foreach (int idx in order)
        {
            var line = lines[idx];
            _cancellation.ThrowIfCancellationRequested();
            var result = RouteOne(line, routed);
            results[idx] = result;
            if (result.Success)
            {
                routed.Add((line, result));
                routeCost += result.Metrics!.Cost.Total;
            }
            else
            {
                failed++;
            }
        }

        var evaluation = new PlanEvaluation(order.ToArray(), results, failed, routeCost, failed * _penaltyUnits);
        _memo[key] = evaluation;
        return evaluation;
    }

    /// <summary>
    /// 對整個計畫做規則檢查並掛在評估結果上：所有成功的管線一起檢查（含管對管淨距與干涉）。
    /// 失敗的管線沒有折線，不納入。管線順序依場景順序，所以報告的順序確定。
    /// </summary>
    public PlanEvaluation AttachRuleReport(PlanEvaluation evaluation)
    {
        var pipes = new List<PipeDef>();
        for (int i = 0; i < _scene.Lines.Count; i++)
            if (evaluation.Results[i].Success)
                pipes.Add(RouteResultExtensions.ToPipe(_scene.Lines[i], evaluation.Results[i]));
        return evaluation with { RuleReport = RuleChecker.Check(_scene, _rules, pipes) };
    }

    /// <summary>
    /// 佈一條管線：基底格子 Clone 後蓋上前面成功的管線（膠囊，邊距 = 兩管半徑和 + 管間淨距）
    /// 與它們的元件（本體：邊距 = 這條管半徑 + 管間淨距；手輪淨空區：邊距 = 這條管半徑），
    /// 並把它們放進放置判斷（<see cref="ComponentSite.WithPipes"/>），讓這條管線的元件也避開前面的管線。
    /// </summary>
    private RouteResult RouteOne(LineRequest line, List<(LineRequest Line, RouteResult Result)> routed)
    {
        double radius = line.CollisionRadiusMm;
        if (!_baseGrids.TryGetValue(radius, out var built))
            _baseGrids[radius] = built = Voxelizer.Build(_scene, _rules, _config.VoxelSizeMm, radius, _options);

        if (built.Grid == null)
        {
            return RouteResult.Fail(line.Id,
                new RouteFailure(built.ErrorCode ?? "InvalidInput", built.Message ?? "無法建立格子"),
                new RouteSearchInfo(0, _config.Search.Seed, _config.VoxelSizeMm));
        }

        var grid = Stamped(built.Grid, radius, routed, out var pipes);
        var constraints = WithPipes(_constraints, pipes);
        var result = _router.Route(grid, line, _config, constraints);

        // 失敗診斷：與 LineRouter 相同的「另一份格子」放寬，另外加上「忽略前面已佈的管線」（前面有成功的管線時）
        if (LineRouter.NeedsRegridDiagnosis(result, _config))
        {
            // kind：0 = 障礙物淨距 0、1 = 維修區改懲罰、2 = 兩者
            (VoxelGrid Grid, RouteConstraints Constraints)? Relaxed(int kind, bool stamp)
            {
                var r = kind == 0 ? LineRouter.ClearanceRelaxed(_rules)
                      : kind == 1 ? LineRouter.ZonesRelaxed(_rules)
                      : LineRouter.ZonesRelaxed(LineRouter.ClearanceRelaxed(_rules));
                if (!_relaxedGrids.TryGetValue((radius, kind), out var b))
                    _relaxedGrids[(radius, kind)] = b = Voxelizer.Build(_scene, r, _config.VoxelSizeMm, radius, _options);
                if (b.Grid == null) return null;
                var c = RouteConstraints.From(r, _scene);
                return stamp ? (Stamped(b.Grid, radius, routed, out _), WithPipes(c, pipes)) : (b.Grid, c);
            }
            bool zones = LineRouter.HasForbiddenZones(_scene, _rules);
            result = LineRouter.AddRegridDiagnosis(result, line, _rules, _config, _router,
                clearance: Relaxed(0, stamp: true),
                serviceZones: zones ? Relaxed(1, stamp: true) : null,
                otherLines: routed.Count == 0 ? null : (built.Grid, _constraints),
                allRelaxed: Relaxed(zones ? 2 : 0, stamp: false));
        }
        return result;
    }

    private static RouteConstraints WithPipes(RouteConstraints c, List<PipeDef> pipes) =>
        pipes.Count > 0 && c.Site is { } site ? c with { Site = site.WithPipes(pipes) } : c;

    /// <summary>基底格子 Clone 後蓋上前面成功的管線與它們的元件（不改動基底格子）。</summary>
    private VoxelGrid Stamped(VoxelGrid baseGrid, double radius, List<(LineRequest Line, RouteResult Result)> routed, out List<PipeDef> pipes)
    {
        var grid = baseGrid.Clone();
        pipes = new List<PipeDef>(routed.Count);
        double ppClr = _rules.Clearance.PipeToPipeMinMm;
        foreach (var (prevLine, prev) in routed)
        {
            double margin = prevLine.CollisionRadiusMm + radius + ppClr;
            for (int i = 0; i + 1 < prev.Polyline.Count; i++)
                grid.StampCapsule(new Segment(prev.Polyline[i], prev.Polyline[i + 1]), margin);

            var pipe = RouteResultExtensions.ToPipe(prevLine, prev);
            pipes.Add(pipe);
            foreach (var shapes in ComponentGeometry.ShapesOf(pipe, _rules))
            {
                if (shapes.Body is { } body) grid.StampBox(body, radius + ppClr);
                if (shapes.WheelBox is { } wb) grid.StampBox(wb, radius);
                if (shapes.WheelCylinder is { } wc) grid.StampCylinder(wc, radius);
            }
        }
        return grid;
    }

    private void ValidateOrder(IReadOnlyList<int> order)
    {
        int n = LineCount;
        if (order.Count != n)
            throw new ArgumentException($"佈線順序有 {order.Count} 項，但場景有 {n} 條管線。");
        var seen = new bool[n];
        foreach (int i in order)
        {
            if (i < 0 || i >= n) throw new ArgumentException($"佈線順序含有不存在的管線索引 {i}（有效範圍 0..{n - 1}）。");
            if (seen[i]) throw new ArgumentException($"佈線順序重複出現管線索引 {i}。");
            seen[i] = true;
        }
    }
}
