using System.Linq;
using Cards.Effects.PlayerCards.WM;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 E】2026-11-09 —— 帷幕包第 5 批 6 张（"可做但没排上"的那批）。
    ///
    /// 本批吃的是四件事：
    ///  · **地区选择通道**（WM056「相邻地区」）：`NeedsAreaTarget` ＋ `AreaTargetAdjacentOnly`，
    ///    并靠 `RemoveToken`→`PlaceToken` 的 `$X` 传递数量（写死 1 会凭空造标志）；
    ///  · **卡数据的隐秘值三件套**（WM053/061/075）：`SecretValue`（无条件）／
    ///    `SecretValueConditional` ＋ `SecretValueCondition`（有条件）——**不是** `EffectData.SecretDuelShownBonus`
    ///    （那是"你展示的某类牌 +N"，WM021 的形态）；
    ///  · **附属持续授予**（WM064/075）：`GrantToHost` ＋ `ContinuousGrants`，图标必须"Icon + Attribute"成对写；
    ///  · **可选二选一**（WM088）：`Modes`（每个 `EffectMode` 自带 `Target`）＋ 动作级 `Optional`。
    ///
    /// 说明：本类以**声明契约**为主；缺原语而未落地的条目（WM053③／WM061②／WM064③／WM075⑤／WM091②③）
    /// 由台账与 `原语需求-WM.md` §12.10 承接，本类**不断言**它们的实现形态，避免把缺口写进测试。
    /// </summary>
    public class WMCardBatchETests : TestRunner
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

        private static EffectGrant Grant(EffectData e, string kind, string value)
            => e?.ContinuousGrants?.FirstOrDefault(g => g != null && g.Kind == kind && g.Value == value);

        private static bool HasRestriction(TargetRule r, TargetRestriction want)
            => r?.Restrictions != null && r.Restrictions.Contains(want);

        // ==================== WM053 学术交流会议 ====================

        /// <summary>
        /// 「隐秘：若你的手牌数量等于或大于四张，+1」＝**有条件**隐秘值（`SecretValue` 必须保持 0，
        /// 否则会变成"永远 +1"）；「非资产」走关键词授予。
        /// </summary>
        [Scenario("SCN-WM053-WIRING-2E7B68081E")]
        public void TestWM053_有条件隐秘值与非资产()
        {
            var tmpl = Load("WM053_xueshujiaoliuhuiyi");

            Assert.AreEqual(0, tmpl.SecretValue, "WM053：无条件隐秘值必须为 0（卡文是『若…，+1』）");
            Assert.AreEqual(1, tmpl.SecretValueConditional, "WM053：有条件隐秘值 +1");
            Assert.AreEqual("HandAtLeast=4", tmpl.SecretValueCondition, "WM053：条件是手牌 ≥4（谓词系统同一套）");

            var nonAsset = Find(tmpl, "WM053_2_NonAsset");
            Assert.IsNotNull(nonAsset, "WM053：非资产应有一条持续效果");
            Assert.AreEqual(ZoneScope.HandZone, nonAsset.Scope, "WM053：非资产在手牌期即生效");
            Assert.IsNotNull(Grant(nonAsset, "Keyword", "非资产"), "WM053：非资产走关键词通道");
        }

        // ==================== WM056 赃物贩子 ====================

        /// <summary>
        /// 「行动2」＝`CharacterActivated` ＋ `ActivateWindow="行动"` ＋ `Cost=2`；**卡文没写横置** ⇒ 不设
        /// `ActivateCondition`；「每回合只能发动一次」＝`MaxUsesPerTurn=1`；「相邻地区」＝
        /// `NeedsAreaTarget` ＋ `AreaTargetAdjacentOnly`；数量必须走 `$X`。
        /// </summary>
        [Scenario("SCN-WM056-WIRING-B0A1A212DE")]
        public void TestWM056_相邻地区搬移势力标志()
        {
            var tmpl = Load("WM056_zangwufanzi");
            var e = Find(tmpl, "WM056_1_MoveAdjacentPowerMark");
            Assert.IsNotNull(e, "WM056：应有行动2 效果");

            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "WM056：角色激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "WM056：行动窗口");
            Assert.AreEqual(2, e.Cost, "WM056：行动2");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "WM056：每回合只能发动一次");
            Assert.IsTrue(string.IsNullOrEmpty(e.ActivateCondition),
                "WM056：卡文只写『行动2』没写横置 ⇒ 不得设 ActivateCondition");

            Assert.IsTrue(e.NeedsAreaTarget, "WM056：需要选一个目标地区");
            Assert.IsTrue(e.AreaTargetAdjacentOnly, "WM056：目标地区必须是相邻地区");
            Assert.IsFalse(e.AreaTargetExcludesCardArea, "WM056：相邻口径已自带『不含本地区』，不要重复声明");

            Assert.AreEqual(2, e.Actions.Count, "WM056：先移除再放置（两条动作）");
            var remove = e.Actions[0];
            Assert.AreEqual(ActionVerb.RemoveToken, remove.Verb, "WM056：①移除势力标志");
            Assert.AreEqual("势力标志", remove.Args[0], "WM056：标志种类");
            Assert.AreEqual("1", remove.Args[1], "WM056：从相邻地区取一个");
            Assert.AreEqual("自己", remove.Args[2], "WM056：本方标志");
            Assert.AreEqual("目标地区", remove.Args[3], "WM056：地区＝本次选定的相邻地区");

            var place = e.Actions[1];
            Assert.AreEqual(ActionVerb.PlaceToken, place.Verb, "WM056：②放回本地区");
            Assert.AreEqual("$X", place.Args[1], "WM056：数量必须用 $X —— 写死 1 会在没有标志时凭空造牌");
            Assert.AreEqual("自身", place.Args[3], "WM056：落点＝本卡所在地区（本地区）");
            Assert.AreEqual("上一条动作数量", e.ValueExpr, "WM056：$X 的来源动词");
            Assert.IsTrue(place.ThenDependent, "WM056：移除失败则不放");
        }

        // ==================== WM061 土归土 ====================

        /// <summary>
        /// 「隐秘：+2」＝卡数据 `SecretValue`（**不是** `EffectData.SecretDuelShownBonus`）；
        /// 「非资产」；「行动：每位玩家牌库顶五张进其墓地」＝`MillTopToGraveyard{"5","双方"}`。
        /// </summary>
        [Scenario("SCN-WM061-WIRING-DA54CF0C57")]
        [Scenario("SCN-WM061-WIRING-11EE267E9E")]
        [Scenario("SCN-WM061-WIRING-FD3544CDDB")]
        public void TestWM061_隐秘值与双方各磨五张()
        {
            var tmpl = Load("WM061_tuguitu");

            Assert.AreEqual(2, tmpl.SecretValue, "WM061：隐秘 +2 走卡数据 SecretValue");
            Assert.AreEqual(0, tmpl.SecretValueConditional, "WM061：本卡没有『若…』形态");

            var nonAsset = Find(tmpl, "WM061_3_NonAsset");
            Assert.IsNotNull(nonAsset, "WM061：非资产");
            Assert.IsNotNull(Grant(nonAsset, "Keyword", "非资产"), "WM061：非资产走关键词通道");

            var mill = Find(tmpl, "WM061_4_MillFiveEachPlayer");
            Assert.IsNotNull(mill, "WM061：应有双方磨牌效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, mill.Timing, "WM061：事务卡结算");
            Assert.AreEqual(PlayTiming.MainPhase, mill.PlayTiming, "WM061：『行动』＝主阶段，不是快速行动");
            Assert.AreEqual(ActionVerb.MillTopToGraveyard, mill.Actions[0].Verb, "WM061：磨牌动词");
            Assert.AreEqual("5", mill.Actions[0].Args[0], "WM061：五张");
            Assert.AreEqual("双方", mill.Actions[0].Args[1], "WM061：每位玩家各磨自己的牌库");

            // 「在本次隐秘对抗后磨一张」：2026-11-10 起引擎内建"本卡是展示牌"门禁，可以落地
            // （此前被挡是因为 OnSecretDuelEnded 是全局广播，直接写会静默多触发）。
            var afterDuel = Find(tmpl, "WM061_2_MillOneAfterSecretDuel");
            Assert.IsNotNull(afterDuel, "WM061②：『本次对抗后磨一』应已落地");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, afterDuel.Timing, "WM061②：时机＝隐秘对抗结束（含平手）");
            Assert.AreEqual(ActionVerb.MillTopToGraveyard, afterDuel.Actions[0].Verb, "WM061②：磨牌动词");
            Assert.AreEqual("1", afterDuel.Actions[0].Args[0], "WM061②：一张");
            Assert.AreEqual("自己", afterDuel.Actions[0].Args[1], "WM061②：磨自己的牌库（本卡控制者）");
            Assert.AreEqual("Always", afterDuel.Condition?.Predicate, "WM061②：门禁由引擎内建（参与者身份），卡上不得另写『赢了』类条件");
        }

        // ==================== WM064 巨蟒纹身 ====================

        /// <summary>
        /// 结附目标本方人类角色（`Friendly` ＋ `StaticSubCategory=人类`）；
        /// 持续授予必须**双通道**（`Icon` 供展示、`Attribute` 供数值），领袖/声望走 `Keyword`，
        /// 「额外具有罪犯类别」走 `SubCategory`。
        /// </summary>
        [Scenario("SCN-WM064-WIRING-0D7E80001B")]
        public void TestWM064_结附人类与宿主持续授予()
        {
            var tmpl = Load("WM064_jumangwenshen");

            Assert.IsNotNull(tmpl.TargetRules, "WM064：应有打出目标规则");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "WM064：只结附角色");
            var rule = tmpl.TargetRules[0];
            Assert.AreEqual(TargetKind.Character, rule.Kind, "WM064：结附角色");
            Assert.IsTrue(HasRestriction(rule, TargetRestriction.Friendly), "WM064：目标本方角色");
            Assert.IsTrue(HasRestriction(rule, TargetRestriction.StaticSubCategory), "WM064：按打印子类别筛");
            Assert.AreEqual("人类", rule.Param, "WM064：人类");

            var grants = Find(tmpl, "WM064_2_HostGrants");
            Assert.IsNotNull(grants, "WM064：应有持续授予");
            Assert.IsTrue(grants.GrantToHost, "WM064：授予结附宿主，不是本附属自己");

            // 图标与属性必须成对（三对）
            foreach (var (icon, attr, n) in new[] { ("黑眼", "调查", 1), ("黑刀", "战斗", 2), ("黑星", "势力", 1) })
            {
                var gi = Grant(grants, "Icon", icon);
                Assert.IsNotNull(gi, $"WM064：缺图标［{icon}］");
                Assert.AreEqual(n, gi.Amount, $"WM064：［{icon}］数量");
                var ga = Grant(grants, "Attribute", attr);
                Assert.IsNotNull(ga, $"WM064：［{icon}］缺数值通道（{attr}）—— 只写 Icon 数值不会加");
                Assert.AreEqual(n, ga.Amount, $"WM064：{attr} 数值");
            }

            Assert.AreEqual(2, Grant(grants, "Attribute", "防御")?.Amount, "WM064：+2 防御力");
            Assert.IsNotNull(Grant(grants, "Keyword", "领袖"), "WM064：获得领袖");
            Assert.IsNotNull(Grant(grants, "Keyword", "声望"), "WM064：获得声望");
            Assert.IsNotNull(Grant(grants, "SubCategory", "罪犯"), "WM064：额外具有罪犯类别");
        }

        // ==================== WM075 第六感 ====================

        /// <summary>
        /// 「隐秘：+4」；「非资产」；「传闻」只能声明**持续授予关键词**（不得塞 `Famous()` 模板条目）；
        /// 「结附于目标角色」**不限归属**（卡文没写"本方"，加 `Friendly` 会错）。
        /// </summary>
        [Scenario("SCN-WM075-WIRING-5D9EDA6B50")]
        [Scenario("SCN-WM075-WIRING-47B36FC5A7")]
        public void TestWM075_隐秘值非资产传闻与结附()
        {
            var tmpl = Load("WM075_diliugan");

            Assert.AreEqual(4, tmpl.SecretValue, "WM075：隐秘 +4");

            Assert.IsNotNull(Find(tmpl, "WM075_2_NonAsset"), "WM075：非资产");

            var famous = Find(tmpl, "WM075_3_Famous");
            Assert.IsNotNull(famous, "WM075：传闻");
            Assert.AreEqual(EffectTiming.Continuous, famous.Timing, "WM075：传闻＝持续授予");
            Assert.IsNotNull(Grant(famous, "Keyword", FamousKeywordRule.Keyword), "WM075：传闻走关键词通道");
            Assert.IsNull(famous.PrereqSpec, "WM075：传闻是无条件关键词，不得挂前提");

            Assert.IsNotNull(tmpl.TargetRules, "WM075：应有打出目标规则");
            Assert.AreEqual(TargetKind.Character, tmpl.TargetRules[0].Kind, "WM075：结附角色");
            Assert.IsFalse(HasRestriction(tmpl.TargetRules[0], TargetRestriction.Friendly),
                "WM075：卡文是『目标角色』（不限归属）——加 Friendly 会错成只能结附本方");
        }

        // ==================== WM088 现场调查 ====================

        /// <summary>
        /// 「非资产」；「抓两张牌。你**可以**…放置**或**移除一个【暴露】标志」＝
        /// `Modes`（严格二选一，不能用两个 `Optional` 拼）＋ 标志动作 `Optional`（可以不做）；
        /// 每个模式必须自己声明 `Target`（`TargetFor` 读模式自己的，不回落卡级）。
        /// </summary>
        [Scenario("SCN-WM088-WIRING-9739042D14")]
        [Scenario("SCN-WM088-WIRING-69FCD22C72")]
        [Scenario("SCN-WM088-WIRING-82DAC1C608")]
        [Scenario("SCN-WM088-WIRING-A633104EDE")]
        public void TestWM088_抓二与可选放置或移除暴露()
        {
            var tmpl = Load("WM088_xianchangdiaocha");

            Assert.IsNotNull(Find(tmpl, "WM088_1_NonAsset"), "WM088：非资产");

            var e = Find(tmpl, "WM088_2_DrawTwoAndOptionalExposed");
            Assert.IsNotNull(e, "WM088：应有抓牌＋标志效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "WM088：事务卡");
            Assert.AreEqual(PlayTiming.MainPhase, e.PlayTiming, "WM088：『行动』＝主阶段");

            Assert.IsTrue(e.HasModes, "WM088：用模式决定是否操作标志以及放置或移除");
            Assert.AreEqual(3, e.Modes.Count, "WM088：放置、移除或跳过标志");
            Assert.AreEqual(TargetKind.None, e.Modes[2].Target.Kind, "只抓牌无需指定秘社");
            Assert.AreEqual(ActionVerb.Draw, e.Modes[2].Actions[0].Verb);
            Assert.AreEqual(0, e.Actions.Count, "WM088：声明 Modes 时卡级 Actions 不参与结算，必须留空");

            var labels = e.Modes.Select(m => m.Label).ToArray();
            Assert.IsTrue(labels[0].Contains("放置"), "WM088：模式1＝放置");
            Assert.IsTrue(labels[1].Contains("移除"), "WM088：模式2＝移除");

            foreach (var m in e.Modes.Take(2))
            {
                Assert.IsNotNull(m.Target, "WM088：模式必须自带 Target");
                Assert.AreEqual(TargetKind.Council, m.Target.Kind, "WM088：目标是秘社");
                Assert.IsTrue(m.Target.NeedsSelection, "WM088：需要玩家选一个秘社");

                Assert.AreEqual(2, m.Actions.Count, "WM088：抓两张 ＋ 标志动作");
                Assert.AreEqual(ActionVerb.Draw, m.Actions[0].Verb, "WM088：①抓牌");
                Assert.AreEqual("2", m.Actions[0].Args[0], "WM088：抓两张");
                Assert.IsFalse(m.Actions[1].Optional, "是否操作标志由模式选择决定");
                Assert.AreEqual("目标", m.Actions[1].Args[2], "WM088：落在本次选定的秘社上");
                Assert.AreEqual(CouncilMarks.Exposed, m.Actions[1].Args[0], "WM088：标志是【暴露】");
                Assert.AreEqual("1", m.Actions[1].Args[1], "WM088：一个");
            }

            Assert.AreEqual(ActionVerb.PlaceCounter, e.Modes[0].Actions[1].Verb, "WM088：模式1 放置");
            Assert.AreEqual(ActionVerb.RemoveCounter, e.Modes[1].Actions[1].Verb, "WM088：模式2 移除");
        }

        // ==================== WM091 灌顶宝瓶 ====================

        /// <summary>
        /// 「结附于本方秘社」＝`TargetRules{Kind=Council, Friendly}`（与本卡两条搬标志的缺口无关）。
        /// </summary>
        public void TestWM091_结附本方秘社()
        {
            var tmpl = Load("WM091_guandingbaoping");

            Assert.IsNotNull(tmpl.TargetRules, "WM091：应有打出目标规则");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "WM091：结附秘社");
            Assert.IsTrue(HasRestriction(tmpl.TargetRules[0], TargetRestriction.Friendly), "WM091：本方秘社");
        }
    }
}
