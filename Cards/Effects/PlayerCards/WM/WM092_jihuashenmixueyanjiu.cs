using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// 已实现秘密计划、可推进、牺牲后按死亡标志快照登记本回合下一次隐秘对抗加值，以及秘密态被敌方检视或消灭抓两张。
    /// 原语已接线，人工验收状态以逐效果台账为准。
    /// </summary>
    public static class WM092_jihuashenmixueyanjiu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM092_jihuashenmixueyanjiu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM092_4_NextDuelBonus", Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速行动", ActivateCondition = "牺牲本卡",
                CardText = "快速行动，牺牲计划：神秘学研究：本回合的下一次隐秘对抗中你获得+X，X等于本附属上的推进标志数量。",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.NextSecretDuelBonus,
                    PerTargetValueExpr = "计数:死亡标志:推进标志:自身", Args = new Array<string> { "$X" } } },
            });
            data.EffectDataList.Add(SecretInspectedOrDestroyed("WM092_5_Inspect", EffectTiming.OnInspected));
            data.EffectDataList.Add(SecretInspectedOrDestroyed("WM092_5_Destroy", EffectTiming.OnDestroyed));
            // 「结附于本方秘社」
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Council,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
            };

            // 【隐秘】秘密计划（背面朝上结附在秘社上打出，效果照常生效）＋仅在有【隐秘】标志时允许秘密打出
            data.SecretPlan = true;
            data.SecretPlanNeedsCovertMark = true;

            // 可推进（`TurnManager.AdvancePlan` 的唯一判据）
            data.CanAdvance = true;
        }

        private static EffectData SecretInspectedOrDestroyed(string id, EffectTiming timing) => new EffectData
        {
            EffectId = id, Timing = timing, EventFaceDownOnly = true, EventCausedByEnemy = true,
            TriggerCovertMode = CovertTriggerMode.Either, EventCardMustBeSelf = true,
            CardText = "秘密计划触发：当计划：神秘学研究在秘密状态被敌方玩家检视或消灭时，你抓两张牌。",
            Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
            Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "2", "自己" } } },
        };
    }
}
