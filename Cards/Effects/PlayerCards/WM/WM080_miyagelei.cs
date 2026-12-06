using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM080 米娅·格雷（角色 / 人类·宿主 / 费用 3 / 防御 2 / 子卡名：失眠症患者）。
    ///
    /// 卡文：**迟缓　快速行动，横置：将另一个位于本地区，且具有魔法领域图标的目标角色封印在米娅·格雷上。
    ///        准备步骤强制触发：若其上封印有卡牌，对米娅·格雷造成1点创伤。**
    ///
    /// 落地要点：
    ///  · 「迟缓」＝持续关键字授予（`KeywordEffects.Slow()`，消费点 `SlowKeywordRule`）；
    ///  · 「快速行动，横置」＝`CharacterActivated` ＋ `ActivateWindow="快速"` ＋ `ActivateCondition="横置本角色"`，
    ///    **没有费用数字** ⇒ `Cost = 0`（与 WM003 的「快速行动5」区分：那是 `Cost = 5`）；
    ///  · 「封印在**米娅·格雷**上」＝`Seal{被封印者="目标", 宿主="自身"}`；
    ///  · 「**另一个**…角色」⇒ `CanTargetSelf = false`（缺省即 false，此处显式写出以免被后人"统一"成 true）；
    ///  · 「具有**魔法领域图标**」＝`TargetRestriction.HasMagicDomainIcon`（读实例 `MagicDomains`，回退模板，
    ///    `-1` 哨兵＝无领域）；
    ///  · 「准备步骤**强制**」＝`OnTurnStarted` ＋ `Forced = true`；
    ///  · 「**若其上封印有卡牌**」＝结算期条件谓词 `封印数至少`（Param＝张数下限）。
    ///    不能用 `封印有`：那条读的是**指定卡名**（LC015 口径），`Param` 空会 fail-closed 恒不满足；
    ///  · 「对**米娅·格雷**造成1点创伤」＝`DealDamage{"1","创伤","自身"}`——`Args` 里的 `"自身"`
    ///    是本批给 `DealDamage` 补的**自伤目标**通道（此前该动作只认 `target`，自伤无路可走）。
    /// </summary>
    public static class WM080_miyagelei_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM080_miyagelei", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 迟缓（关键字，无前提）
            var slow = KeywordEffects.Slow();
            slow.EffectId = "WM080_1_Slow";
            slow.CardText = "迟缓";
            slow.FaqNote = "本卡以**横置**状态进场（`SlowKeywordRule` 在进场唯一出口消费）。";
            data.EffectDataList.Add(slow);

            // ② 快速行动，横置：把另一个本地区、带魔法领域图标的角色封印在本卡上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM080_2_QuickSealLocalDomainCharacter",
                RequireSourceVersionUnchanged = true,
                CardText = "快速行动，横置：将另一个位于本地区，且具有魔法领域图标的目标角色封印在米娅·格雷上。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                Cost = 0,                       // 卡文「快速行动」后没有数字 ⇒ 无费用（不是"快速行动0"
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = false,      // 「另一个」
                    IsLocalZone = true,         // 「位于本地区」
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.HasMagicDomainIcon,   // 「具有魔法领域图标」
                    },
                },
                Actions = new Array<EffectAction>
                {
                    // 被封印者＝目标角色；宿主＝本卡自己
                    new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "目标", "自身" } },
                },
                Duration = "瞬时",
                FaqNote = "横置本卡：把本地区另一个带魔法领域图标的角色封在本卡上（封印不改变该角色的控制权与在场状态）。"
                        + "「快速行动」＝有优先权即可发动，不限于自己的行动阶段。",
            });

            // ③ 准备步骤强制触发：其上有封印牌 ⇒ 本卡受 1 点创伤
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM080_3_PrepareTraumaIfSealed",
                RequireSourceVersionUnchanged = true,
                CardText = "准备步骤强制触发：若其上封印有卡牌，对米娅·格雷造成1点创伤。",
                Timing = EffectTiming.OnTurnStarted,   // 准备步骤（先例 WM028 / WM049）
                Forced = true,                         // 卡文「强制」
                Condition = new EffectCondition { Predicate = "封印数至少", Param = "1" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // Args[2]＝"自身" ⇒ 伤害落在本卡（DealDamage 的自伤通道）
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1", "创伤", "自身" } },
                },
                Duration = "瞬时",
                FaqNote = "每回合准备步骤检查一次：只要本卡上还封着牌就吃 1 点创伤（强制，无放弃窗口）。",
            });
        }
    }
}
