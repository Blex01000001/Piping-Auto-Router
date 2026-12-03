using PipingRouter.Engine.Routing;

namespace PipingRouter.Engine.Io;

public static class RoutingConfigJson
{
    public static LoadResult<RoutingConfig> Parse(string? json) => JsonLoader.Parse(json, Read);
    public static LoadResult<RoutingConfig> Load(string path) => JsonLoader.Load(path, Read);
    public static void Save(string path, RoutingConfig config) => JsonLoader.Save(path, Serialize(config));

    private static readonly Dictionary<string, PlacementPreference> Preferences = new()
    {
        ["nearStart"] = PlacementPreference.NearStart,
        ["nearEnd"] = PlacementPreference.NearEnd,
    };

    private static RoutingConfig? Read(JsonObj root, IssueList issues)
    {
        int version = root.ReqInt("schemaVersion");
        if (root.Has("schemaVersion") && version != RoutingConfig.CurrentSchemaVersion)
            root.Error("schemaVersion", "UnsupportedSchemaVersion",
                $"不支援的 schemaVersion {version}（目前支援 {RoutingConfig.CurrentSchemaVersion}）");

        double voxel = root.ReqNum("voxelSizeMm");
        if (root.Has("voxelSizeMm") && !(voxel > 0)) root.Error("voxelSizeMm", "OutOfRange", "voxelSizeMm 必須 > 0");

        RoutingWeights weights = new(1, 0, 0);
        var w = root.Obj("weights", true);
        if (w != null)
        {
            double len = w.ReqNum("length");
            double bend = w.ReqNum("bend");
            double zone = w.OptNum("zonePenaltyPerCell", 0);
            if (w.Has("length") && !(len > 0)) w.Error("length", "OutOfRange", "length 權重必須 > 0（啟發函數以它為基準）");
            if (w.Has("bend") && bend < 0) w.Error("bend", "OutOfRange", "bend 權重必須 ≥ 0");
            if (zone < 0) w.Error("zonePenaltyPerCell", "OutOfRange", "zonePenaltyPerCell 必須 ≥ 0");
            double place = w.OptNum("componentPlacementPerMm", 0);
            if (!(place >= 0) || place > 1e6) w.Error("componentPlacementPerMm", "OutOfRange", "componentPlacementPerMm 必須 ≥ 0 且 ≤ 1e6");
            weights = new RoutingWeights(len, bend, zone) { ComponentPlacementPerMm = place };
        }

        var directions = DirectionSetKind.Axis6;
        if (root.Has("directions"))
        {
            string d = root.ReqStr("directions");
            if (d == "axis6+diag45")
                root.Error("directions", "NotSupported", "45 度方向集合已預留但尚未實作，請使用 \"axis6\"");
            else if (d != "axis6")
                root.Error("directions", "InvalidValue", $"不認得的方向集合 \"{d}\"，可用：axis6");
        }

        SearchSettings search = new(5_000_000, 0);
        var s = root.Obj("search", false);
        if (s != null)
        {
            long max = s.OptLong("maxExpandedNodes", 5_000_000);
            long seed = s.OptLong("seed", 0);
            if (max <= 0) s.Error("maxExpandedNodes", "OutOfRange", "maxExpandedNodes 必須 > 0");
            search = new SearchSettings(max, seed);
        }

        var planning = PlanningSettings.Default;
        var pl = root.Obj("planning", false);
        if (pl != null)
        {
            double penalty = pl.OptNum("failurePenalty", PlanningSettings.Default.FailurePenalty);
            if (!(penalty > 0) || penalty > 1e12) pl.Error("failurePenalty", "OutOfRange", "failurePenalty 必須 > 0 且 ≤ 1e12");
            var annealing = AnnealingSettings.Default;
            var an = pl.Obj("annealing", false);
            if (an != null)
            {
                var d = AnnealingSettings.Default;
                long max = an.OptLong("maxEvaluations", d.MaxEvaluations);
                double t0 = an.OptNum("initialTemperature", d.InitialTemperature);
                double t1 = an.OptNum("finalTemperature", d.FinalTemperature);
                long seed = an.OptLong("seed", d.Seed);
                if (max < 1 || max > 1_000_000) an.Error("maxEvaluations", "OutOfRange", "maxEvaluations 必須在 1..1000000");
                if (!(t1 > 0) || t1 > 1e12) an.Error("finalTemperature", "OutOfRange", "finalTemperature 必須 > 0 且 ≤ 1e12");
                if (!(t0 >= t1) || t0 > 1e12) an.Error("initialTemperature", "OutOfRange", "initialTemperature 必須 ≥ finalTemperature 且 ≤ 1e12");
                annealing = new AnnealingSettings(max, t0, t1, seed);
            }
            planning = new PlanningSettings(penalty) { Annealing = annealing };
        }

        var prefs = new SortedDictionary<string, ComponentPreference>(StringComparer.Ordinal);
        var cp = root.Obj("componentPreferences", false);
        if (cp != null)
        {
            foreach (var key in cp.Keys.ToList())
            {
                var o = cp.Obj(key, true);
                if (o == null) continue;
                var prefer = o.ReqEnum("prefer", Preferences);
                double wpm = o.ReqNum("weightPerMm");
                if (o.Has("weightPerMm") && (!(wpm >= 0) || wpm > 1e6))
                    o.Error("weightPerMm", "OutOfRange", "weightPerMm 必須 ≥ 0 且 ≤ 1e6");
                prefs[key] = new ComponentPreference(prefer, wpm);
            }
        }

        bool diagnose = root.OptBool("diagnoseOnFailure", true);
        return new RoutingConfig(version, voxel, weights, directions, search, diagnose) { Planning = planning, ComponentPreferences = prefs };
    }

    public static string Serialize(RoutingConfig c)
    {
        var root = new JObj()
            .Add("schemaVersion", c.SchemaVersion)
            .Add("voxelSizeMm", c.VoxelSizeMm)
            .Add("weights", new JObj()
                .Add("length", c.Weights.Length)
                .Add("bend", c.Weights.Bend)
                .Add("zonePenaltyPerCell", c.Weights.ZonePenaltyPerCell)
                .Add("componentPlacementPerMm", c.Weights.ComponentPlacementPerMm))
            .Add("directions", "axis6")
            .Add("search", new JObj()
                .Add("maxExpandedNodes", c.Search.MaxExpandedNodes)
                .Add("seed", c.Search.Seed))
            .Add("planning", new JObj()
                .Add("failurePenalty", c.Planning.FailurePenalty)
                .Add("annealing", new JObj()
                    .Add("maxEvaluations", c.Planning.Annealing.MaxEvaluations)
                    .Add("initialTemperature", c.Planning.Annealing.InitialTemperature)
                    .Add("finalTemperature", c.Planning.Annealing.FinalTemperature)
                    .Add("seed", c.Planning.Annealing.Seed)));
        var prefs = new JObj();
        foreach (var (type, p) in c.ComponentPreferences.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value)))
            prefs.Add(type, new JObj()
                .Add("prefer", p.Prefer == PlacementPreference.NearStart ? "nearStart" : "nearEnd")
                .Add("weightPerMm", p.WeightPerMm));
        root.Add("componentPreferences", prefs)
            .Add("diagnoseOnFailure", c.DiagnoseOnFailure);
        return JsonOut.Write(root);
    }
}
