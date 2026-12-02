using PipingRouter.Engine.Geometry;
using PipingRouter.Engine.Routing;
using PipingRouter.Engine.Scene;
using Xunit;
using static PipingRouter.Tests.Rules.RuleTestKit;
using static PipingRouter.Tests.Routing.RouteTestKit;

namespace PipingRouter.Tests.Routing;

/// <summary>啟發函數的兩個下界：最少彎頭數（MinRemainingBends）與繞過障礙物的格數（DistanceField）。</summary>
public class AStarHeuristicTests
{
    private const int PX = (int)AxisDirection.PosX, NX = (int)AxisDirection.NegX;
    private const int PY = (int)AxisDirection.PosY, NY = (int)AxisDirection.NegY;
    private const int PZ = (int)AxisDirection.PosZ, NZ = (int)AxisDirection.NegZ;

    private static int B(int dx, int dy, int dz, int dir, int arrive) =>
        AStarRouter.MinRemainingBends(DirectionSet.Axis6, dx, dy, dz, dir, arrive);

    [Theory]
    // 已在終點：0
    [InlineData(0, 0, 0, PX, PX, 0)]
    // 正前方直走、抵達方向相同：必要方向 {+X} ∪ {dir=+X} → 1 − 1 = 0
    [InlineData(5, 0, 0, PX, PX, 0)]
    // 還要往 +Y：{+X, +Y} → 1（實際最少 2：+X → +Y → +X；下界不必緊）
    [InlineData(5, 3, 0, PX, PX, 1)]
    // 抵達方向 +Y 但 Y 位移 0：要有 +Y 與 −Y 才回得來 → {+X, +Y, −Y} → 2
    [InlineData(5, 0, 0, PX, PY, 2)]
    // 目前朝 −X、終點在 +X：{−X(dir), +X} → 1
    [InlineData(5, 0, 0, NX, PX, 1)]
    // 抵達方向與位移反號：+X 抵達但終點在 −X 側 → {−X, +X} ∪ {dir=+Z} → 2
    [InlineData(-4, 0, 0, PZ, PX, 2)]
    // 不要求抵達方向（-1）：{+X, −Z} ∪ {dir=+Y} → 2
    [InlineData(3, 0, -2, PY, -1, 2)]
    // 三軸都要走、目前方向在其中：{+X, +Y, +Z} → 2
    [InlineData(1, 1, 1, PX, PZ, 2)]
    public void MinRemainingBends_HandComputed(int dx, int dy, int dz, int dir, int arrive, int expected)
    {
        Assert.Equal(expected, B(dx, dy, dz, dir, arrive));
    }

    /// <summary>
    /// 一致性：沿任何合法的一步（不回頭；走進終點時必須是抵達方向）B(s) ≤ [轉彎] + B(s')。
    /// 窮舉位移 [-3, 3]³、6 個目前方向、6 個抵達方向與「不要求」。
    /// </summary>
    [Fact]
    public void MinRemainingBends_IsConsistent()
    {
        var d = DirectionSet.Axis6;
        for (int dx = -3; dx <= 3; dx++)
        for (int dy = -3; dy <= 3; dy++)
        for (int dz = -3; dz <= 3; dz++)
        {
            if (dx == 0 && dy == 0 && dz == 0) continue;
            for (int dir = 0; dir < 6; dir++)
            for (int arrive = -1; arrive < 6; arrive++)
            {
                int b = B(dx, dy, dz, dir, arrive);
                for (int nd = 0; nd < 6; nd++)
                {
                    if (nd == d.Opposite(dir)) continue;
                    int ndx = dx - d.StepX(nd), ndy = dy - d.StepY(nd), ndz = dz - d.StepZ(nd);
                    bool entersGoal = ndx == 0 && ndy == 0 && ndz == 0;
                    if (entersGoal && arrive >= 0 && nd != arrive) continue;
                    int turn = nd == dir ? 0 : 1;
                    int next = B(ndx, ndy, ndz, nd, arrive);
                    Assert.True(b <= turn + next,
                        $"不一致：δ=({dx},{dy},{dz}) dir={dir} arrive={arrive} → nd={nd}：{b} > {turn} + {next}");
                }
            }
        }
    }

    /// <summary>7 × 5 × 1 的格子（100 mm），x = 3 的直牆擋住 y = 0..3，只在 y = 4 留一個缺口。</summary>
    private static VoxelGrid WallGrid(bool closeGap)
    {
        var g = new VoxelGrid(new Aabb(V(0, 0, 0), V(700, 500, 100)), 100, 7, 5, 1);
        for (int y = 0; y < (closeGap ? 5 : 4); y++)
            g.AddFlag(g.LinearIndex(new CellIndex(3, y, 0)), CellFlags.Obstacle);
        return g;
    }

    [Fact]
    public void DistanceField_GoesAroundTheWall()
    {
        var g = WallGrid(closeGap: false);
        var dist = AStarRouter.DistanceField(g, DirectionSet.Axis6, new CellIndex(6, 0, 0));
        int At(int x, int y) => dist[g.LinearIndex(new CellIndex(x, y, 0))];

        Assert.Equal(0, At(6, 0));
        // (0,0) → 缺口 (3,4)：3 + 4 = 7；(3,4) → (6,0)：3 + 4 = 7；共 14（曼哈頓只有 6）
        Assert.Equal(14, At(0, 0));
        Assert.Equal(7, At(3, 4));
        Assert.Equal(-1, At(3, 0));          // 牆本身
        Assert.Equal(4, At(6, 4));           // 牆的同側：曼哈頓距離
    }

    [Fact]
    public void DistanceField_UnreachableCellsAreMinusOne()
    {
        var g = WallGrid(closeGap: true);
        var dist = AStarRouter.DistanceField(g, DirectionSet.Axis6, new CellIndex(6, 0, 0));
        Assert.Equal(-1, dist[g.LinearIndex(new CellIndex(0, 0, 0))]);
        Assert.Equal(1, dist[g.LinearIndex(new CellIndex(5, 0, 0))]);
    }

    private static LineRequest WallLine() => new("L", 100, 0,
        new PortSpec(V(50, 50, 50), AxisDirection.PosX),       // 格子 (0,0,0)，往 +X 出發
        new PortSpec(V(650, 50, 50), AxisDirection.NegX),      // 格子 (6,0,0)，從 −X 側沿 +X 抵達
        Array.Empty<string>());

    [Fact]
    public void Disconnected_FailsImmediately_WithFloodFillClosestCell()
    {
        var g = WallGrid(closeGap: true);
        var r = new AStarRouter().Route(g, WallLine(), Config with { DiagnoseOnFailure = false });

        Assert.Equal("NoPathExists", r.Failure!.Code);
        Assert.Equal(0, r.Failure.Expanded);
        Assert.Equal(0, r.Search.Expanded);
        // 起點側是 x = 0..2、y = 0..4 共 15 格；到終點 (6,0,0) 曼哈頓最小的是 (2,0,0)：4 格 = 400 mm
        Assert.Equal(new CellIndex(2, 0, 0), r.Failure.ClosestCell);
        Assert.Equal(400, r.Failure.ClosestDistanceMm!.Value, 9);
        Assert.Contains("可達 15 格", r.Failure.Message);
        Assert.Null(ReferenceOptimum(g, WallLine(), Config));
    }

    [Fact]
    public void Connected_ThroughTheGap_StillRoutesOptimally()
    {
        var g = WallGrid(closeGap: false);
        var r = new AStarRouter().Route(g, WallLine(), Config);
        Assert.True(r.Success);
        Assert.Equal(ReferenceOptimum(g, WallLine(), Config), r.Metrics!.Cost.Total);
        Assert.Equal(1400, r.Metrics.LengthMm, 9);     // 繞過缺口：14 步 × 100 mm
    }

    /// <summary>效能回歸：BFS 距離場 + 彎頭下界之前，s03 展開 856,983、s14 展開 1,900,166 個狀態（範例設定）。成本必須不變。</summary>
    [Fact]
    public void Heuristic_CutsExpansions_WithoutChangingCost()
    {
        var s03 = Route(LoadScene("s03_wall_detour"));
        Assert.Equal(13_400_000, s03.Metrics!.Cost.Total);   // 改啟發函數前後量到的成本相同
        Assert.True(s03.Search.Expanded < 856_983 / 2, $"s03 展開 {s03.Search.Expanded}");

        var s14 = Route(LoadScene("s14_search_limit"));
        Assert.Equal(24_600_000, s14.Metrics!.Cost.Total);
        Assert.True(s14.Search.Expanded < 100_000, $"s14 展開 {s14.Search.Expanded}");
    }
}
