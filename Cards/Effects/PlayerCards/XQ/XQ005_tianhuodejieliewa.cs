using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ005 天火的捷列娃 效果（角色，费用 5，人类/法师，调查1 战力2 势力1 防御2）。
    /// 卡文：**领袖** 触发：当天火的捷列娃**或另一个本方法师角色**进场时，横置目标角色。该能力每回合只能发动一次。
    ///
    /// 实现：
    ///  · **领袖** ＝ `KeywordEffects.Leader()`（持续授予 `Keyword=领袖`；`LeaderRule` 负责"同控制者至多 1 个"）。
    ///  · **触发＝旁观进场**（`EffectTiming.EnterTriggerOther`）：卡文明确写「**另一个**本方法师角色进场时」，
    ///    是**旁观**语义——若用 `EnterTrigger`，`TriggerRegistry` 规则 1.6 只收集"事件卡 == 本卡"的效果，
    ///    本卡将**永远收不到**（别人进场时被自身语义规则丢掉）。
    ///  · **事件卡门禁**（`EventCardFilter/Relation/ExcludeSelf`）：卡文「天火的捷列娃**或**另一个本方法师角色」
    ///    ⇒ 筛 `类别:角色;子类别:法师` + `EventCardRelation="本方"`，且 **不要求"另一个"**
    ///    （`EventCardExcludeSelf=false`，因为本卡自己进场也算——它本身就是法师）。
    ///    ⚠ 这里**必须**用收集阶段门禁，不能写成 `Condition` 谓词：谓词在结算时会被重判，
    ///    那时上下文卡已换成"玩家选定的目标"⇒ 收集时 true、结算时 false，整条效果被吞。
    ///  · **目标＝目标角色**：卡文没写"本地区/本方" ⇒ 不筛（用户口径）；未写"另一个" ⇒ `CanTargetSelf=true`
    ///    （与 JC002/JC003 同一约定：卡文不排除自身即可指定自身）。
    ///  · **每回合一次** ＝ `MaxUsesPerTurn = 1`（K23：按"每张卡·每回合·每能力"计数）。
    /// </summary>
    public static class XQ005_tianhuodejieliewa_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ005_tianhuodejieliewa", Build);

        private static void Build(PlayerCardData data)
        {
            var leader = KeywordEffects.Leader();
            leader.EffectId = "XQ005_0_Leader";
            data.EffectDataList.Add(leader);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ005_1_AllyMageEnterTapCharacter",
                Timing = EffectTiming.EnterTriggerOther,   // 旁观进场（另一张卡进场时）
                // 「天火的捷列娃（自身也是法师）或另一个本方法师角色」⇒ 角色 + 法师子类别 + 本方，
                // 且**不排除自身**（EventCardExcludeSelf 缺省 false）
                EventCardFilter = "类别:角色;子类别:法师",
                EventCardRelation = "本方",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = true,                  // 卡文未写"另一个目标"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Tap }
                },
                MaxUsesPerTurn = 1,                        // "该能力每回合只能发动一次"
                CountTriggerUseOnPush = true,
                Duration = "瞬时",
                FaqNote = "本方法师角色（含本卡自身）进场时横置目标角色；每回合只能发动一次。",
            });
        }
    }
}
