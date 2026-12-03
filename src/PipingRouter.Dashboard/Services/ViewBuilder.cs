using System.Globalization;
using PipingRouter.Engine;
using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Routing;
using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;

namespace PipingRouter.Dashboard.Services;

/// <summary>
/// 把場景、佈線結果與規則報告轉成 3D 檢視器要的資料，並組出點選時顯示的文字。
/// 只做轉換與格式化，不做任何判斷（數值都來自場景、設定或 Engine 的結果）。
/// </summary>
public static class ViewBuilder
{
    /// <param name="lineResults">依場景 lines 對齊的佈線結果；失敗或沒有結果的為 null 或 NoPath。</param>
    /// <param name="markers">要在 3D 標示的規則檢查結果（通常是違規項目）。</param>
    /// <param name="routing">佈線設定（用來顯示佈線結果元件的放置偏好與來源；null 時不顯示）。</param>
    public static ViewScene Build(
        SceneModel scene,
        RuleConfig? rules,
        IReadOnlyList<RouteResult?> lineResults,
        IReadOnlyList<RuleCheckResult> markers,
        RoutingConfig? routing = null)
    {
        var boxes = new List<ViewBox>();
        var cylinders = new List<ViewCylinder>();
        string[] obstacleGroups = { ViewGroups.Obstacles };
        foreach (var ob in scene.Obstacles)
        {
            switch (ob.Shape)
            {
                case BoxShape b:
                    boxes.Add(new ViewBox(ob.Id, ob.Kind.ToString(), A(b.Box.Min), A(b.Box.Max), obstacleGroups,
                        new[] { $"障礙物 {ob.Id}", $"種類：{ob.Kind}" }.Concat(BoxInfo(b.Box)).ToArray()));
                    break;
                case CylinderShape c:
                    cylinders.Add(new ViewCylinder(ob.Id, ob.Kind.ToString(), A(c.Cylinder.BaseCenter),
                        c.Cylinder.Radius, c.Cylinder.Height, c.Cylinder.Axis.ToString(), obstacleGroups,
                        new[] { $"障礙物 {ob.Id}", $"種類：{ob.Kind}" }.Concat(CylinderInfo(c.Cylinder)).ToArray()));
                    break;
            }
        }

        string[] zoneGroups = { ViewGroups.Zones };
        var zones = scene.ServiceZones.Select(z => new ViewBox(z.Id, z.Kind.ToString(), A(z.Box.Min), A(z.Box.Max), zoneGroups,
            new[] { $"{(z.Kind == ServiceZoneKind.Maintenance ? "維修區" : "操作區")} {z.Id}" }.Concat(BoxInfo(z.Box)).ToArray())).ToList();

        var components = new List<ViewComponent>();
        var ports = new List<ViewPort>();
        var pipes = new List<ViewPipe>();
        var snaps = new List<ViewSnap>();
        for (int i = 0; i < scene.Lines.Count; i++)
        {
            var line = scene.Lines[i];
            string[] lineGroups = { ViewGroups.Line(line.Id) };
            string size = $"外徑 {N(line.OuterDiameterMm)} mm、保溫 {N(line.InsulationThicknessMm)} mm（碰撞半徑 {N(line.CollisionRadiusMm)} mm）";
            ports.Add(new ViewPort(line.Id, i, "start", A(line.Start.Position), A(line.Start.Direction.ToVector()), lineGroups,
                new[] { $"管線 {line.Id} 起點接口", $"座標：{P(line.Start.Position)}", $"接口方向：{line.Start.Direction.ToText()}", size }));
            ports.Add(new ViewPort(line.Id, i, "end", A(line.End.Position), A(line.End.Direction.ToVector()), lineGroups,
                new[] { $"管線 {line.Id} 終點接口", $"座標：{P(line.End.Position)}", $"接口方向：{line.End.Direction.ToText()}", size }));

            var result = i < lineResults.Count ? lineResults[i] : null;
            if (result is not { Success: true } || result.Polyline.Count < 2) continue;

            var info = new List<string> { $"管線 {line.Id}（佈線結果）", size };
            if (result.Metrics is { } m)
            {
                info.Add($"長度 {N(m.LengthMm)} mm、彎頭 {m.BendCount} 個");
                info.Add($"成本 {N((double)m.Cost.Total / CostUnits.Scale)}（長度 {N((double)m.Cost.Length / CostUnits.Scale)}、彎頭 {N((double)m.Cost.Bend / CostUnits.Scale)}、區域 {N((double)m.Cost.Zone / CostUnits.Scale)}、放置偏好 {N((double)m.Cost.Placement / CostUnits.Scale)}）");
            }
            info.Add($"折線 {result.Polyline.Count} 點、格子 {N(result.Search.VoxelSizeMm)} mm、種子 {result.Search.Seed}");
            if (result.Components.Count > 0)
                info.Add($"元件 {result.Components.Count} 個：{string.Join(" → ", result.Components.Select(c => c.Type))}");
            foreach (var w in result.Warnings) info.Add($"⚠ {w.Code}：{w.Message}");
            pipes.Add(new ViewPipe(line.Id, "routed", i, line.OuterDiameterMm / 2, line.CollisionRadiusMm,
                result.Polyline.Select(A).ToArray(), lineGroups, info.ToArray()));

            // 佈線放置的元件：與人工管線的元件用同一套顯示（屬於這條佈線需求的群組）
            var routedPipe = new PipeDef(line.Id, null, line.OuterDiameterMm, line.InsulationThicknessMm, result.Polyline, result.Components);
            for (int k = 0; k < result.Components.Count; k++)
            {
                string? prefInfo = routing != null && k < line.ComponentSequence.Count
                    ? PreferenceText(PlacementPreferences.Resolve(line, k, routing))
                    : null;
                AddComponent(routedPipe, result.Components[k], rules, lineGroups, components, boxes, cylinders, prefInfo);
            }

            // 折線端點就是吸附後的格子中心（約定：折線一律取格子中心）
            if (result.Snap is { } snap)
            {
                string[] snapGroups = { ViewGroups.Line(line.Id), ViewGroups.Snaps };
                snaps.Add(Snap(line.Id, i, "start", "起點", snap.StartPort, result.Polyline[0], snap.StartCell, snap.StartOffsetMm, snapGroups));
                snaps.Add(Snap(line.Id, i, "end", "終點", snap.EndPort, result.Polyline[^1], snap.EndCell, snap.EndOffsetMm, snapGroups));
            }
        }

        for (int i = 0; i < scene.Pipes.Count; i++)
        {
            var pipe = scene.Pipes[i];
            if (pipe.Points.Count < 2) continue;
            string[] pipeGroups = { ViewGroups.Pipe(pipe.Id) };
            pipes.Add(new ViewPipe(pipe.Id, "manual", i, pipe.OuterDiameterMm / 2, pipe.CollisionRadiusMm,
                pipe.Points.Select(A).ToArray(), pipeGroups, new[]
                {
                    $"人工管線 {pipe.Id}" + (pipe.LineId != null ? $"（管線 {pipe.LineId}）" : ""),
                    $"外徑 {N(pipe.OuterDiameterMm)} mm、保溫 {N(pipe.InsulationThicknessMm)} mm（碰撞半徑 {N(pipe.CollisionRadiusMm)} mm）",
                    $"折線 {pipe.Points.Count} 點、元件 {pipe.Components.Count} 個",
                    $"起點 {P(pipe.Points[0])}",
                    $"終點 {P(pipe.Points[^1])}",
                }));
            foreach (var comp in pipe.Components)
                AddComponent(pipe, comp, rules, pipeGroups, components, boxes, cylinders);
        }

        string[] markerGroups = { ViewGroups.Markers };
        var viewMarkers = markers.Select((r, idx) => new ViewMarker(idx,
            r.Severity == Severity.Error ? "error" : "warning", r.RuleId, A(r.Location), markerGroups,
            new[]
            {
                $"{(r.Severity == Severity.Error ? "error" : "warning")}：{r.RuleId}",
                $"物件：{string.Join(", ", r.ObjectIds)}",
                r.Measured is { } mv ? $"量測：{N(mv)} {r.Unit}" : "量測：—",
                $"位置：{P(r.Location)}",
                r.Message,
            })).ToList();

        return new ViewScene(A(scene.Bounds.Min), A(scene.Bounds.Max), scene.FloorZ,
            boxes, cylinders, zones, ports, pipes, components, snaps, viewMarkers);
    }

    private static ViewSnap Snap(string lineId, int index, string role, string roleName, Vec3 port, Vec3 cellCenter,
        CellIndex cell, double offset, string[] groups) =>
        new(lineId, index, role, A(port), A(cellCenter), offset, groups, new[]
        {
            $"管線 {lineId} {roleName}吸附",
            $"接口原座標：{P(port)}",
            $"格子 {cell} 中心：{P(cellCenter)}",
            $"吸附誤差：{N(offset)} mm",
        });

    /// <summary>
    /// 元件位置 = 第 SegmentIndex 段起點沿線段方向 DistanceFromStartMm；索引不合法時略過（場景讀入時已驗證過，這裡只是防禦）。
    /// 手輪中心與淨空區一律經 HandwheelGeometry（與規則檢查器、佈線器同一份定義）。
    /// </summary>
    private static string PreferenceText(ResolvedPreference p) => p.Prefer switch
    {
        PlacementPreference.NearStart => $"放置偏好：靠近起點（{SourceText(p.Source)}，{N(p.WeightPerMm)}／mm）",
        PlacementPreference.NearEnd => $"放置偏好：靠近終點（{SourceText(p.Source)}，{N(p.WeightPerMm)}／mm）",
        _ => "放置偏好：無",
    };

    private static string SourceText(string source) => source == "scene" ? "場景逐項指定" : "設定預設";

    private static void AddComponent(PipeDef pipe, PlacedComponent comp, RuleConfig? rules, string[] groups,
        List<ViewComponent> components, List<ViewBox> boxes, List<ViewCylinder> cylinders, string? extraInfo = null)
    {
        int s = comp.SegmentIndex;
        if (s < 0 || s + 1 >= pipe.Points.Count) return;
        var a = pipe.Points[s];
        var d = pipe.Points[s + 1] - a;
        double len = Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
        if (len <= 0) return;
        var axis = new Vec3(d.X / len, d.Y / len, d.Z / len);
        var center = a + axis * comp.DistanceFromStartMm;

        ComponentTypeSpec? spec = null;
        rules?.ComponentTypes.TryGetValue(comp.Type, out spec);
        var info = new List<string>
        {
            $"元件 {comp.Id}（{comp.Type}）",
            $"所在管線 {pipe.Id}，第 {s} 段，離段起點 {N(comp.DistanceFromStartMm)} mm",
            $"中心：{P(center)}",
            spec?.Size is { } sz ? $"尺寸 長 {N(sz.LengthMm)} × 寬 {N(sz.WidthMm)} × 高 {N(sz.HeightMm)} mm" : "型錄沒有尺寸（以 200 mm 方塊示意）",
        };
        if (spec == null) info.Add("規則設定的元件型錄沒有這個種類");
        if (extraInfo != null) info.Add(extraInfo);

        double[]? wheel = null;
        bool horizontal = Math.Abs(axis.Z) < 1e-9;
        if (spec?.Handwheel is { } hw)
        {
            if (!horizontal)
            {
                info.Add("非水平管段：手輪不支援，未畫出");
            }
            else
            {
                var wc = HandwheelGeometry.Center(center, hw);
                wheel = A(wc);
                info.Add($"手輪中心：{P(wc)}");
                string[] zoneGroups = groups.Append(ViewGroups.HandwheelZones).ToArray();
                string title = $"手輪淨空區：元件 {comp.Id}（管線 {pipe.Id}）";
                var (zoneBox, zoneCyl) = HandwheelGeometry.Zone(wc, hw.ClearanceZone);
                if (zoneCyl is { } cyl)
                    cylinders.Add(new ViewCylinder(comp.Id + ":zone", "HandwheelZone", A(cyl.BaseCenter), cyl.Radius, cyl.Height,
                        cyl.Axis.ToString(), zoneGroups, new[] { title }.Concat(CylinderInfo(cyl)).ToArray()));
                if (zoneBox is { } box)
                    boxes.Add(new ViewBox(comp.Id + ":zone", "HandwheelZone", A(box.Min), A(box.Max), zoneGroups,
                        new[] { title }.Concat(BoxInfo(box)).ToArray()));
            }
        }

        int axisIndex = ComponentGeometry.AxialIndex(axis);
        components.Add(new ViewComponent(comp.Id, comp.Type, pipe.Id, A(center), A(axis),
            spec?.Size is { } size && axisIndex >= 0 ? A(ComponentGeometry.BodyExtent(axisIndex, size)) : null,
            wheel, groups, info.ToArray()));
    }

    private static IEnumerable<string> BoxInfo(Aabb b)
    {
        var s = b.Size;
        yield return $"方塊 {N(s.X)} × {N(s.Y)} × {N(s.Z)} mm";
        yield return $"min {P(b.Min)}";
        yield return $"max {P(b.Max)}";
    }

    private static IEnumerable<string> CylinderInfo(AxisCylinder c)
    {
        yield return $"圓柱（沿 {c.Axis} 軸）半徑 {N(c.Radius)} mm、高 {N(c.Height)} mm";
        yield return $"底面圓心 {P(c.BaseCenter)}";
    }

    private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static string P(Vec3 v) => $"({N(v.X)}, {N(v.Y)}, {N(v.Z)})";

    private static double[] A(Vec3 v) => new[] { v.X, v.Y, v.Z };
}
