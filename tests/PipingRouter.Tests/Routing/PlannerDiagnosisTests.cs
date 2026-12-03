using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Io;
using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;
using PipingRouter.Engine.Routing;
using Xunit;
using static PipingRouter.Tests.Rules.RuleTestKit;
using static PipingRouter.Tests.Routing.RouteTestKit;

namespace PipingRouter.Tests.Routing;

/// <summary>
/// RoutePlanner 的失敗診斷與 LineRouter 相同（含需要另一份格子的障礙物淨距、全部放寬），
/// 前面有成功的管線時另加 OtherLines（忽略前面已佈的管線）。
/// </summary>
public class PlannerDiagnosisTests
{
    public static IEnumerable<object[]> SingleLineScenes() =>
        Directory.EnumerateFiles(RepoPaths.Combine("samples", "scenes"), "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n => SceneJson.Load(RepoPaths.Combine("samples", "scenes", n + ".json")).Value!.Lines.Count == 1)
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => new object[] { n! });

    /// <summary>只有一條管線時，Planner 的結果（含診斷）必須與 LineRouter 逐位元相同。</summary>
    [Theory]
    [MemberData(nameof(SingleLineScenes))]
    public void SingleLine_PlannerMatchesLineRouter(string scene)
    {
        var s = LoadScene(scene);
        var cfg = scene.StartsWith("s14", StringComparison.Ordinal) ? Config with { VoxelSizeMm = 200 } : Config;
        var viaRouter = RouteResultJson.Serialize(LineRouter.Route(s, s.Lines[0], Example, cfg));
        var viaPlanner = RouteResultJson.Serialize(new RoutePlanner(s, Example, cfg).Evaluate(new[] { 0 }).Results[0]);
        Assert.Equal(viaRouter, viaPlanner);
    }

    [Fact]
    public void S16_FailingOrder_PointsAtTheEarlierLine()
    {
        // 先 L-A 再 L-B：L-B 的終點格被 L-A 佔住（GoalBlocked）。障礙物淨距放寬沒用（被擋的是管線不是障礙物）；
        // 忽略前面已佈的管線就有解 → 診斷指向佈線順序。
        var e = new RoutePlanner(LoadScene("s16_route_order"), Example, Config).Evaluate(new[] { 0, 1 });
        var f = e.Results[1].Failure!;
        Assert.Equal("GoalBlocked", f.Code);
        Assert.Equal(new[] { "Clearance", "OtherLines", "AllRelaxed" }, f.Diagnosis!.Relaxations.Select(o => o.Id));
        Assert.False(f.Diagnosis.Relaxations[0].Succeeds);
        Assert.True(f.Diagnosis.Relaxations[1].Succeeds);
        Assert.Equal("放寬以下任一項即可找到路徑：已佈的其他管線。", f.Diagnosis.Summary);
    }

    [Fact]
    public void NoDiagnosis_WhenDisabled()
    {
        var e = new RoutePlanner(LoadScene("s16_route_order"), Example, Config with { DiagnoseOnFailure = false }).Evaluate(new[] { 0, 1 });
        Assert.Null(e.Results[1].Failure!.Diagnosis);
    }

    // ------------------------------------------------------------ 維修／操作區改成只提醒（ServiceZones）

    /// <summary>
    /// 2000 × 500 × 500 的場景，x ∈ [900, 1100] 整片是維修區（禁止）→ 管線（y = z = 250，沿 +X）完全過不去。
    /// 改成懲罰後可以直線穿過：長 1900 mm、0 彎頭。
    /// </summary>
    private static SceneModel ZoneWall(ZonePolicy policy, out RuleConfig rules)
    {
        rules = Example with { ServiceZonePolicy = new ServiceZonePolicyConfig(policy, policy) };
        var line = new LineRequest("L", 100, 0,
            new PortSpec(V(50, 250, 250), AxisDirection.PosX), new PortSpec(V(1950, 250, 250), AxisDirection.NegX), Array.Empty<string>());
        return Scene(zones: new[] { Zone("MZ", ServiceZoneKind.Maintenance, 900, 0, 0, 1100, 500, 500) }) with
        {
            Bounds = new Aabb(V(0, 0, 0), V(2000, 500, 500)),
            Lines = new[] { line },
        };
    }

    [Fact]
    public void ForbiddenZoneWall_DiagnosisPointsAtTheZone()
    {
        var s = ZoneWall(ZonePolicy.Forbid, out var rules);
        var r = LineRouter.Route(s, s.Lines[0], rules, Config);
        Assert.Equal("NoPathExists", r.Failure!.Code);
        var d = r.Failure.Diagnosis!;
        Assert.Equal(new[] { "MinStraight", "ArrivalDirection", "Clearance", "ServiceZones", "AllRelaxed" }, d.Relaxations.Select(o => o.Id));
        var zone = d.Relaxations.Single(o => o.Id == "ServiceZones");
        Assert.True(zone.Succeeds);
        Assert.Equal((0, 1900.0), (zone.BendCount!.Value, zone.LengthMm!.Value));
        Assert.False(d.Relaxations.Single(o => o.Id == "Clearance").Succeeds);
        Assert.True(d.Relaxations.Single(o => o.Id == "AllRelaxed").Succeeds);     // 全部放寬也包含維修區，不會誤判成「幾何上被阻隔」
        Assert.Equal("放寬以下任一項即可找到路徑：維修／操作區（改成只提醒）。", d.Summary);

        // RoutePlanner（單條）結果與 LineRouter 逐位元相同
        Assert.Equal(RouteResultJson.Serialize(r), RouteResultJson.Serialize(new RoutePlanner(s, rules, Config).Evaluate(new[] { 0 }).Results[0]));
    }

    [Fact]
    public void ZonesThatAreOnlyPenalized_AreNotListed()
    {
        // 策略本來就是懲罰：管線直接穿過成功，沒有診斷；把起點堵住讓它失敗，診斷也不會列 ServiceZones
        var s = ZoneWall(ZonePolicy.Penalize, out var rules);
        Assert.True(LineRouter.Route(s, s.Lines[0], rules, Config).Success);
        var blocked = s with { Obstacles = new[] { Box("WALL", 1400, 0, 0, 1500, 500, 500) } };
        var r = LineRouter.Route(blocked, blocked.Lines[0], rules, Config);
        Assert.Equal("NoPathExists", r.Failure!.Code);
        Assert.DoesNotContain("ServiceZones", r.Failure.Diagnosis!.Relaxations.Select(o => o.Id));
    }
}
