using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Scene;

namespace PipingRouter.Engine.Rules;

/// <summary>
/// 手輪的位置與淨空區：規則檢查器（<see cref="RuleChecker"/>）、佈線器的放置判斷與 Dashboard 共用同一份定義，
/// 確保「佈線時判斷可放」與「事後規則檢查通過」一致。
///  • 手輪中心 = 元件中心 + 型錄的世界座標偏移（只支援水平管）。
///  • 圓柱淨空區沿 Z 軸、以手輪中心為高度中點；方塊淨空區以手輪中心為中心。
///  • 與障礙物的重疊用 <see cref="ShapeOverlap"/>（各內縮 eps 後閉集合相交，貼合不算重疊）。
/// </summary>
public static class HandwheelGeometry
{
    public static Vec3 Center(Vec3 componentCenter, HandwheelSpec hw) => componentCenter + hw.CenterOffsetFromAxisMm;

    /// <summary>手輪中心離地高度是否在型錄範圍內（剛好等於邊界算通過）。</summary>
    public static bool HeightOk(Vec3 wheelCenter, HandwheelSpec hw, double floorZ, double eps)
    {
        double h = wheelCenter.Z - floorZ;
        return h >= hw.HeightAboveFloorMm.Min - eps && h <= hw.HeightAboveFloorMm.Max + eps;
    }

    /// <summary>淨空區的形狀：方塊或圓柱（兩者恰有一個不為 null；型錄沒有淨空區時兩者皆為 null）。</summary>
    public static (Aabb? Box, AxisCylinder? Cylinder) Zone(Vec3 wheelCenter, ClearanceZoneSpec? spec) => spec switch
    {
        CylinderClearanceZone cz => (null, new AxisCylinder(
            wheelCenter.With(Axis.Z, wheelCenter.Z - cz.HeightMm / 2), cz.RadiusMm, cz.HeightMm, Axis.Z)),
        BoxClearanceZone bz => (new Aabb(wheelCenter - bz.SizeMm * 0.5, wheelCenter + bz.SizeMm * 0.5), null),
        _ => (null, null),
    };

    public static bool Overlaps(Aabb? zoneBox, AxisCylinder? zoneCyl, Shape shape, double eps) => (zoneBox, zoneCyl, shape) switch
    {
        ({ } zb, _, BoxShape b) => ShapeOverlap.Overlaps(zb, b.Box, eps),
        ({ } zb, _, CylinderShape c) => ShapeOverlap.Overlaps(zb, c.Cylinder, eps),
        (_, { } zc, BoxShape b) => ShapeOverlap.Overlaps(zc, b.Box, eps),
        (_, { } zc, CylinderShape c) => ShapeOverlap.Overlaps(zc, c.Cylinder, eps),
        _ => false,
    };
}
