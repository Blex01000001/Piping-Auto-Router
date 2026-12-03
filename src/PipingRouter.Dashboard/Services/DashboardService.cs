using PipingRouter.Engine;
using PipingRouter.Engine.Io;
using PipingRouter.Engine.Routing;
using PipingRouter.Engine.Rules;
using PipingRouter.Engine.Scene;

namespace PipingRouter.Dashboard.Services;

/// <summary>讀檔結果：沒有錯誤才有 Value；訊息已轉成給人看的文字。</summary>
public sealed record Loaded<T>(T? Value, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings) where T : class
{
    public bool Ok => Value != null;

    public static Loaded<T> Fail(string message) => new(null, new[] { message }, Array.Empty<string>());

    public static Loaded<T> From(LoadResult<T> r) =>
        new(r.Value, r.Errors.Select(i => i.ToString()).ToList(), r.Warnings.Select(i => i.ToString()).ToList());
}

/// <summary>佈線順序策略：場景給定的順序、窮舉（最多 7 條）、模擬退火（參數來自佈線設定的 planning.annealing）。</summary>
public enum PlanStrategy
{
    Given,
    Exhaustive,
    Annealing,
}

/// <summary>整體佈線結果與實際佈線過的不同順序數；Cancelled 時 Plan 為 null（不顯示不完整的結果）。</summary>
public sealed record PlanRun(PlanEvaluation? Plan, int Evaluations, bool Cancelled = false);

/// <summary>結果檔的種類，依檔名結尾判斷（見 samples/results 的命名）。</summary>
public enum ResultFileKind
{
    Route,
    Plan,
    Rules,
}

/// <summary>
/// 開啟的結果檔：對應的場景檔名（結果檔名第一個「.」之前 + ".json"），以及依種類而定的內容。
/// LineResults 依場景 lines 的順序對齊，沒有結果的管線為 null。
/// </summary>
public sealed record OpenedResult(
    ResultFileKind Kind,
    string SceneFile,
    SceneModel Scene,
    IReadOnlyList<RouteResult?> LineResults,
    PlanEvaluation? Plan,
    RuleReport? Report);

/// <summary>
/// Dashboard 與 Engine 之間的薄層：讀檔、佈線、規則檢查。沒有狀態，可同時給多個連線使用。
/// 所有失敗都以結果（Loaded／錯誤訊息）回傳；Engine 的例外只代表程式誤用，由頁面接住顯示。
/// </summary>
public sealed class DashboardService
{
    private readonly DataCatalog _catalog;

    public DashboardService(DataCatalog catalog) => _catalog = catalog;

    public DataCatalog Catalog => _catalog;

    public Loaded<SceneModel> LoadScene(string fileName) =>
        _catalog.ScenePath(fileName) is { } path
            ? Loaded<SceneModel>.From(SceneJson.Load(path))
            : Loaded<SceneModel>.Fail($"找不到場景檔 {fileName}");

    public Loaded<RuleConfig> LoadRules(string fileName) =>
        _catalog.ConfigPath(fileName) is { } path
            ? Loaded<RuleConfig>.From(RuleConfigJson.Load(path))
            : Loaded<RuleConfig>.Fail($"找不到規則設定檔 {fileName}");

    public Loaded<RoutingConfig> LoadRouting(string fileName) =>
        _catalog.ConfigPath(fileName) is { } path
            ? Loaded<RoutingConfig>.From(RoutingConfigJson.Load(path))
            : Loaded<RoutingConfig>.Fail($"找不到佈線設定檔 {fileName}");

    /// <summary>窮舉策略的管線數上限（與 <see cref="ExhaustiveOrderStrategy"/> 的預設相同）。</summary>
    public const int ExhaustiveMaxLines = 7;

    /// <summary>
    /// 依策略決定佈線順序並佈所有管線，附上整體規則報告（含管對管檢查）。
    /// 做順序搜尋時關掉失敗診斷（每個順序都診斷太慢），選定順序後再用原設定重算一次，讓失敗的管線有診斷。
    /// </summary>
    public static PlanRun RunPlan(SceneModel scene, RuleConfig rules, RoutingConfig routing, PlanStrategy strategy,
        CancellationToken cancellation = default)
    {
        // Engine 以 OperationCanceledException 表示取消；這裡轉成結果，頁面只需要看 Cancelled。
        RoutePlanner? search = null;
        try
        {
            return RunPlanCore(scene, rules, routing, strategy, cancellation, p => search = p);
        }
        catch (OperationCanceledException)
        {
            return new PlanRun(null, search?.EvaluationCount ?? 0, Cancelled: true);
        }
    }

    private static PlanRun RunPlanCore(SceneModel scene, RuleConfig rules, RoutingConfig routing, PlanStrategy strategy,
        CancellationToken cancellation, Action<RoutePlanner> searching)
    {
        IRouteOrderStrategy s = strategy switch
        {
            PlanStrategy.Exhaustive => new ExhaustiveOrderStrategy(ExhaustiveMaxLines),
            PlanStrategy.Annealing => new AnnealingOrderStrategy(routing.Planning.Annealing),
            _ => new GivenOrderStrategy(),
        };
        if (strategy == PlanStrategy.Given)
        {
            var direct = new RoutePlanner(scene, rules, routing, cancellation: cancellation);
            searching(direct);
            return new PlanRun(direct.AttachRuleReport(direct.Plan(s)), direct.EvaluationCount);
        }
        var search = new RoutePlanner(scene, rules, routing with { DiagnoseOnFailure = false }, cancellation: cancellation);
        searching(search);
        var chosen = search.Plan(s);
        var final = new RoutePlanner(scene, rules, routing, cancellation: cancellation);
        return new PlanRun(final.AttachRuleReport(final.Evaluate(chosen.Order)), search.EvaluationCount);
    }

    /// <summary>檢查場景裡的人工管線（scene.pipes）。</summary>
    public static RuleReport CheckManualPipes(SceneModel scene, RuleConfig rules) => RuleChecker.Check(scene, rules);

    public static ResultFileKind? KindOf(string fileName) =>
        fileName.EndsWith(".route.json", StringComparison.Ordinal) ? ResultFileKind.Route
        : fileName.EndsWith(".rules.json", StringComparison.Ordinal) ? ResultFileKind.Rules
        : fileName.Contains(".plan", StringComparison.Ordinal) ? ResultFileKind.Plan
        : null;

    public static string SceneFileFor(string resultFileName)
    {
        int dot = resultFileName.IndexOf('.', StringComparison.Ordinal);
        return (dot < 0 ? resultFileName : resultFileName[..dot]) + ".json";
    }

    public Loaded<OpenedResult> OpenResult(string fileName)
    {
        var path = _catalog.ResultPath(fileName);
        if (path == null) return Loaded<OpenedResult>.Fail($"找不到結果檔 {fileName}");
        if (KindOf(fileName) is not { } kind)
            return Loaded<OpenedResult>.Fail($"無法從檔名判斷結果種類：{fileName}（應以 .route.json、.plan*.json 或 .rules.json 結尾）");

        string sceneFile = SceneFileFor(fileName);
        var scene = LoadScene(sceneFile);
        if (scene.Value is not { } sc)
            return new Loaded<OpenedResult>(null,
                scene.Errors.Prepend($"結果檔 {fileName} 對應的場景 {sceneFile} 無法讀取").ToList(), scene.Warnings);

        var noResults = new RouteResult?[sc.Lines.Count];
        switch (kind)
        {
            case ResultFileKind.Route:
            {
                var r = RouteResultJson.Load(path);
                if (r.Value is not { } route) return Convert<RouteResult>(r);
                int idx = IndexOfLine(sc, route.LineId);
                if (idx < 0) return Loaded<OpenedResult>.Fail($"場景 {sceneFile} 沒有管線 {route.LineId}");
                var results = new RouteResult?[sc.Lines.Count];
                results[idx] = route;
                return Ok(new OpenedResult(kind, sceneFile, sc, results, null, route.RuleReport), r);
            }
            case ResultFileKind.Plan:
            {
                var r = PlanJson.Load(path);
                if (r.Value is not { } plan) return Convert<PlanEvaluation>(r);
                if (plan.Results.Count != sc.Lines.Count)
                    return Loaded<OpenedResult>.Fail($"結果有 {plan.Results.Count} 條管線，但場景 {sceneFile} 有 {sc.Lines.Count} 條");
                return Ok(new OpenedResult(kind, sceneFile, sc, plan.Results.ToArray(), plan, plan.RuleReport), r);
            }
            default:
            {
                var r = RuleReportJson.Load(path);
                if (r.Value is not { } report) return Convert<RuleReport>(r);
                return Ok(new OpenedResult(kind, sceneFile, sc, noResults, null, report), r);
            }
        }
    }

    private static int IndexOfLine(SceneModel scene, string lineId)
    {
        for (int i = 0; i < scene.Lines.Count; i++)
            if (string.Equals(scene.Lines[i].Id, lineId, StringComparison.Ordinal)) return i;
        return -1;
    }

    private static Loaded<OpenedResult> Ok<T>(OpenedResult value, LoadResult<T> source) where T : class =>
        new(value, Array.Empty<string>(), source.Warnings.Select(i => i.ToString()).ToList());

    private static Loaded<OpenedResult> Convert<T>(LoadResult<T> source) where T : class =>
        new(null, source.Errors.Select(i => i.ToString()).ToList(), source.Warnings.Select(i => i.ToString()).ToList());
}
