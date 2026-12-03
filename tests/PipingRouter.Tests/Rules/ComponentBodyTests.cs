using PipingRouter.Engine;
using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;
using Xunit;
using static PipingRouter.Tests.Rules.RuleTestKit;

namespace PipingRouter.Tests.Rules;

/// <summary>
/// 元件本體（ComponentBody）。範例型錄的控制閥：長 500、寬 250、高 400；管到障礙物與管間淨距皆為 100（範例值）。
/// 水平管 P 沿 X、y = 0、z = 1000，控制閥在 x = 2000 → 本體 x ∈ [1750, 2250]、y ∈ [−125, 125]、z ∈ [800, 1200]。
/// </summary>
public class ComponentBodyTests
{
    private static PipeDef P() => Pipe("P", 100, 0, new[] { V(0, 0, 1000), V(4000, 0, 1000) }, Comp("CV", "controlValve", 0, 2000));

    private static List<RuleCheckResult> Body(SceneModel s) => Of(Check(s), RuleIds.ComponentBody);

    [Fact]
    public void ObstacleAbove_ExactlyAtTheClearance_Passes_OneMmCloser_Fails()
    {
        // 本體頂 1200，障礙物底 1300 → 間隙 100 = 限值（剛好等於算通過）
        var ok = Body(Scene(new[] { Box("EQ", 1500, -500, 1300, 2500, 500, 1600) }, pipes: new[] { P() }));
        Assert.False(Assert.Single(ok).IsViolation);
        Assert.Equal(100, ok[0].Measured!.Value, 6);

        var bad = Body(Scene(new[] { Box("EQ", 1500, -500, 1299, 2500, 500, 1600) }, pipes: new[] { P() }));
        var v = Assert.Single(bad);
        Assert.True(v.IsViolation);
        Assert.Equal(99, v.Measured!.Value, 6);
        Assert.Equal(new[] { "P", "CV", "EQ" }, v.ObjectIds);
    }

    [Fact]
    public void ObstacleOverlappingTheBody_IsAViolation()
    {
        // 障礙物底 1150 < 本體頂 1200 → 重疊（管線本身 z ≤ 1050，與障礙物仍有 100 間隙，不算管線干涉）
        var v = Assert.Single(Body(Scene(new[] { Box("EQ", 1500, -500, 1150, 2500, 500, 1600) }, pipes: new[] { P() })));
        Assert.True(v.IsViolation);
        Assert.Equal(0, v.Measured!.Value, 6);
        Assert.Contains("重疊", v.Message);
    }

    [Fact]
    public void OtherPipe_UsesPipeToPipeClearance()
    {
        // 管 Q 沿 Y、x = 2000：本體頂 1200 到 Q 中心線 z 的距離 − Q 半徑 50
        // z = 1350 → 150 − 50 = 100（剛好通過）；z = 1340 → 140 − 50 = 90（違規）
        PipeDef Q(double z) => Pipe("Q", 100, 0, new[] { V(2000, -1000, z), V(2000, 1000, z) });
        var ok = Body(Scene(pipes: new[] { P(), Q(1350) }));
        Assert.DoesNotContain(ok, r => r.IsViolation);
        var bad = Body(Scene(pipes: new[] { P(), Q(1340) })).Single(r => r.IsViolation);
        Assert.Equal(90, bad.Measured!.Value, 6);
        Assert.Equal(new[] { "P", "CV", "Q" }, bad.ObjectIds);
    }

    [Fact]
    public void ForbiddenZone_TouchingIsFine_OverlapIsNot()
    {
        var touch = Body(Scene(zones: new[] { Zone("MZ", ServiceZoneKind.Maintenance, 1900, -100, 1200, 2100, 100, 1500) }, pipes: new[] { P() }));
        Assert.DoesNotContain(touch, r => r.IsViolation);
        var overlap = Body(Scene(zones: new[] { Zone("MZ", ServiceZoneKind.Maintenance, 1900, -100, 1190, 2100, 100, 1500) }, pipes: new[] { P() }));
        Assert.Contains(overlap, r => r.IsViolation && r.ObjectIds.Contains("MZ"));

        // 策略改成懲罰：本體不檢查區域
        var rules = Example with { ServiceZonePolicy = new ServiceZonePolicyConfig(ZonePolicy.Penalize, ZonePolicy.Penalize) };
        var s = Scene(zones: new[] { Zone("MZ", ServiceZoneKind.Maintenance, 1900, -100, 1190, 2100, 100, 1500) }, pipes: new[] { P() });
        Assert.Empty(Of(Check(s, rules), RuleIds.ComponentBody));
    }

    [Fact]
    public void VerticalPipe_UsesMaxOfWidthAndHeight_OnBothHorizontalAxes()
    {
        // 垂直管：本體水平半寬 = max(250, 400) / 2 = 200 → 障礙物 x ≥ 300 時間隙 100（通過）、x ≥ 299 時 99（違規）
        // （若只用寬度 250，間隙會是 175，299 也會通過）
        PipeDef V1() => Pipe("PV", 100, 0, new[] { V(0, 0, 0), V(0, 0, 3000) }, Comp("CV", "controlValve", 0, 1500));
        Assert.DoesNotContain(Body(Scene(new[] { Box("EQ", 300, -500, 1000, 800, 500, 2000) }, pipes: new[] { V1() })), r => r.IsViolation);
        Assert.Contains(Body(Scene(new[] { Box("EQ", 299, -500, 1000, 800, 500, 2000) }, pipes: new[] { V1() })), r => r.IsViolation);
    }

    [Fact]
    public void BodyToBodyOnAnotherPipe_UsesPipeToPipeClearance_AndIsReportedOnce()
    {
        // 管 Q 與 P 平行（y = d），控制閥同在 x = 2000：本體 y 間隙 = (d − 125) − 125 = d − 250。
        // d = 350 → 100（剛好通過）；d = 349 → 99（違規）。管對管 249 − 100 = 149、P 本體到 Q 管 224 − 50 = 174，都不受影響。
        PipeDef Q(double d) => Pipe("Q", 100, 0, new[] { V(0, d, 1000), V(4000, d, 1000) }, Comp("CQ", "controlValve", 0, 2000));
        Assert.DoesNotContain(Body(Scene(pipes: new[] { P(), Q(350) })), r => r.IsViolation);
        var bad = Body(Scene(pipes: new[] { P(), Q(349) })).Where(r => r.IsViolation).ToList();
        var v = Assert.Single(bad);                                     // 只報一次（不會 CV 對 CQ、CQ 對 CV 各一筆）
        Assert.Equal(new[] { "P", "CV", "CQ" }, v.ObjectIds);
        Assert.Equal(99, v.Measured!.Value, 6);
    }

    [Fact]
    public void BodyInsideAnotherValvesHandwheelZone_IsAHandwheelClearanceViolation()
    {
        // P 上的手閥在 x = 2000 → 手輪 (2000, 0, 1250)，淨空圓柱半徑 300、z ∈ [1150, 1350]。
        // 管 Q 沿 Y、x = 2000，控制閥在 y = 0：本體高 400 → z ∈ [zq − 200, zq + 200]。
        // zq = 1550 → 本體底 1350 貼著淨空區頂（不算侵入）；zq = 1549 → 重疊 1 mm（侵入）。Q 管本身離淨空區 ≥ 199，不侵入。
        var p = Pipe("P", 100, 0, new[] { V(0, 0, 1000), V(4000, 0, 1000) }, Comp("HV", "handValve", 0, 2000));
        PipeDef Q(double z) => Pipe("Q", 100, 0, new[] { V(2000, -1000, z), V(2000, 1000, z) }, Comp("CQ", "controlValve", 0, 1000));
        var ok = Of(Check(Scene(pipes: new[] { p, Q(1550) })), RuleIds.HandwheelClearance);
        Assert.DoesNotContain(ok, r => r.IsViolation);
        var bad = Of(Check(Scene(pipes: new[] { p, Q(1549) })), RuleIds.HandwheelClearance).Single(r => r.IsViolation);
        Assert.Contains("CQ", bad.ObjectIds);
        Assert.Equal(1, bad.Measured!.Value, 6);                       // 侵入物件數
    }

    [Fact]
    public void ObliqueSegments_AndComponentsWithoutSize_AreNotChecked()
    {
        var oblique = Pipe("PO", 100, 0, new[] { V(0, 0, 1000), V(4000, 3000, 1000) }, Comp("CV", "controlValve", 0, 2500));
        Assert.Empty(Body(Scene(new[] { Box("EQ", 1800, 1300, 900, 2200, 1700, 1100) }, pipes: new[] { oblique })));
    }

    [Fact]
    public void BodyBox_HandComputed()
    {
        var size = new ComponentSize(500, 250, 400);
        Assert.Equal(new Aabb(V(1750, -125, 800), V(2250, 125, 1200)), ComponentGeometry.BodyBox(V(2000, 0, 1000), V(1, 0, 0), size));
        Assert.Equal(new Aabb(V(-125, 1750, 800), V(125, 2250, 1200)), ComponentGeometry.BodyBox(V(0, 2000, 1000), V(0, -3, 0), size));
        Assert.Equal(new Aabb(V(-200, -200, 1250), V(200, 200, 1750)), ComponentGeometry.BodyBox(V(0, 0, 1500), V(0, 0, 5), size));
        Assert.Null(ComponentGeometry.BodyBox(V(0, 0, 0), V(1, 1, 0), size));
        Assert.Null(ComponentGeometry.BodyBox(V(0, 0, 0), V(1, 0, 0), null));
    }
}
