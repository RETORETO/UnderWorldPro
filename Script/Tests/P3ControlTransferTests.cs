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
    /// 【P3·控制权转移 + 到期归还（`ActionVerb.GainControl` / `ZoneManager.ChangeController`）→ JC129 操控心智】
    /// 卡文：行动：你获得目标敌方角色的控制权直到回合结束。
    ///
    /// 语义：
    ///  · 只改**控制者**（`ControllerId`），`OwnerId` 不变（与引擎内各处"夺控"口径一致：
    ///    归属/窗口/付费/激活都以控制者为准）；
    ///  · 经 `ZoneManager.ChangeController` 走**同一条**内部夺控出口（不变版；仍重算光环、前提并刷新 UI）；
    ///  · "直到回合结束"＝登记时效项（`TimedMod{Kind="Control", PlayerId=原控制者}`），
    ///    回合结束时由 `ExpireTurnEndEffects` **归还**给原控制者（卡已离场则安全跳过）。
    /// </summary>
    public class P3ControlTransferTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 173 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData Probe(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        // ==================== ① 结构 ====================

        public void TestControl_JC129结构()
        {
            var tmpl = Load("JC129_caokongxinzhi");
            Assert.IsNotNull(tmpl, "JC129 模板应可加载");
            var e = FindEffect(tmpl, "JC129_1_GainControlUntilEndOfTurn");
            Assert.IsNotNull(e, "JC129 应有『获得目标敌方角色控制权』效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡结算时机");
            Assert.AreEqual(PlayTiming.MainPhase, e.PlayTiming, "卡文『行动：』→ 行动阶段打出");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标＝角色");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.Enemy), "目标限定**敌方**角色");
            Assert.AreEqual(ActionVerb.GainControl, e.Actions[0].Verb, "动作＝获得控制权");
            Assert.AreEqual("直到回合结束", e.Actions[0].Args[1], "期限＝直到回合结束");
            Assert.AreEqual("直到回合结束", e.Duration, "时效＝直到回合结束");
        }

        // ==================== ② 变更控制者：只改 ControllerId，OwnerId 不变 ====================

        public void TestControl_只改控制者不改拥有者()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var enemy = game.CardManager.CreateCardInstance(Probe("TS_ct_enemy"), 2);
            game.ZoneManager.MoveToArea(enemy, area, 2);
            Assert.AreEqual(2, enemy.ControllerId, "前置：控制者＝P2");
            Assert.AreEqual(2, enemy.OwnerId, "前置：拥有者＝P2");

            int version = enemy.VersionId;
            game.ZoneManager.ChangeController(enemy, 1);
            Assert.AreEqual(version, enemy.VersionId, "仅变更控制者不改变牌的版本");

            Assert.AreEqual(1, enemy.ControllerId, "控制者已变更为 P1");
            Assert.AreEqual(2, enemy.OwnerId, "**拥有者不变**（夺控不改归属）");
            Assert.AreEqual(area, enemy.ZoneDetailId, "不移动地区");
        }

        // ==================== ③ 端到端：事务卡结算 → 获得控制权；回合结束 → 归还 ====================

        [Scenario("SCN-JC129-CONTROL")]
        public void TestControl_获得控制权并在回合结束归还()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var enemy = game.CardManager.CreateCardInstance(Probe("TS_ct_enemy2"), 2);
            game.ZoneManager.MoveToArea(enemy, area, 2);
            var sorcery = game.CardManager.CreateCardInstance(Load("JC129_caokongxinzhi"), 1);

            var e = FindEffect(sorcery.PlayerTemplate, "JC129_1_GainControlUntilEndOfTurn");
            int version = enemy.VersionId;
            game.CardManager.AddCounter(enemy, "时间标志", 1);
            enemy.MarkAbilityUsedThisTurn("TS_ControlCounter");
            EffectEngine.Instance.ResolveEffect(e, sorcery, enemy, area);
            Assert.AreEqual(version, enemy.VersionId, "JC129 夺控不变版");
            Assert.AreEqual(1, enemy.Counters["时间标志"], "夺控不清标志");
            Assert.IsTrue(enemy.IsAbilityLimitReached("TS_ControlCounter", 1), "夺控不重置发动次数");

            Assert.AreEqual(1, enemy.ControllerId, "结算后由**施术者 P1** 控制");
            Assert.AreEqual(2, enemy.OwnerId, "拥有者仍是 P2");
            Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone, "控制权变更不移动卡");
            var snapshot = new TargetValidity.TargetSnapshot(area, 1);
            var unrestricted = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true };
            Assert.IsTrue(TargetValidity.Check(sorcery, enemy, unrestricted, snapshot).valid, "不分敌我的目标保持有效");
            var enemyOnly = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true,
                Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy } };
            Assert.IsFalse(TargetValidity.Check(sorcery, enemy, enemyOnly, snapshot).valid, "限定敌方的效果仍按当前敌我关系复检");

            // 回合结束：归还
            EffectEngine.Instance.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.AreEqual(2, enemy.ControllerId, "回合结束 → 控制权**归还**原控制者 P2");
            Assert.AreEqual(version, enemy.VersionId, "归还也不变版");
            Assert.AreEqual(1, enemy.Counters["时间标志"], "归还不清标志");
        }

        /// <summary>常驻期限（非"直到回合结束"）→ 不登记归还。</summary>
        public void TestControl_常驻期限不归还()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var enemy = game.CardManager.CreateCardInstance(Probe("TS_ct_enemy3"), 2);
            game.ZoneManager.MoveToArea(enemy, area, 2);

            var data = new EffectData
            {
                EffectId = "TS_ct_permanent",
                Timing = EffectTiming.OnSorceryCast,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.GainControl, Args = new Array<string> { "目标", "常驻" } },
                },
                Duration = "常驻",
            };
            var src = game.CardManager.CreateCardInstance(Probe("TS_ct_src"), 1);
            EffectEngine.Instance.ResolveEffect(data, src, enemy, area);
            Assert.AreEqual(1, enemy.ControllerId, "已夺取控制权");

            EffectEngine.Instance.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.AreEqual(1, enemy.ControllerId, "常驻 → 回合结束**不**归还");
        }

        /// <summary>卡在归还前已离场 → 安全跳过（不报错、不误改）。</summary>
        public void TestControl_卡离场后归还安全跳过()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var enemy = game.CardManager.CreateCardInstance(Probe("TS_ct_enemy4"), 2);
            game.ZoneManager.MoveToArea(enemy, area, 2);
            var sorcery = game.CardManager.CreateCardInstance(Load("JC129_caokongxinzhi"), 1);

            var e = FindEffect(sorcery.PlayerTemplate, "JC129_1_GainControlUntilEndOfTurn");
            EffectEngine.Instance.ResolveEffect(e, sorcery, enemy, area);
            Assert.AreEqual(1, enemy.ControllerId, "前置：已夺取");

            game.CardManager.ResolveDeath(enemy, CardManager.DeathCause.Destroy);
            EffectEngine.Instance.ExpireTurnEndEffects(game.TurnManager.TurnCount);   // 不应抛异常

            Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone, "卡仍在墓地");
        }

        public void TestControl_先操控心智后初拥_回合结束仍由初拥操控()
            => CheckMindControlAndEmbrace(removeEmbraceFirst: false);

        public void TestControl_先操控心智后初拥_先失去初拥不提前结束临时夺控()
            => CheckMindControlAndEmbrace(removeEmbraceFirst: true);

        private static void CheckMindControlAndEmbrace(bool removeEmbraceFirst)
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("mixed-control-host", "人类"), 2);
            int version = host.VersionId;
            var sorcery = BtFixture.Hand(game, "JC129_caokongxinzhi");
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, sorcery.UID, null, host.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, host.ControllerId);
            var embrace = BtFixture.Hand(game, "JC036_chuyong");
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, embrace.UID, null, host.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, embrace.AttachedTo);
            Assert.IsTrue(host.HasSubCategory("吸血鬼"));
            if (removeEmbraceFirst)
            {
                game.CardManager.DestroyInstance(embrace);
                Assert.AreEqual(1, host.ControllerId, "初拥结束不能提前撤销仍在期限内的临时夺控");
                Assert.IsFalse(host.HasSubCategory("吸血鬼"));
            }

            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.AreEqual(removeEmbraceFirst ? 2 : 1, host.ControllerId, "仅结束临时夺控");
            if (!removeEmbraceFirst)
            {
                Assert.AreEqual(host, embrace.AttachedTo);
                Assert.IsTrue(host.HasSubCategory("吸血鬼"));
                game.CardManager.DestroyInstance(embrace);
            }
            Assert.AreEqual(2, host.ControllerId, "所有夺控结束才归还给物主");
            Assert.AreEqual(version, host.VersionId, "换操控者与归还都不变版");
        }

        public void TestControl_先初拥后操控心智_临时到期恢复初拥()
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("embrace-before-mind", "人类"), 2);
            var embrace = BtFixture.Hand(game, "JC036_chuyong");
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, embrace.UID, null, host.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, host.ControllerId);
            int version = host.VersionId;
            var sorcery = BtFixture.Hand(game, "JC129_caokongxinzhi", 2);
            game.TurnManager.FirstPlayerId = 2;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.PlayerActionService.PlayCard(2, sorcery.UID, null, host.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, host.ControllerId, "后结算的临时夺控在有效期内覆盖初拥");
            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.AreEqual(1, host.ControllerId, "时效结束后恢复仍结附的初拥");
            Assert.AreEqual(host, embrace.AttachedTo);
            Assert.AreEqual(version, host.VersionId);
        }

        public void TestControl_初拥宿主死亡时不广播原地归还且保留旧操控者()
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("dying-emb-host", "人类"), 2);
            var embrace = BtFixture.Hand(game, "JC036_chuyong");
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, embrace.UID, null, host.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, host.ControllerId);
            int version = host.VersionId;
            var reportedZones = new System.Collections.Generic.List<CardZone>();
            game.ZoneManager.OnCardMoved += (c, zone, _, _) =>
            {
                if (c == host) reportedZones.Add(zone);
            };
            Assert.IsTrue(game.CardManager.ResolveDeath(host, CardManager.DeathCause.Destroy));
            Assert.AreEqual(CardZone.Graveyard, host.CurrentZone);
            Assert.AreEqual(2, host.ControllerId);
            Assert.AreEqual(1, host.LastControllerBeforeDeath);
            Assert.AreEqual(version + 1, host.VersionId);
            Assert.AreEqual(1, reportedZones.Count);
            Assert.AreEqual(CardZone.Graveyard, reportedZones[0]);
        }

        public void TestControl_易主角色换区只变版一次且仅广播实际落点()
        {
            foreach (var destination in new[] { CardZone.Graveyard, CardZone.Hand, CardZone.Deck, CardZone.ScoreZone, CardZone.Stack })
            {
                var game = BtFixture.Game();
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("stolen-zone-" + destination), 2);
                var sorcery = BtFixture.Hand(game, "JC129_caokongxinzhi");
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, sorcery.UID, null, host.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, host.ControllerId);
                int version = host.VersionId;
                var reportedZones = new System.Collections.Generic.List<CardZone>();
                game.ZoneManager.OnCardMoved += (c, zone, _, _) =>
                {
                    if (c == host) reportedZones.Add(zone);
                };
                switch (destination)
                {
                    case CardZone.Graveyard:
                        Assert.IsTrue(game.CardManager.ResolveDeath(host, CardManager.DeathCause.Destroy));
                        Assert.AreEqual(1, host.LastControllerBeforeDeath, "保留离场前的操控者");
                        break;
                    case CardZone.Hand: game.CardManager.MoveCardToHand(host); break;
                    case CardZone.Deck: game.ZoneManager.MoveToDeckBottom(host, 2); break;
                    case CardZone.ScoreZone: game.ZoneManager.MoveToScore(host, 2); break;
                    case CardZone.Stack: game.ZoneManager.MoveToStack(host, 2, resetToBaseState: true); break;
                }
                Assert.AreEqual(destination, host.CurrentZone);
                Assert.AreEqual(2, host.ControllerId);
                Assert.AreEqual(version + 1, host.VersionId, destination.ToString());
                Assert.AreEqual(1, reportedZones.Count, "不得先广播旧区里的假移动");
                Assert.AreEqual(destination, reportedZones[0]);
            }
        }

        public void TestControl_用指定操控者进场仅换区变版一次()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var card = game.CardManager.CreateCardInstance(Probe("TS_claimed_entry"), 2);
            game.ZoneManager.MoveToGraveyard(card, 2);
            int before = card.VersionId;
            Assert.IsTrue(game.CardManager.MoveCardToArea(card, area, entryControllerId: 1));
            Assert.AreEqual(1, card.ControllerId);
            Assert.AreEqual(2, card.OwnerId);
            Assert.AreEqual(before + 1, card.VersionId, "换区进场只更新一次，指定新操控者不额外更新");
        }

        /// <summary>已是本方控制 → 不重复夺取（幂等提示，避免时效项错记原控制者）。</summary>
        public void TestControl_已是本方控制则跳过()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var own = game.CardManager.CreateCardInstance(Probe("TS_ct_own"), 1);
            game.ZoneManager.MoveToArea(own, area, 1);
            var sorcery = game.CardManager.CreateCardInstance(Load("JC129_caokongxinzhi"), 1);

            var e = FindEffect(sorcery.PlayerTemplate, "JC129_1_GainControlUntilEndOfTurn");
            EffectEngine.Instance.ResolveEffect(e, sorcery, own, area);
            Assert.AreEqual(1, own.ControllerId, "仍由 P1 控制");

            // 结束后不应把它"归还"给 P2
            EffectEngine.Instance.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.AreEqual(1, own.ControllerId, "不会因跳过而错记归还对象");
        }
    }
}
