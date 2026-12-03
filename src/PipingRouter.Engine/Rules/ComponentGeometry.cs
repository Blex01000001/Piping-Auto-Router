using PipingRouter.Engine.Geometry;

namespace PipingRouter.Engine.Rules;

/// <summary>
/// 元件本體的形狀：以元件中心為中心的軸對齊方塊（規則檢查器、佈線器、Dashboard 共用）。
///  • 水平管（沿 X 或 Y）：長度沿管線、寬度沿另一個水平軸、高度沿 Z。
///  • 垂直管（沿 Z）：長度沿 Z，兩個水平方向都用 max(寬, 高)（保守，因為沒有定義本體朝向）。
///  • 型錄沒有尺寸、或線段不是軸向（人工管線可能是斜的）時沒有本體（回傳 null，不檢查）。
/// </summary>
public static class ComponentGeometry
{
    public static Aabb? BodyBox(Vec3 center, Vec3 direction, ComponentSize? size)
    {
        if (size == null) return null;
        int axis = AxialIndex(direction);
        if (axis < 0) return null;
        var ext = BodyExtent(axis, size);
        var half = ext * 0.5;
        return new Aabb(center - half, center + half);
    }

    /// <summary>本體在世界座標三個軸向的尺寸（axis = 0/1/2 為線段沿 X/Y/Z）。</summary>
    public static Vec3 BodyExtent(int axis, ComponentSize size) => axis switch
    {
        0 => new Vec3(size.LengthMm, size.WidthMm, size.HeightMm),
        1 => new Vec3(size.WidthMm, size.LengthMm, size.HeightMm),
        _ => new Vec3(Math.Max(size.WidthMm, size.HeightMm), Math.Max(size.WidthMm, size.HeightMm), size.LengthMm),
    };

    /// <summary>方向是否沿某個座標軸：是則回傳 0/1/2，否則 -1。</summary>
    public static int AxialIndex(Vec3 d)
    {
        double len = d.Length;
        if (len <= 0) return -1;
        double ax = Math.Abs(d.X) / len, ay = Math.Abs(d.Y) / len, az = Math.Abs(d.Z) / len;
        const double tol = 1e-9;
        if (ay < tol && az < tol) return 0;
        if (ax < tol && az < tol) return 1;
        if (ax < tol && ay < tol) return 2;
        return -1;
    }

    /// <summary>本體方塊到障礙物：(是否重疊（各內縮 eps）, 距離（重疊或接觸為 0）)。</summary>
    public static (bool Overlaps, double Distance) ToShape(Aabb body, Scene.Shape shape, double eps) => shape switch
    {
        Scene.BoxShape b => (ShapeOverlap.Overlaps(body, b.Box, eps), ShapeDistance.Between(body, b.Box)),
        Scene.CylinderShape c => (ShapeOverlap.Overlaps(body, c.Cylinder, eps), ShapeDistance.Between(body, c.Cylinder)),
        _ => (false, double.MaxValue),
    };

    /// <summary>
    /// 一條管線上每個元件的實體範圍：本體方塊（沒有尺寸或線段不是軸向時為 null）與手輪淨空區
    /// （只有水平段上的手輪元件；方塊或圓柱其一）。位置 = 第 SegmentIndex 段起點沿線段 DistanceFromStartMm，
    /// 與規則檢查器相同；型錄沒有的類型或位置無效的元件略過。順序與 pipe.Components 相同。
    /// </summary>
    public static IEnumerable<PlacedShapes> ShapesOf(Scene.PipeDef pipe, RuleConfig rules)
    {
        foreach (var c in pipe.Components)
        {
            int s = c.SegmentIndex;
            if (s < 0 || s + 1 >= pipe.Points.Count) continue;
            if (!rules.ComponentTypes.TryGetValue(c.Type, out var spec)) continue;
            var a = pipe.Points[s];
            var d = pipe.Points[s + 1] - a;
            double len = d.Length;
            if (len <= 0) continue;
            var center = a + d * (c.DistanceFromStartMm / len);
            var body = BodyBox(center, d, spec.Size);
            Aabb? wheelBox = null;
            AxisCylinder? wheelCyl = null;
            if (spec.Handwheel is { } hw && Math.Abs(d.Z) <= 1e-9 * len)
                (wheelBox, wheelCyl) = HandwheelGeometry.Zone(HandwheelGeometry.Center(center, hw), hw.ClearanceZone);
            yield return new PlacedShapes(c, center, body, wheelBox, wheelCyl);
        }
    }
}

/// <summary>一個已放置元件的實體範圍（見 <see cref="ComponentGeometry.ShapesOf"/>）。</summary>
public sealed record PlacedShapes(Scene.PlacedComponent Component, Vec3 Center, Aabb? Body, Aabb? WheelBox, AxisCylinder? WheelCylinder);
