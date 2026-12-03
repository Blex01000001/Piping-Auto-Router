namespace PipingRouter.Dashboard.Services;

// 傳給 3D 檢視器（wwwroot/js/viewer.js）的資料。座標一律是場景的 mm、Z 向上，以 [x, y, z] 陣列表示。
// JS interop 以 camelCase 序列化，欄位名稱改了要同步改 viewer.js。
//
// 共通欄位：
//  • Groups：顯示開關的群組（見 ViewGroups）；任一群組被隱藏，物件就隱藏。
//  • Info：點選物件時顯示的文字（第一行是標題）；為 null 的物件不能點選。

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
    IReadOnlyList<ViewSnap> Snaps,
    IReadOnlyList<ViewMarker> Markers);

/// <summary>方塊（障礙物、維修／操作區、手輪淨空區）。Kind：障礙物種類（Equipment…）、區域種類（Maintenance／Operation）或 HandwheelZone。</summary>
public sealed record ViewBox(string Id, string Kind, double[] Min, double[] Max, string[] Groups, string[]? Info);

/// <summary>軸向圓柱（障礙物或手輪淨空區）：Base 為底面圓心，Axis 為 "X"／"Y"／"Z"。</summary>
public sealed record ViewCylinder(string Id, string Kind, double[] Base, double Radius, double Height, string Axis, string[] Groups, string[]? Info);

/// <summary>管線接口（原座標）。Role：start／end；Direction 為接口外向法線（單位向量）。</summary>
public sealed record ViewPort(string LineId, int LineIndex, string Role, double[] Position, double[] Direction, string[] Groups, string[]? Info);

/// <summary>
/// 一條管線的折線。Source：routed（佈線結果）／manual（場景的人工管線）。
/// ColorIndex：佈線結果用管線在場景 lines 的索引，人工管線用 pipes 的索引。
/// </summary>
public sealed record ViewPipe(string Id, string Source, int ColorIndex, double OuterRadius, double InsulatedRadius,
    double[][] Points, string[] Groups, string[]? Info);

/// <summary>
/// 管線上的元件：Center 為本體中心，Axis 為所在線段的方向；Size 為本體在世界座標 X/Y/Z 的尺寸
/// （<c>ComponentGeometry.BodyExtent</c>；型錄沒有尺寸或線段不是軸向時為 null，以 200 mm 方塊示意）；
/// Handwheel 為手輪中心（沒有手輪或非水平管時為 null）。手輪淨空區另外放在 ViewScene 的 Boxes／Cylinders（Kind = HandwheelZone）。
/// </summary>
public sealed record ViewComponent(string Id, string Type, string PipeId, double[] Center, double[] Axis, double[]? Size,
    double[]? Handwheel, string[] Groups, string[]? Info);

/// <summary>接口原座標與吸附後格子中心（折線端點）之間的偏移（RouteResult.Snap）。</summary>
public sealed record ViewSnap(string LineId, int LineIndex, string Role, double[] Port, double[] Cell, double OffsetMm,
    string[] Groups, string[]? Info);

/// <summary>規則違規的位置標記。Severity：error／warning。</summary>
public sealed record ViewMarker(int Index, string Severity, string Label, double[] Position, string[] Groups, string[]? Info);

/// <summary>顯示開關的群組名稱。</summary>
public static class ViewGroups
{
    public const string Obstacles = "layer:obstacles";
    public const string Zones = "layer:zones";
    public const string Markers = "layer:markers";
    public const string HandwheelZones = "layer:wheelzones";
    public const string Snaps = "layer:snaps";

    /// <summary>可整層開關的圖層與顯示名稱（頁面依這個順序列出）。</summary>
    public static readonly IReadOnlyList<(string Group, string Name)> Layers = new[]
    {
        (Obstacles, "障礙物"),
        (Zones, "維修／操作區"),
        (HandwheelZones, "手輪淨空區"),
        (Snaps, "接口吸附誤差"),
        (Markers, "違規標記"),
    };

    /// <summary>佈線需求（scene.lines）：接口、佈線結果、吸附誤差。</summary>
    public static string Line(string id) => "line:" + id;

    /// <summary>人工管線（scene.pipes）：管線、元件、手輪、淨空區。</summary>
    public static string Pipe(string id) => "pipe:" + id;
}
