namespace PipingRouter.Engine.Routing;

/// <summary>
/// 搜尋狀態的編碼：(格子, 方向, 連續直管格數 run ∈ [1,MinRun], 元件序列進度 comp ∈ [0,ComponentCount))。
/// 沒有元件序列時 ComponentCount = 1、comp 恆為 0；有元件序列時 AStarRouter 把進度編成
/// comp = 已放元件數 × 3 + 上一個事件種類（起點／彎頭／元件），MinRun 則是直管格數的上限（見 AStarRouter 的說明）。
/// </summary>
internal sealed class StateLayout
{
    public int DirectionCount { get; }
    public int MinRun { get; }
    public int ComponentCount { get; }

    public StateLayout(int directionCount, int minRun, int componentCount = 1)
    {
        if (directionCount < 1 || minRun < 1 || componentCount < 1) throw new ArgumentOutOfRangeException();
        DirectionCount = directionCount;
        MinRun = minRun;
        ComponentCount = componentCount;
    }

    /// <summary>每個格子的狀態數 = 方向數 × N × 元件數。</summary>
    public long StatesPerCell => (long)DirectionCount * MinRun * ComponentCount;

    public int Encode(int linear, int dir, int run, int comp = 0) =>
        (((linear * DirectionCount + dir) * MinRun) + (run - 1)) * ComponentCount + comp;

    public void Decode(int state, out int linear, out int dir, out int run, out int comp)
    {
        comp = state % ComponentCount;
        int rest = state / ComponentCount;
        run = rest % MinRun + 1;
        rest /= MinRun;
        dir = rest % DirectionCount;
        linear = rest / DirectionCount;
    }
}
