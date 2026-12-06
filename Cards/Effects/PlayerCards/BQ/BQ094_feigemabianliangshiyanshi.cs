using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ094 费格马变量实验室（附属 / 设施·研究 / 费用 3 / 方碑序列 / 副名：圣甲虫产业）。
    /// 卡文：**非资产　结附于目标地区
    ///        强制触发：每当一个本地区的本方角色死亡时，在受此结附的地区上放置一个本方势力标记。
    ///        能力图标：［白眼］**
    ///
    /// 实现要点：
    ///  · `.tres` 已含 `FirstStrikeInvestigation = 1`，切勿再以持续效果重复授予［白眼］（否则先手调查双算）。
    ///  · 打出目标：`TargetRule.Make(TargetKind.Area)`（结附于目标地区）。
    ///  ① 非资产：`KeywordEffects.NonAsset()`。
    ///  ② 强制触发：`Timing = OnCardDied` ＋ `Scope = ZoneScope.AttachTarget` ＋ `Forced = true`
    ///     ＋ `EventCardRelation = "本方"` ＋ `EventCardFilter = "类别:角色"` ＋ `EventCardSameAreaAsSelf = true`，
    ///     动作 `PlaceToken{"势力标志","1"}`（结附地区附属的 `ZoneDetailId` 即受此结附的地区）。
    /// </summary>
    public static class BQ094_feigemabianliangshiyanshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ094_feigemabianliangshiyanshi", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附于目标地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ094_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 强制触发：本地区本方角色死亡 → 在受此结附的地区放置 1 个本方势力标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ094_2_ForcedPlaceTokenOnLocalAllyDied",
                CardText = "强制触发：每当一个本地区的本方角色死亡时，在受此结附的地区上放置一个本方势力标记。",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AttachTarget,
                Forced = true,
                EventCardRelation = "本方",
                EventCardFilter = "类别:角色",
                EventCardSameAreaAsSelf = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅响应受结附地区内的本方角色死亡（敌方角色或外地区角色死亡不触发）；印刷［白眼］由 `.tres` 的 `FirstStrikeInvestigation = 1` 提供。",
            });
        }
    }
}
