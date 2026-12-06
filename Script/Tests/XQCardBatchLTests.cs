using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ 卡效果·批 L】2026-11-04。三张卡、四个新口径：
    ///
    ///  · **XQ009 临时征召**：「翻面且不需付费」复用 `Uncover`（走 `RevealCard`，天然免付费/免忠诚）；
    ///    「回合结束时若仍在场则潜伏」＝ 新动词 `ScheduleTurnEndLatent` ＋ `EffectEngine.ApplyTurnEndLatents()`
    ///    （在 `OnTurnEnded` **之前**兑现）。
    ///  · **XQ020 灵魂通道**：双卡槽「另一张由**相同玩家**操控的卡」＝ 新 `TargetSlot.SameControllerAsSlot`
    ///    （`Friendly/Enemy` 表达不了"与上一槽同一玩家"）＋ `ReferenceOnly`（目的地不单独跑动作）；
    ///    「把所有标志移过去」＝ 新动词 `MoveAllCounters`。
    ///  · **XQ025 监控探头**：「向所结附地区秘密派遣 +1」＝ 新 `StaticKind.DeployCovertCostPlus`
    ///    （持续规则；唯一查询口径 `EffectEngine.DeployCovertExtraCost`，权威扣费在 `TurnManager.DeployCovert`）。
    /// </summary>
    public class XQCardBatchLTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261116 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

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

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character, int cost = 1)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = cat,
                Strength = 0,
                Defense = 3,
            };
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        /// <summary>把附属卡结附到地区（`AttachedZone` ＋ `ZoneDetailId=地区UID`），供 `Scope=AttachTarget` 的效果生效。</summary>
        private static CardInstance AttachedToArea(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToAttachedZone(c, area, pid);
            return c;
        }

        // ==================== 结构 ====================

        /// <summary>XQ009：快速行动翻面（免付费）+ 登记回合结束潜伏。</summary>
        public void TestXQ009_结构_翻面并登记回合结束潜伏()
        {
            var tmpl = Load("XQ009_linshizhengzhao");
            var e = Find(tmpl, "XQ009_1_UncoverOwnCovertThenLatentAtTurnEnd");
            Assert.IsNotNull(e, "XQ009 应有『快速行动：翻面 + 回合结束潜伏』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出结算");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "卡文『**快速行动**』⇒ 响应窗口可打出");
            Assert.AreEqual(TargetKind.Covert, e.Target.Kind, "卡文『目标本方**暗藏者**』（不是正面角色）");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.Friendly), "卡文『**本方**暗藏者』");
            Assert.AreEqual(2, e.Actions.Count, "两段动作：翻面 + 登记");
            Assert.AreEqual(ActionVerb.Uncover, e.Actions[0].Verb, "段①＝翻面（走 RevealCard，天然免付费）");
            Assert.AreEqual(ActionVerb.ScheduleTurnEndLatent, e.Actions[1].Verb, "段②＝登记回合结束潜伏（本批新增）");
            Assert.AreEqual(1, e.Actions[0].Args.Count, "段①带一个参数（对象）");
            Assert.AreEqual("目标", e.Actions[0].Args[0], "翻面对象＝本次目标");
        }

        /// <summary>XQ020：双卡槽（第二槽同控制者、只作参照）+ 整组标志移动。</summary>
        public void TestXQ020_结构_双卡槽与整组标志移动()
        {
            var tmpl = Load("XQ020_linghuntongdao");
            var e = Find(tmpl, "XQ020_1_MoveAllCountersToAnotherCard");
            Assert.IsNotNull(e, "XQ020 应有『把所有指示物标志移动到另一张卡』");
            Assert.AreEqual(2, e.TargetSlots.Count, "两个卡槽：源 + 目的地");
            var src = e.TargetSlots[0];
            var dst = e.TargetSlots[1];
            Assert.AreEqual(TargetKind.Character, src.Spec.Kind, "槽 0 大类＝角色");
            Assert.AreEqual(TargetKind.Attachment, src.Spec.KindAlt, "卡文『角色**或附属**』⇒ KindAlt 作 OR");
            Assert.IsFalse(src.Optional, "源必选");
            Assert.AreEqual(-1, src.SameControllerAsSlot, "槽 0 无依赖（哨兵值 -1）");
            Assert.AreEqual(0, dst.SameControllerAsSlot,
                "槽 1 须与槽 0 属于**同一控制者**（卡文『由**相同玩家**操控』——Friendly/Enemy 表达不了）");
            Assert.IsTrue(dst.ReferenceOnly, "槽 1 只是**目的地**，不得对它单独跑一遍动作序列");
            Assert.IsFalse(dst.Optional, "目的地必选");
            Assert.AreEqual(2, e.MinChosenSlots, "两个槽都要选");
            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.MoveAllCounters, e.Actions[0].Verb, "整组搬移（本批新增）");
            Assert.AreEqual("目标", e.Actions[0].Args[0], "来源＝本次动作目标（槽 0）");
            Assert.AreEqual("2", e.Actions[0].Args[1], "目的＝第 2 个卡槽");
        }

        /// <summary>XQ025：持续加价规则（Continuous + SelfUntapped + DeployCovertCostPlus）。</summary>
        public void TestXQ025_结构_未横置时派遣加价()
        {
            var tmpl = Load("XQ025_jiankongtantou");
            var e = Find(tmpl, "XQ025_1_DeployCovertCostPlusWhileUntapped");
            Assert.IsNotNull(e, "XQ025 应有『向所结附地区秘密派遣 +1』");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing,
                "登记表类规则必须 Continuous（写 Static 只会 AddStaticFlag ⇒ 登记表恒空、加价静默失效）");
            Assert.IsNotNull(e.PrereqSpec, "『只要未横置』必须结构化声明，否则横置后不解除");
            Assert.AreEqual(PrereqKind.SelfUntapped, e.PrereqSpec.Kind, "前提＝来源卡自身未横置");
            Assert.AreEqual(1, e.StaticEffects.Count, "一条静止规则");
            Assert.AreEqual(StaticKind.DeployCovertCostPlus, e.StaticEffects[0].Kind, "派遣加价（本批新增）");
            Assert.AreEqual("1", e.StaticEffects[0].Param, "卡文『额外增加**1**』");
            Assert.AreEqual(ZoneScope.AttachTarget, e.Scope, "附属卡结附后生效");
        }

        // ==================== XQ009 行为 ====================

        /// <summary>XQ009：暗藏者被翻面；回合结束时若仍在场则重新潜伏。</summary>
        [Scenario("SCN-XQ009-ADMISSION-1350FB06EC")]
        public void TestXQ009_翻面后回合结束重新潜伏()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var covert = OnField(game, Probe("T_l_covert"), 1, area);
            covert.SetCovert(true);
            Assert.IsTrue(covert.IsCovert, "前置：暗藏者");

            var e = Find(Load("XQ009_linshizhengzhao"), "XQ009_1_UncoverOwnCovertThenLatentAtTurnEnd");
            game.EffectEngine.ResolveEffect(e, covert, covert, area);

            Assert.IsFalse(covert.IsCovert, "段①：翻面（免付费现身）");
            game.EffectEngine.ApplyTurnEndLatents();
            Assert.IsTrue(covert.IsCovert, "段②：回合结束时仍在场 ⇒ 重新潜伏");
        }

        /// <summary>
        /// **负例关键**：登记之后**离场**的卡在回合结束时**不**潜伏（卡文"若…**仍然在场**"）。
        /// 没有这一条，"无条件潜伏"也能让上一条用例全绿。
        /// </summary>
        [Scenario("SCN-XQ009-ADMISSION-0C796E4B32")]
        public void TestXQ009_离场后回合结束不潜伏()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var covert = OnField(game, Probe("T_l_covert2"), 1, area);
            covert.SetCovert(true);

            var e = Find(Load("XQ009_linshizhengzhao"), "XQ009_1_UncoverOwnCovertThenLatentAtTurnEnd");
            game.EffectEngine.ResolveEffect(e, covert, covert, area);
            Assert.IsFalse(covert.IsCovert, "前置：已翻面");

            game.CardManager.MoveCardToGraveyard(covert);      // 模拟"被闪烁/被消灭"
            game.EffectEngine.ApplyTurnEndLatents();

            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone, "前置：已离场");
            Assert.IsFalse(covert.IsCovert, "已离场 ⇒ 回合结束不得潜伏它");
        }

        // ==================== XQ020 行为 ====================

        /// <summary>XQ020：源卡上的**全部类别**标志整组搬到目的卡（目的卡已有同类别时累加）。</summary>
        [Scenario("SCN-XQ020-ADMISSION-DA5E0A2A1E")]
        public void TestXQ020_整组标志搬到另一张卡()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var a = OnField(game, Probe("T_l_src"), 1, area);
            var b = OnField(game, Probe("T_l_dst"), 1, area);
            game.CardManager.AddCounter(a, "时间标志", 2);
            game.CardManager.AddCounter(a, "冥想标志", 1);
            game.CardManager.AddCounter(b, "时间标志", 1);

            var tmpl = Load("XQ020_linghuntongdao");
            var e = Find(tmpl, "XQ020_1_MoveAllCountersToAnotherCard");
            // ⚠ source 必须是**这张事务卡自己**（真实路径＝堆叠里的 XQ020），不能传槽 0 的卡：
            //   `TargetSpec.CanTargetSelf=false` 会把 `c == source` 的候选排除 ⇒ 源卡自己进不了槽。
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            var choices = new List<TargetChoice> { TargetChoice.Card(a.UID), TargetChoice.Card(b.UID) };
            game.EffectEngine.ResolveEffect(e, spell, a, area, -1, -1, -1, choices);

            Assert.AreEqual(0, a.Counters.Count, "源卡：所有标志都搬走，一个不剩");
            Assert.AreEqual(3, b.Counters["时间标志"], "目的卡同类别标志**累加**（1 + 2）");
            Assert.AreEqual(1, b.Counters["冥想标志"], "别的类别也一并搬过来");
        }

        /// <summary>
        /// **负例关键**：槽 1 的候选只含**与槽 0 同一控制者**的卡。
        /// 没有这一条，"任意另一张卡"也能让上一条用例全绿。
        /// </summary>
        [Scenario("SCN-XQ020-ADMISSION-CC8A082AB6")]
        public void TestXQ020_目的槽只收同一控制者的卡()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var src = OnField(game, Probe("T_l_src2"), 1, area);
            var mine = OnField(game, Probe("T_l_mine"), 1, area);
            var theirs = OnField(game, Probe("T_l_theirs"), 2, area);

            var e = Find(Load("XQ020_linghuntongdao"), "XQ020_1_MoveAllCountersToAnotherCard");
            var chosen = new List<TargetChoice> { TargetChoice.Card(src.UID), TargetChoice.Empty };
            var cands = MultiTargetSlots.CollectCards(e, 1, src.ControllerId, chosen,
                game.ZoneManager, game.CardManager, game.PlayerManager, src, game.AreaManager);

            bool hasMine = false, hasTheirs = false;
            foreach (var c in cands)
            {
                if (c.UID == mine.UID) hasMine = true;
                if (c.UID == theirs.UID) hasTheirs = true;
            }
            Assert.IsTrue(hasMine, "同一玩家操控的卡必须在候选里");
            Assert.IsFalse(hasTheirs, "卡文『由**相同玩家**操控』⇒ 对手的卡不得进候选");
        }

        // ==================== XQ025 行为 ====================

        /// <summary>XQ025：真卡进场后，向其所结附的地区秘密派遣 +1（其他地区不加）。</summary>
        [Scenario("SCN-XQ025-ADMISSION-23BBD5EC7A")]
        public void TestXQ025_派遣加价生效且只对所结附地区()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var here = areas[0];
            var elsewhere = areas.Count > 1 ? areas[1] : areas[0];
            var probe = AttachedToArea(game, Load("XQ025_jiankongtantou"), 1, here);

            Assert.AreEqual(1, game.EffectEngine.DeployCovertExtraCost(2, here),
                "对手向该地区派遣也应 +1（卡文写『**玩家**』⇒ 不限敌我）");
            Assert.AreEqual(1, game.EffectEngine.DeployCovertExtraCost(1, here), "控制者自己派遣同样 +1");
            if (elsewhere != here)
                Assert.AreEqual(0, game.EffectEngine.DeployCovertExtraCost(2, elsewhere),
                    "别的地区不受影响（只加『其所结附的地区』）");
            Assert.IsNotNull(probe, "前置：卡在场");
        }

        // ==================== 死亡回合号（XQ030 用；本批先立原语） ====================

        /// <summary>
        /// 【XQ 批M 前置原语】死亡回合号：`ResolveDeath` 时写入本回合号（用户口径「XQ030 可以增加时间戳记录」）。
        /// 与 `LastDeathAreaUid` 同一时点（进墓地会 `ResetToBaseState`，事后取不到）。
        /// </summary>
        public void TestDiedTurn_死亡时记录本回合()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var victim = OnField(game, Probe("T_m_died"), 1, area);
            Assert.AreEqual(-1, victim.DiedTurn, "前置：没死过 ⇒ -1");

            game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);

            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "前置：已进墓地");
            Assert.AreEqual(game.TurnManager.TurnCount, victim.DiedTurn,
                "死亡时记下本回合号（进墓地后仍可读——那是它没被 ResetToBaseState 清掉的原因）");
        }

        /// <summary>**负例关键**：非死亡离场不写死亡回合号（回手/回牌库不是"死亡"）。</summary>
        public void TestDiedTurn_非死亡离场不记录()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var c = OnField(game, Probe("T_m_alive"), 1, area);

            game.CardManager.ReturnCardToHand(c);

            Assert.AreEqual(-1, c.DiedTurn, "回手 ≠ 死亡 ⇒ 不得写死亡回合号");
        }

        /// <summary>
        /// **负例关键**：横置后加价失效（卡文「只要监控探头**未横置**」）。
        /// 前提重判走 `ReevaluatePrereqs`——真实对局里由横置动作的状态变化事件触发，这里显式调一次。
        /// </summary>
        [Scenario("SCN-XQ025-ADMISSION-B3506AAD4E")]
        public void TestXQ025_横置后加价失效()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var probe = AttachedToArea(game, Load("XQ025_jiankongtantou"), 1, area);
            Assert.AreEqual(1, game.EffectEngine.DeployCovertExtraCost(1, area), "前置：未横置时 +1");

            probe.IsTapped = true;
            game.EffectEngine.ReevaluatePrereqs(probe.ControllerId);

            Assert.AreEqual(0, game.EffectEngine.DeployCovertExtraCost(1, area),
                "横置 ⇒ 前提不满足 ⇒ 登记注销，加价必须消失");
        }
    }
}
