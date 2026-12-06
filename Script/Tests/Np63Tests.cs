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
    /// 【NP63·2026-11-18】CQ003 空间转移术：**可选、恰好一个、且不减费**的横置额外费用 ＋
    /// 「已支付额外费用」分支谓词。
    ///
    /// 结论先说：`TapAnySubCategory`（LC008）**不能复用**——它是"每横置一个减 1 费"，
    /// 而 CQ003 一分钱都不减，只是解锁卡面后半句。硬复用等于在减费分支里塞一条"减 0"的旁路。
    ///
    /// 本批两处新原语：
    ///  · `ExtraCostKind.TapOneSubCategory`（候选与 LC008 同源，区别是上限 1、减费恒 0、留支付凭据）；
    ///  · 条件谓词 `已支付额外费用`（读 `CardInstance.ExtraCostPaid`）。
    ///
    /// 🔴 **本条的实现陷阱**：`ExtraCostPaid` 必须写在 `MoveCardToStackForPlay` **之后**。
    /// 那条路径调 `MoveToStack(resetToBaseState: true)` → `ResetToBaseState()`，
    /// 而它里面有一行 `ExtraCostPaid = false`（"回手牌/牌库即重置"）。
    /// 写在支付阶段 ⇒ 入栈时被清 ⇒ 效果侧恒判"未支付" ⇒ 后半句"横置该角色"永远不执行，且**没有任何报错**。
    ///
    /// 反向验证见工单 NP63 回执。
    /// </summary>
    public class Np63Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string EffectId = "CQ003_1_MoveEnemyToOtherArea";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261126 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            // CQ003 要「黄忠诚 1」：忠诚是**从资产区卡的 Colors 现算**的（`GetColorLoyalty` 每次新建字典），
            // 不是可写的计数板 —— 所以只能往资产区放黄卡。不补这一行 PlayCard 会以
            // 「忠诚不足，无法打出」失败，而那条失败**恰好也是 return false**，
            // 会让"非法候选应拒绝"这类负例**因错误原因变绿**（假绿）。
            game.ZoneManager.MoveToAsset(
                game.CardManager.CreateCardInstance(Probe("T63_loy1", color: CardColor.Yellow), 1), 1);
            game.ZoneManager.MoveToAsset(
                game.CardManager.CreateCardInstance(Probe("T63_loy2", color: CardColor.Yellow), 1), 1);
            game.ZoneManager.MoveToAsset(
                game.CardManager.CreateCardInstance(Probe("T63_loy3", color: CardColor.Yellow), 2), 2);
            return game;
        }

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>造一张探针角色（默认人类子类别；可指定子类别与防御）。</summary>
        private static PlayerCardData Probe(string uid, string[] subs = null, int defense = 3,
            CardCategory cat = CardCategory.Character, CardColor color = CardColor.Brown)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 2, CategoryFlag = cat,
                Strength = 0, Defense = defense,
                Colors = new Array<CardColor> { color },
                SubCategories = new Array<string>(),
            };
            if (subs != null) foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        private static CardInstance InHand(GameInitializer game, PlayerCardData tmpl, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToHand(card, playerId);
            return card;
        }

        // ==================== ① 形态 ====================

        /// <summary>
        /// 形态锁：额外费用＝`TapOneSubCategory`（不是 LC008 的任意数量、不是 JC081 的展示手牌），
        /// 且**必填字段**是 `TapSubCategory="法师"`、`Mandatory=false`。
        /// </summary>
        public void TestNp63_形态_额外费用是横置一个法师且可选()
        {
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            Assert.IsNotNull(tmpl, "CQ003 模板必须能加载");
            Assert.IsNotNull(tmpl.ExtraCost, "『额外费用：你可以横置一个本方法师角色』必须挂 ExtraCost");
            Assert.AreEqual(ExtraCostKind.TapOneSubCategory, tmpl.ExtraCost.Kind,
                "★新 Kind：恰好一个、且**不减费**（不是 TapAnySubCategory 的『每横置一个减 1』）");
            Assert.AreEqual("法师", tmpl.ExtraCost.TapSubCategory, "候选限定本方法师角色");
            Assert.IsFalse(tmpl.ExtraCost.Mandatory,
                "『你可以』⇒ 不横置也能打出（Mandatory=true 会在无候选时整张卡打不出）");
        }

        /// <summary>
        /// 形态锁：两个槽（地区＋敌方角色）、不能原地移动、动作＝移动＋（已付时）横置、否则只移动。
        /// </summary>
        public void TestNp63_形态_两槽与分支动作()
        {
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var e = Find(tmpl, EffectId);
            Assert.IsNotNull(e, "CQ003 行动效果必须已落地");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡＝法术结算时机");
            Assert.AreEqual(PlayTiming.MainPhase, e.PlayTiming, "卡文前缀『行动：』＝行动档");
            Assert.AreEqual("已支付额外费用", e.Condition?.BranchPredicate,
                "★分支谓词必须是它（写成 Predicate 会让整条效果在未支付时被门禁吞掉）");
            Assert.AreEqual(2, e.TargetSlots.Count, "地区槽 ＋ 敌方角色槽");
            Assert.AreEqual(TargetKind.Area, e.TargetSlots[0].Spec.Kind, "槽 0＝目标地区");
            Assert.IsFalse(e.TargetSlots[0].Optional, "地区必选");
            Assert.AreEqual(TargetKind.Character, e.TargetSlots[1].Spec.Kind, "槽 1＝目标敌方角色");
            Assert.IsTrue(e.TargetSlots[1].ExcludeInChosenArea,
                "★『移动至**另一个**地区』⇒ 已在目标地区的角色不进候选（不能原地移动）");
            Assert.AreEqual(1, e.TargetSlots[1].Spec.Restrictions.Count, "只一条限制：敌方");
            Assert.AreEqual(TargetRestriction.Enemy, e.TargetSlots[1].Spec.Restrictions[0], "目标限敌方角色");

            Assert.AreEqual(2, e.Actions.Count, "已支付：移动 ＋ 横置");
            Assert.AreEqual(ActionVerb.Move, e.Actions[0].Verb, "先移动");
            Assert.AreEqual("目标", e.Actions[0].Args[0], "移动对象＝槽 1 的角色（不是来源卡自己）");
            Assert.AreEqual(ActionVerb.Tap, e.Actions[1].Verb, "再横置该角色");
            Assert.AreEqual("目标", e.Actions[1].Args[0], "横置对象同上");

            Assert.AreEqual(1, e.Condition.ElseBranch.Count,
                "★未支付也必须**照样移动**（ElseBranch 留空＝整条什么都不做，卡就白打了）");
            Assert.AreEqual(ActionVerb.Move, e.Condition.ElseBranch[0].Verb, "否则分支＝只移动");
            Assert.AreEqual("目标", e.Condition.ElseBranch[0].Args[0], "移动的仍是那个敌方角色");
        }

        // ==================== ② 候选 ====================

        /// <summary>
        /// 候选唯一判据：本方 ＋ 场上 ＋ 角色 ＋ 未横置 ＋ 具『法师』子类别。
        /// 与 LC008 同源（同一个 `GetExtraCostTapCandidates`），因此敌方/已横置/非法师全不合格。
        /// </summary>
        public void TestNp63_候选只认本方未横置法师()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var okMage = OnField(game, Probe("T63_m_ok", new[] { "法师" }), 1, area);
            var tapped = OnField(game, Probe("T63_m_tap", new[] { "法师" }), 1, area);
            tapped.SetTapped(true);
            var plain = OnField(game, Probe("T63_m_plain", new[] { "人类" }), 1, area);
            var enemy = OnField(game, Probe("T63_m_enemy", new[] { "法师" }), 2, area);

            var cands = game.TurnManager.GetExtraCostTapCandidates(1, "法师");
            Assert.AreEqual(1, cands.Count, "只剩未横置的本方法师");
            Assert.IsTrue(ReferenceEquals(cands[0], okMage), "就是它");
            Assert.IsFalse(cands.Contains(tapped), "★已横置的不能再横置一次");
            Assert.IsFalse(cands.Contains(plain), "★非法师不合格");
            Assert.IsFalse(cands.Contains(enemy), "★敌方法师不合格");
        }

        // ==================== ③ 支付：不减费 ＋ 凭据写入 ====================

        /// <summary>
        /// 打出并支付额外费用：**费用照付 1 点**（不减），且入栈后 `ExtraCostPaid=true`。
        /// ★这是与 LC008 的分界线：若误复用 `TapAnySubCategory`，实付会变成 0。
        /// </summary>
        public void TestNp63_支付后不减费且凭据写入实例()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var mage = OnField(game, Probe("T63_mage", new[] { "法师" }), 1, areas[0]);
            var victim = OnField(game, Probe("T63_victim"), 2, areas[0]);
            game.PlayerManager.GrantTemporaryMana(1, 5);

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            var choices = new List<TargetChoice>
            {
                TargetChoice.Area(areas[1]),
                TargetChoice.Card(victim.UID),
            };
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1,
                null, new List<string> { mage.UID });

            Assert.IsTrue(ok, "额外费用合法 ⇒ 应能打出");
            Assert.AreEqual(1, manaBefore - game.PlayerManager.GetAvailableMana(1),
                "★实付 1 点（基础费用）——**额外费用不减费**，与 LC008『每横置一个减 1』不同");
            Assert.IsTrue(mage.IsTapped, "被选中的法师被横置（这是代价）");
            Assert.IsTrue(spell.ExtraCostPaid,
                "★支付凭据必须活到入栈之后（写在支付阶段会被 ResetToBaseState 清掉）");
        }

        // ==================== ④ 效果侧分支 ====================

        /// <summary>
        /// 已支付：角色移动到选定地区 **且** 被横置。
        /// </summary>
        public void TestNp63_已支付则移动并横置()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var src = OnField(game, tmpl, 1, areas[0]);
            var victim = OnField(game, Probe("T63_v1"), 2, areas[0]);
            src.ExtraCostPaid = true;

            var e = Find(tmpl, EffectId);
            game.EffectEngine.ResolveEffect(e, src, victim, areas[2], -1, -1, -1,
                new List<TargetChoice> { TargetChoice.Area(areas[2]), TargetChoice.Card(victim.UID) });

            Assert.AreEqual(areas[2], victim.ZoneDetailId, "★移动到选定地区");
            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "仍在场上");
            Assert.IsTrue(victim.IsTapped, "★已支付额外费用 ⇒ 该角色被横置");
        }

        /// <summary>
        /// 未支付：角色**照样移动**，但不横置。
        /// ★若 ElseBranch 被留空（或误把谓词写成 Predicate），这条会红。
        /// </summary>
        public void TestNp63_未支付则只移动不横置()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var src = OnField(game, tmpl, 1, areas[0]);
            var victim = OnField(game, Probe("T63_v2"), 2, areas[0]);
            src.ExtraCostPaid = false;

            var e = Find(tmpl, EffectId);
            game.EffectEngine.ResolveEffect(e, src, victim, areas[2], -1, -1, -1,
                new List<TargetChoice> { TargetChoice.Area(areas[2]), TargetChoice.Card(victim.UID) });

            Assert.AreEqual(areas[2], victim.ZoneDetailId, "★未支付也**照样移动**（否则整张卡白打）");
            Assert.IsFalse(victim.IsTapped, "★未支付 ⇒ 不横置");
        }

        // ==================== ⑤ 不能原地移动 ====================

        /// <summary>
        /// 「移动至**另一个**地区」的候选侧判据：已在目标地区内的敌方角色**不进候选**。
        /// ★这是 `ExcludeInChosenArea` 的行为面（结构断言只证明字段写上了，不证明它真在筛）。
        /// </summary>
        public void TestNp63_不能原地移动()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var src = OnField(game, tmpl, 1, areas[0]);
            var stay = OnField(game, Probe("T63_same"), 2, areas[2]);    // 已经在目标地区
            var other = OnField(game, Probe("T63_other"), 2, areas[0]);  // 在别的地区

            var e = Find(tmpl, EffectId);
            var chosen = new List<TargetChoice> { TargetChoice.Area(areas[2]), TargetChoice.Empty };
            var cand = MultiTargetSlots.CollectSlot(e, 1, 1, chosen, game.ZoneManager,
                game.CardManager, game.PlayerManager, src, game.AreaManager);

            bool hasOther = false, hasStay = false;
            foreach (var c in cand.Cards)
            {
                if (ReferenceEquals(c, other)) hasOther = true;
                if (ReferenceEquals(c, stay)) hasStay = true;
            }
            Assert.IsTrue(hasOther, "在别的地区的敌方角色可选");
            Assert.IsFalse(hasStay, "★已在目标地区的角色不在候选（『另一个地区』＝不能原地移动）");
        }

        // ==================== ⑥ 拒绝非法支付 ====================
        /// <summary>
        /// 传两个横置候选 ⇒ 拒绝（卡文是"**一个**"）。
        /// ★若实现静默只取第一个，玩家会以为付了 2 个却只横置 1 个。
        /// </summary>
        public void TestNp63_横置两个候选则拒绝()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var m1 = OnField(game, Probe("T63_m1", new[] { "法师" }), 1, areas[0]);
            var m2 = OnField(game, Probe("T63_m2", new[] { "法师" }), 1, areas[0]);
            var victim = OnField(game, Probe("T63_v3"), 2, areas[0]);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl),
                "前置：忠诚足够（否则下面的 IsFalse 会因『忠诚不足』这个**别的原因**变绿＝假绿）");

            var choices = new List<TargetChoice> { TargetChoice.Area(areas[1]), TargetChoice.Card(victim.UID) };
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1,
                null, new List<string> { m1.UID, m2.UID });

            Assert.IsFalse(ok, "★『一个』⇒ 两个候选必须拒绝，不能静默只横置一个");
            Assert.IsFalse(m1.IsTapped || m2.IsTapped, "拒绝时不得已经横置任何角色（代价白付）");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "拒绝时不得扣费");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "卡留在手牌");
        }

        /// <summary>
        /// 横置一个**非法**候选（已横置的法师）⇒ 拒绝。
        /// </summary>
        public void TestNp63_非法候选则拒绝()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var mage = OnField(game, Probe("T63_m_t", new[] { "法师" }), 1, areas[0]);
            mage.SetTapped(true);
            var victim = OnField(game, Probe("T63_v4"), 2, areas[0]);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl),
                "前置：忠诚足够（否则 IsFalse 会因为忠诚而不是因为候选非法变绿）");

            var choices = new List<TargetChoice> { TargetChoice.Area(areas[1]), TargetChoice.Card(victim.UID) };
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1,
                null, new List<string> { mage.UID });

            Assert.IsFalse(ok, "★已横置的角色不能作为横置代价（拒绝，不静默放行）");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "卡留在手牌");
        }

        /// <summary>
        /// 不支付额外费用也能正常打出（『你可以』），且入栈后 `ExtraCostPaid=false`。
        /// </summary>
        public void TestNp63_不支付也能打出()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var victim = OnField(game, Probe("T63_v5"), 2, areas[0]);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            var choices = new List<TargetChoice> { TargetChoice.Area(areas[1]), TargetChoice.Card(victim.UID) };
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1, null, null);

            Assert.IsTrue(ok, "『你可以』⇒ 不横置也能打出");
            Assert.AreEqual(1, manaBefore - game.PlayerManager.GetAvailableMana(1), "照付 1 点费用");
            Assert.IsFalse(spell.ExtraCostPaid, "没付额外费用 ⇒ 凭据为 false");
        }
    }
}
