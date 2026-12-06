using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 N】2026-11-17 —— 关键词前提（【暴露】/无条件）与"封印/自伤"：
    ///
    ///  · WM029-1「公开」＝无条件 `KeywordEffects.Public()`。
    ///    ②③ 曾标 ⛔（"缺逐卡条件的持续/群体授予"），2026-11-28·D04 已转正
    ///    （`SelfHasAnyCounter`／`SelfHasSealedCards` 前提 ＋ `Gain` 的逐卡条件群体主体），
    ///    行为级用例在 `WmD04D07GrantTests`，本类不重复。
    ///  · WM040-1「【暴露】公开」＝**条件授予**（`PrereqSpec{CouncilMark,暴露,1}`），不是无条件；
    ///    WM040-2「【暴露】机动」＝机动是**触发式**能力 ⇒ 前提只能走收集期条件 `CouncilMarkAtLeast`。
    ///  · WM080 迟缓／「快速行动，横置」（无费用数字 ⇒ `Cost=0`）／封印宿主＝自身／
    ///    「另一个…具有魔法领域图标」＝`CanTargetSelf=false`＋`HasMagicDomainIcon`；
    ///    准备步骤强制触发用**新谓词** `封印数至少`（`封印有` 要求卡名，不能用于"有牌就行"）＋
    ///    `DealDamage{"1","创伤","自身"}`（本批新加的**自伤目标**通道）。
    ///  · WM095「传闻」＝持续授予关键词（不重复塞 `KeywordEffects.Famous()`）；
    ///    「结附于本方秘社」＝`TargetRules`（空表 ⇒ 整张卡打不出）。
    /// </summary>
    public class WMCardBatchNTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/WM/";

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static bool HasRestriction(TargetSpec spec, TargetRestriction r)
        {
            if (spec?.Restrictions == null) return false;
            foreach (var x in spec.Restrictions) if (x == r) return true;
            return false;
        }

        private static bool HasGrant(EffectData e, string kind, string value)
        {
            if (e?.ContinuousGrants == null) return false;
            foreach (var g in e.ContinuousGrants)
                if (g != null && g.Kind == kind && g.Value == value) return true;
            return false;
        }

        /// <summary>WM080：迟缓／快速行动横置封印／准备步骤强制自伤。</summary>
        [Scenario("SCN-WM080-WIRING-A6B495470F")]
        [Scenario("SCN-WM080-WIRING-11AB8F1B60")]
        [Scenario("SCN-WM080-WIRING-6064767E99")]
        public void TestWM080_封印与准备步骤自伤()
        {
            var tmpl = Load("WM080_miyagelei");

            var slow = Find(tmpl, "WM080_1_Slow");
            Assert.IsNotNull(slow, "「迟缓」必须存在");
            Assert.IsTrue(HasGrant(slow, "Keyword", "迟缓"), "迟缓＝持续授予关键字");

            var seal = Find(tmpl, "WM080_2_QuickSealLocalDomainCharacter");
            Assert.IsNotNull(seal, "快速行动封印必须存在");
            Assert.AreEqual(EffectTiming.CharacterActivated, seal.Timing, "「快速行动，横置」＝角色激活能力");
            Assert.AreEqual("快速", seal.ActivateWindow, "「快速行动」＝快速窗口");
            Assert.AreEqual("横置本角色", seal.ActivateCondition, "「横置」是发动条件");
            Assert.AreEqual(0, seal.Cost, "卡文「快速行动」后无数字 ⇒ 无费用");
            Assert.AreEqual(TargetKind.Character, seal.Target?.Kind, "目标是角色");
            Assert.IsTrue(seal.Target.IsLocalZone, "「位于本地区」");
            Assert.IsFalse(seal.Target.CanTargetSelf, "「另一个」⇒ 不能选自己");
            Assert.IsTrue(HasRestriction(seal.Target, TargetRestriction.HasMagicDomainIcon), "「具有魔法领域图标」");
            Assert.AreEqual(ActionVerb.Seal, seal.Actions[0].Verb, "「封印」＝Seal");
            Assert.AreEqual("目标", seal.Actions[0].Args[0], "被封印者＝目标角色");
            Assert.AreEqual("自身", seal.Actions[0].Args[1], "宿主＝米娅·格雷自己");

            var prep = Find(tmpl, "WM080_3_PrepareTraumaIfSealed");
            Assert.IsNotNull(prep, "准备步骤触发必须存在");
            Assert.AreEqual(EffectTiming.OnTurnStarted, prep.Timing, "「准备步骤」＝OnTurnStarted");
            Assert.IsTrue(prep.Forced, "「强制」");
            Assert.AreEqual("封印数至少", prep.Condition?.Predicate, "「其上封印有卡牌」＝数量谓词（不是要求卡名的『封印有』）");
            Assert.AreEqual("1", prep.Condition?.Param, "下限 1 张");
            Assert.AreEqual(ActionVerb.DealDamage, prep.Actions[0].Verb, "「造成1点创伤」＝DealDamage");
            Assert.AreEqual("1", prep.Actions[0].Args[0], "1 点");
            Assert.AreEqual("创伤", prep.Actions[0].Args[1], "是创伤不是伤害");
            Assert.AreEqual("自身", prep.Actions[0].Args[2], "对米娅·格雷自己（自伤通道）");
        }

        /// <summary>WM095：传闻＋结附本方秘社。</summary>
        [Scenario("SCN-WM095-WIRING-85A8C15961")]
        public void TestWM095_传闻与结附本方秘社()
        {
            var tmpl = Load("WM095_wuyediantai");

            Assert.IsNotNull(tmpl.TargetRules, "「结附于本方秘社」必须由打出目标规则承担");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "只允许一个结附目标");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "结附目标是秘社");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "「本方」秘社");

            var famous = Find(tmpl, "WM095_1_Famous");
            Assert.IsNotNull(famous, "传闻必须存在");
            Assert.AreEqual(EffectTiming.Continuous, famous.Timing, "传闻＝持续授予（不是触发模板另塞一份）");
            Assert.IsTrue(HasGrant(famous, "Keyword", FamousKeywordRule.Keyword), "授予的是「传闻」关键词");
            Assert.AreEqual(ZoneScope.AttachTarget, famous.Scope, "附属常驻结附 ⇒ 生效区＝结附区");
        }

        /// <summary>WM029：公开（无条件）。</summary>
        [Scenario("SCN-WM029-WIRING-3A48C9358C")]
        public void TestWM029_公开()
        {
            var tmpl = Load("WM029_beixiepodezhengyao");
            var pub = Find(tmpl, "WM029_1_Public");
            Assert.IsNotNull(pub, "「公开」必须存在");
            Assert.IsNull(pub.PrereqSpec, "卡文没有【暴露】/【隐秘】前缀 ⇒ 无条件，不挂前提");
            Assert.IsTrue(HasGrant(pub, "Keyword", "公开"), "授予「公开」");
        }

        /// <summary>WM040：【暴露】公开＝条件授予；【暴露】机动＝收集期条件。</summary>
        [Scenario("SCN-WM040-WIRING-3E2CBBE3C3")]
        [Scenario("SCN-WM040-WIRING-EBBDE4DA06")]
        public void TestWM040_暴露前缀的两条落地()
        {
            var tmpl = Load("WM040_xinlishenchaweiyuan");

            var pub = Find(tmpl, "WM040_1_ExposedPublic");
            Assert.IsNotNull(pub, "【暴露】公开必须存在");
            Assert.IsNotNull(pub.PrereqSpec, "【暴露】＝条件授予，不能无条件");
            Assert.AreEqual(PrereqKind.CouncilMark, pub.PrereqSpec.Kind, "前提是秘社标志");
            Assert.AreEqual(CouncilMarks.Exposed, pub.PrereqSpec.Param, "标志是【暴露】");
            Assert.AreEqual(1, pub.PrereqSpec.Amount, "至少 1 个");
            Assert.IsTrue(HasGrant(pub, "Keyword", "公开"), "满足时授予「公开」");

            var man = Find(tmpl, "WM040_2_ExposedManeuver");
            Assert.IsNotNull(man, "【暴露】机动必须存在");
            Assert.AreEqual("CouncilMarkAtLeast", man.Condition?.Predicate, "机动是触发式 ⇒ 前提走收集期条件");
            Assert.AreEqual("暴露,1", man.Condition?.Param, "条件＝本方秘社【暴露】≥1");
        }
    }
}
