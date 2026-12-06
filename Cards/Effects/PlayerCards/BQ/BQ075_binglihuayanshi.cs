using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ075 病理化验室（附属 / 设施·研究 / 费用 2 / 圣贤 / 副名：圣甲虫产业）。
    /// 卡文：
    ///   结附于目标地区
    ///   准备步骤触发：若本方墓地有七张或更多牌，抓一张牌。
    ///   手牌触发：当对手的卡牌或能力令你弃掉病理化验室时，你可以将其放置进场，且置于地区一。
    ///
    /// 实现要点：
    ///  · 打出目标：`TargetRule.Make(TargetKind.Area)`（结附于目标地区）。
    ///  ① 准备步骤触发：`OnTurnStarted` ＋ `Scope = ZoneScope.AttachTarget` ＋ `Condition = GraveyardAtLeast("7")`
    ///     ＋ `Forced = false` ＋ `Draw{"1"}`。
    ///  ② 手牌触发（对照 XQ010）：`OnDiscard` ＋ `Scope = ZoneScope.Graveyard` ＋ `EventCardMustBeSelf = true`
    ///     ＋ `Forced = false` ＋ `Condition = DiscardCausedByEnemy`
    ///     ＋ `MoveToZone{"自身", "争夺区", "正面", "", "地区一"}` ＋ `RequireSourceVersionUnchanged = true`。
    ///     `LandMoveToZone` 对地区附属走 `ZoneManager.AttachAndRegister(card, null, area)`，确保以地区附属身份
    ///     结附于地区一（进入 `AttachedZone`）并正常激活附属区效果。
    /// </summary>
    public static class BQ075_binglihuayanshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ075_binglihuayanshi", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附于目标地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // ① 准备步骤触发：若本方墓地有七张或更多牌，抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ075_1_PrepStepDrawIfGraveyardAtLeast7",
                CardText = "准备步骤触发：若本方墓地有七张或更多牌，抓一张牌。",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                Condition = new EffectCondition
                {
                    Predicate = "GraveyardAtLeast",
                    Param = "7",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "结附于地区期间，每回合准备步骤若控制者墓地牌数 ≥ 7，可触发抓 1 张牌；不足 7 张不触发。",
            });

            // ② 手牌触发：当对手的卡牌或能力令你弃掉病理化验室时，你可以将其放置进场，且置于地区一
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ075_2_EnterArea1OnEnemyDiscard",
                CardText = "手牌触发：当对手的卡牌或能力令你弃掉病理化验室时，你可以将其放置进场，且置于地区一。",
                Timing = EffectTiming.OnDiscard,
                Scope = ZoneScope.Graveyard,
                EventCardMustBeSelf = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "DiscardCausedByEnemy" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "自身", "争夺区", "正面", "", "地区一" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅当对手的卡牌或能力令你从手牌弃掉本卡时触发（己方主动弃牌或回合末手牌上限弃牌不触发）；"
                        + "结算时按来源版本锁把本地区附属结附进场于地区一（进入附属区并激活附属区效果）。",
            });
        }
    }
}
