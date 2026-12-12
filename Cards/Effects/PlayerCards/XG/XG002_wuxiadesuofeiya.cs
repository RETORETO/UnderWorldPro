using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG002 无瑕的索菲娅 效果（角色，圣贤；法师系）。
    /// 卡文：**【暴露】领袖　触发：当你打出一张法术牌时，将其复制并进入堆叠，你可以为之选择新目标。
    ///        快速行动，弃一张法术牌：无瑕的索菲娅获得屏障直到回合结束，将其横置。**
    ///
    /// 三条能力分别声明：
    ///  ① 【暴露】领袖 —— 持续授予 `Keyword=领袖` ＋ `PrereqSpec=CouncilMark(暴露,1)`
    ///     （写法与 CQ037「【隐秘】领袖」同源，只换标志名；`LeaderRule.IsLeader` 已读前提，见 NP42）。
    ///  ③ 快速行动，弃一张法术牌：屏障到回合结束 ＋ 横置自身 ——
    ///     `ActivateWindow="快速行动"`（快速档由 `ActivateEligibility.IsQuickActionWindow` 分类，别裸判字符串）；
    ///     代价＝`CardCost{FromZone="手牌", HostSelf=false, Count=1, AsDiscard=true,
    ///     Filter="子类别:法术"}`（`CardCostSpec.Filter` 早早就是 `DeckSearchFilter` 语法，
    ///     故 `NP55` 无需新增字段）；动作＝`Gain{"屏障","1","自身"}`（`Duration="直到回合结束"`）→ `Tap{"自身"}`。
    ///
    /// ② 打出本方法术时捕获结算快照，普通触发结算后可重选目标并加入独立效果条目。
    /// </summary>
    public static class XG002_wuxiadesuofeiya_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG002_wuxiadesuofeiya", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG002_1_LeaderIfExposed",
                CardText = "【暴露】领袖",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【暴露】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
                ContinuousEffect = "领袖",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = LeaderRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "秘社上有【暴露】标志时才有领袖；标志消失即失去（领袖上限在进场时判，见 LeaderRule）。",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG002_2_CopyPlayedSpell",
                Timing = EffectTiming.OnCardPlayed,
                Scope = ZoneScope.AreaZone,
                CardText = "触发：当你打出一张法术牌时，将其复制并进入堆叠，你可以为之选择新目标。",
                EventCardFilter = "类别:事务;子类别:法术",
                FaqNote = "复制限法术事务。法术附属可用于第三项弃牌代价，但不会复制。",
                EventCardRelation = "本方",
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.CopyPlayedSpell } },
            });

            // ③ 快速行动，弃一张法术牌：屏障到回合结束 ＋ 横置自身
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG002_3_BarrierByDiscardingSpell",
                CardText = "快速行动，弃一张法术牌：无瑕的索菲娅获得屏障直到回合结束，将其横置。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速行动",
                Cost = 0,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    HostSelf = false,                      // 取控制者的手牌，不是"本卡封印的牌"
                    Count = 1,
                    Mandatory = true,                      // 没有法术牌可弃 ⇒ 不能发动
                    AsDiscard = true,                      // 走唯一弃牌出口（广播 OnDiscard）
                    Filter = "子类别:法术",        // 含法术附属，候选与权威复检同源
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "自身" } },
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "自身" } },
                },
                Duration = "直到回合结束",
                FaqNote = "门槛＝手里有法术牌（弃一张作代价）；先获得屏障再横置自身（横置是效果不是代价）。",
            });
        }
    }
}
