namespace Script.Net.Godot
{
    // 相对当前竞技策略的加分系数。只作用于参与评分的候选，不能开关规则或扩展座位权限。
    internal sealed record BotParameters(double AssetBias = 0, double DrawBias = 0,
        double InvestigationBias = 0, double StrengthBias = 0, double PowerBias = 0, double ResponseBias = 0)
    {
        internal static readonly BotParameters Default = new();
    }
}
