using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 I】2026-11-17 —— 四张**整卡新建**：WM001 粗心学生、WM011 亚太区投资部主管、
    /// WM036 烬归烬、WM043 精准打击。
    ///
    /// 本批**没有新增原语**，只把既有通道按卡文接上；四张卡都用到了"容易被写成近似实现"的通道，
    /// 因此每个用例除了验声明，还钉住那条通道的判据：
    ///  · 【黄】是**颜色**忠诚（`AssetLoyaltyAtLeast`），不是领域忠诚；
    ///  · 「你获得1」＝`GrantTemporaryMana`（临时费用池），不是 `Gain`／`PlaceCounter`；
    ///  · 「本方秘社为X」＝谓词 `秘社是`（`Param`＝秘社**卡名**），不是 `秘社组织`／`秘社为`；
    ///  · 「角色**或**暗藏者」＝`Kind=Character` ＋ `KindAlt=Covert`（只写 `Character` 会漏掉全部暗藏者）；
    ///  · 「每位玩家各牺牲一个角色」＝`SacrificeChoice{"角色","每位玩家","任意"}`（口径 A11）。
    /// </summary>
    public class WMCardBatchITests : TestRunner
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

        /// <summary>取"装载了指定关键字的常驻效果"（`ContinuousGrants` 里的 `Keyword` 授予）。</summary>
        private static EffectData FindKeyword(PlayerCardData tmpl, string keyword)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
            {
                if (e?.ContinuousGrants == null) continue;
                foreach (var grant in e.ContinuousGrants)
                    if (grant != null && grant.Kind == "Keyword" && grant.Value == keyword) return e;
            }
            return null;
        }

        // ==================== WM001 粗心学生 ====================

        [Scenario("SCN-WM001-WIRING-2E6687AF8D")]
        [Scenario("SCN-WM001-WIRING-1F13F8CE5F")]
        public void TestWM001_公开关键字与隐秘后续句齐全()
        {
            var tmpl = Load("WM001_cuxinxuesheng");
            Assert.IsNotNull(FindKeyword(tmpl, "公开"),
                "「公开」必须由脚本显式装载（KeyboardEffects.Public），引擎不读卡面文本");
            Assert.AreEqual(3, tmpl.SecretValue, "「隐秘：+3」是卡数据 SecretValue，不是效果条目");
            Assert.IsNotNull(Find(tmpl, "WM001_2_PredictAfterDuelIfYellow"), "隐秘后续句要独立成条");
            Assert.IsNotNull(Find(tmpl, "WM001_4_EnterDrawThenDiscard"), "进场触发要独立成条");
        }

        public void TestWM001_隐秘后续预测1只认资产区黄色()
        {
            var tmpl = Load("WM001_cuxinxuesheng");
            var e = Find(tmpl, "WM001_2_PredictAfterDuelIfYellow");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, e.Timing,
                "「在本次隐秘对抗后」＝OnSecretDuelEnded（含平手，卡侧不写「是否参与」）");
            Assert.AreEqual("AssetLoyaltyAtLeast", e.Condition.Predicate, "资产区图标走 AssetLoyaltyAtLeast");
            Assert.AreEqual("颜色:黄,1", e.Condition.Param, "【黄】是**颜色**忠诚 1 个（不是领域忠诚）");
            Assert.IsFalse(e.Forced, "隐秘段可在触发排序时放弃");
            Assert.AreEqual(ActionVerb.Predict, e.Actions[0].Verb, "动作＝预测");
            Assert.AreEqual("1", e.Actions[0].Args[0], "预测 1 张");

            // 条件真实求值：空资产区不满足，放入一张黄资产后满足
            var g = JzWmFixture.Game();
            var card = JzWmFixture.Field(g, tmpl, 1);
            Assert.IsFalse(JzWmFixture.Condition(g, card, "AssetLoyaltyAtLeast", "颜色:黄,1"),
                "资产区空 ⇒ 条件不成立");
            JzWmFixture.Asset(g, 1, CardColor.Brown, MagicDomain.Blood);
            Assert.IsFalse(JzWmFixture.Condition(g, card, "AssetLoyaltyAtLeast", "颜色:黄,1"),
                "只有血领域资产 ⇒ 仍不成立（颜色与领域不是同一维度）");
            JzWmFixture.Asset(g, 1, CardColor.Yellow);
            Assert.IsTrue(JzWmFixture.Condition(g, card, "AssetLoyaltyAtLeast", "颜色:黄,1"),
                "有一张黄资产 ⇒ 条件成立");
        }

        public void TestWM001_进场触发先抓后弃()
        {
            var tmpl = Load("WM001_cuxinxuesheng");
            var e = Find(tmpl, "WM001_4_EnterDrawThenDiscard");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "「进场触发」＝EnterTrigger");
            Assert.IsFalse(e.Forced,
                "普通进场触发默认可放弃（规则书 8.3.3／十问 §6.4）；卡文没有『强制』字样");
            Assert.AreEqual(2, e.Actions.Count, "抓一张 → 弃一张，两段");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[0].Verb, "第一段是抓牌");
            Assert.AreEqual("1", e.Actions[0].Args[0], "固定抓 1 张（Draw 不是 DrawTo 补到上限）");
            Assert.AreEqual(ActionVerb.Discard, e.Actions[1].Verb, "第二段是弃牌");
            Assert.AreEqual("自己", e.Actions[1].Args[1], "由自己选弃哪张");
            Assert.IsFalse(e.Actions[1].ThenDependent, "抓牌失败不阻断弃牌段（卡文没有「若你如此做」）");
        }

        // ==================== WM011 亚太区投资部主管 ====================

        [Scenario("SCN-WM011-WIRING-35075D5227")]
        public void TestWM011_迟缓与横置获临时费用()
        {
            var tmpl = Load("WM011_yataiqutouzibuzhuguan");
            Assert.IsNotNull(FindKeyword(tmpl, SlowKeywordRule.Keyword),
                "「迟缓」必须由脚本装载（进场即横置，判定收口在 SlowKeywordRule）");

            var e = Find(tmpl, "WM011_2_TapForTemporaryMana");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "角色激活能力");
            Assert.AreEqual("快速", e.ActivateWindow, "「快速行动」＝快速窗口（有优先权即可发动）");
            Assert.AreEqual("横置本角色", e.ActivateCondition, "「横置」是发动代价，不是结算动作");
            Assert.AreEqual(1, e.Actions.Count, "单一动作");
            Assert.AreEqual(ActionVerb.GrantTemporaryMana, e.Actions[0].Verb,
                "「你获得1」＝临时费用池（不是 Gain／PlaceCounter）");
            Assert.AreEqual("1", e.Actions[0].Args[0], "获得 1 点");
        }

        // ==================== WM036 烬归烬 ====================

        [Scenario("SCN-WM036-WIRING-4CA41011FB")]
        public void TestWM036_非资产与计时者放时间标志()
        {
            var tmpl = Load("WM036_jinguijin");
            Assert.IsNotNull(FindKeyword(tmpl, "非资产"), "「非资产」＝KeywordEffects.NonAsset()");
            Assert.AreEqual(2, tmpl.SecretValue, "「隐秘：+2」是卡数据");

            var e = Find(tmpl, "WM036_2_TimeMarkerIfChronologist");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, e.Timing, "「在本次隐秘对抗后」");
            Assert.AreEqual("秘社是", e.Condition.Predicate,
                "「本方秘社为计时者」＝秘社**卡名**谓词（不是秘社组织／秘社为）");
            Assert.AreEqual("计时者", e.Condition.Param, "Param 是秘社卡名");
            Assert.IsFalse(e.Forced, "卡文「你可以」⇒ 可选");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标大类＝角色");
            Assert.AreEqual(TargetKind.Attachment, e.Target.KindAlt, "「或附属」＝KindAlt");
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Actions[0].Verb, "放时间标志");
            Assert.AreEqual("时间标志", e.Actions[0].Args[0], "标志名");
        }

        [Scenario("SCN-WM036-WIRING-B21E8F97AB")]
        public void TestWM036_行动是每位玩家各牺牲一个角色()
        {
            var tmpl = Load("WM036_jinguijin");
            var e = Find(tmpl, "WM036_4_EachPlayerSacrificesCharacter");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡的「行动」＝OnSorceryCast");
            Assert.AreEqual(PlayTiming.MainPhase, e.PlayTiming, "「行动：」＝主阶段");
            Assert.IsFalse(e.Forced,
                "事务结算不参与触发排序；强制性在动作层（SacrificeChoice＋每位玩家），不是 `Forced`");
            Assert.AreEqual(1, e.Actions.Count, "单一动作");
            Assert.AreEqual(ActionVerb.SacrificeChoice, e.Actions[0].Verb, "由玩家自己选＝SacrificeChoice");
            Assert.AreEqual("角色", e.Actions[0].Args[0], "牺牲种类＝角色");
            Assert.AreEqual("每位玩家", e.Actions[0].Args[1], "主体＝每位玩家（口径 A11：先手先选、一起牺牲）");
            Assert.AreEqual("任意", e.Actions[0].Args[2], "地区不限");
        }

        // ==================== WM043 精准打击 ====================

        [Scenario("SCN-WM043-WIRING-F395885064")]
        public void TestWM043_哨兵放锁定标志且目标含暗藏者()
        {
            var tmpl = Load("WM043_jingzhundaji");
            var e = Find(tmpl, "WM043_2_LockMarkerIfSentinel");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, e.Timing, "「在本次隐秘对抗后」");
            Assert.AreEqual("秘社是", e.Condition.Predicate, "秘社**卡名**谓词");
            Assert.AreEqual("哨兵", e.Condition.Param, "Param 是秘社卡名");
            Assert.IsFalse(e.Forced, "卡文「你可以」⇒ 可选");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标大类＝角色");
            Assert.AreEqual(TargetKind.Covert, e.Target.KindAlt,
                "「或暗藏者」＝KindAlt=Covert（只写 Character 会把暗藏者整批挡在候选外）");
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Actions[0].Verb, "放置锁定标志");
            Assert.AreEqual("锁定标志", e.Actions[0].Args[0], "标志名");
        }

        public void TestWM043_快速行动二选一两个模式()
        {
            var tmpl = Load("WM043_jingzhundaji");
            var e = Find(tmpl, "WM043_3_ChooseOne");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡能力");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "「快速行动」＝响应时机");
            Assert.IsNotNull(e.Modes, "「选择一项」＝模式分支（打出前选定，入堆叠后不可改）");
            Assert.AreEqual(2, e.Modes.Count, "两个模式");

            Assert.AreEqual(TargetKind.Covert, e.Modes[0].Target.KindAlt, "模式①目标同样含暗藏者");
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Modes[0].Actions[0].Verb, "模式①＝放锁定标志");

            Assert.AreEqual(TargetKind.Covert, e.Modes[1].Target.KindAlt, "模式②目标同样含暗藏者");
            Assert.IsNotNull(e.Modes[1].Target.Restrictions, "模式②有候选筛选");
            Assert.IsTrue(e.Modes[1].Target.Restrictions.Contains(TargetRestriction.HasCounter),
                "模式②只能选「其上有锁定标志」的卡");
            Assert.AreEqual("锁定标志", e.Modes[1].Target.Param,
                "HasCounter 不做别名，标志名必须与放置端字面一致");
            Assert.AreEqual(ActionVerb.Destroy, e.Modes[1].Actions[0].Verb, "模式②＝消灭");
        }

        [Scenario("SCN-WM043-WIRING-E80C87AD30")]
        [Scenario("SCN-WM043-WIRING-D6A0875C69")]
        [Scenario("SCN-WM043-WIRING-06F67304B3")]
        public void TestWM043_两个模式与缺省路径一致()
        {
            var tmpl = Load("WM043_jingzhundaji");
            var e = Find(tmpl, "WM043_3_ChooseOne");
            // 缺省（modeIndex = -1）走 Target/Actions，必须与 Modes[0] 等价，否则"不选模式"会静默换效果
            Assert.AreEqual(e.Modes[0].Target.Kind, e.Target.Kind, "缺省目标大类与模式①一致");
            Assert.AreEqual(e.Modes[0].Target.KindAlt, e.Target.KindAlt, "缺省目标备选大类与模式①一致");
            Assert.AreEqual(e.Modes[0].Actions[0].Verb, e.Actions[0].Verb, "缺省动作与模式①一致");
            Assert.AreEqual(e.Modes[0].Actions[0].Args[0], e.Actions[0].Args[0], "缺省标志名与模式①一致");
        }
    }
}
