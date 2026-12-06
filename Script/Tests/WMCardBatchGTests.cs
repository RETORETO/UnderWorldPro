using System.Collections.Generic;
using Cards.Effects.PlayerCards.WM;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 G】2026-11-17 —— 原语复核后的"已通但未写"6 条（WM004/009/025/050/066）。
    ///
    /// 本批不新增任何原语，只把已有通道接到真实卡上；每条都用**真实卡文 + 真实 .tres** 断言：
    ///  · WM004 三条：`OnSecretDuelEnded` ＋ `AssetLoyaltyAtLeast(颜色:黄,3)` ＋ `Flicker`；
    ///    `CharacterActivated{快速, Cost=2}`；`CardCost{手牌, AsDiscard}` ＋ `MoveToZone{自身,手牌}`。
    ///  · WM009-1：`OptionalPayCost=2`（"你可以支付2"）＋ `Destroy{Attachment}`。
    ///  · WM025-4：`ContinuousCostMod{AmountExpr, CostScope=现身, PerTurn=false}`——**动态**现身减费，
    ///    与 JC033 的定值版共用同一条通道，区别只是查询时实时求值。
    ///  · WM050-4：`ScaleExpr="计数:秘社标志:暴露:双方"`——**双方**秘社暴露标志之和作为授予倍数。
    ///  · WM066-3：`OnSealed`（自身）／`OnSealedOther`（旁观）两条互斥通道 ＋
    ///    `SealedOnFriendlyCharacterOrAttachment`（宿主归属与类别）＋ 指示物模板 `TK005_mengyan`。
    ///
    /// ⚠ 本类只证明"声明口径与接入通道正确"＋两条真实行为（资产区颜色忠诚、暴露标志倍增授予）。
    ///   `OnSealed` 自身通道的**运行期**行为由 `JzWmRemainingATests.TestWM066_封印宿主的类别和阵营独立于被封印卡`
    ///   覆盖（原语层），本类不重复造同一份场景。
    /// </summary>
    public class WMCardBatchGTests : TestRunner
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

        private static EffectData ByTiming(PlayerCardData tmpl, EffectTiming timing)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.Timing == timing) return e;
            return null;
        }

        private static EffectGrant Grant(EffectData e, string kind, string value)
        {
            if (e?.ContinuousGrants == null) return null;
            foreach (var g in e.ContinuousGrants)
                if (g != null && g.Kind == kind && g.Value == value) return g;
            return null;
        }

        // ==================== WM004 相位转化师（整卡新建） ====================

        [Scenario("SCN-WM004-WIRING-2F1F579736")]
        public void TestWM004_隐秘后闪烁挂资产区黄3且可放弃()
        {
            var tmpl = Load("WM004_xiangweizhuanhuashi");
            var e = Find(tmpl, "WM004_1_FlickerAfterDuelIfYellow3");
            Assert.IsNotNull(e, "WM004-1 必须存在（本卡原先整卡无脚本）");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, e.Timing, "「在本次隐秘对抗后」＝OnSecretDuelEnded（含平手）");
            Assert.IsNotNull(e.Condition, "必须声明资产区条件");
            Assert.AreEqual("AssetLoyaltyAtLeast", e.Condition.Predicate, "【黄黄黄】＝资产区颜色忠诚，不是领域忠诚");
            Assert.AreEqual("颜色:黄,3", e.Condition.Param, "三个黄 ⇒ 阈值 3");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标＝角色");
            Assert.IsTrue(e.Target.NeedsSelection, "「目标本方角色」要选目标");
            Assert.IsTrue(e.Target.Restrictions != null
                          && e.Target.Restrictions.Contains(TargetRestriction.Friendly), "「本方」＝Friendly 限制");
            Assert.IsTrue(e.Target.CanTargetSelf, "卡文没写「另一个」⇒ 可指自身");
            Assert.AreEqual(1, e.Actions.Count, "单一动作");
            Assert.AreEqual(ActionVerb.Flicker, e.Actions[0].Verb, "动作＝闪烁原语，不拆成两条翻面");
            Assert.IsFalse(e.Forced, "「你可以」⇒ 触发排序窗可放弃（Forced=false）");
        }

        [Scenario("SCN-WM004-WIRING-8B91E0FAE7")]
        [Scenario("SCN-WM004-WIRING-078907FBD4")]
        public void TestWM004_两条快速行动的费用通道不同()
        {
            var tmpl = Load("WM004_xiangweizhuanhuashi");

            var quick2 = Find(tmpl, "WM004_2_QuickFlickerSelf");
            Assert.IsNotNull(quick2, "WM004-2 必须存在");
            Assert.AreEqual(EffectTiming.CharacterActivated, quick2.Timing, "快速行动＝角色激活");
            Assert.AreEqual("快速", quick2.ActivateWindow, "「快速行动」的窗口是快速（含响应）");
            Assert.AreEqual(2, quick2.Cost, "「快速行动2」＝费用 2");
            Assert.AreEqual(ActionVerb.Flicker, quick2.Actions[0].Verb, "动作＝闪烁");
            Assert.IsTrue(quick2.Target == null || quick2.Target.Kind == TargetKind.None,
                "无目标 ⇒ Flicker 取来源卡自身");

            var quickDiscard = Find(tmpl, "WM004_3_QuickDiscardReturnSelf");
            Assert.IsNotNull(quickDiscard, "WM004-3 必须存在");
            Assert.AreEqual(EffectTiming.CharacterActivated, quickDiscard.Timing, "同样是快速行动");
            Assert.AreEqual("快速", quickDiscard.ActivateWindow, "「快速行动」不带 N ⇒ 费用 0");
            Assert.AreEqual(0, quickDiscard.Cost, "不带数字 ⇒ 没有费用式成本");
            Assert.IsNotNull(quickDiscard.CardCost, "「弃一张牌」＝发动代价（CardCost），不是结算内 Discard");
            Assert.AreEqual("手牌", quickDiscard.CardCost.FromZone, "从手牌取");
            Assert.AreEqual(1, quickDiscard.CardCost.Count, "弃一张");
            Assert.IsTrue(quickDiscard.CardCost.Mandatory, "付不出（没有手牌）就不能发动");
            Assert.IsTrue(quickDiscard.CardCost.AsDiscard, "必须走 DiscardCards 出口（广播 OnDiscard），不是置入墓地");
            var mv = quickDiscard.Actions[0];
            Assert.AreEqual(ActionVerb.MoveToZone, mv.Verb, "回手用 MoveToZone");
            Assert.AreEqual("自身", mv.Args[0], "对象＝本卡自身");
            Assert.AreEqual("手牌", mv.Args[1], "去向＝手牌（归属打回拥有者）");
        }

        public void TestWM004_资产区黄图标数量真实决定条件()
        {
            var g = JzWmFixture.Game();
            var data = Load("WM004_xiangweizhuanhuashi");
            var card = JzWmFixture.Field(g, data, 1);
            JzWmFixture.Asset(g, 1, CardColor.Yellow);
            JzWmFixture.Asset(g, 1, CardColor.Yellow);
            Assert.IsFalse(JzWmFixture.Condition(g, card, "AssetLoyaltyAtLeast", "颜色:黄,3"),
                "只有 2 个黄 ⇒ 不满足【黄黄黄】");
            JzWmFixture.Asset(g, 1, CardColor.Yellow);
            Assert.IsTrue(JzWmFixture.Condition(g, card, "AssetLoyaltyAtLeast", "颜色:黄,3"),
                "3 个黄 ⇒ 满足");
            JzWmFixture.Asset(g, 2, CardColor.Yellow);
            Assert.IsTrue(JzWmFixture.Condition(g, card, "AssetLoyaltyAtLeast", "颜色:黄,3"),
                "对手资产区的黄不算（只数控制者自己）");
        }

        // ==================== WM009 尘归尘 ====================

        [Scenario("SCN-WM009-WIRING-B7E05106FD")]
        public void TestWM009_隐秘后支付2才消灭附属()
        {
            var tmpl = Load("WM009_chenguichen");
            var e = Find(tmpl, "WM009_1_DestroyAttachmentAfterDuel");
            Assert.IsNotNull(e, "WM009-1 必须存在");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, e.Timing, "时机＝本次隐秘对抗后");
            Assert.AreEqual("AssetLoyaltyAtLeast", e.Condition.Predicate, "【黄】走资产区颜色忠诚");
            Assert.AreEqual("颜色:黄,1", e.Condition.Param, "一个黄 ⇒ 阈值 1");
            Assert.AreEqual(2, e.OptionalPayCost, "「你可以支付2」＝发动前的可选固定费用（不付则不入堆叠）");
            Assert.AreEqual(TargetKind.Attachment, e.Target.Kind, "目标＝附属（不限敌我）");
            Assert.AreEqual(ActionVerb.Destroy, e.Actions[0].Verb, "动作＝消灭");
        }

        // ==================== WM025 安哥拉·曼纽 ====================

        [Scenario("SCN-WM025-WIRING-1EA2A80A19")]
        public void TestWM025_吸血鬼现身费按秘社隐秘数动态减()
        {
            var tmpl = Load("WM025_angelamanniu");
            var e = Find(tmpl, "WM025_4_VampireRevealCostMinusSecretMarks");
            Assert.IsNotNull(e, "WM025-4 必须存在");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续效果");
            Assert.IsNotNull(e.ContinuousCostMod, "改费走 ContinuousCostMod");
            var mod = e.ContinuousCostMod;
            Assert.AreEqual("计数:秘社标志:隐秘:自己", mod.AmountExpr, "X＝本方秘社【隐秘】数（动态求值，不是定值）");
            Assert.AreEqual("现身", mod.CostScope, "只作用于付费翻面通道，不影响打出");
            Assert.AreEqual("子类别:吸血鬼", mod.Filter, "只限吸血鬼角色");
            Assert.IsFalse(mod.PerTurn, "动态路径只服务整回合口径（PerTurn=true 会被跳过）");
            Assert.AreEqual("常驻", e.ContinuousPrereq, "无前提但需显式常驻，避免被当成条件效果");
        }

        // ==================== WM050 高文·卡尔森 ====================

        [Scenario("SCN-WM050-WIRING-35731348CB")]
        [Scenario("SCN-WM050-WIRING-39D7485800")]
        public void TestWM050_暴露标志按双方阵营分两条缩放()
        {
            var tmpl = Load("WM050_gaowenkaersen");
            var own = Find(tmpl, "WM050_4a_BlackBladesPerOwnExposed");
            var foe = Find(tmpl, "WM050_4b_BlackBladesPerEnemyExposed");
            Assert.IsNotNull(own, "本方秘社的【暴露】必须有一条");
            Assert.IsNotNull(foe, "对手秘社的【暴露】必须有一条（卡文是「双方」）");
            Assert.AreEqual("计数:秘社标志:暴露:自己", own.PrereqSpec.ScaleExpr, "本方那条按自己计数");
            Assert.AreEqual("计数:秘社标志:暴露:对手", foe.PrereqSpec.ScaleExpr,
                "对手那条按对手计数（`计数:秘社标志` 没有「双方」阵营段，拆开相加才是精确等价）");
            foreach (var e in new[] { own, foe })
            {
                Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续效果");
                var icon = Grant(e, "Icon", "黑刀");
                Assert.IsNotNull(icon, "［黑刀］走图标通道");
                Assert.AreEqual(2, icon.Amount, "每 1 个【暴露】给**两个**［黑刀］");
                var def = Grant(e, "Attribute", "防御");
                Assert.IsNotNull(def, "+1 防御力走属性通道（防御没有对应图标）");
                Assert.AreEqual(1, def.Amount, "每 1 个【暴露】给 1 点防御");
            }
        }

        public void TestWM050_双方暴露真实叠加到防御与战斗()
        {
            var g = JzWmFixture.Game();
            var data = Load("WM050_gaowenkaersen");
            var card = JzWmFixture.Field(g, data, 1);
            Assert.AreEqual(1, card.CurrentDefense, "基础防御 1，无标志时无加成");

            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Exposed, 1);
            g.EffectEngine.ReevaluatePrereqs(1); g.EffectEngine.ReevaluatePrereqs(2);
            Assert.AreEqual(3, card.CurrentDefense, "双方各 1 个【暴露】⇒ N=2 ⇒ 防御 1+2=3");
            Assert.AreEqual(4, card.GetAttributeRaw("战斗"), "黑刀×2 每标志 ⇒ N=2 时战斗 +4（图标⇄属性成对折算）");
            Assert.IsTrue(card.HasIconRaw("黑刀"), "同时具有［黑刀］图标");

            CouncilMarks.Remove(g.ZoneManager, g.CardManager, 2, CouncilMarks.Exposed, 1);
            g.EffectEngine.ReevaluatePrereqs(1); g.EffectEngine.ReevaluatePrereqs(2);
            Assert.AreEqual(2, card.CurrentDefense, "对手标志撤掉 ⇒ N=1 ⇒ 防御 1+1=2（不是只看本方）");
        }

        // ==================== WM050-3 / WM068-2 三选一前提（D09/D14·2026-11-28） ====================

        /// <summary>
        /// 卡文：「若位于黄昏地区，或本地区有梦境，或其上封印有卡牌，…」
        ///
        /// 判别力：
        ///  · 把 `LocalAreaHasSubCategoryCard` 退化成"地区卡自身子类别"（即复用 `AreaHasSubCategory`）
        ///    ⇒ ② 必红（地区卡本身没有梦境，是地区里躺着一张梦境牌）；
        ///  · 把 `SelfHasSealedCards` 写成恒 true ⇒ ④ 的前置断言必红；
        ///  · 把 `AnyOf` 当成"全部成立" ⇒ ①②④ 全部必红（这三条是各自单独成立的）。
        /// </summary>
        [Scenario("SCN-WM050-DUSK-DREAM-SEALED-ANY")]
        [Scenario("SCN-WM068-DUSK-DREAM-SEALED-ANY")]
        public void TestWM050_068_三选一前提逐条成立()
        {
            var g = JzWmFixture.Game();
            string area = JzWmFixture.Area(g, 0);
            var gao = JzWmFixture.Field(g, Load("WM050_gaowenkaersen"), 1, 0);
            var you = JzWmFixture.Field(g, Load("WM068_youmingsheng"), 1, 0);
            g.EffectEngine.ReevaluatePrereqs(1);

            // 前置：三条皆假
            Assert.IsFalse(g.AreaManager.AreaHasSubCategory(area, "黄昏"), "前置：不是黄昏地区");
            Assert.IsFalse(gao.HasActiveKeyword("屏障"), "前置：无屏障");
            Assert.IsFalse(you.HasActiveKeyword("机动"), "前置：无机动");

            // ① 位于黄昏地区 —— 判的是**地区子类别**（与"地区上有 TK002"无关）
            g.AreaManager.GetAreaInstance(area).Grant("SubCategory", "黄昏", 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(gao.HasActiveKeyword("屏障"), "① 黄昏地区 ⇒ 屏障");
            Assert.IsTrue(gao.HasActiveKeyword("声望"), "① 同时获得声望");
            Assert.IsTrue(gao.HasMagicDomain(MagicDomain.Divine), "① 【圣】＝神圣魔法领域图标");
            Assert.IsTrue(you.HasActiveKeyword("机动"), "① 幽明生同样获得机动");
            Assert.IsTrue(you.HasActiveKeyword("灵体"), "① 以及灵体");

            // 撤销 ① ⇒ 回到三条皆假（授予不是一次性的）
            g.AreaManager.GetAreaInstance(area).Revoke("SubCategory", "黄昏", 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(g.AreaManager.AreaHasSubCategory(area, "黄昏"), "前置：黄昏已撤销");
            Assert.IsFalse(gao.HasActiveKeyword("屏障"), "① 撤销后失去屏障");
            Assert.IsFalse(you.HasActiveKeyword("机动"), "① 撤销后失去机动");

            // ② 本地区有梦境 ＝ **地区里有一张梦境牌**（不是地区卡自身获得梦境子类别）
            var dream = JzWmFixture.Field(g, JzWmFixture.Probe("t_dream_card", "梦境"), 2, 0);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(gao.HasActiveKeyword("屏障"), "② 本地区有梦境牌 ⇒ 屏障（卡文没写「本方」⇒ 敌方牌也算）");
            Assert.IsFalse(g.AreaManager.AreaHasSubCategory(area, "梦境"),
                "★判据是「地区里有梦境牌」而不是「地区卡具有梦境子类别」");

            // 别的地区有梦境不算：换个地区放一张，本卡所在地区仍不成立
            JzWmFixture.Field(g, JzWmFixture.Probe("t_dream_far", "梦境"), 2, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(gao.HasActiveKeyword("屏障"), "② 本地区那张还在，仍然成立");

            g.ZoneManager.MoveToGraveyard(dream, 2);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(gao.HasActiveKeyword("屏障"), "② 梦境牌离场 ⇒ 失去（另一地区的梦境牌不顶替）");

            // ③ 其上封印有卡牌（封印在**高文自己**身上，幽明生身上没有 ⇒ 后者仍不成立）
            var sealedProbe = g.CardManager.CreateCardInstance(JzWmFixture.Probe("t_sealed_probe"), 2);
            bool sealedOk = g.TurnManager.SealCard(sealedProbe, gao);
            Assert.IsTrue(sealedOk, "前置：封印动作成立");
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(gao.HasActiveKeyword("屏障"), "③ 高文其上封印有牌 ⇒ 屏障");
            Assert.IsFalse(you.HasActiveKeyword("机动"), "③ 前提看的是**自己**身上的封印，幽明生不因此获得机动");
        }


        [Scenario("SCN-WM066-WIRING-86CD0656BD")]
        [Scenario("SCN-WM066-WIRING-B33BB3FE39")]
        public void TestWM066_自身与旁观两条封印触发互斥()
        {
            var tmpl = Load("WM066_yuanchumuzhebeilasikesi");

            var other = Find(tmpl, "WM066_3a_NightmareWhenOtherSealed");
            Assert.IsNotNull(other, "「另一张卡牌」必须单独一条（OnSealedOther），否则旁观永远收不到");
            Assert.AreEqual(EffectTiming.OnSealedOther, other.Timing, "旁观封印＝OnSealedOther");
            Assert.AreEqual(ZoneScope.AreaZone, other.Scope, "旁观时本卡在场（争夺区）");
            Assert.IsTrue(other.SealedOnFriendlyCharacterOrAttachment, "宿主须为本方角色或附属");

            var self = Find(tmpl, "WM066_3b_NightmareWhenSelfSealed");
            Assert.IsNotNull(self, "「原初牧者贝拉斯克斯」自己被封印要单独一条（OnSealed）");
            Assert.AreEqual(EffectTiming.OnSealed, self.Timing, "自身封印＝OnSealed");
            Assert.AreEqual(ZoneScope.SealedZone, self.Scope, "自身被封印时来源区＝封印区（不写就永远收集不到）");
            Assert.IsTrue(self.SealedOnFriendlyCharacterOrAttachment, "宿主同样须为本方角色或附属");

            foreach (var e in new[] { other, self })
            {
                Assert.AreEqual("AssetLoyaltyAtLeast", e.Condition.Predicate, "【紫】走资产区颜色忠诚");
                Assert.AreEqual("颜色:紫,1", e.Condition.Param, "一个紫 ⇒ 阈值 1");
                Assert.AreEqual(TargetKind.Area, e.Target.Kind, "「目标地区」＝选地区");
                Assert.AreEqual(ActionVerb.GenerateToken, e.Actions[0].Verb, "生成指示物");
                Assert.AreEqual("TK005_mengyan", e.Actions[0].Args[0], "梦魇指示物模板（已在库：CardName=梦魇）");
                Assert.AreEqual("目标地区", e.Actions[0].Args[2], "落点＝选定地区");
                Assert.IsFalse(e.Forced, "卡文没有「必须」⇒ 可放弃");
            }
        }

        public void TestWM066_旁观通道真的能收到别人被封印()
        {
            var g = JzWmFixture.Game();
            var data = Load("WM066_yuanchumuzhebeilasikesi");
            var self = JzWmFixture.Field(g, data, 1);
            var sealed1 = JzWmFixture.Field(g, JzWmFixture.Probe("sealed-enemy"), 2);
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("friendly-host"), 1);

            // 条件「资产区具有【紫】」在**收集期**就判定（永不满足就不该占排序窗）⇒ 没有紫资产时一条都不收
            var ctxNoPurple = new TriggerContext { SourceCard = sealed1, ContextCard = sealed1, SealedHost = host };
            Assert.AreEqual(0, Collect(g, self, GameEvent.OnSealed, ctxNoPurple).WithEffectId("WM066_3a_NightmareWhenOtherSealed").Count,
                "资产区没有【紫】⇒ 收集期就拦下");

            JzWmFixture.Asset(g, 1, CardColor.Purple);

            // 宿主要求：本方、非暗藏、类别含角色/附属 ⇒ 用本方角色当宿主
            var ctx = new TriggerContext { SourceCard = sealed1, ContextCard = sealed1, SealedHost = host };
            Assert.AreEqual(1, Collect(g, self, GameEvent.OnSealed, ctx).WithEffectId("WM066_3a_NightmareWhenOtherSealed").Count,
                "敌方牌封在本方宿主上 ⇒ 旁观通道收集一次");
            Assert.AreEqual(0, Collect(g, self, GameEvent.OnSealed, ctx).WithEffectId("WM066_3b_NightmareWhenSelfSealed").Count,
                "旁观事件不会触发「自身被封印」那条（两条互斥）");

            var enemyHost = JzWmFixture.Field(g, JzWmFixture.Probe("enemy-host"), 2);
            var ctx2 = new TriggerContext { SourceCard = sealed1, ContextCard = sealed1, SealedHost = enemyHost };
            Assert.AreEqual(0, Collect(g, self, GameEvent.OnSealed, ctx2).WithEffectId("WM066_3a_NightmareWhenOtherSealed").Count,
                "敌方宿主不算本方 ⇒ 不收集");
        }

        // ==================== 收集辅助 ====================

        private static List<StackEffectInstance> Collect(GameInitializer g, CardInstance self, GameEvent evt, TriggerContext ctx)
        {
            var bus = new GameEventBus();
            var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => new List<CardInstance> { self },
                RunTriggerPhase = list => found.AddRange(list),
            };
            bus.Emit(evt, ctx);
            return found;
        }
    }

    /// <summary>小工具：把"收集到的条目"按 EffectId 过滤（避免断言里写长 lambda）。</summary>
    internal static class StackEffectQuery
    {
        public static List<StackEffectInstance> WithEffectId(this List<StackEffectInstance> list, string effectId)
        {
            var hit = new List<StackEffectInstance>();
            foreach (var e in list)
                if (e?.EffectDataRef?.EffectId == effectId) hit.Add(e);
            return hit;
        }
    }
}
