using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【B3-4 静态/转变 + B4-1 挂起原语·2026-11-26】第 3 批的**真实证据**。
    ///
    /// 为什么必须新写：这批六张卡原有用例只有两类——
    ///  · **只读 `EffectData` 字段**（证明"写法对"）：字段写对了但接错通道、或作用域写错，
    ///    在实机上一条都不生效，结构断言全绿（JZ072 的护卫、JZ016 的灵体都踩过）；
    ///  · **只断 `Args` 文本**（如 JZ054「目标玩家」）：文本对但玩家真的没得选 / 牺牲没落地，一样是绿。
    ///
    /// 本类的判别点（每一条都能被"改坏代码"打红）：
    ///  · CQ016/CQ017：**公开**真的拦住暗藏派遣；**快速行动N** 真的付费＋横置，
    ///    检索**真的**把符合印刷费用与子类别的士兵放进**来源所在地区**（不是手牌、不是别处）；
    ///  · CQ034：**非资产**真的拦住建立资产；**准备步骤触发**在缺【隐秘】时**一条都不收集**，
    ///    有【隐秘】才收集，且检视**不改变任何状态**；
    ///  · JZ039：牺牲**恶魔角色**是**代价**（入堆叠前付清），被指定的**敌方玩家自己**牺牲一个角色；
    ///  · JZ054：快速行动打出后目标玩家的角色**真的进墓地**（不是只声明了 `Args`）；
    ///  · JZ073：**公开**拦派遣；**不能移动**真的让 `MoveCardToArea` 返回 false 且一步不动。
    /// </summary>
    public class Sys04Batch3Tests : TestRunner
    {
        // ==================== 夹具 ====================

        private static void Priority(GameInitializer g, int pid)
        {
            g.TurnManager.FirstPlayerId = pid;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = pid;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string id)
        {
            foreach (var e in tmpl.EffectDataList) if (e.EffectId == id) return e;
            Assert.IsTrue(false, "缺效果 " + id);
            return null;
        }

        /// <summary>带印刷费用与子类别的角色探针（检索筛选读的就是这两个字段）。</summary>
        private static PlayerCardData CharacterProbe(string uid, int cost, string sub)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = uid,
                Defense = 20,
                Cost = cost,
                CategoryFlag = CardCategory.Character,
                _effectsInjected = true,
            };
            t.SubCategories.Add(sub);
            return t;
        }

        /// <summary>把一张探针放进某玩家牌库顶（检索范围＝整库，位置只影响确定性取牌顺序）。</summary>
        private static CardInstance DeckTop(GameInitializer g, PlayerCardData t, int pid = 1)
        {
            var c = g.CardManager.CreateCardInstance(t, pid);
            g.ZoneManager.MoveToDeckTop(c, pid);
            return c;
        }

        /// <summary>
        /// 只收集、不入栈：用真实 `GameEventBus` + `TriggerRegistry` 收集一次 `OnTurnStarted`
        /// （与 `TurnManager.DoPrepare` 的广播同一个事件与同一套收集逻辑）。
        /// </summary>
        private static List<StackEffectInstance> CollectTurnStart(GameInitializer g, params CardInstance[] cards)
        {
            var bus = new GameEventBus();
            var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => cards.ToList(),
                RunTriggerPhase = list => found.AddRange(list),
            };
            Assert.IsNotNull(registry, "收集器不得为空");
            bus.Emit(GameEvent.OnTurnStarted, new TriggerContext { TriggeringPlayerId = 1 });
            return found;
        }

        // ==================== ① CQ016 公开 ＋ 快速行动1 检索 ====================

        /// <summary>
        /// CQ016 前线士官：**公开** ＋ **快速行动1，横置：检索印刷费用 1 的士兵角色 → 放置进场并置于本地区**。
        ///
        /// 负例判别力：
        ///  · 把 `CQ016_1_Public` 的 `Scope` 从 `HandZone` 改成 `AreaZone` ⇒ 手牌期没注册，`DeployCovert` 放行 → 红；
        ///  · 把检索 `Args[1]` 从 `"进场"` 改成 `"手牌"` ⇒ 落点断言红；
        ///  · 把 `Args[0]` 的费用段去掉 ⇒ 同费用但子类别不是士兵的诱饵被取走 → 红。
        /// </summary>
        [Scenario("SCN-CQ016-PUBLIC-SEARCH")]
        public void TestCQ016_公开与快速行动检索一费士兵()
        {
            var g = BtFixture.Game();
            string area = JzWmFixture.Area(g, 0);
            var tmpl = JzWmFixture.Load("CQ", "CQ016_qianxianshiguan");

            // ---- ① 公开：手牌期禁止秘密派遣（门禁发生在手牌）----
            var inHand = BtFixture.Hand(g, "CQ016_qianxianshiguan", 1);
            Assert.IsFalse(g.PlayerActionService.DeployCovert(1, inHand.UID, area),
                "【公开】⇒ 不得秘密派遣为暗藏者");
            Assert.AreEqual(CardZone.Hand, inHand.CurrentZone, "被拒后仍留在手牌（不误耗）");

            // ---- ② 快速行动1，横置：检索印刷费用 1 的士兵角色 → 本地区进场 ----
            var soldier = DeckTop(g, CharacterProbe("TS_b3_cq016_soldier1", 1, "士兵"));
            var decoy = DeckTop(g, CharacterProbe("TS_b3_cq016_human1", 1, "人类"));   // 同费用、子类别不符

            var src = JzWmFixture.Field(g, tmpl, 1, 0);
            Priority(g, 1);
            g.PlayerManager.GrantTemporaryMana(1, 5);
            int mana = g.PlayerManager.GetAvailableMana(1);

            Assert.IsTrue(g.PlayerActionService.ActivateAbility(
                    src, FindEffect(tmpl, "CQ016_3_SearchCost1SoldierIntoPlay"), null),
                "快速行动1 应能发动（有优先权即可）");
            Assert.IsTrue(src.IsTapped, "「横置」是发动代价，代价在入堆叠前支付");
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1), "「行动**1**」必须真的付 1 费");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AreaZone, soldier.CurrentZone, "★一费士兵必须被检索**进场**");
            Assert.AreEqual(area, soldier.ZoneDetailId, "★落点＝**来源所在地区**（不是手牌、不是玩家自选地区）");
            Assert.IsFalse(soldier.IsCovert, "检索进场是**正面**进场");
            Assert.AreEqual(CardZone.Deck, decoy.CurrentZone, "子类别不是「士兵」⇒ 不取（筛选是 AND）");
            Assert.AreEqual(CardZone.AreaZone, src.CurrentZone, "来源仍在场上（检索不改动来源）");
        }

        // ==================== ② CQ017 公开 ＋ 护卫1 ＋ 快速行动2 检索 ====================

        /// <summary>
        /// CQ017 绍朗中尉：**公开** ＋ **护卫1** ＋ 持续光环（由 `SCN-CQ017-AURA-GRAY-LOCAL` 单独钉）
        /// ＋ **快速行动2，横置：检索印刷费用 2 的士兵角色 → 本地区进场**。
        ///
        /// 负例判别力：把 `Cost` 从 2 改成 1 ⇒ 付费断言红；把筛选改成 `费用=1` ⇒ 二费士兵取不到 → 红。
        /// </summary>
        [Scenario("SCN-CQ017-PUBLIC-GUARD-SEARCH")]
        public void TestCQ017_公开护卫与快速行动检索二费士兵()
        {
            var g = BtFixture.Game();
            string area = JzWmFixture.Area(g, 0);
            var tmpl = JzWmFixture.Load("CQ", "CQ017_shaolangzhongwei");

            // ---- ① 公开 ----
            var inHand = BtFixture.Hand(g, "CQ017_shaolangzhongwei", 1);
            Assert.IsFalse(g.PlayerActionService.DeployCovert(1, inHand.UID, area),
                "【公开】⇒ 不得秘密派遣为暗藏者");

            // ---- ② 护卫1 真的落到属性上（`GuardAllocationRule` 读的是 Attribute，不是 Keyword）----
            var src = JzWmFixture.Field(g, tmpl, 1, 0);
            Assert.AreEqual(1, src.GetAttribute("护卫"), "护卫1 必须落到 `Attribute:护卫`（只写 Keyword 等于没接线）");

            // ---- ③ 快速行动2，横置：检索印刷费用 2 的士兵角色 → 本地区进场 ----
            var soldier = DeckTop(g, CharacterProbe("TS_b3_cq017_soldier2", 2, "士兵"));
            var cheap = DeckTop(g, CharacterProbe("TS_b3_cq017_soldier1", 1, "士兵"));   // 同子类别、费用不符

            Priority(g, 1);
            g.PlayerManager.GrantTemporaryMana(1, 5);
            int mana = g.PlayerManager.GetAvailableMana(1);

            Assert.IsTrue(g.PlayerActionService.ActivateAbility(
                    src, FindEffect(tmpl, "CQ017_4_SearchCost2SoldierIntoPlay"), null),
                "快速行动2 应能发动");
            Assert.IsTrue(src.IsTapped, "「横置」代价已支付");
            Assert.AreEqual(mana - 2, g.PlayerManager.GetAvailableMana(1), "「行动**2**」必须真的付 2 费");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AreaZone, soldier.CurrentZone, "★二费士兵必须被检索进场");
            Assert.AreEqual(area, soldier.ZoneDetailId, "★落点＝来源所在地区");
            Assert.AreEqual(CardZone.Deck, cheap.CurrentZone, "印刷费用 1 ≠ 2 ⇒ 不取（读印刷值，不是当前费用）");
        }

        // ==================== ③ CQ034 非资产 ＋ 准备步骤检视 ====================

        /// <summary>
        /// CQ034 灵能海豚基森：**非资产** ＋ **准备步骤触发：若本方秘社上有【隐秘】，检视目标敌方玩家的手牌和牌库顶牌**。
        ///
        /// 负例判别力：
        ///  · 去掉 `Condition{CouncilMarkAtLeast}` ⇒ 无【隐秘】时也收集 → 红；
        ///  · 把 `OnTurnStarted` 写成别的时机 ⇒ 收集不到 → 红；
        ///  · 往动作里塞一个 `Draw` ⇒ 状态不变断言红（检视是**私密查看**，不动任何牌）。
        /// </summary>
        [Scenario("SCN-CQ034-NONASSET-PREP-INSPECT")]
        public void TestCQ034_非资产与准备步骤检视敌方()
        {
            var g = BtFixture.Game();

            // ---- ① 非资产：手牌不能建立为资产 ----
            var inHand = BtFixture.Hand(g, "CQ034_lingnenghaitunjisen", 1);
            Assert.IsFalse(g.PlayerActionService.EstablishAsset(1, inHand.UID),
                "【非资产】⇒ 不得建立为资产");
            Assert.AreEqual(CardZone.Hand, inHand.CurrentZone, "被拒后仍留在手牌");

            // ---- ② 准备步骤触发：缺【隐秘】⇒ 一条都不收集 ----
            var tmpl = JzWmFixture.Load("CQ", "CQ034_lingnenghaitunjisen");
            var card = JzWmFixture.Field(g, tmpl, 1, 0);
            const string eid = "CQ034_4_PrepareInspectEnemyHandAndTop";

            var none = CollectTurnStart(g, card);
            Assert.IsFalse(none.Any(e => e.EffectDataRef?.EffectId == eid),
                "★本方秘社没有【隐秘】⇒ 准备步骤触发**整条不收集**（条件在收集期把关，不是结算期）");

            // ---- ③ 有【隐秘】⇒ 收集出条目，且结算不改变任何状态（检视是私密查看）----
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            var got = CollectTurnStart(g, card);
            var entry = got.FirstOrDefault(e => e.EffectDataRef?.EffectId == eid);
            Assert.IsNotNull(entry, "有【隐秘】⇒ 必须在准备步骤收集出这条触发");

            var enemyHand = g.TurnManager.GetHandOf(2);
            var enemyDeck = g.DeckManager.GetDeckPlayer2();
            int handBefore = enemyHand.Count, deckBefore = enemyDeck.Count;
            int gyBefore = g.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count;

            g.EffectEngine.ResolveEffect(entry.EffectDataRef, card, null, card.ZoneDetailId, -1, 2);
            JzWmFixture.Settle(g);

            Assert.AreEqual(handBefore, g.TurnManager.GetHandOf(2).Count, "检视**不弃牌**：敌方手牌数不变");
            Assert.AreEqual(deckBefore, g.DeckManager.GetDeckPlayer2().Count, "检视**不磨牌**：敌方牌库数不变");
            Assert.AreEqual(gyBefore, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count, "敌方墓地不变");
        }

        // ==================== ④ JZ039 牺牲恶魔是代价 ⇒ 敌方玩家牺牲 ====================

        /// <summary>
        /// JZ039 恶魔刺青（附属）：**行动1，横置，牺牲一个恶魔角色：目标敌方玩家牺牲一个角色**。
        ///
        /// 这条的关键是**顺序与归属**：牺牲恶魔是**发动代价**（入堆叠前就进墓地），
        /// 而被指定玩家牺牲谁由**他自己**选（口径 A11/A12）。
        /// 负例：把 `SacrificeCost] 删掉 ⇒ 代价断言红（恶魔还活着）；把 `Args[1]` 改成「每位玩家」⇒
        /// 本方也会被要求牺牲 → 本方角色数断言红。
        /// </summary>
        [Scenario("SCN-JZ039-SACRIFICE-REAL")]
        public void TestJZ039_真实牺牲代价与敌方牺牲()
        {
            var g = BtFixture.Game();
            string area = JzWmFixture.Area(g, 0);
            var tmpl = JzWmFixture.Load("JZ", "JZ039_emociqing");

            // 宿主：人类角色（本卡的打出目标规则要求"人类"）
            var host = JzWmFixture.Field(g, CharacterProbe("TS_b3_jz039_host", 0, "人类"), 1, 0);
            // 代价：本方恶魔角色（"牺牲一个恶魔角色"）
            var demon = JzWmFixture.Field(g, CharacterProbe("TS_b3_jz039_demon", 0, "恶魔"), 1, 0);
            // 敌方要牺牲的角色
            var victim = JzWmFixture.Field(g, CharacterProbe("TS_b3_jz039_victim", 0, "人类"), 2, 0);

            var tattoo = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(tattoo, host, area);
            Assert.AreEqual(host, tattoo.AttachedTo, "前置：已结附到宿主");

            Priority(g, 1);
            g.PlayerManager.GrantTemporaryMana(1, 5);
            int mana = g.PlayerManager.GetAvailableMana(1);

            var e = FindEffect(tmpl, "JZ039_2_SacrificeDemonThenEnemySacrifices");
            Assert.IsTrue(g.PlayerActionService.ActivateAbility(tattoo, e, null, 2, demon.UID),
                "行动1＋横置＋牺牲恶魔：应能发动");

            // 代价在入堆叠前付清
            Assert.AreEqual(CardZone.Graveyard, demon.CurrentZone, "★牺牲恶魔是**代价**，入堆叠前就该进墓地");
            Assert.IsTrue(tattoo.IsTapped, "「横置本角色」代价已支付");
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1), "「行动**1**」必须真的付 1 费");

            var gateway = TestGateway.InstallAny(g, new PendingGateway());
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId);
            Assert.AreEqual(tattoo.UID, g.StackManager.Resolving?.SourceCardUid);
            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone);
            gateway.AnswerAt(0, victim.UID);
            Assert.IsFalse(g.EffectEngine.HasPendingSettlement);
            Assert.AreEqual(0, g.TurnManager.DecisionHoldDepth);
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone,
                "★被指定的**敌方玩家**牺牲一个角色（他的角色应进墓地）");
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone,
                "本方其他角色不受牵连（「目标玩家」不是「每位玩家」）");
        }

        // ==================== ⑤ JZ054 目标玩家真的牺牲 ====================

        /// <summary>
        /// JZ054 阿塔玛斯奉献仪式（事务）：**快速行动：目标玩家牺牲一个角色**。
        ///
        /// 原用例只断 `Actions[0].Args[1] == "目标玩家"`（文本），这里补**行为**：
        /// 真实打出并把**敌方玩家**作为目标 ⇒ 他的角色真的进墓地；无角色时什么都不付出。
        /// </summary>
        [Scenario("SCN-JZ054-TARGET-SACRIFICE-REAL")]
        public void TestJZ054_目标玩家真的牺牲角色()
        {
            // ---- 甲：目标玩家有角色 ⇒ 真的牺牲一个 ----
            var g = BtFixture.Game();
            string area = JzWmFixture.Area(g, 0);
            var victim = JzWmFixture.Field(g, CharacterProbe("TS_b3_jz054_victim", 0, "人类"), 2, 0);
            var own = JzWmFixture.Field(g, CharacterProbe("TS_b3_jz054_own", 0, "人类"), 1, 0);
            var card = BtFixture.Hand(g, "JZ054_atamasifengxianyishi", 1);
            Priority(g, 1);
            g.PlayerManager.GrantTemporaryMana(1, 5);

            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, targetPlayerId: 2), "快速行动应能指定敌方玩家打出");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "★目标玩家必须真的牺牲一个角色");
            Assert.AreEqual(CardZone.AreaZone, own.CurrentZone, "本方角色不受牵连（目标是被指定的那位）");

            // ---- 乙：目标玩家没有角色 ⇒ 什么都不付出，效果不报错 ----
            var g2 = BtFixture.Game();
            var card2 = BtFixture.Hand(g2, "JZ054_atamasifengxianyishi", 1);
            Priority(g2, 1);
            g2.PlayerManager.GrantTemporaryMana(1, 5);
            int gy2 = g2.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count;
            Assert.IsTrue(g2.TurnManager.PlayCard(1, card2.UID, targetPlayerId: 2),
                "空手玩家仍可作为目标（卡文没写「有角色的玩家」）");
            JzWmFixture.Settle(g2);
            Assert.AreEqual(gy2, g2.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count,
                "没有角色 ⇒ 什么都不付出");
        }

        // ==================== ⑥ JZ073 公开 ＋ 不能移动 ====================

        /// <summary>
        /// JZ073 道祖神（结附于目标地区）：**公开** ＋ **不能移动**。
        ///
        /// 「不能移动」的消费点读**模板印刷的 `StaticEffects`**（`CardManager.MoveCardToArea` →
        /// `HasPrintedStaticKind`），与注册表、实例 `StaticFlags` 无关 ⇒ **只能行为验**：
        /// 真去移一次、断言返回 false 且一步没动。
        /// 负例：删掉 `StaticEffects` ⇒ 移动成功 → 红。
        /// </summary>
        [Scenario("SCN-JZ073-PUBLIC-CANNOTMOVE")]
        public void TestJZ073_公开与不能移动()
        {
            var g = BtFixture.Game();
            string area0 = JzWmFixture.Area(g, 0), area1 = JzWmFixture.Area(g, 1);
            var tmpl = JzWmFixture.Load("JZ", "JZ073_daozushen");

            // ---- ① 公开（手牌期）：不得秘密派遣 ----
            var inHand = BtFixture.Hand(g, "JZ073_daozushen", 1);
            Assert.IsFalse(g.PlayerActionService.DeployCovert(1, inHand.UID, area0),
                "【公开】⇒ 不得秘密派遣为暗藏者");

            // ---- ② 不能移动：结附到地区后真去移一次 ----
            // ⚠ 防御力＝所结附地区的本方标志数 ⇒ 先铺 2 枚，否则结附那一刻 0 防即死（规则 13.2.1）
            g.AreaManager.AddPowerMark(area0, 1, 2);
            var att = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(att, null, area0);
            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "前置：已结附到地区");
            Assert.IsNull(att.AttachedTo, "前置：结附于**地区**（没有宿主卡）⇒ 该静止规则恒定适用");
            Assert.IsTrue(g.EffectEngine.HasPrintedStaticKind(att, StaticKind.CannotMoveWhileUnattached),
                "前置：模板上确实印着「不能移动」");

            Assert.IsFalse(g.CardManager.MoveCardToArea(att, area1),
                "★「不能移动」⇒ 移动必须被**拒绝**（返回 false）");
            Assert.AreEqual(area0, att.ZoneDetailId, "★一步都没动（拒绝不是只打日志）");
        }
    }
}
