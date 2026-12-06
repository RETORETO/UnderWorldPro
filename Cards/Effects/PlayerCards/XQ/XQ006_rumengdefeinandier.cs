using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ006 入梦的费南迪尔 效果（角色，人类/法师，帷幕守望，费用 6）。
    /// 卡文：**领袖 灵体 触发：防止入梦的费南迪尔将受到的所有非战斗伤害。
    /// 进场触发：将目标位于相同地区且已横置的角色封印在本方秘社上。**
    ///
    /// 三段实现：
    ///  · 「领袖」＝ `KeywordEffects.Leader()`（既有词条）；
    ///  · 「灵体」＝ `ContinuousGrants{Kind="Keyword", Value="灵体"}`（既有词条，消费点 `DamageRules`）；
    ///  · 「防止…受到的所有**非战斗**伤害」＝ **持续型**静止规则 `StaticKind.PreventNonCombatDamage`（本批新增）：
    ///    卡文用的是"触发："前缀，但它防的是"接下来会被打的伤害"，属**替代式/常驻**语义——
    ///    写成一次性触发只会防住结算那一瞬间。故按持续规则实现（`Timing = Continuous`），
    ///    离场/失效由 `SetStaticRuleRegistrations(active:false)` 注销。
    ///    伤害维度由 `CardManager.CurrentDamageIsCombat` 提供（唯一置位点＝`CombatManager` 的战斗伤害分配），
    ///    ⇒ **战斗伤害照常落地**，效果伤害/扣防御类伤害被防止；**创伤不是伤害**（13.1），本规则也不防。
    ///  · 「进场触发：将目标位于相同地区且已横置的角色封印在本方秘社上」＝ `EnterTrigger`
    ///    ＋ 目标 `Character` ＋ `Restrictions{LocalZone, Tapped}` ＋ `Seal{"目标","本方秘社"}`
    ///    （宿主令牌 `本方秘社` 为本批新增：取来源卡控制者的秘社卡实例）。
    /// </summary>
    public static class XQ006_rumengdefeinandier_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ006_rumengdefeinandier", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 领袖（词条）
            var leader = KeywordEffects.Leader();
            leader.EffectId = "XQ006_A_Leader";
            data.EffectDataList.Add(leader);

            // ② 灵体（词条）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ006_B_Spirit",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
            });

            // ③ 非战斗伤害防止（持续规则）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ006_1_PreventNonCombatDamage",
                Timing = EffectTiming.Continuous,          // ⚠ 登记表类规则必须 Continuous
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "入梦的费南迪尔受到的非战斗伤害被防止",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.PreventNonCombatDamage },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "触发：防止入梦的费南迪尔将受到的所有非战斗伤害。",
                FaqNote = "只防止**非战斗**伤害：战斗对抗分配的伤害照常落地；创伤不是伤害，也不在防止范围内。",
            });

            // ④ 进场触发：把"同地区且已横置的角色"封印到本方秘社上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ006_2_SealTappedCharacterOntoCouncil",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    // 判据㉕：卡文没写"其他/另一个" ⇒ 默认允许取自身；"防自伤"靠下面的 `Tapped` 筛选
                    // （本卡进场时是**未横置**的，根本进不了候选），不靠 `CanTargetSelf=false`。
                    CanTargetSelf = true,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.LocalZone,   // 卡文"位于**相同地区**"
                        TargetRestriction.Tapped,      // 卡文"**已横置**的角色"
                    },
                },
                Actions = new Array<EffectAction>
                {
                    // Args：[被封印者, 宿主]——宿主令牌「本方秘社」＝来源卡控制者的秘社卡（本批新增）
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "目标", "本方秘社" },
                    },
                },
                Duration = "瞬时",
                CardText = "进场触发：将目标位于相同地区且已横置的角色封印在本方秘社上。",
                FaqNote = "进场时只能选本地区**已横置**的角色；封印在本方秘社上（被封印者离场/秘社封印牌处理走既有规则）。",
            });
        }
    }
}
