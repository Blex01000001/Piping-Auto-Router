namespace PipingRouter.Engine.Routing;

/// <summary>
/// 模擬退火的佈線順序搜尋。從場景給定的順序出發，每一步隨機挑一個鄰居：
///  • 交換：交換兩個位置的管線；
///  • 移動：把一條管線拿出來插到另一個位置。
/// Score 變好（或相同）就接受；變差 Δ 時以機率 exp(−Δ / T) 接受。溫度 T 從 InitialTemperature
/// 等比下降到 FinalTemperature（成本單位，與長度權重、failurePenalty 同尺度；比較時換成 ×1000 定點）。
/// 總共呼叫 evaluate MaxEvaluations 次（含起點；Planner 對重複的順序有快取，重複的不會重新佈線）。
/// 回傳整個過程中 Score 最小的順序（同分取先遇到者）。
///
/// 確定性：亂數只來自 <see cref="DeterministicRandom"/>（種子 = AnnealingSettings.Seed）；
/// 接受機率用 Math.Exp，不同平台的最後一個位元可能不同，但亂數剛好落在那個位元上的機率可以忽略。
/// 失敗懲罰（範例 100 萬）遠大於溫度，所以幾乎不會接受「多失敗一條」的順序。
/// </summary>
public sealed class AnnealingOrderStrategy : IRouteOrderStrategy
{
    private readonly AnnealingSettings _settings;

    public AnnealingOrderStrategy(AnnealingSettings settings) => _settings = settings;

    public IReadOnlyList<int> Choose(int lineCount, Func<IReadOnlyList<int>, PlanEvaluation> evaluate)
    {
        var current = Enumerable.Range(0, lineCount).ToArray();
        if (lineCount < 2) return current;

        var rng = new DeterministicRandom(_settings.Seed);
        long currentScore = evaluate(current).Score;
        var best = (int[])current.Clone();
        long bestScore = currentScore;
        long steps = _settings.MaxEvaluations - 1;
        double t0 = _settings.InitialTemperature * CostUnits.Scale;
        double t1 = _settings.FinalTemperature * CostUnits.Scale;

        for (long i = 0; i < steps; i++)
        {
            double temperature = steps <= 1 ? t1 : t0 * Math.Pow(t1 / t0, (double)i / (steps - 1));
            var next = Neighbor(current, rng);
            long score = evaluate(next).Score;
            long delta = score - currentScore;
            if (delta <= 0 || rng.NextDouble() < Math.Exp(-delta / temperature))
            {
                current = next;
                currentScore = score;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = (int[])next.Clone();
                }
            }
        }
        return best;
    }

    private static int[] Neighbor(int[] order, DeterministicRandom rng)
    {
        int n = order.Length;
        var next = (int[])order.Clone();
        int i = rng.NextInt(n);
        int j = rng.NextInt(n - 1);
        if (j >= i) j++;                                   // j ≠ i
        if (rng.NextInt(2) == 0)
        {
            (next[i], next[j]) = (next[j], next[i]);        // 交換
        }
        else
        {
            var list = next.ToList();                       // 移動：取出 i，插到 j
            int item = list[i];
            list.RemoveAt(i);
            list.Insert(j, item);
            next = list.ToArray();
        }
        return next;
    }
}
