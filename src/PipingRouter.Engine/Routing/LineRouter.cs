using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;

namespace PipingRouter.Engine.Routing;

/// <summary>
/// 便利入口：依管線的外徑與保溫建立格子，再執行 A*。一條管線的完整流程。
/// 失敗時（RoutingConfig.DiagnoseOnFailure 開啟）補上需要重新體素化的診斷：障礙物淨距 = 0，以及「全部放寬」
/// （與 RoutePlanner 共用 <see cref="AddRegridDiagnosis"/>）。
/// 診斷只會在 NoPathExists／StartBlocked／GoalBlocked 時發生，多跑最多兩次搜尋。
/// </summary>
public static class LineRouter
{
    public static RouteResult Route(
        SceneModel scene,
        LineRequest line,
        RuleConfig rules,
        RoutingConfig config,
        VoxelizeOptions? options = null,
        IRouter? router = null)
    {
        var grid = Voxelizer.Build(scene, rules, config.VoxelSizeMm, line.CollisionRadiusMm, options);
        if (grid.Grid == null)
        {
            return RouteResult.Fail(line.Id,
                new RouteFailure(grid.ErrorCode ?? "InvalidInput", grid.Message ?? "無法建立格子"),
                new RouteSearchInfo(0, config.Search.Seed, config.VoxelSizeMm));
        }
        router ??= new AStarRouter();
        var constraints = RouteConstraints.From(rules, scene);
        var result = router.Route(grid.Grid, line, config, constraints);

        if (NeedsRegridDiagnosis(result, config))
        {
            (VoxelGrid, RouteConstraints)? Relaxed(RuleConfig r) =>
                Voxelizer.Build(scene, r, config.VoxelSizeMm, line.CollisionRadiusMm, options).Grid is { } g
                    ? (g, RouteConstraints.From(r, scene)) : null;
            var clearance = Relaxed(ClearanceRelaxed(rules));
            bool zones = HasForbiddenZones(scene, rules);
            result = AddRegridDiagnosis(result, line, rules, config, router,
                clearance: clearance,
                serviceZones: zones ? Relaxed(ZonesRelaxed(rules)) : null,
                otherLines: null,
                allRelaxed: zones ? Relaxed(ZonesRelaxed(ClearanceRelaxed(rules))) : clearance);
        }
        return result;
    }

    /// <summary>失敗代碼屬於可診斷的種類，且設定開啟診斷。</summary>
    internal static bool NeedsRegridDiagnosis(RouteResult result, RoutingConfig config) =>
        config.DiagnoseOnFailure && result.Failure is { Code: "NoPathExists" or "StartBlocked" or "GoalBlocked" };

    /// <summary>障礙物淨距 = 0 的規則（放寬淨距也套用到元件本體，因為本體淨距沿用管到障礙物淨距）。</summary>
    internal static RuleConfig ClearanceRelaxed(RuleConfig rules) =>
        rules with { Clearance = rules.Clearance with { PipeToObstacleMinMm = 0 } };

    /// <summary>維修／操作區都改成「懲罰」（可穿越、加成本；元件本體也不再受禁止區域限制）。</summary>
    internal static RuleConfig ZonesRelaxed(RuleConfig rules) =>
        rules with { ServiceZonePolicy = new ServiceZonePolicyConfig(ZonePolicy.Penalize, ZonePolicy.Penalize) };

    /// <summary>場景裡有策略為「禁止」的維修／操作區（沒有就不列 ServiceZones 這項放寬，AllRelaxed 也不用另建格子）。</summary>
    internal static bool HasForbiddenZones(SceneModel scene, RuleConfig rules) =>
        scene.ServiceZones.Any(z => (z.Kind == ServiceZoneKind.Maintenance
            ? rules.ServiceZonePolicy.Maintenance : rules.ServiceZonePolicy.Operation) == ZonePolicy.Forbid);

    /// <summary>
    /// 補上需要另一份格子的診斷（LineRouter 與 RoutePlanner 共用，順序固定）：
    ///  • Clearance（障礙物淨距 = 0；多條管線時格子仍蓋著前面的管線與元件）— 規則本來就是 0 時不列；
    ///  • ServiceZones（禁止的維修／操作區改成「懲罰」；多條管線時同樣蓋著前面的管線）— 沒有禁止的區域時不列；
    ///  • OtherLines（已佈的其他管線：只有 RoutePlanner 在前面有成功的管線時才有，原規則、不蓋前面的管線）；
    ///  • AllRelaxed（障礙物淨距 = 0、維修區改懲罰、不蓋其他管線，並放寬最小直管、抵達方向與所有元件條件）。
    /// 格子為 null（建不出來）的項目略過。重跑時不再診斷。
    /// </summary>
    internal static RouteResult AddRegridDiagnosis(RouteResult result, LineRequest line, RuleConfig rules, RoutingConfig config,
        IRouter router,
        (VoxelGrid Grid, RouteConstraints Constraints)? clearance,
        (VoxelGrid Grid, RouteConstraints Constraints)? serviceZones,
        (VoxelGrid Grid, RouteConstraints Constraints)? otherLines,
        (VoxelGrid Grid, RouteConstraints Constraints)? allRelaxed)
    {
        var failure = result.Failure!;
        var outcomes = new List<RelaxationOutcome>(failure.Diagnosis?.Relaxations ?? Array.Empty<RelaxationOutcome>());
        var quiet = config with { DiagnoseOnFailure = false };
        if (clearance is { } c && rules.Clearance.PipeToObstacleMinMm > 0)
            outcomes.Add(AStarRouter.Outcome("Clearance", "障礙物淨距", router.Route(c.Grid, line, quiet, c.Constraints)));
        if (serviceZones is { } z)
            outcomes.Add(AStarRouter.Outcome("ServiceZones", "維修／操作區（改成只提醒）", router.Route(z.Grid, line, quiet, z.Constraints)));
        if (otherLines is { } o)
            outcomes.Add(AStarRouter.Outcome("OtherLines", "已佈的其他管線", router.Route(o.Grid, line, quiet, o.Constraints)));
        if (allRelaxed is { } a)
            outcomes.Add(AStarRouter.Outcome("AllRelaxed", "全部條件", router.Route(a.Grid, line, quiet, a.Constraints with
            {
                MinStraightBetweenBendsMm = 0,
                EnforceArrivalDirection = false,
                RelaxComponentStraightRun = true,
                RelaxHandwheel = true,
                RelaxComponentBody = true,
            })));
        return result with { Failure = failure with { Diagnosis = RouteDiagnosis.From(outcomes) } };
    }

    /// <summary>佈線後立刻做規則檢查，報告掛在結果上（失敗的結果沒有報告）。</summary>
    public static RouteResult RouteAndCheck(
        SceneModel scene,
        LineRequest line,
        RuleConfig rules,
        RoutingConfig config,
        VoxelizeOptions? options = null,
        IRouter? router = null) =>
        Route(scene, line, rules, config, options, router).WithRuleReport(scene, line, rules);

    /// <summary>
    /// 同成本的備選方案：以 config 的種子為起點，依序換種子（種子 + 1、+ 2…）重跑，依路徑去重，最多嘗試 maxSeeds 個種子，
    /// 湊滿 count 條即停。格子只建一次。種子只影響等成本路徑之間的選擇，所以每條備選的成本都相同、都合法。
    /// 第一條永遠是 config 種子的結果；若第一條就失敗，只回傳那個失敗（含診斷）。結果順序確定。
    /// 路徑只有一種時（例如空場景直線）會少於 count 條。
    /// </summary>
    public static IReadOnlyList<RouteResult> RouteAlternatives(
        SceneModel scene,
        LineRequest line,
        RuleConfig rules,
        RoutingConfig config,
        int count,
        int maxSeeds = 32,
        VoxelizeOptions? options = null,
        IRouter? router = null)
    {
        router ??= new AStarRouter();
        var first = Route(scene, line, rules, config, options, router);
        if (!first.Success || count <= 1) return new[] { first };

        var built = Voxelizer.Build(scene, rules, config.VoxelSizeMm, line.CollisionRadiusMm, options);
        if (built.Grid == null) return new[] { first };

        var constraints = RouteConstraints.From(rules, scene);
        var results = new List<RouteResult> { first };
        // 同一條路徑、元件位置不同也算不同的備選
        static string Key(RouteResult r) => string.Join(";", r.Cells) + "|" +
            string.Join(";", r.Components.Select(c => $"{c.SegmentIndex}@{c.DistanceFromStartMm.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        var seen = new HashSet<string>(StringComparer.Ordinal) { Key(first) };
        for (int i = 1; i < maxSeeds && results.Count < count; i++)
        {
            var cfg = config with { Search = config.Search with { Seed = config.Search.Seed + i } };
            var r = router.Route(built.Grid, line, cfg, constraints);
            if (r.Success && seen.Add(Key(r))) results.Add(r);
        }
        return results;
    }
}
