namespace PipingRouter.Dashboard.Services;

// 傳給 3D 檢視器（wwwroot/js/viewer.js）的資料。座標一律是場景的 mm、Z 向上，以 [x, y, z] 陣列表示。
// JS interop 以 camelCase 序列化，欄位名稱改了要同步改 viewer.js。

public sealed record ViewScene(
    double[] BoundsMin,
    double[] BoundsMax,
    double FloorZ,
    IReadOnlyList<ViewBox> Boxes,
    IReadOnlyList<ViewCylinder> Cylinders,
    IReadOnlyList<ViewBox> Zones,
    IReadOnlyList<ViewPort> Ports,
    IReadOnlyList<ViewPipe> Pipes,
    IReadOnlyList<ViewComponent> Components,
    IReadOnlyList<ViewMarker> Markers);

/// <summary>方塊障礙物或維修／操作區。Kind：障礙物種類（Equipment…）或區域種類（Maintenance／Operation）。</summary>
public sealed record ViewBox(string Id, string Kind, double[] Min, double[] Max);

/// <summary>軸向圓柱：Base 為底面圓心，Axis 為 "X"／"Y"／"Z"。</summary>
public sealed record ViewCylinder(string Id, string Kind, double[] Base, double Radius, double Height, string Axis);

/// <summary>管線接口。Role：start／end；Direction 為接口外向法線（單位向量）。</summary>
public sealed record ViewPort(string LineId, int LineIndex, string Role, double[] Position, double[] Direction);

/// <summary>
/// 一條管線的折線。Source：routed（佈線結果）／manual（場景的人工管線）。
/// ColorIndex：佈線結果用管線在場景 lines 的索引，人工管線用 pipes 的索引。
/// </summary>
public sealed record ViewPipe(string Id, string Source, int ColorIndex, double OuterRadius, double InsulatedRadius, double[][] Points);

/// <summary>管線上的元件：Center 為本體中心，Axis 為所在線段的方向；Size 為 [長, 寬, 高]（型錄沒有尺寸時為 null）；Handwheel 為手輪中心（沒有手輪時為 null）。</summary>
public sealed record ViewComponent(string Id, string Type, string PipeId, double[] Center, double[] Axis, double[]? Size, double[]? Handwheel);

/// <summary>規則違規的位置標記。Severity：error／warning。</summary>
public sealed record ViewMarker(int Index, string Severity, string Label, double[] Position);
