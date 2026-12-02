using PipingRouter.Engine;
using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Routing;
using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;

namespace PipingRouter.Dashboard.Services;

/// <summary>把場景、佈線結果與規則報告轉成 3D 檢視器要的資料（只做轉換，不做任何判斷）。</summary>
public static class ViewBuilder
{
    /// <param name="lineResults">依場景 lines 對齊的佈線結果；失敗或沒有結果的為 null 或 NoPath。</param>
    /// <param name="markers">要在 3D 標示的規則檢查結果（通常是違規項目）；Index 對應頁面表格的列號。</param>
    public static ViewScene Build(
        SceneModel scene,
        RuleConfig? rules,
        IReadOnlyList<RouteResult?> lineResults,
        IReadOnlyList<RuleCheckResult> markers)
    {
        var boxes = new List<ViewBox>();
        var cylinders = new List<ViewCylinder>();
        foreach (var ob in scene.Obstacles)
        {
            switch (ob.Shape)
            {
                case BoxShape b:
                    boxes.Add(new ViewBox(ob.Id, ob.Kind.ToString(), A(b.Box.Min), A(b.Box.Max)));
                    break;
                case CylinderShape c:
                    cylinders.Add(new ViewCylinder(ob.Id, ob.Kind.ToString(), A(c.Cylinder.BaseCenter),
                        c.Cylinder.Radius, c.Cylinder.Height, c.Cylinder.Axis.ToString()));
                    break;
            }
        }

        var zones = scene.ServiceZones.Select(z => new ViewBox(z.Id, z.Kind.ToString(), A(z.Box.Min), A(z.Box.Max))).ToList();

        var ports = new List<ViewPort>();
        var pipes = new List<ViewPipe>();
        for (int i = 0; i < scene.Lines.Count; i++)
        {
            var line = scene.Lines[i];
            ports.Add(new ViewPort(line.Id, i, "start", A(line.Start.Position), A(line.Start.Direction.ToVector())));
            ports.Add(new ViewPort(line.Id, i, "end", A(line.End.Position), A(line.End.Direction.ToVector())));

            var result = i < lineResults.Count ? lineResults[i] : null;
            if (result is { Success: true } && result.Polyline.Count >= 2)
                pipes.Add(new ViewPipe(line.Id, "routed", i, line.OuterDiameterMm / 2, line.CollisionRadiusMm,
                    result.Polyline.Select(A).ToArray()));
        }

        var components = new List<ViewComponent>();
        for (int i = 0; i < scene.Pipes.Count; i++)
        {
            var pipe = scene.Pipes[i];
            if (pipe.Points.Count < 2) continue;
            pipes.Add(new ViewPipe(pipe.Id, "manual", i, pipe.OuterDiameterMm / 2, pipe.CollisionRadiusMm,
                pipe.Points.Select(A).ToArray()));
            foreach (var comp in pipe.Components)
                if (BuildComponent(pipe, comp, rules) is { } vc) components.Add(vc);
        }

        var viewMarkers = markers.Select((r, idx) => new ViewMarker(idx,
            r.Severity == Severity.Error ? "error" : "warning", r.RuleId, A(r.Location))).ToList();

        return new ViewScene(A(scene.Bounds.Min), A(scene.Bounds.Max), scene.FloorZ,
            boxes, cylinders, zones, ports, pipes, components, viewMarkers);
    }

    /// <summary>元件位置 = 第 SegmentIndex 段起點沿線段方向 DistanceFromStartMm；索引不合法時略過（場景讀入時已驗證過，這裡只是防禦）。</summary>
    private static ViewComponent? BuildComponent(PipeDef pipe, PlacedComponent comp, RuleConfig? rules)
    {
        int s = comp.SegmentIndex;
        if (s < 0 || s + 1 >= pipe.Points.Count) return null;
        var a = pipe.Points[s];
        var d = pipe.Points[s + 1] - a;
        double len = Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
        if (len <= 0) return null;
        var axis = new Vec3(d.X / len, d.Y / len, d.Z / len);
        var center = new Vec3(a.X + axis.X * comp.DistanceFromStartMm, a.Y + axis.Y * comp.DistanceFromStartMm,
            a.Z + axis.Z * comp.DistanceFromStartMm);

        ComponentTypeSpec? spec = null;
        rules?.ComponentTypes.TryGetValue(comp.Type, out spec);
        double[]? size = spec?.Size is { } sz ? new[] { sz.LengthMm, sz.WidthMm, sz.HeightMm } : null;
        // 手輪中心 = 元件中心 + 型錄的世界座標偏移（與規則檢查器相同；只有水平管才有意義，垂直管不畫）
        double[]? wheel = spec?.Handwheel is { } hw && Math.Abs(axis.Z) < 1e-9
            ? A(center + hw.CenterOffsetFromAxisMm)
            : null;
        return new ViewComponent(comp.Id, comp.Type, pipe.Id, A(center), A(axis), size, wheel);
    }

    private static double[] A(Vec3 v) => new[] { v.X, v.Y, v.Z };
}
