using PipingRouter.Engine.Routing;
using Xunit;
using static PipingRouter.Tests.Rules.RuleTestKit;
using static PipingRouter.Tests.Routing.RouteTestKit;

namespace PipingRouter.Tests.Routing;

/// <summary>模擬退火的佈線順序搜尋與它的亂數產生器。</summary>
public class AnnealingOrderStrategyTests
{
    private static AnnealingSettings Settings(long evals = 300, long seed = 0) => new(evals, 2000, 10, seed);

    [Fact]
    public void Random_MatchesTheSplitMix64Reference_AndIsReproducible()
    {
        // splitmix64 種子 0 的公開參考輸出
        var r = new DeterministicRandom(0);
        Assert.Equal(0xE220A8397B1DCDAFUL, r.NextULong());
        Assert.Equal(0x6E789E6AA1B965F4UL, r.NextULong());

        var a = new DeterministicRandom(42);
        var b = new DeterministicRandom(42);
        for (int i = 0; i < 1000; i++)
        {
            int x = a.NextInt(7);
            Assert.InRange(x, 0, 6);
            Assert.Equal(x, b.NextInt(7));
            double d = a.NextDouble();
            Assert.InRange(d, 0, 1 - 1e-17);
            Assert.Equal(d, b.NextDouble());
        }
    }

    /// <summary>不佈線的假評分：Score = Σ |order[i] − target[i]|，最佳順序就是 target（Score 0）。</summary>
    private static Func<IReadOnlyList<int>, PlanEvaluation> FakeEvaluate(int[] target, List<string>? log = null) => order =>
    {
        log?.Add(string.Join(",", order));
        long cost = order.Select((v, i) => (long)Math.Abs(v - target[i])).Sum() * 1000 * 100;   // 每差一格 100 成本
        return new PlanEvaluation(order.ToArray(), Array.Empty<RouteResult>(), 0, cost, 0);
    };

    [Fact]
    public void FindsAKnownOptimum_OnASyntheticScore()
    {
        int[] target = { 6, 2, 0, 5, 1, 4, 3 };
        var order = new AnnealingOrderStrategy(Settings(3000)).Choose(7, FakeEvaluate(target));
        Assert.Equal(target, order);
    }

    [Fact]
    public void EscapesALocalOptimum_ThatTrapsPureHillClimbing()
    {
        // 目標 = 反序。一般順序 Score = Σ|order[i] − target[i]| × 100；但給定順序（起點）被特別壓低到 100（陷阱）：
        // 它的鄰居都至少 1400，只接受「變好」的爬山法會永遠停在起點。退火在高溫時接受變差，能跳出去找到 Score 0 的目標。
        int[] target = { 5, 4, 3, 2, 1, 0 };
        var smooth = FakeEvaluate(target);
        PlanEvaluation Trap(IReadOnlyList<int> o) =>
            o.SequenceEqual(Enumerable.Range(0, 6)) ? new PlanEvaluation(o.ToArray(), Array.Empty<RouteResult>(), 0, 100 * 1000, 0) : smooth(o);
        Assert.Equal(target, new AnnealingOrderStrategy(Settings(3000)).Choose(6, Trap));
    }

    [Fact]
    public void ReturnsTheBestOrderSeen_NotTheLastOne()
    {
        // 溫度極高 → 幾乎是隨機漫步，最後停在的順序幾乎一定不是看過最好的
        int[] target = { 3, 1, 4, 0, 2 };
        var log = new List<string>();
        var order = new AnnealingOrderStrategy(new AnnealingSettings(200, 1e9, 1e9, 7)).Choose(5, FakeEvaluate(target, log));
        var score = FakeEvaluate(target);                       // 不寫 log 的同一個評分
        long bestSeen = log.ToList().Select(o => score(o.Split(',').Select(int.Parse).ToArray()).Score).Min();
        long last = score(log[^1].Split(',').Select(int.Parse).ToArray()).Score;
        Assert.Equal(bestSeen, score(order).Score);
        Assert.True(last > bestSeen, "測試設定沒有發揮作用：最後一個順序剛好就是最佳");
    }

    [Fact]
    public void CallsEvaluateExactlyMaxEvaluationsTimes_StartingFromTheGivenOrder()
    {
        var log = new List<string>();
        new AnnealingOrderStrategy(Settings(25)).Choose(5, FakeEvaluate(new[] { 4, 3, 2, 1, 0 }, log));
        Assert.Equal(25, log.Count);
        Assert.Equal("0,1,2,3,4", log[0]);
        Assert.All(log, o => Assert.Equal(new[] { 0, 1, 2, 3, 4 }, o.Split(',').Select(int.Parse).OrderBy(x => x)));   // 都是排列
    }

    [Fact]
    public void ZeroOrOneLine_ReturnsTheTrivialOrder()
    {
        Assert.Empty(new AnnealingOrderStrategy(Settings()).Choose(0, FakeEvaluate(Array.Empty<int>())));
        Assert.Equal(new[] { 0 }, new AnnealingOrderStrategy(Settings()).Choose(1, FakeEvaluate(new[] { 0 })));
    }

    [Fact]
    public void S18_MatchesExhaustiveSearch()
    {
        // 5 條管線（窮舉 5! = 120 種）：給定順序失敗 2 條；最佳順序全部成功。退火在範例預算內要找到同樣的 Score。
        var scene = LoadScene("s18_order_search_5_lines");
        var planner = new RoutePlanner(scene, Example, Config with { DiagnoseOnFailure = false });
        var given = planner.Evaluate(Enumerable.Range(0, 5).ToArray());
        Assert.Equal(2, given.FailedCount);

        var exhaustive = planner.Plan(new ExhaustiveOrderStrategy());
        Assert.Equal(0, exhaustive.FailedCount);
        var annealed = new RoutePlanner(scene, Example, Config with { DiagnoseOnFailure = false })
            .Plan(new AnnealingOrderStrategy(Config.Planning.Annealing));
        Assert.Equal(exhaustive.Score, annealed.Score);
    }

    [Fact]
    public void S19_BeatsTheGivenOrder_AndIsReproducible()
    {
        // 8 條管線（8! = 40320，窮舉做不到）：給定順序失敗 5 條；退火（預算 120）至少要少失敗兩條
        var scene = LoadScene("s19_order_search_8_lines");
        var cfg = Config with { DiagnoseOnFailure = false };
        var given = new RoutePlanner(scene, Example, cfg).Evaluate(Enumerable.Range(0, 8).ToArray());
        Assert.Equal(5, given.FailedCount);

        var a = new RoutePlanner(scene, Example, cfg).Plan(new AnnealingOrderStrategy(Settings(120)));
        var b = new RoutePlanner(scene, Example, cfg).Plan(new AnnealingOrderStrategy(Settings(120)));
        Assert.True(a.FailedCount <= 3, $"退火後仍失敗 {a.FailedCount} 條");
        Assert.True(a.Score < given.Score);
        Assert.Equal(a.Order, b.Order);
        Assert.Equal(a.Score, b.Score);
    }
}
