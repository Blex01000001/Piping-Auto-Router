namespace PipingRouter.Engine.Routing;

/// <summary>可用的方向集合。Axis6 = ±X/±Y/±Z；45 度（Axis6Diag45）預留，尚未實作。</summary>
public enum DirectionSetKind
{
    Axis6,
}

/// <summary>成本權重。ZonePenaltyPerCell 只在區域策略為 Penalize 時使用。</summary>
public sealed record RoutingWeights(double Length, double Bend, double ZonePenaltyPerCell);

public sealed record SearchSettings(long MaxExpandedNodes, long Seed);

/// <summary>
/// 多條管線整體評估的設定。FailurePenalty 是每條佈線失敗的管線加上的固定懲罰（成本單位，與長度權重同一個尺度），
/// 要大到讓「少失敗」永遠優先於「少成本」；範例值僅供示範。
/// </summary>
public sealed record PlanningSettings(double FailurePenalty)
{
    public static PlanningSettings Default { get; } = new(1_000_000);

    /// <summary>模擬退火順序搜尋（<see cref="AnnealingOrderStrategy"/>）的參數。</summary>
    public AnnealingSettings Annealing { get; init; } = AnnealingSettings.Default;
}

/// <summary>
/// 模擬退火的參數（範例值僅供示範）：評估次數上限、起始與結束溫度（成本單位，與長度權重同尺度）、亂數種子。
/// 種子與 search.seed 分開：換順序搜尋的種子，不會改變單條佈線在等成本路徑之間的選擇。
/// </summary>
public sealed record AnnealingSettings(long MaxEvaluations, double InitialTemperature, double FinalTemperature, long Seed)
{
    public static AnnealingSettings Default { get; } = new(300, 2000, 10, 0);
}

/// <summary>元件放置偏好的方向：靠近起點或靠近終點。</summary>
public enum PlacementPreference
{
    NearStart,
    NearEnd,
}

/// <summary>
/// 某種元件的放置偏好（成本，不是規則）：NearStart = 元件放下之前每走 1 mm 加 WeightPerMm；
/// NearEnd = 元件放下之後每走 1 mm 加 WeightPerMm。兩者都是非負成本，不影響 A* 的可採納性。範例值僅供示範。
/// </summary>
public sealed record ComponentPreference(PlacementPreference Prefer, double WeightPerMm);

public sealed record RoutingConfig(
    int SchemaVersion,
    double VoxelSizeMm,
    RoutingWeights Weights,
    DirectionSetKind Directions,
    SearchSettings Search,
    bool DiagnoseOnFailure)
{
    public const int CurrentSchemaVersion = 1;

    public PlanningSettings Planning { get; init; } = PlanningSettings.Default;

    /// <summary>元件放置偏好（以元件類型為鍵）；沒有列出的類型不加成本。</summary>
    public IReadOnlyDictionary<string, ComponentPreference> ComponentPreferences { get; init; } =
        new SortedDictionary<string, ComponentPreference>(StringComparer.Ordinal);
}
