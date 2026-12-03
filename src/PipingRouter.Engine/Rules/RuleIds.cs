namespace PipingRouter.Engine.Rules;

/// <summary>規則檢查項目的識別字串（規則設定的 severities 與檢查結果的 ruleId 共用）。</summary>
public static class RuleIds
{
    public const string Collision = "Collision";
    public const string MinClearance = "MinClearance";
    public const string HandwheelHeight = "HandwheelHeight";
    public const string HandwheelClearance = "HandwheelClearance";
    public const string FlowMeterStraightRun = "FlowMeterStraightRun";
    public const string ControlValveStraightRun = "ControlValveStraightRun";
    /// <summary>流量計、控制閥以外、但型錄有定義前後直管需求的元件（例如逆止閥）。</summary>
    public const string ComponentStraightRun = "ComponentStraightRun";
    public const string ServiceZoneIntrusion = "ServiceZoneIntrusion";
    public const string MinStraightBetweenBends = "MinStraightBetweenBends";
    public const string UnsupportedComponent = "UnsupportedComponent";
    /// <summary>元件本體（型錄尺寸的方塊）與障礙物、其他管線的淨距，以及侵入禁止的維修／操作區。</summary>
    public const string ComponentBody = "ComponentBody";
    /// <summary>同一條管線自己碰撞：不相鄰的兩段管表面重疊，或相鄰兩段往回折（夾角 &gt; 90 度）。</summary>
    public const string SelfCollision = "SelfCollision";

    public static readonly IReadOnlyList<string> All = new[]
    {
        Collision, MinClearance, HandwheelHeight, HandwheelClearance,
        FlowMeterStraightRun, ControlValveStraightRun, ComponentStraightRun, ServiceZoneIntrusion,
        MinStraightBetweenBends, UnsupportedComponent, ComponentBody, SelfCollision,
    };

    /// <summary>未在設定檔指定時的預設嚴重度：不支援的元件屬提醒，其餘為 error。</summary>
    public static Severity DefaultSeverity(string ruleId) =>
        ruleId == UnsupportedComponent ? Severity.Warning : Severity.Error;
}
