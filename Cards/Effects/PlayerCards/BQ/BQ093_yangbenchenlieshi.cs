using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ093 样本陈列室（附属 / 设施·研究 / 费用 2 / 方碑序列 / 副名：圣甲虫产业）。
    /// 卡文：
    ///   结附于目标地区
    ///   触发：当一个副名为圣甲虫产业的本方附属进场时，将你的牌库顶牌置于墓地。
    ///   触发：当一张角色牌被封印在副名为圣甲虫产业的本方附属上时，该附属获得［黑眼］直到回合结束。
    ///
    /// 实现要点：
    ///  · 打出目标：`TargetRule.Make(TargetKind.Area)`（结附于目标地区）。
    ///  ① 进场触发（遵循 `C-BQ093`：卡文未写「其他」，自身进场亦触发）：
    ///     `EnterTriggerOther` ＋ `Scope = ZoneScope.AttachTarget` ＋ `EventCardRelation = "本方"`
    ///     ＋ `EventCardFilter = "类别:附属;副名:圣甲虫产业"` ＋ `EventCardExcludeSelf = false`
    ///     ＋ `Forced = false` ＋ `MillTopToGraveyard{"1", "自己"}`。
    ///  ② 旁观封印触发：`OnSealedOther` ＋ `Scope = ZoneScope.AttachTarget` ＋ `EventCardFilter = "类别:角色"`
    ///     ＋ `SealedHostKind = TargetKind.Attachment` ＋ `SealedHostRelation = "本方"`
    ///     ＋ `SealedHostFilter = "类别:附属;副名:圣甲虫产业"` ＋ `Forced = false`
    ///     ＋ `Gain{"黑眼", "1", "事件封印宿主"}` ＋ `Duration = "直到回合结束"`（按事件封印宿主版本锁授予，防换版/离场越权）。
    /// </summary>
    public static class BQ093_yangbenchenlieshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ093_yangbenchenlieshi", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附于目标地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // ① 触发：当一个副名为圣甲虫产业的本方附属进场时，将你的牌库顶牌置于墓地（含自身进场）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ093_1_Mill1OnScarabAttachmentEnter",
                CardText = "触发：当一个副名为圣甲虫产业的本方附属进场时，将你的牌库顶牌置于墓地。",
                Timing = EffectTiming.EnterTriggerOther,
                Scope = ZoneScope.AttachTarget,
                EventCardRelation = "本方",
                EventCardFilter = "类别:附属;副名:圣甲虫产业",
                EventCardExcludeSelf = false,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MillTopToGraveyard,
                        Args = new Array<string> { "1", "自己" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "任意本方副名为「圣甲虫产业」的附属进场时（包含样本陈列室自身进场，因卡文未写「其他」）均可触发磨 1；"
                        + "敌方或非圣甲虫产业附属不触发。",
            });

            // ② 触发：当一张角色牌被封印在副名为圣甲虫产业的本方附属上时，该附属获得［黑眼］直到回合结束
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ093_2_GrantBlackEyeToScarabAttachmentOnCharSealed",
                CardText = "触发：当一张角色牌被封印在副名为圣甲虫产业的本方附属上时，该附属获得［黑眼］直到回合结束。",
                Timing = EffectTiming.OnSealedOther,
                Scope = ZoneScope.AttachTarget,
                EventCardFilter = "类别:角色",
                SealedHostKind = TargetKind.Attachment,
                SealedHostRelation = "本方",
                SealedHostFilter = "类别:附属;副名:圣甲虫产业",
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "黑眼", "1", "事件封印宿主" },
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "仅当「角色牌」被封印在「本方副名为圣甲虫产业的附属」上时触发（非角色牌/非圣甲虫产业/敌方附属/角色宿主均不触发）；"
                        + "结算时按事件封印宿主锁为该附属授予［黑眼］（图标与调查属性双通道）直到回合结束。",
            });
        }
    }
}
