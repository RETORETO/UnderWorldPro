using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC009 辟邪十字架：打出时对僧侣宿主减费2；结附宿主死亡触发。
    /// R20：不再要求牺牲本卡。询问是否将死亡宿主移回原地区，选是则由死亡前控制者操控并横置。
    /// 触发选择者、拥有者与宿主死亡前控制者分别处理；死亡后的上下文版本锁拒绝新身份。
    /// </summary>
    public static class LC009_bixieshizijia_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC009_bixieshizijia", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标＝任意角色（卡文「结附于目标角色」，不限定子类别/阵营）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
            };

            // ① 条件式减费：结附目标是僧侣 ⇒ 费用 -2（打出时已选定的目标，不另行绑定）
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.ConditionalDiscount,
                Mandatory = false,                       // 「若…则减」；不满足＝全额支付，永不阻塞
                ConditionSubCategory = "僧侣",
                DiscountAmount = 2,
            };
            data.ExtraCostDescription = "若结附的目标是僧侣角色，则所需费用减少2";
            data.IsExtraCostMandatory = false;

            // ② + ③ 宿主死亡触发
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC009_2_HostDiedRevive",
                CardText = "触发：当受此结附的角色死亡时，你可以将该角色移回场上，置于其之前所在的地区并横置。",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AttachTarget,          // 结附于角色时生效
                Forced = false,                          // 「你可以…」＝非强制
                EventCardIsAttachHost = true,            // 事件卡＝**本卡的结附宿主**（不是本卡自己）
                TargetIsEventCard = true,                // 作用对象就是那个死掉的宿主
                Condition = new EffectCondition { Predicate = "Always", AskBranch = true,
                    AskPrompt = "是否将该角色移回场上？", AskYesLabel = "是", AskNoLabel = "否" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = false,              // 不选目标：只认引发事件的宿主
                },
                Actions = new Array<EffectAction>
                {
                    // R20：意愿在Condition.AskBranch中处理；回场不再支付牺牲。
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "争夺区", "正面", "死亡前控制者", "死亡地" },
                        ThenDependent = false,
                    },
                    // 「并横置」
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        Args = new Array<string> { "目标" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "宿主死亡时才会触发（本卡随宿主一并进墓地，但触发在死亡广播那一刻已经成立）；"
                        + "R20：不要求牺牲本卡；选择是否回场。复活落点是宿主**死亡时所在的地区**（死亡地快照），回场后**横置**。"
                        + "选否 ⇒ 不回场。",
            });
        }
    }
}
