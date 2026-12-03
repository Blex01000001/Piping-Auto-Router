using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;

namespace PipingRouter.Engine.Routing;

/// <summary>
/// 佈線時要遵守的規則值（來自規則設定，不是成本權重）。
/// 最小直管長度只約束「兩個彎頭之間」：起點接口段與抵達終點的最後一段不受限；以彎頭頂點中心到中心量測。
/// EnforceArrivalDirection = false 時不要求終點的抵達方向（任何方向抵達終點格都算到達），
/// 只用於失敗診斷（「放寬抵達方向後是否有解」），正式佈線一律為 true。
///
/// 元件序列（<see cref="LineRequest.ComponentSequence"/>）需要：
///  • ComponentTypes：規則設定的元件型錄（尺寸、直管段倍數、手輪）；
///  • Site：場景資訊（地面高度、障礙物、維修區）與淨距，判斷手輪高度／淨空區與元件本體。
/// 兩者由 <see cref="From(RuleConfig, SceneModel)"/> 提供；序列不為空卻缺少時，佈線器回報 InvalidInput。
/// RelaxComponentStraightRun／RelaxHandwheel／RelaxComponentBody 只用於失敗診斷
/// （直管段當 0、只保留元件本體長度／不檢查手輪的水平、高度與淨空／不檢查元件本體）。
/// </summary>
public sealed record RouteConstraints(double MinStraightBetweenBendsMm, bool EnforceArrivalDirection = true)
{
    public static RouteConstraints None { get; } = new(0);

    public IReadOnlyDictionary<string, ComponentTypeSpec>? ComponentTypes { get; init; }

    public ComponentSite? Site { get; init; }

    public bool RelaxComponentStraightRun { get; init; }

    public bool RelaxHandwheel { get; init; }

    public bool RelaxComponentBody { get; init; }

    /// <summary>只有最小直管（沒有元件型錄）：給沒有元件序列的管線，或只需要格子規則的情況。</summary>
    public static RouteConstraints From(RuleConfig rules) => new(rules.MinStraightBetweenBendsMm);

    /// <summary>完整約束：最小直管 + 元件型錄 + 手輪判斷所需的場景資訊。</summary>
    public static RouteConstraints From(RuleConfig rules, SceneModel scene) => From(rules) with
    {
        ComponentTypes = rules.ComponentTypes,
        Site = new ComponentSite(scene, rules),
    };

    /// <summary>
    /// 兩彎頭之間至少要走幾步。向上取整（保守）：N = max(1, ceil(最小直管 / 格子大小))，
    /// 因此實際長度 N × 格子 ≥ 最小直管，規則檢查器必然通過；代價是格子不整除時會稍微多繞。
    /// </summary>
    public int MinStraightCells(double cellSizeMm)
    {
        if (!(MinStraightBetweenBendsMm > 0)) return 1;
        double n = Math.Ceiling(MinStraightBetweenBendsMm / cellSizeMm - 1e-9);
        return n < 1 ? 1 : n > int.MaxValue ? int.MaxValue : (int)n;
    }
}

/// <summary>
/// 元件放置判斷需要的場景資訊：地面高度、障礙物、維修／操作區與淨距。判斷公式與規則檢查器相同
/// （<see cref="HandwheelGeometry"/>、<see cref="ComponentGeometry"/>）。
/// 預設只看障礙物與維修區；多條管線依序佈線時，Planner 以 <see cref="WithPipes"/> 帶入「前面已佈好的管線」，
/// 放置時也要求手輪淨空區不被它們（含它們的元件本體）侵入、本體與它們及它們的元件本體保持管間淨距、
/// 本體不侵入它們的手輪淨空區（與規則檢查器的 HandwheelClearance／ComponentBody 相同）。
/// </summary>
public sealed class ComponentSite
{
    private readonly SceneModel _scene;
    private readonly RuleConfig _rules;
    private readonly IReadOnlyList<PipeDef> _pipes;
    private readonly IReadOnlyList<PlacedShapes> _otherShapes;   // 已佈管線上的元件（本體與手輪淨空區）

    public ComponentSite(SceneModel scene, RuleConfig rules) : this(scene, rules, Array.Empty<PipeDef>())
    {
    }

    private ComponentSite(SceneModel scene, RuleConfig rules, IReadOnlyList<PipeDef> pipes)
    {
        _scene = scene;
        _rules = rules;
        _pipes = pipes;
        _otherShapes = pipes.SelectMany(p => ComponentGeometry.ShapesOf(p, rules)).ToList();
    }

    /// <summary>已佈好的其他管線（放置時要避開）。</summary>
    public IReadOnlyList<PipeDef> OtherPipes => _pipes;

    /// <summary>同一個場景與規則，另外要避開這些已佈好的管線。</summary>
    public ComponentSite WithPipes(IReadOnlyList<PipeDef> pipes) => new(_scene, _rules, pipes);

    public double EpsilonMm => _rules.EpsilonMm;

    public double FloorZ => _scene.FloorZ;

    /// <summary>
    /// 元件本體放在 center、沿座標軸 axis（0/1/2）時：不與障礙物重疊且淨距 ≥ 管到障礙物最小淨距，
    /// 也不與策略為禁止的維修／操作區重疊（與規則檢查器的 ComponentBody 相同）。
    /// </summary>
    public bool BodyAllows(Geometry.Vec3 center, int axis, ComponentSize size)
    {
        var half = ComponentGeometry.BodyExtent(axis, size) * 0.5;
        var body = new Geometry.Aabb(center - half, center + half);
        double eps = _rules.EpsilonMm, clr = _rules.Clearance.PipeToObstacleMinMm;
        foreach (var ob in _scene.Obstacles)
        {
            var (ov, dist) = ComponentGeometry.ToShape(body, ob.Shape, eps);
            if (ov || dist < clr - eps) return false;
        }
        foreach (var zone in _scene.ServiceZones)
        {
            var policy = zone.Kind == ServiceZoneKind.Maintenance ? _rules.ServiceZonePolicy.Maintenance : _rules.ServiceZonePolicy.Operation;
            if (policy == ZonePolicy.Forbid && Geometry.ShapeOverlap.Overlaps(body, zone.Box, eps)) return false;
        }
        // 已佈好的其他管線：間隙 = 中心線到本體距離 − 管半徑，要 ≥ 管間淨距
        double ppClr = _rules.Clearance.PipeToPipeMinMm;
        foreach (var p in _pipes)
            for (int i = 0; i + 1 < p.Points.Count; i++)
                if (Geometry.SegmentAabb.Distance(new Geometry.Segment(p.Points[i], p.Points[i + 1]), body) - p.CollisionRadiusMm < ppClr - eps)
                    return false;
        // 已佈管線上的元件：本體之間保持管間淨距；本體不可侵入它們的手輪淨空區（貼合可以）
        foreach (var o in _otherShapes)
        {
            if (o.Body is { } ob && (Geometry.ShapeOverlap.Overlaps(body, ob, eps) || Geometry.ShapeDistance.Between(body, ob) < ppClr - eps))
                return false;
            if (HandwheelGeometry.Overlaps(o.WheelBox, o.WheelCylinder, new BoxShape(body), eps)) return false;
        }
        return true;
    }

    /// <summary>元件中心放在 componentCenter（水平管）時，手輪高度與淨空區是否都合規。</summary>
    public bool Allows(Geometry.Vec3 componentCenter, HandwheelSpec hw)
    {
        var wheel = HandwheelGeometry.Center(componentCenter, hw);
        if (!HandwheelGeometry.HeightOk(wheel, hw, _scene.FloorZ, EpsilonMm)) return false;
        var (box, cyl) = HandwheelGeometry.Zone(wheel, hw.ClearanceZone);
        foreach (var ob in _scene.Obstacles)
            if (HandwheelGeometry.Overlaps(box, cyl, ob.Shape, EpsilonMm)) return false;
        // 已佈好的其他管線不可侵入淨空區：中心線到淨空區距離 < 管半徑 − eps 即為侵入（貼合可以）
        foreach (var p in _pipes)
            for (int i = 0; i + 1 < p.Points.Count; i++)
            {
                var seg = new Geometry.Segment(p.Points[i], p.Points[i + 1]);
                double dist = box is { } b ? Geometry.SegmentAabb.Distance(seg, b)
                            : cyl is { } c ? Geometry.SegmentCylinder.Distance(seg, c)
                            : double.MaxValue;
                if (dist < p.CollisionRadiusMm - EpsilonMm) return false;
            }
        // 已佈管線上的元件本體不可侵入這個手輪淨空區
        foreach (var o in _otherShapes)
            if (o.Body is { } ob && HandwheelGeometry.Overlaps(box, cyl, new BoxShape(ob), EpsilonMm)) return false;
        return true;
    }
}
