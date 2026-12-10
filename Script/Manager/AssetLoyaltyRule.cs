using System;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>资产忠诚的 AND 条件：颜色:黄,3;领域:血,1。沿用 PlayerManager 的忠诚统计，不按“有一张”替代数量。</summary>
    public static class AssetLoyaltyRule
    {
        public static bool Meets(CardInstance source, PlayerManager players, string requirements)
        {
            if (source == null || source.ControllerId is not (1 or 2) || players == null
                || string.IsNullOrWhiteSpace(requirements)) return false;
            foreach (var part in requirements.Split(';'))
            {
                var fields = part.Split(new[] { ':', ',' });
                if (fields.Length != 3 || !Script.IO.WebSafeText.TryParseInt(fields[2], out int need) || need < 0) return false;
                int have;
                switch (fields[0].Trim())
                {
                    case "颜色":
                        CardColor? color = fields[1].Trim() switch
                        {
                            "棕" or "中立" => CardColor.Brown, "黄" => CardColor.Yellow,
                            "白" => CardColor.White, "绿" => CardColor.Green, "灰" => CardColor.Gray,
                            "紫" => CardColor.Purple, "蓝" => CardColor.Blue, "黑" => CardColor.Black,
                            "红" => CardColor.Red, _ => null,
                        };
                        if (color == null) return false;
                        players.GetColorLoyalty(source.ControllerId).TryGetValue(color.Value, out have);
                        break;
                    case "领域":
                        if (!CostModFilter.TryParseDomain(fields[1].Trim(), out var domain)) return false;
                        players.GetDomainLoyalty(source.ControllerId).TryGetValue(domain, out have);
                        break;
                    default: return false;
                }
                if (have < need) return false;
            }
            return true;
        }
    }
}
