using PipingRouter.Engine.Io;
using PipingRouter.Engine.Routing;
using PipingRouter.Engine.Scene;
using Xunit;
using static PipingRouter.Tests.Io.IssueAssert;
using static PipingRouter.Tests.Routing.RouteTestKit;

namespace PipingRouter.Tests.Io;

/// <summary>
/// 場景 componentSequence 的逐項放置偏好（{"type", "prefer"}），以及偏好的解析規則
/// （場景逐項指定優先；權重來自類型設定，否則 weights.componentPlacementPerMm）。
/// </summary>
public class SequencePreferenceTests
{
    private const string Mixed = "[\"checkValve\", { \"type\": \"handValve\", \"prefer\": \"nearEnd\" }, { \"type\": \"flowMeter\" }, { \"type\": \"handValve\", \"prefer\": \"none\" }]";

    private static string SceneWith(string sequence) => Mutate(SceneJsonTests.FullScene,
        "\"componentSequence\": [\"checkValve\", \"handValve\"]", "\"componentSequence\": " + sequence);

    [Fact]
    public void MixedSequence_ReadsTypesAndPreferences()
    {
        var r = SceneJson.Parse(SceneWith(Mixed));
        NoIssues(r);
        var line = r.Value!.Lines[0];
        Assert.Equal(new[] { "checkValve", "handValve", "flowMeter", "handValve" }, line.ComponentSequence);
        Assert.Equal(new PlacementPreference?[] { null, PlacementPreference.NearEnd, null, PlacementPreference.None }, line.SequencePreferences);
    }

    [Fact]
    public void MixedSequence_RoundTrips_AndPlainSequencesStayStrings()
    {
        var once = SceneJson.Serialize(SceneJson.Parse(SceneWith(Mixed)).ValueOrThrow());
        Assert.Contains("\"prefer\": \"nearEnd\"", once);
        Assert.Contains("\"prefer\": \"none\"", once);
        Assert.Equal(once, SceneJson.Serialize(SceneJson.Parse(once).ValueOrThrow()));

        // 沒有逐項偏好的序列（包括只寫 {"type"} 的物件）照舊輸出成字串陣列，讀回來也沒有逐項偏好
        var plain = SceneJson.Serialize(SceneJson.Parse(SceneWith("[\"checkValve\", { \"type\": \"handValve\" }]")).ValueOrThrow());
        string linesPart = plain[plain.IndexOf("\"lines\"", StringComparison.Ordinal)..plain.IndexOf("\"pipes\"", StringComparison.Ordinal)];
        Assert.DoesNotContain("\"type\"", linesPart);
        Assert.DoesNotContain("\"prefer\"", linesPart);
        Assert.Empty(SceneJson.Parse(plain).ValueOrThrow().Lines[0].SequencePreferences);
    }

    [Fact]
    public void ExistingSampleScenes_SerializeByteForByte()
    {
        foreach (var path in Directory.EnumerateFiles(RepoPaths.Combine("samples", "scenes"), "*.json"))
        {
            var text = File.ReadAllText(path).Replace("\r\n", "\n");
            var s = SceneJson.Parse(text).ValueOrThrow();
            Assert.Equal(SceneJson.Serialize(s), SceneJson.Serialize(SceneJson.Parse(SceneJson.Serialize(s)).ValueOrThrow()));
        }
    }

    [Fact]
    public void InvalidItems_AreReportedWithPaths()
    {
        var r = SceneJson.Parse(SceneWith("[{ \"type\": \"handValve\", \"prefer\": \"middle\" }, { \"prefer\": \"nearEnd\" }, 42]"));
        HasError(r, "InvalidValue", "lines[0].componentSequence[0].prefer");
        HasError(r, "MissingField", "lines[0].componentSequence[1].type");
        HasError(r, "WrongType", "lines[0].componentSequence[2]");
    }

    // ------------------------------------------------------------ 解析規則

    private static LineRequest Line(params PlacementPreference?[] prefs) =>
        new("L", 100, 0, new PortSpec(new(0, 0, 0), Engine.Geometry.AxisDirection.PosX), new PortSpec(new(1000, 0, 0), Engine.Geometry.AxisDirection.NegX),
            new[] { "handValve", "handValve", "flowMeter", "flowMeter" }) { SequencePreferences = prefs };

    [Fact]
    public void Resolve_SceneOverridesTheTypeDefault_WeightComesFromTheTypeOrTheFallback()
    {
        // 範例設定：handValve nearStart 0.01；flowMeter 沒有類型設定；weights.componentPlacementPerMm = 0.01
        var cfg = Config with { Weights = Config.Weights with { ComponentPlacementPerMm = 0.02 } };
        var line = Line(null, PlacementPreference.NearEnd, null, PlacementPreference.NearStart);
        Assert.Equal(new ResolvedPreference(PlacementPreference.NearStart, 0.01, "config"), PlacementPreferences.Resolve(line, 0, cfg));
        Assert.Equal(new ResolvedPreference(PlacementPreference.NearEnd, 0.01, "scene"), PlacementPreferences.Resolve(line, 1, cfg));   // 類型權重優先
        Assert.Equal(new ResolvedPreference(PlacementPreference.None, 0, "none"), PlacementPreferences.Resolve(line, 2, cfg));        // 沒有任何偏好
        Assert.Equal(new ResolvedPreference(PlacementPreference.NearStart, 0.02, "scene"), PlacementPreferences.Resolve(line, 3, cfg)); // 退回預設權重
        Assert.Equal(new ResolvedPreference(PlacementPreference.None, 0, "none"),
            PlacementPreferences.Resolve(Line(PlacementPreference.None), 0, cfg));                                                    // 場景 none 蓋掉類型預設
    }

    // ------------------------------------------------------------ 設定欄位 weights.componentPlacementPerMm

    private static string RoutingText => File.ReadAllText(RepoPaths.Combine("config", "routing.example.json"));

    [Fact]
    public void PlacementWeight_ExampleValue_IsOptional_AndRangeChecked()
    {
        Assert.Equal(0.01, RoutingConfigJson.Parse(RoutingText).ValueOrThrow().Weights.ComponentPlacementPerMm);
        var without = RoutingConfigJson.Parse(Mutate(RoutingText, ",\n    \"componentPlacementPerMm\": 0.01", "")).ValueOrThrow();
        Assert.Equal(0, without.Weights.ComponentPlacementPerMm);
        HasError(RoutingConfigJson.Parse(Mutate(RoutingText, "\"componentPlacementPerMm\": 0.01", "\"componentPlacementPerMm\": -1")),
            "OutOfRange", "weights.componentPlacementPerMm");
    }
}
