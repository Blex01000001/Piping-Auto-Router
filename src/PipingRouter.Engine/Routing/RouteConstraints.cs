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
///  • Handwheels：場景資訊（地面高度、障礙物），判斷手輪高度與淨空區。
/// 兩者由 <see cref="From(RuleConfig, SceneModel)"/> 提供；序列不為空卻缺少時，佈線器回報 InvalidInput。
/// RelaxComponentStraightRun／RelaxHandwheel 只用於失敗診斷（直管段當 0、只保留元件本體長度／不檢查手輪的水平、高度與淨空）。
/// </summary>
public sealed record RouteConstraints(double MinStraightBetweenBendsMm, bool EnforceArrivalDirection = true)
{
    public static RouteConstraints None { get; } = new(0);

    public IReadOnlyDictionary<string, ComponentTypeSpec>? ComponentTypes { get; init; }

    public HandwheelSite? Handwheels { get; init; }

    public bool RelaxComponentStraightRun { get; init; }

    public bool RelaxHandwheel { get; init; }

    /// <summary>只有最小直管（沒有元件型錄）：給沒有元件序列的管線，或只需要格子規則的情況。</summary>
    public static RouteConstraints From(RuleConfig rules) => new(rules.MinStraightBetweenBendsMm);

    /// <summary>完整約束：最小直管 + 元件型錄 + 手輪判斷所需的場景資訊。</summary>
    public static RouteConstraints From(RuleConfig rules, SceneModel scene) => From(rules) with
    {
        ComponentTypes = rules.ComponentTypes,
        Handwheels = new HandwheelSite(scene, rules.EpsilonMm),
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
/// 手輪放置判斷需要的場景資訊：地面高度與障礙物。判斷公式與規則檢查器相同（<see cref="HandwheelGeometry"/>）。
/// 只看障礙物；其他管線侵入淨空區由整體計畫的規則報告抓出（佈線器拿不到其他管線的折線）。
/// </summary>
public sealed class HandwheelSite
{
    private readonly SceneModel _scene;

    public HandwheelSite(SceneModel scene, double epsilonMm)
    {
        _scene = scene;
        EpsilonMm = epsilonMm;
    }

    public double EpsilonMm { get; }

    public double FloorZ => _scene.FloorZ;

    /// <summary>元件中心放在 componentCenter（水平管）時，手輪高度與淨空區是否都合規。</summary>
    public bool Allows(Geometry.Vec3 componentCenter, HandwheelSpec hw)
    {
        var wheel = HandwheelGeometry.Center(componentCenter, hw);
        if (!HandwheelGeometry.HeightOk(wheel, hw, _scene.FloorZ, EpsilonMm)) return false;
        var (box, cyl) = HandwheelGeometry.Zone(wheel, hw.ClearanceZone);
        foreach (var ob in _scene.Obstacles)
            if (HandwheelGeometry.Overlaps(box, cyl, ob.Shape, EpsilonMm)) return false;
        return true;
    }
}
