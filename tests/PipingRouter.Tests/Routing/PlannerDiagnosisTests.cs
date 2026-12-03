using PipingRouter.Engine.Io;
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
}
