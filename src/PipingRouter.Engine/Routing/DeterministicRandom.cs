namespace PipingRouter.Engine.Routing;

/// <summary>
/// 由種子決定的亂數（splitmix64）。Engine 不用 System.Random（不同 .NET 版本的序列不保證相同）。
/// 種子 0 的第一個輸出為 0xE220A8397B1DCDAF（splitmix64 的公開參考值），測試會鎖住。
/// </summary>
internal sealed class DeterministicRandom
{
    private ulong _state;

    public DeterministicRandom(long seed) => _state = unchecked((ulong)seed);

    public ulong NextULong()
    {
        ulong z = unchecked(_state += 0x9E3779B97F4A7C15UL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        return z ^ (z >> 31);
    }

    /// <summary>[0, n) 的均勻整數（拒絕取樣，無偏差）。</summary>
    public int NextInt(int n)
    {
        if (n <= 0) throw new ArgumentOutOfRangeException(nameof(n));
        ulong limit = ulong.MaxValue - ulong.MaxValue % (ulong)n;
        ulong x;
        do x = NextULong(); while (x >= limit);
        return (int)(x % (ulong)n);
    }

    /// <summary>[0, 1) 的均勻實數（53 位元）。</summary>
    public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));
}
