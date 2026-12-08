using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG043 暗夜密谋 效果（事务 / 阴谋，费用 3）。
    /// 卡文：**【暴露】非资产　行动：目标玩家弃两张手牌。**
    ///
    /// 「行动：」标出事务正常打出后的结算内容（A8 续裁）。
    /// XG043 与 JZ067 失忆均按 OnSorceryCast 结算，由通用事务入口判定打出时机、资格与费用。
    /// 本卡适用事务默认 A 档，正常打出要求处于本方行动步骤、持有行动权且堆叠为空。
    ///
    /// 两条：
    ///  ① 【暴露】非资产 —— `KeywordEffects.NonAsset()` ＋ `PrereqSpec=CouncilMark(暴露,1)`。
    ///     （用户 2026-11-17 裁定 A11「`【X】` 只管紧邻词条」⇒ 只有 `非资产` 吃【暴露】，`行动` 不吃。）
    ///  ② 行动：目标玩家弃两张手牌 —— `OnSorceryCast` ＋ `TargetKind.Player`（"目标玩家"＝任意玩家含自己，
    ///     不加 `Restrictions`，与 XQ038①/JZ067 同口径）＋ `Discard{"2","目标玩家","自选"}`
    ///     （弃牌者自己选两张，走 `TurnManager.DiscardCards` 唯一弃牌出口，照常广播 `OnDiscard`）。
    /// </summary>
    public static class XG043_anyemimou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG043_anyemimou", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "XG043_1_NonAssetIfExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.ContinuousPrereq = "本方秘社有【暴露】标志";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            nonAsset.FaqNote = "「【暴露】」只修饰紧邻的「非资产」（A11 裁定）：秘社有【暴露】标志时才不能用它建立资产。";
            data.EffectDataList.Add(nonAsset);

            // ② 事务正常打出并结算时，目标玩家弃两张手牌。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG043_2_TargetPlayerDiscardsTwo",
                CardText = "行动：目标玩家弃两张手牌。",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    // 不加 Restrictions：卡文只写"目标玩家"＝任意玩家（含自己）
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "2", "目标玩家", "自选" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "此牌按普通事务规则打出。结算时，目标玩家从自己的手牌中选择两张弃掉。",
            });
        }
    }
}
