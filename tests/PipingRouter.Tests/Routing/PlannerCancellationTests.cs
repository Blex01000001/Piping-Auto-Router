using PipingRouter.Engine.Routing;
using PipingRouter.Engine.Scene;
using Xunit;
using static PipingRouter.Tests.Rules.RuleTestKit;
using static PipingRouter.Tests.Routing.RouteTestKit;

namespace PipingRouter.Tests.Routing;

/// <summary>
/// 取消：RoutePlanner 在每條管線開始佈線前檢查取消權杖，已取消就丟 OperationCanceledException；
/// 被取消的順序不進快取；順序策略會跟著停下。
/// </summary>
public class PlannerCancellationTests
{
    private static readonly RoutingConfig Cfg = Config with { DiagnoseOnFailure = false };

    /// <summary>照常佈線，但在第 cancelAt 次被呼叫時（佈完那一條之後）取消。</summary>
    private sealed class CancellingRouter : IRouter
    {
        private readonly CancellationTokenSource _cts;
        private readonly int _cancelAt;
        private readonly AStarRouter _inner = new();

        public CancellingRouter(CancellationTokenSource cts, int cancelAt)
        {
            _cts = cts;
            _cancelAt = cancelAt;
        }

        public int Calls { get; private set; }

        public RouteResult Route(VoxelGrid grid, LineRequest line, RoutingConfig config, RouteConstraints constraints)
        {
            var r = _inner.Route(grid, line, config, constraints);
            if (++Calls == _cancelAt) _cts.Cancel();
            return r;
        }
    }

    [Fact]
    public void AlreadyCancelled_RoutesNothing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var router = new CancellingRouter(cts, int.MaxValue);
        var planner = new RoutePlanner(LoadScene("s18_order_search_5_lines"), Example, Cfg, router, cancellation: cts.Token);
        Assert.Throws<OperationCanceledException>(() => planner.Evaluate(new[] { 0, 1, 2, 3, 4 }));
        Assert.Equal(0, router.Calls);
        Assert.Equal(0, planner.EvaluationCount);
    }

    [Fact]
    public void CancelledMidway_StopsBeforeTheNextLine_AndCachesNothing()
    {
        // 第 2 條佈完時取消 → 第 3 條開始前就停：佈線器只被呼叫 2 次，這個順序不進快取
        using var cts = new CancellationTokenSource();
        var router = new CancellingRouter(cts, 2);
        var planner = new RoutePlanner(LoadScene("s18_order_search_5_lines"), Example, Cfg, router, cancellation: cts.Token);
        Assert.Throws<OperationCanceledException>(() => planner.Evaluate(new[] { 0, 1, 2, 3, 4 }));
        Assert.Equal(2, router.Calls);
        Assert.Equal(0, planner.EvaluationCount);
    }

    [Fact]
    public void OrderStrategies_StopWithTheCancellation()
    {
        // 退火每次評估要佈 5 條；第 12 次佈線時取消 → 第 3 個順序評估到一半就停，例外穿過策略傳出來
        using var cts = new CancellationTokenSource();
        var router = new CancellingRouter(cts, 12);
        var planner = new RoutePlanner(LoadScene("s18_order_search_5_lines"), Example, Cfg, router, cancellation: cts.Token);
        Assert.Throws<OperationCanceledException>(() => planner.Plan(new AnnealingOrderStrategy(Cfg.Planning.Annealing)));
        Assert.Equal(12, router.Calls);
        Assert.Equal(2, planner.EvaluationCount);
    }

    [Fact]
    public void WithoutCancellation_ResultsAreUnchanged()
    {
        var scene = LoadScene("s18_order_search_5_lines");
        using var cts = new CancellationTokenSource();
        var a = new RoutePlanner(scene, Example, Cfg).Evaluate(new[] { 2, 0, 4, 1, 3 });
        var b = new RoutePlanner(scene, Example, Cfg, cancellation: cts.Token).Evaluate(new[] { 2, 0, 4, 1, 3 });
        Assert.Equal(a.Score, b.Score);
        Assert.Equal(a.Results.Select(r => string.Join(";", r.Cells)), b.Results.Select(r => string.Join(";", r.Cells)));
    }
}
