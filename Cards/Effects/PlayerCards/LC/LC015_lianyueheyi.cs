using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC015 莲月合一：结附于本方秘社，唯一、永恒、屏障。
    /// R24：一条强制进场能力，非目标扫描本方场上的江莲和江月并封印在本卡上。
    /// 集合复用AllInArea+AllAreas，不创建目标、不询问是否封印，不改变正常触发排序。
    /// 封印江莲时法术/阴免费用与忠诚；准备步骤封印有江月时回收墓地所有法术/阴。
    /// </summary>
    public static class LC015_lianyueheyi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC015_lianyueheyi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 打出目标：仅本方秘社（"结附于本方秘社"）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ② 永恒（关键词，替代式）：只在"已置入场中"时保护；卡在堆叠/手牌/墓地时不受保护
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC015_1_Eternal",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AttachTarget,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.Eternal, Param = "" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "永恒：若此卡已置入场中，不会因任何能力置入墓地（但此卡在堆叠中可被抹除现实指定）。",
                FaqNote = "替代式：进墓地的收口处直接拦下（留在原处），不广播死亡、不重置状态。",
            });

            // ③ 屏障（持续关键字）
            var barrier = KeywordEffects.Barrier();
            barrier.EffectId = "LC015_2_Barrier";
            barrier.Scope = ZoneScope.AttachTarget;    // 结附于秘社时生效（不在争夺区）
            data.EffectDataList.Add(barrier);

            // R24：同一原文段，一条强制、非目标群体扫描。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC015_3_SealJiangLianAndYue",
                RequireSourceVersionUnchanged = true,
                Timing = EffectTiming.EnterTrigger,
                Forced = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character, NeedsSelection = false,
                    AllAreas = true, MassMode = MassMode.AllInArea,
                    Filter = "名称:江莲,江月",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "目标", "自身" } },
                },
                Duration = "瞬时",
                CardText = "进场强制触发：将名为江莲和名为江月的本方角色封印在莲月合一上。",
                FaqNote = "R24：直接扫描本方符合名称的角色，不取目标，不询问是否封印。",
            });

            // ⑤ 持续：江莲在其上 ⇒ 法术/阴牌免付费、免忠诚（静态授权，判定在 SorceryFreeCastRule）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC015_5_FreeSpellAndShadowWithJiangLian",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AttachTarget,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.FreeCastSpellAndShadow, Param = "" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：若江莲封印在其上，你所打出的法术牌和阴牌不需要支付费用，也不需符合忠诚需求。",
                FaqNote = "两项**同时**免除（免付费＋免忠诚）；前提是‘江莲’确实封印在本卡上，江莲离场即失效。",
            });

            // ⑥ 准备步骤触发：江月在其上 ⇒ 墓地所有法术/阴牌入手
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC015_6_ReturnSpellsOnPrepareStep",
                Timing = EffectTiming.OnTurnStarted,
                Forced = false,
                Condition = new EffectCondition { Predicate = "封印有", Param = "江月", PredicateAtTriggerOnly = true },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.TakeAllMatchingFromGraveyard,
                        Args = new Array<string> { "子类别:法术,阴", "自己" },
                    },
                },
                Duration = "瞬时",
                CardText = "准备步骤触发：若江月封印在其上，将你墓地中的所有法术牌和阴牌置于你的手中。",
                FaqNote = "‘所有’⇒ 有几张拿几张；墓地 0 张也合法（不报错、不中断后续）。",
            });
        }
    }
}
