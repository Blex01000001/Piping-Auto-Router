using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;

namespace PipingRouter.Engine.Routing;

/// <summary>
/// 一條管線的元件序列換算成搜尋用的格數需求。元件中心放在格子中心、且在直管段內部（前後同方向）。
/// 「事件」= 起點、彎頭、元件中心、終點；相鄰兩個事件之間的直管距離（中心到中心）至少要：
///  • 起點／彎頭 → 元件 k：h(k) + 上游(k)
///  • 元件 k−1 → 元件 k：h(k−1) + h(k) + max(下游(k−1), 上游(k))
///  • 元件 k → 終點：h(k) + 下游(k)
///  • 元件 k → 彎頭：max(h(k) + 下游(k), 兩彎頭間最小直管)（保守：元件夾在兩彎頭之間時，不把彎頭到元件的那段算進最小直管）
/// h = 本體長度 / 2（型錄沒有尺寸時為 0），上／下游 = 直管段倍數 × 外徑。換成格數一律向上取整且至少 1 格
/// （元件不能放在起點格、終點格或彎頭頂點），所以規則檢查器的直管段規則必然通過。
/// </summary>
internal sealed class ComponentPlan
{
    public int Count { get; }
    public string[] Types { get; }
    public int[] FromStartOrBend { get; }
    public int[] FromPrevious { get; }
    public int[] ToEnd { get; }
    public int[] ToBend { get; }

    /// <summary>需要判斷手輪的元件（放寬手輪條件時全部為 null）。</summary>
    public HandwheelSpec?[] Handwheel { get; }

    /// <summary>需要判斷本體的元件尺寸（型錄沒有尺寸或放寬本體條件時為 null）。</summary>
    public ComponentSize?[] Body { get; }

    /// <summary>所有需求的最大格數（狀態裡直管格數的上限要涵蓋它）。</summary>
    public int MaxNeed { get; }

    private ComponentPlan(string[] types, int[] fromStartOrBend, int[] fromPrevious, int[] toEnd, int[] toBend,
        HandwheelSpec?[] handwheel, ComponentSize?[] body)
    {
        Body = body;
        Count = types.Length;
        Types = types;
        FromStartOrBend = fromStartOrBend;
        FromPrevious = fromPrevious;
        ToEnd = toEnd;
        ToBend = toBend;
        Handwheel = handwheel;
        MaxNeed = new[] { fromStartOrBend, fromPrevious, toEnd, toBend }.SelectMany(a => a).DefaultIfEmpty(1).Max();
    }

    /// <summary>沒有元件序列時回傳 null 且 error 為 null；型錄或場景資訊不足時回傳 null 並附錯誤訊息。</summary>
    public static ComponentPlan? Build(LineRequest line, RouteConstraints c, double cellSize, int minStraightCells, out string? error)
    {
        error = null;
        int k = line.ComponentSequence.Count;
        if (k == 0) return null;
        if (c.ComponentTypes == null)
        {
            error = "管線有元件序列，但佈線約束沒有元件型錄（請用 RouteConstraints.From(rules, scene)）。";
            return null;
        }

        var types = line.ComponentSequence.ToArray();
        var half = new double[k];
        var up = new double[k];
        var down = new double[k];
        var hw = new HandwheelSpec?[k];
        var body = new ComponentSize?[k];
        double d = line.OuterDiameterMm;
        for (int i = 0; i < k; i++)
        {
            if (!c.ComponentTypes.TryGetValue(types[i], out var spec))
            {
                error = $"componentSequence[{i}] 的元件類型 \"{types[i]}\" 不在規則設定的元件型錄中。";
                return null;
            }
            half[i] = (spec.Size?.LengthMm ?? 0) / 2;
            if (!c.RelaxComponentBody && spec.Size is { } size)
            {
                if (c.Site == null)
                {
                    error = $"元件類型 \"{types[i]}\" 有本體尺寸，但佈線約束沒有場景資訊（請用 RouteConstraints.From(rules, scene)）。";
                    return null;
                }
                body[i] = size;
            }
            if (!c.RelaxComponentStraightRun && spec.StraightRun is { } run)
            {
                up[i] = run.UpstreamDiameters * d;
                down[i] = run.DownstreamDiameters * d;
            }
            if (!c.RelaxHandwheel && spec.Handwheel is { } h)
            {
                if (c.Site == null)
                {
                    error = $"元件類型 \"{types[i]}\" 有手輪，但佈線約束沒有場景資訊（請用 RouteConstraints.From(rules, scene)）。";
                    return null;
                }
                hw[i] = h;
            }
        }

        int Cells(double mm) => Math.Max(1, (int)Math.Ceiling(mm / cellSize - 1e-9));
        var fromStartOrBend = new int[k];
        var fromPrevious = new int[k];
        var toEnd = new int[k];
        var toBend = new int[k];
        for (int i = 0; i < k; i++)
        {
            fromStartOrBend[i] = Cells(half[i] + up[i]);
            fromPrevious[i] = i == 0 ? 0 : Cells(half[i - 1] + half[i] + Math.Max(down[i - 1], up[i]));
            toEnd[i] = Cells(half[i] + down[i]);
            toBend[i] = Math.Max(Cells(half[i] + down[i]), minStraightCells);
        }
        return new ComponentPlan(types, fromStartOrBend, fromPrevious, toEnd, toBend, hw, body);
    }

    public bool AnyStraightRunRequirement(IReadOnlyDictionary<string, ComponentTypeSpec> types) =>
        Types.Any(t => types.TryGetValue(t, out var s) && s.StraightRun is { } r && (r.UpstreamDiameters > 0 || r.DownstreamDiameters > 0));

    public bool AnyBody(IReadOnlyDictionary<string, ComponentTypeSpec> types) =>
        Types.Any(t => types.TryGetValue(t, out var s) && s.Size != null);

    public bool AnyHandwheel(IReadOnlyDictionary<string, ComponentTypeSpec> types) =>
        Types.Any(t => types.TryGetValue(t, out var s) && s.Handwheel != null);
}
