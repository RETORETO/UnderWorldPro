using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ041 衰败之环 效果（附属，`Cost = 1`）。
    /// 卡文：**结附于目标角色** 进场触发：预测2。 触发：**每当受到此结附的角色受到伤害时**，
    ///       对该角色额外造成1点创伤。
    ///
    /// ① 结附目标 ＝ `TargetRule.Make(TargetKind.Character)`（不筛子类别/阵营）。
    ///
    /// ② 「进场触发：预测2」＝ `EnterTrigger` + `Predict{"2"}`，`Forced=false`
    ///   （卡文只写"触发："，未写"强制/必须"）。附属进场同样会广播 `EnterTrigger`
    ///   （`ZoneManager.MoveToAttachedZone` → `EnterTrigger`，见 `CardManager` 注释）。
    ///
    /// ③ 「每当**受到此结附的角色**受到伤害时」＝ 时机 `OnDamaged`（唯一发点
    ///   `TriggerEmitPoints.OnDamagedOrTrauma`，`SourceCard/ContextCard` 均为被伤害的那张卡）
    ///   ＋ 门禁 `EventCardIsAttachHost`（收集阶段判 `self.AttachedTo == 事件卡`）。
    ///   ⚠ 不能写 `EventCardMustBeSelf`（那是"本卡自己受伤"），也不能靠 `EventCardFilter` 近似
    ///   （宿主是"任意角色"，筛不出来）——LC009 踩过同类坑。
    ///   ⚠ 只用 `OnDamaged`，**不含 `OnTrauma`**：卡文写的是"受到**伤害**"；
    ///   本卡追加的那 1 点恰恰是**创伤**（创伤不会再触发自己，故不会自激循环）。
    ///
    /// ④ 「对该角色额外造成1点创伤」＝ `DealDamage{"1","创伤"}`（`Args` 含"创伤" ⇒ `isTrauma:true`）
    ///   ＋ `TargetIsEventCard = true`（作用对象就是引发事件的那张卡，不需选目标）。
    /// </summary>
    public static class JZ041_shuaibaizhihuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ041_shuaibaizhihuan", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
            };

            // ② 进场触发：预测2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ041_1_PredictTwoOnEnter",
                CardText = "进场触发：预测2。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AttachTarget,        // 结附类卡：生效区＝结附落点（与 LC009 同款）
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "2" } },
                },
                Duration = "瞬时",
                FaqNote = "结附落地时预测 2。",
            });

            // ③ 宿主受伤 → 额外 1 点创伤
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ041_2_ExtraTraumaOnHostDamaged",
                CardText = "触发：每当受到此结附的角色受到伤害时，对该角色额外造成1点创伤。",
                Timing = EffectTiming.OnDamaged,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                EventCardIsAttachHost = true,          // "**受到此结附的角色**"受伤
                TargetIsEventCard = true,              // 作用对象＝受损的宿主，不需选目标
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        Args = new Array<string> { "1", "创伤" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "宿主每受到一次伤害（非创伤）就额外吃 1 点创伤；创伤本身不再触发本条。",
            });
        }
    }
}
