using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Rules;
using Xunit;
using static PipingRouter.Tests.Rules.RuleTestKit;

namespace PipingRouter.Tests.Rules;

/// <summary>
/// SelfCollision：同一條管線不相鄰的兩段管表面重疊（間隙 = 中心線距離 − 2 × 碰撞半徑 &lt; 0），或相鄰兩段往回折（夾角 &gt; 90 度）。
/// 同一條管線不要求淨距；貼合算通過。外徑 100、無保溫 → 碰撞半徑 50、2r = 100。
/// </summary>
public class SelfCollisionTests
{
    private static List<RuleCheckResult> Self(double od, double ins, params Vec3[] pts) =>
        Of(Check(Scene(pipes: new[] { Pipe("P", od, ins, pts) })), RuleIds.SelfCollision);

    [Fact]
    public void UTurn_LegsTouching_Passes_OneMmCloser_Fails()
    {
        // U 形：兩條腿相距 L = 中間段長度。L = 100 → 間隙 0（貼合，通過）；L = 99 → −1（碰撞）
        var ok = Assert.Single(Self(100, 0, V(0, 0, 0), V(1000, 0, 0), V(1000, 100, 0), V(0, 100, 0)));
        Assert.False(ok.IsViolation);
        Assert.Equal(0, ok.Measured!.Value, 6);

        var bad = Assert.Single(Self(100, 0, V(0, 0, 0), V(1000, 0, 0), V(1000, 99, 0), V(0, 99, 0)));
        Assert.True(bad.IsViolation);
        Assert.Equal(-1, bad.Measured!.Value, 6);
        Assert.Equal(new[] { "P" }, bad.ObjectIds);
    }

    [Fact]
    public void Insulation_CountsInTheRadius()
    {
        // 外徑 100 + 保溫 25 → 碰撞半徑 75、2r = 150：L = 150 通過、149 碰撞
        Assert.DoesNotContain(Self(100, 25, V(0, 0, 0), V(1000, 0, 0), V(1000, 150, 0), V(0, 150, 0)), r => r.IsViolation);
        Assert.Contains(Self(100, 25, V(0, 0, 0), V(1000, 0, 0), V(1000, 149, 0), V(0, 149, 0)), r => r.IsViolation);
    }

    [Fact]
    public void ZBend_WithAMiddleShorterThanTheDiameter_Collides()
    {
        // Z 字中間段 50 < 外徑 100：兩條腿的端點相距 50 → 間隙 −50；階梯中間段 100 → 貼合，通過
        Assert.Equal(-50, Self(100, 0, V(0, 0, 0), V(500, 0, 0), V(500, 50, 0), V(1000, 50, 0)).Single(r => r.IsViolation).Measured!.Value, 6);
        Assert.DoesNotContain(Self(100, 0, V(0, 0, 0), V(500, 0, 0), V(500, 100, 0), V(600, 100, 0), V(600, 200, 0), V(1100, 200, 0)), r => r.IsViolation);
    }

    [Fact]
    public void FarApartSegmentsCrossing_Collide()
    {
        // 第 3 段（x = 500，y 從 500 到 −500）穿過第 0 段（y = 0）→ 中心線距離 0 → 間隙 −100
        var v = Self(100, 0, V(0, 0, 0), V(1000, 0, 0), V(1000, 500, 0), V(500, 500, 0), V(500, -500, 0)).Single(r => r.IsViolation);
        Assert.Equal(-100, v.Measured!.Value, 6);
        Assert.Equal(new Vec3(500, 0, 0), v.Location);
        Assert.Contains("第 0 段與第 3 段", v.Message);
    }

    [Fact]
    public void FoldBack_IsACollision_MeasuredAsTheAngle()
    {
        // 相鄰兩段往回折 180 度：量測值 180 度、限值 ≤ 90 度
        var v = Assert.Single(Self(100, 0, V(0, 0, 0), V(1000, 0, 0), V(200, 0, 0)));
        Assert.True(v.IsViolation);
        Assert.Equal(180, v.Measured!.Value, 6);
        Assert.Equal(90, v.Limit!.Max);
        Assert.Equal("度", v.Unit);
        Assert.Equal(new Vec3(1000, 0, 0), v.Location);
        // 90 度彎頭不算
        Assert.Empty(Self(100, 0, V(0, 0, 0), V(1000, 0, 0), V(1000, 500, 0)));
    }

    [Fact]
    public void PipesWithoutNonAdjacentSegments_HaveNoRecord()
    {
        Assert.Empty(Self(100, 0, V(0, 0, 0), V(1000, 0, 0)));
        Assert.Empty(Self(100, 0, V(0, 0, 0), V(1000, 0, 0), V(1000, 500, 0)));
    }
}
