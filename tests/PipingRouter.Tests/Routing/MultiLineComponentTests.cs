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
/// 多條管線時，元件也避開其他管線：前面管線的元件本體與手輪淨空區蓋進格子（OtherComponent），
/// 後面管線的元件放置時也檢查前面的管線（ComponentSite.WithPipes）。
/// 範例值：管半徑 50、管間淨距 100；手閥長 300、寬 200、高 200，手輪中心 = 閥中心 + 250（Z），淨空區半徑 300、高 200 的 Z 向圓柱。
/// </summary>
public class MultiLineComponentTests
{
    // -------------------------------------------------------------- VoxelGrid 蓋元件

    private static VoxelGrid Grid10() => new(new Aabb(V(0, 0, 0), V(1000, 1000, 1000)), 100, 10, 10, 10);

    [Fact]
    public void StampBox_UsesExactCellToBoxDistance()
    {
        // 方塊 [450, 550]³ 跨格子 4、5；邊距 50：格子 3 的方塊 [300, 400] 到 450 剛好 50（不擋）→ 只有 2³ = 8 格
        var g = Grid10();
        Assert.Equal(8, g.StampBox(new Aabb(V(450, 450, 450), V(550, 550, 550)), 50));
        Assert.Equal(CellFlags.OtherComponent, g.FlagsAt(new CellIndex(4, 4, 4)));
        Assert.False(g.IsBlocked(new CellIndex(3, 4, 4)));
        // 邊距 51：六個面外側各 4 格（距離 50 < 51）也擋；兩軸都在外側的距離 √2 × 50 = 70.7 不擋 → 8 + 24 = 32
        Assert.Equal(32, Grid10().StampBox(new Aabb(V(450, 450, 450), V(550, 550, 550)), 51));
    }

    [Fact]
    public void StampCylinder_UsesExactCellToCylinderDistance()
    {
        // Z 向圓柱：軸心 (500, 500)、半徑 100、z ∈ [400, 600]。軸向：z 格 3..6 間隙 0，格 2、7 間隙 100（≥ 邊距，不擋）。
        // 水平：格子 3..6 到軸心的最近距離為 0 或 100，四個角 √2 × 100 = 141.4；減掉半徑 100 後與邊距比較。
        // 邊距 50：141.4 − 100 = 41.4 < 50 → 16 格 × 4 層 = 64；邊距 41：角落不擋 → 12 × 4 = 48
        var cyl = new AxisCylinder(V(500, 500, 400), 100, 200, Axis.Z);
        Assert.Equal(64, Grid10().StampCylinder(cyl, 50));
        Assert.Equal(48, Grid10().StampCylinder(cyl, 41));
    }

    // -------------------------------------------------------------- ComponentSite 帶入其他管線

    private static readonly HandwheelSpec Wheel = Example.ComponentTypes["handValve"].Handwheel!;
    private static readonly ComponentSize ValveSize = Example.ComponentTypes["handValve"].Size!;

    private static ComponentSite SiteWith(params PipeDef[] pipes) => new ComponentSite(Scene(), Example).WithPipes(pipes);

    [Fact]
    public void Handwheel_TouchingAnotherPipe_IsFine_IntrudingIsNot()
    {
        // 閥中心 (0, 0, 1000) → 手輪 (0, 0, 1250)、淨空圓柱半徑 300、z ∈ [1150, 1350]。
        // 另一條管沿 Y、z = 1250、x = 350：中心線到圓柱 50 = 管半徑（貼合，可放）；x = 349 → 49（侵入）
        PipeDef Q(double x) => Pipe("Q", 100, 0, new[] { V(x, -1000, 1250), V(x, 1000, 1250) });
        Assert.True(SiteWith(Q(350)).Allows(V(0, 0, 1000), Wheel));
        Assert.False(SiteWith(Q(349)).Allows(V(0, 0, 1000), Wheel));
        Assert.True(new ComponentSite(Scene(), Example).Allows(V(0, 0, 1000), Wheel));   // 沒有帶入其他管線時不檢查
    }

    [Fact]
    public void Body_KeepsThePipeToPipeClearanceFromAnotherPipe()
    {
        // 手閥本體（沿 X）z ∈ [900, 1100]。另一條管在正上方 z = 1250：1250 − 1100 − 50 = 100 = 管間淨距（可放）；z = 1249 → 99（不可）
        PipeDef Q(double z) => Pipe("Q", 100, 0, new[] { V(0, -1000, z), V(0, 1000, z) });
        Assert.True(SiteWith(Q(1250)).BodyAllows(V(0, 0, 1000), 0, ValveSize));
        Assert.False(SiteWith(Q(1249)).BodyAllows(V(0, 0, 1000), 0, ValveSize));
    }

    [Fact]
    public void Site_ChecksTheComponentsOfEarlierPipes()
    {
        // 前面的管線 Q（沿 X、y = 350、z = 1000）在 x = 0 有控制閥：本體 x ∈ [−250, 250]、y ∈ [225, 475]、z ∈ [800, 1200]。
        // 要放的手閥（沿 X、中心 (0, 0, 1000)）本體 y ∈ [−100, 100] → 本體間隙 225 − 100 = 125 ≥ 100（可放）；
        // 中心 y = 26 → 本體上緣 126 → 間隙 99（不可）。
        var q = Pipe("Q", 100, 0, new[] { V(-2000, 350, 1000), V(2000, 350, 1000) }, Comp("CQ", "controlValve", 0, 2000));
        Assert.True(SiteWith(q).BodyAllows(V(0, 0, 1000), 0, ValveSize));
        Assert.False(SiteWith(q).BodyAllows(V(0, 26, 1000), 0, ValveSize));

        // 手輪淨空區（圓柱半徑 300、z ∈ [1150, 1350]）被 Q 的控制閥本體侵入：Q 上移到 z = 1340 → 本體 z ∈ [1140, 1540]、y ∈ [225, 475]；
        // 閥中心 (0, 0, 1000) 的淨空圓柱 y 到 300 → 與本體重疊 → 不可放。Q 在 z = 1000 時本體頂 1200 > 1150 也重疊 → 也不可。
        // 改把閥中心放到 y = −80：圓柱 y 上緣 220 < 225 → 不重疊；本體上緣 20 → 與 Q（z = 1000）本體間隙 205 → 都可放。
        Assert.False(SiteWith(q).Allows(V(0, 0, 1000), Wheel));
        Assert.True(SiteWith(q).Allows(V(0, -80, 1000), Wheel));
    }

    // -------------------------------------------------------------- s20：兩個方向都要避開

    private static PlanEvaluation Evaluate(RoutePlanner p, params int[] order) => p.AttachRuleReport(p.Evaluate(order));

    [Fact]
    public void S20_IndependentRoutes_WouldViolateTheHandwheelClearance()
    {
        // 修改前的行為（各自佈線、互不知道）：B 直線經過 A 手閥的淨空區
        var s = LoadScene("s20_component_vs_other_pipe");
        var a = LineRouter.Route(s, s.Lines[0], Example, Config);
        var b = LineRouter.Route(s, s.Lines[1], Example, Config);
        var report = RuleChecker.Check(s, Example, new[]
        {
            new PipeDef("L-A", null, 100, 0, a.Polyline, a.Components),
            new PipeDef("L-B", null, 100, 0, b.Polyline, b.Components),
        });
        Assert.Contains(report.Violations, v => v.RuleId == RuleIds.HandwheelClearance);
    }

    [Fact]
    public void S20_LaterPipe_AvoidsTheEarlierHandwheelZone()
    {
        // 先 A：手閥偏好靠近起點 → 格 2（x = 250），淨空圓柱 x ∈ [−50, 550]、y ∈ [750, 1350]、z ∈ [1200, 1400]。
        // 再 B（x = 250、z = 1350 沿 Y）：直線會穿過淨空區，必須繞到 x 方塊下緣 ≥ 550 + 管半徑 50 = 600 → 格子中心 x = 650。
        // B 長度 = 2300 + 2 × 400 = 3100、4 個彎頭。
        var p = new RoutePlanner(LoadScene("s20_component_vs_other_pipe"), Example, Config);
        var e = Evaluate(p, 0, 1);
        Assert.Equal(0, e.FailedCount);
        Assert.Equal(200, e.Results[0].Components.Single().DistanceFromStartMm, 9);
        Assert.Equal(3100, e.Results[1].Metrics!.LengthMm, 9);
        Assert.Equal(4, e.Results[1].Metrics!.BendCount);
        Assert.Contains(e.Results[1].Polyline, pt => Math.Abs(pt.X - 650) < 1e-9);
        Assert.Empty(e.RuleReport!.Violations);
    }

    [Fact]
    public void S20_LaterComponent_AvoidsTheEarlierPipe()
    {
        // 先 B（直線 x = 250、z = 1350）：A 的手閥淨空圓柱（半徑 300）要離 B 中心線 ≥ 管半徑 50 → 閥中心 x ≥ 250 + 300 + 50 = 600，
        // 格子中心最早 650 → 離起點 600 mm；放置偏好 6 格 × 1000 = 6000。B 長 2300、0 彎頭。此順序 Score 較低。
        var p = new RoutePlanner(LoadScene("s20_component_vs_other_pipe"), Example, Config);
        var e = Evaluate(p, 1, 0);
        Assert.Equal(0, e.FailedCount);
        Assert.Equal(600, e.Results[0].Components.Single().DistanceFromStartMm, 9);
        Assert.Equal(6000, e.Results[0].Metrics!.Cost.Placement);
        Assert.Equal(2300, e.Results[1].Metrics!.LengthMm, 9);
        Assert.Empty(e.RuleReport!.Violations);
        Assert.True(e.Score < Evaluate(p, 0, 1).Score);
    }
}
