using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// 借阅＝结附目标角色；收藏＝结附本方秘社。打出模式沿用 JC082 的 PlayChoice。
    /// 用户 2026-11-12 暂定：古卷因宿主闪烁而进入墓地时触发，改为收藏，然后抓两张牌。
    /// 不改变闪烁消灭宿主附属的通用规则；本卡真实进入墓地之后才入栈。
    /// </summary>
    public static class JZ007_zhoufagujuan_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ007_zhoufagujuan", Build);

        private static void Build(PlayerCardData data)
        {
            data.PlayChoice = true;
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ007_2_CollectAfterHostFlicker",
                CardText = "触发：当咒法古卷因受此结附的角色闪烁而进入墓地时，将咒法古卷改为收藏，然后抓两张牌。",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.Graveyard,
                EventCardMustBeSelf = true,
                EnterGraveyardByHostFlickerOnly = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Attach, Args = new Array<string> { "本方秘社" } },
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "2" }, ThenDependent = true },
                },
                RequireSourceVersionUnchanged = true,
                Duration = "瞬时",
                FaqNote = "2026-11-12 暂定口径：闪烁消灭古卷，进墓地后产生触发；收藏是从墓地结附于本方秘社。"
                    + "普通潜伏/普通消灭不触发；来源状态变化则失效；收藏未完成不执行然后抓牌。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ007_3_ActivatePredict1",
                CardText = "行动1，横置：预测1。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 1,
                Forced = false,
                Condition = new EffectCondition { Predicate = "HostIsCouncil" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "仅收藏状态（结附秘社）具有本行动；横置本附属并支付1均在入堆叠前完成。",
            });
        }
    }
}
