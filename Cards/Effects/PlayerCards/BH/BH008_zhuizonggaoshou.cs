using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH008 追踪高手（角色 / 人类·猎手 / 猎魔人 / 费用 2 / 红忠诚 1 / 战力 1 / 势力 1 / 防御 1）。
    ///
    /// 卡文：**【先手】机动
    ///        触发：当一个敌方角色或暗藏者移动时，在其上放置一个锁定标志，追踪高手获得［黑眼］直到回合结束。**
    ///
    /// 落地十问要点：
    ///  · ①「【先手】机动」＝ `Continuous` ＋ `PrereqSpec{ Kind = PrereqKind.FirstPlayerMark }` ＋
    ///    `ContinuousGrants[{ Kind = "Keyword", Value = "机动", Amount = 1 }]`：
    ///      - 带有 `PrereqSpec` ⇒ `HasUnconditionalInherentKeyword("机动") == false`；
    ///      - 当控制者持有先手标志时由 `ReevaluatePrereqs`（含 `TurnManager.NextTurn()` 换先手刷新，C-S6）授予「机动」，
    ///        `TriggerRegistry` 经 `RuntimeTriggerTemplates()["机动"]` 合成对抗前机动触发；失去先手后自动撤销；
    ///  · ②「触发：当一个敌方角色或暗藏者移动时，在其上放置一个锁定标志，追踪高手获得［黑眼］直到回合结束。」：
    ///      - `Timing = EffectTiming.OnMoveOther`（旁观移动，共用 `GameEvent.OnMove`）＋ `OnMoveFromAreaOnly = true`
    ///        （仅匹配地区→另一地区的真实移动，排除手牌/墓地进场）；
    ///      - 事件卡门禁：`EventCardRelation = "敌方"` ＋ `EventCardMustBeCharacterOrCovert = true`（覆盖敌方正面角色与敌方暗藏者，
    ///        排除附属；卡文未限本地区，全场敌方移动均触发）；
    ///      - `TargetIsEventCard = true` ＋ `Target = None`（作用对象即引发移动的事件卡，不弹选目标窗）；
    ///      - 动作 1：`PlaceCounter{"锁定标志", "1", "触发卡"}`（在移动的敌方角色/暗藏者上放置 1 个锁定标志）；
    ///      - 动作 2：`Gain{"黑眼", "1", "自身"}`（`RequireSourceVersionUnchanged = true`，`Duration = "直到回合结束"`，
    ///        追踪高手获得 1 个［黑眼］即 +1 调查至回合结束；两句并列无「然后」，移动卡提前离场不影响自身获得［黑眼］）。
    /// </summary>
    public static class BH008_zhuizonggaoshou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH008_zhuizonggaoshou", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【先手】机动
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH008_1_FirstPlayerManeuver",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "若你具有【先手标志】",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.FirstPlayerMark,
                },
                ContinuousEffect = "【先手】机动",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【先手】机动",
                FaqNote = "仅当控制者具有【先手标志】时具有「机动」；换回合先手切换后由 ReevaluatePrereqs 实时授予/撤销。",
            });

            // ② 触发：当一个敌方角色或暗藏者移动时，在其上放置一个锁定标志，追踪高手获得［黑眼］直到回合结束
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH008_2_LockAndGainEyeOnEnemyMove",
                Timing = EffectTiming.OnMoveOther,
                Scope = ZoneScope.AreaZone,
                OnMoveFromAreaOnly = true,
                EventCardRelation = "敌方",
                EventCardMustBeCharacterOrCovert = true,
                TargetIsEventCard = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "锁定标志", "1", "触发卡" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "黑眼", "1", "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "直到回合结束",
                CardText = "触发：当一个敌方角色或暗藏者移动时，在其上放置一个锁定标志，追踪高手获得［黑眼］直到回合结束。",
                FaqNote = "监听任意地区的敌方角色或暗藏者跨地区移动（不含进场、不含本方移动、不含附属）；"
                        + "在移动者上放置 1 个锁定标志，且追踪高手获得 1 个［黑眼］（+1 调查）至回合结束。",
            });
        }
    }
}
