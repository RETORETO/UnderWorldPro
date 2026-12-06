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
    /// 用户 2026-11-17 裁定（待裁定 A8）：
    ///  · 「行动：」是**常规写法**——所有非快速行动都这么印，**不是**"手牌发动能力"、也不是排版笔误。
    ///  · 门禁＝**与角色行动效果同一档**（行动窗口、非快速、堆叠需空），结算时**结算行动内容**。
    ///    事务牌的缺省档（`PlayerCardData.LimitToActionPhaseOnly=false` ⇒ A档）恰好就是这一档，
    ///    故本卡**不声明** `PlayTiming.Response`（那是快速行动的 C 档）、也不动 `LimitToActionPhaseOnly`。
    ///    先例：JZ067 失忆「行动：目标玩家随机选择一张手牌…」同样按 `OnSorceryCast` 结算。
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

            // ② 行动：目标玩家弃两张手牌（事务牌打出即结算；门禁＝角色行动效果同一档）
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
                FaqNote = "「行动：」＝常规（非快速）行动，按行动窗口打出并结算行动内容；"
                    + "目标玩家由**该玩家本人**选两张手牌弃掉。",
            });
        }
    }
}
