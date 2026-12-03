using PipingRouter.Engine;
using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Routing;
using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;
using Xunit;
using static PipingRouter.Tests.Rules.RuleTestKit;
using static PipingRouter.Tests.Routing.RouteTestKit;

namespace PipingRouter.Tests.Routing;

/// <summary>
/// 元件序列佈線。範例型錄（外徑 100 mm、格子 100 mm）：
///  flowMeter 長 400（h=200）、上游 10D=1000、下游 5D=500；controlValve 長 500（h=250）、上游 2D=200、下游 3D=300；
///  checkValve 長 250（h=125）、直管段 0；handValve 長 300（h=150）、手輪中心 = 元件中心 + 250 mm（Z），離地 900–1500，
///  淨空區為半徑 300、高 200 的 Z 向圓柱（以手輪中心為高度中點）。
/// </summary>
public class ComponentRoutingTests
{
    // -------------------------------------------------------------- 1 × 1 截面的直通道：只能直走，位置可手算

    /// <summary>nx 格長、截面 1 格的通道；起點格 0（+X 出發），終點格 nx−1（沿 +X 抵達）。</summary>
    private static (VoxelGrid Grid, LineRequest Line) Corridor(int nx, params string[] sequence)
    {
        var g = new VoxelGrid(new Aabb(V(0, 0, 0), V(nx * 100, 100, 100)), 100, nx, 1, 1);
        var line = new LineRequest("L", 100, 0,
            new PortSpec(V(50, 50, 50), AxisDirection.PosX),
            new PortSpec(V(nx * 100 - 50, 50, 50), AxisDirection.NegX), sequence);
        return (g, line);
    }

    /// <summary>範例規則 + 沒有障礙物的場景（本體、手輪都不受阻）。</summary>
    private static RouteConstraints Catalog(bool relaxStraight = false) =>
        RouteConstraints.From(Example, Scene()) with { RelaxComponentStraightRun = relaxStraight };

    [Fact]
    public void Corridor_ExactFit_PlacesComponentsAtTheOnlyPositions()
    {
        // 起點 → 流量計：ceil(200 + 1000) = 12 格；流量計 → 控制閥：ceil(200 + 250 + max(500, 200)) = 10 格；
        // 控制閥 → 終點：ceil(250 + 300) = 6 格。共 28 格 → 通道 29 格（格 0..28）剛好放得下，位置唯一：格 12、格 22
        var (g, line) = Corridor(29, "flowMeter", "controlValve");
        var r = new AStarRouter().Route(g, line, Config, Catalog());

        Assert.True(r.Success, r.Failure?.Message);
        Assert.Equal(2800, r.Metrics!.LengthMm, 9);
        Assert.Equal(2, r.Components.Count);
        Assert.Equal(new PlacedComponent("L-C1", "flowMeter", 0, 1200), r.Components[0]);
        Assert.Equal(new PlacedComponent("L-C2", "controlValve", 0, 2200), r.Components[1]);
        Assert.Equal(ReferenceOptimumWithComponents(g, line, Config, 3, Example, Scene()), r.Metrics.Cost.Total);

        // 規則檢查器：上游 1200 − 200 = 1000 ≥ 1000（剛好等於算通過）、下游 2200 − 250 − (1200 + 200) = 550 ≥ 500 ……全部通過
        var report = RuleChecker.Check(Scene(), Example, new[] { new PipeDef("L", null, 100, 0, r.Polyline, r.Components) });
        Assert.Empty(report.Violations);
    }

    [Fact]
    public void Corridor_OneCellShort_FailsAndDiagnosisPointsAtStraightRuns()
    {
        // 28 格的通道（格 0..27）少一格；放寬直管段後只要 ceil(200)=2、ceil(450)=5、ceil(250)=3，共 10 格 → 有解
        var (g, line) = Corridor(28, "flowMeter", "controlValve");
        var r = new AStarRouter().Route(g, line, Config, Catalog());

        Assert.Equal("NoPathExists", r.Failure!.Code);
        Assert.Null(ReferenceOptimumWithComponents(g, line, Config, 3, Example, Scene()));
        var d = r.Failure.Diagnosis!;
        Assert.Equal(new[] { "MinStraight", "ArrivalDirection", "ComponentStraightRun", "ComponentBody" }, d.Relaxations.Select(o => o.Id));
        Assert.False(d.Relaxations.Single(o => o.Id == "ComponentBody").Succeeds);
        Assert.True(d.Relaxations.Single(o => o.Id == "ComponentStraightRun").Succeeds);
        Assert.Equal("放寬以下任一項即可找到路徑：元件直管段。", d.Summary);
    }

    [Fact]
    public void Preferences_PullComponentsTowardsTheChosenEnd()
    {
        // 40 格的通道（格 0..39）放一個控制閥：可放範圍 起點後 ceil(450)=5 格 ～ 終點前 ceil(550)=6 格 → 格 5..33
        var (g, line) = Corridor(40, "controlValve");
        RoutingConfig With(PlacementPreference p) => Config with
        {
            ComponentPreferences = new Dictionary<string, ComponentPreference> { ["controlValve"] = new(p, 0.01) },
        };
        // nearStart：放下前走 5 格 × (0.01 × 100 × 1000) = 5000；nearEnd：放下後走 39 − 33 = 6 格 → 6000
        var near = new AStarRouter().Route(g, line, With(PlacementPreference.NearStart), Catalog());
        Assert.Equal(500, near.Components.Single().DistanceFromStartMm, 9);
        Assert.Equal(5000, near.Metrics!.Cost.Placement);
        var far = new AStarRouter().Route(g, line, With(PlacementPreference.NearEnd), Catalog());
        Assert.Equal(3300, far.Components.Single().DistanceFromStartMm, 9);
        Assert.Equal(6000, far.Metrics!.Cost.Placement);
        Assert.Equal(far.Metrics.Cost.Length + 6000, far.Metrics.Cost.Total);
        Assert.Equal(ReferenceOptimumWithComponents(g, line, With(PlacementPreference.NearEnd), 3, Example, Scene()), far.Metrics.Cost.Total);
    }

    [Fact]
    public void Preferences_NeverMakeThePathLonger()
    {
        // 偏好成本遠小於長度成本時，只在等長路徑中挑位置：有沒有偏好，長度與彎頭都相同
        var scene = LoadScene("s17_component_sequence");
        var with = LineRouter.Route(scene, scene.Lines[0], Example, Config);
        var without = LineRouter.Route(scene, scene.Lines[0], Example, Config with
        {
            ComponentPreferences = new Dictionary<string, ComponentPreference>(),
            Weights = Config.Weights with { ComponentPlacementPerMm = 0 },     // 場景逐項指定的偏好也沒有權重
        });
        Assert.Equal(without.Metrics!.Cost.Length + without.Metrics.Cost.Bend, with.Metrics!.Cost.Length + with.Metrics.Cost.Bend);
        Assert.Equal(0, without.Metrics.Cost.Placement);
    }

    [Fact]
    public void ComponentsWithoutStraightRuns_StillNeedTheirBodyLength()
    {
        // 逆止閥 h = 125 → 起點到中心 ceil(125) = 2 格、中心到終點 2 格：4 格的通道（格 0..3）放不下、5 格剛好（格 2）
        var (g4, l4) = Corridor(4, "checkValve");
        Assert.False(new AStarRouter().Route(g4, l4, Config, Catalog()).Success);
        var (g5, l5) = Corridor(5, "checkValve");
        var r = new AStarRouter().Route(g5, l5, Config, Catalog());
        Assert.True(r.Success);
        Assert.Equal(new PlacedComponent("L-C1", "checkValve", 0, 200), r.Components.Single());
    }

    // -------------------------------------------------------------- 手輪：用場景（需要地面與障礙物）

    /// <summary>X 方向 3000 mm 的開放場景，管線在 y = 350、z = pipeZ 直線（起點 x=50、終點 x=2950）。</summary>
    private static SceneModel WheelScene(double pipeZ, double topZ, params Obstacle[] obstacles)
    {
        var line = new LineRequest("L", 100, 0,
            new PortSpec(V(50, 350, pipeZ), AxisDirection.PosX),
            new PortSpec(V(2950, 350, pipeZ), AxisDirection.NegX), new[] { "handValve" });
        return Scene(obstacles) with { Bounds = new Aabb(V(0, 0, 0), V(3000, 700, topZ)), Lines = new[] { line } };
    }

    [Fact]
    public void Handwheel_AtAValidHeight_IsPlacedAndPassesTheChecker()
    {
        // 管中心 z = 1050 → 手輪中心 1300，離地 1300 ∈ [900, 1500]
        var scene = WheelScene(1050, 1600);
        var r = LineRouter.RouteAndCheck(scene, scene.Lines[0], Example, Config);
        Assert.True(r.Success, r.Failure?.Message);
        Assert.Equal(0, r.Metrics!.BendCount);
        Assert.Equal("handValve", r.Components.Single().Type);
        Assert.Empty(r.RuleReport!.Violations);
        AssertValid(scene, scene.Lines[0], r, GridFor(scene, scene.Lines[0]));
    }

    [Fact]
    public void Handwheel_TooLowEverywhere_FailsAndDiagnosisPointsAtTheHandwheel()
    {
        // 場景只有 300 mm 高：管中心最高 z = 250 → 手輪離地最高 500 < 900，哪裡都放不下
        var scene = WheelScene(150, 300);
        var r = LineRouter.Route(scene, scene.Lines[0], Example, Config);
        Assert.Equal("NoPathExists", r.Failure!.Code);
        var d = r.Failure.Diagnosis!;
        Assert.Contains("Handwheel", d.Relaxations.Select(o => o.Id));
        Assert.DoesNotContain("ComponentStraightRun", d.Relaxations.Select(o => o.Id));   // 手閥沒有直管段要求，不列出
        Assert.True(d.Relaxations.Single(o => o.Id == "Handwheel").Succeeds);
        Assert.True(d.Relaxations.Single(o => o.Id == "AllRelaxed").Succeeds);
        Assert.Equal("放寬以下任一項即可找到路徑：手輪條件。", d.Summary);
    }

    [Fact]
    public void Handwheel_AvoidsObstaclesInItsClearanceZone()
    {
        // 管線上方 x ∈ [0, 2000]、z ∈ [1350, 1500] 有平台：淨空圓柱（手輪中心 z=1300、半徑 300、z ∈ [1200, 1400]）與它重疊，
        // 除非圓柱完全在 x > 2000（中心 x − 300 ≥ 2000，貼合不算重疊）→ 閥中心 x ≥ 2300，格子中心最早 2350。
        // 平台離管表面 1350 − 1100 = 250 ≥ 淨距 100，不擋管線。
        var scene = WheelScene(1050, 1600, Box("DECK", 0, 0, 1350, 2000, 700, 1500));
        var r = LineRouter.RouteAndCheck(scene, scene.Lines[0], Example, Config);
        Assert.True(r.Success, r.Failure?.Message);
        double x = r.Polyline[0].X + r.Components.Single().DistanceFromStartMm;
        Assert.True(x >= 2350 - 1e-9, $"手閥在 x = {x}，淨空區會碰到平台");
        Assert.Empty(r.RuleReport!.Violations);
    }

    [Fact]
    public void ControlValveBody_KeepsClearFromALowObstacle()
    {
        // 控制閥本體（長 500、寬 250、高 400）在 z = 1050 的管上：本體頂 1250。管線上方 x ∈ [0, 2000] 有底面 z = 1300 的障礙物：
        // 本體在 x < 2000 下方時間隙只有 50 < 100；本體 x 下緣 ≥ 2000 時距離 = √(dx² + 50²) ≥ 100 → dx ≥ 86.6
        // → 中心 x ≥ 2000 + 250 + 86.6 = 2336.6，格子中心最早 2350。管線本身頂 1100，到障礙物 200 ≥ 100，不受影響。
        var line = new LineRequest("L", 100, 0,
            new PortSpec(V(50, 350, 1050), AxisDirection.PosX),
            new PortSpec(V(2950, 350, 1050), AxisDirection.NegX), new[] { "controlValve" });
        var scene = Scene(new[] { Box("LOW", 0, 0, 1300, 2000, 700, 1600) }) with
        {
            Bounds = new Aabb(V(0, 0, 0), V(3000, 700, 1700)),
            Lines = new[] { line },
        };
        var r = LineRouter.RouteAndCheck(scene, line, Example, Config);
        Assert.True(r.Success, r.Failure?.Message);
        double x = r.Polyline[0].X + r.Components.Single().DistanceFromStartMm;
        Assert.True(x >= 2350 - 1e-9, $"控制閥在 x = {x}，本體離障礙物太近");
        Assert.Empty(r.RuleReport!.Violations);

        // 放寬本體條件時可以放在更前面（例如起點後 5 格）
        var relaxed = new AStarRouter().Route(GridFor(scene, line), line, Config,
            RouteConstraints.From(Example, scene) with { RelaxComponentBody = true });
        Assert.True(relaxed.Success);
    }

    [Fact]
    public void Handwheel_OnlyOnHorizontalRuns()
    {
        // 只能垂直走的通道（1 × 1 × 30）：手閥哪裡都不能放
        var g = new VoxelGrid(new Aabb(V(0, 0, 0), V(100, 100, 3000)), 100, 1, 1, 30);
        var line = new LineRequest("L", 100, 0,
            new PortSpec(V(50, 50, 50), AxisDirection.PosZ), new PortSpec(V(50, 50, 2950), AxisDirection.NegZ), new[] { "handValve" });
        var c = RouteConstraints.From(Example, Scene());
        var r = new AStarRouter().Route(g, line, Config with { DiagnoseOnFailure = false }, c);
        Assert.Equal("NoPathExists", r.Failure!.Code);
        Assert.True(new AStarRouter().Route(g, line, Config, c with { RelaxHandwheel = true }).Success);
    }

    // -------------------------------------------------------------- 狀態數

    [Fact]
    public void StateCount_IncludesComponentProgress_AndReportsGridTooLarge()
    {
        // 格子 10 mm 的 3 m 立方：300³ = 2700 萬格；流量計需要 ceil(1200/10) = 120 格 → 每格 6 × 121 × 6 個狀態，遠超過 int 範圍
        var scene = Scene() with { Bounds = new Aabb(V(0, 0, 0), V(3000, 3000, 3000)) };
        var line = new LineRequest("L", 100, 0, new PortSpec(V(5, 5, 5), AxisDirection.PosX),
            new PortSpec(V(2995, 5, 5), AxisDirection.NegX), new[] { "flowMeter" });
        var cfg = Config with { VoxelSizeMm = 10 };
        var g = new VoxelGrid(scene.Bounds, 10, 300, 300, 300);
        var r = new AStarRouter().Route(g, line, cfg, RouteConstraints.From(Example, scene));
        Assert.Equal("GridTooLarge", r.Failure!.Code);
        Assert.Contains("元件進度", r.Failure.Message);
    }

    // -------------------------------------------------------------- 備選方案與確定性

    [Fact]
    public void SameInput_SameComponents_AndAlternativesHaveEqualCost()
    {
        var scene = WheelScene(1050, 1600);
        var line = scene.Lines[0] with { ComponentSequence = new[] { "checkValve", "handValve", "controlValve" } };
        scene = scene with { Lines = new[] { line } };
        var a = LineRouter.Route(scene, line, Example, Config);
        var b = LineRouter.Route(scene, line, Example, Config);
        Assert.Equal(a.Components, b.Components);

        var alts = LineRouter.RouteAlternatives(scene, line, Example, Config, 4);
        Assert.True(alts.Count >= 2, "直線上元件有多個等成本位置，應該有備選");
        Assert.All(alts, x => Assert.Equal(a.Metrics!.Cost.Total, x.Metrics!.Cost.Total));
        Assert.All(alts, x => AssertValid(scene, line, x, GridFor(scene, line)));
    }
}
