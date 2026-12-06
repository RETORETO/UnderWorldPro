using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK012 网站 效果（**指示物附属** `CategoryFlag = 36` ＝ Token|Attachment，`Cost = -1`）。
    /// 卡文：**结附于目标地区**（无其它效果——本卡作为"被生成物"存在，生成方在别的卡上）。
    ///
    /// 🔴 「结附于目标地区」**必须显式声明** `TargetRules = [TargetRule.Make(TargetKind.Area)]`：
    /// 附属的 `GetRequiresTarget()` 恒 true，而 `CardManager.IsLegalPlayTarget` 在 `TargetRules` 为空时
    /// 逐条匹配必然 false ⇒ 手里永远拖不出去、也拿不到 `Area` 候选（同 XQ025 的 C1 修复）。
    ///
    /// 结附落点：`ZoneManager.MoveToAttach` 对"地区附属"只写 `ZoneDetailId`、不写 `AttachedTo`
    /// （这正是 NP37-A 要修的那条落点解析的前提）。
    /// </summary>
    public static class TK012_wangzhan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("TK012_wangzhan", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };
            // 本卡自身效果为零（"结附于目标地区"是结附规则句，不是效果）
        }
    }
}
