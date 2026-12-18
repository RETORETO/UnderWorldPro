using System.Collections.Generic;
using System.Linq;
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
    /// 【NP68·2026-11-19】A 档卡：CQ035 / CQ013 / CQ021 / CQ024 / CQ022 / CQ031 / CQ012。
    ///
    /// <para>带 Scenario 的用例运行卡片对应入口并验证结算结果。</para>
    ///
    /// <para>每张卡至少一条**注入缺陷能转红**的用例，写在注释里标 ★。</para>
    /// </summary>
    public class CqNp68Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string WmDir = "res://Cards/Data/PlayerCards/WM/";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261119 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData LoadWm(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(WmDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, int defense = 3, int cost = 2,
            CardCategory cat = CardCategory.Character)
            => new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Strength = 0, Defense = defense,
                Colors = new Array<CardColor> { CardColor.Brown },
                SubCategories = new Array<string>(),
                _effectsInjected = true,
            };

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            Assert.IsTrue(false, $"卡 {tmpl.UID} 上找不到效果 {effectId}");
            return null;
        }

        private static void PutCouncil(GameInitializer game, string councilTres)
        {
            var data = Godot.ResourceLoader.Load<CouncilCardData>(CouncilDir + councilTres + ".tres");
            Assert.IsNotNull(data, $"找不到秘社 {councilTres}");
            for (int pid = 1; pid <= 2; pid++)
            {
                game.ZoneManager.ClearCouncilZone(pid);
                game.ZoneManager.MoveToCouncil(game.CardManager.CreateCardInstance(data, pid), pid);
            }
        }

        /// <summary>
        /// 摆一张**卡名**指定的秘社（用于 `秘社是` 谓词）。
        /// 不加载 `.tres`：卡池里的末日钟模板未必叫这个名字，而 `秘社是` 只比 `CardName`，
        /// 探针能精确控制"是／不是"，也避免为了测试去改卡数据。
        /// </summary>
        private static void PutProbeCouncil(GameInitializer game, string cardName)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                game.ZoneManager.ClearCouncilZone(pid);
                var probe = new CouncilCardData { CardName = cardName, UID = "T68_council_" + cardName };
                game.ZoneManager.MoveToCouncil(game.CardManager.CreateCardInstance(probe, pid), pid);
            }
        }

        /// <summary>把一张附属真正**结附**到宿主上（只 `MoveToArea` 会让它大类仍是"角色"，D16 目标复检会拒）。</summary>
        private static CardInstance AttachTo(GameInitializer game, CardInstance att, CardInstance host, string area, int owner)
        {
            att.IsAttached = true;
            att.AttachedTo = host;
            host.AttachedCards.Add(att);
            game.ZoneManager.MoveToAttachedZone(att, area, owner);
            game.EffectEngine.RegisterPersistent(att);
            return att;
        }

        /// <summary>把堆叠跑空（无视图时触发按收集顺序入栈但不自动结算）。</summary>
        private static void SettleAll(GameInitializer game)
        {
            var m = typeof(TurnManager).GetMethod("ResolveStackTop",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.IsNotNull(m, "找不到 ResolveStackTop（改名了就更新本用例）");
            for (int guard = 0; guard < 40; guard++)
            {
                if (game.TurnManager.StackManagerRef == null || game.TurnManager.StackManagerRef.IsEmpty) return;
                m.Invoke(game.TurnManager, null);
            }
            Assert.IsTrue(false, "堆叠 40 轮仍未跑空（疑似触发死循环）");
        }

        // ==================== CQ035 多功能人型作战平台 ====================

        /// <summary>形态：四个互斥模式，每个模式的动作与卡文逐项对应。</summary>
        public void TestNP68_CQ035_四模式形态()
        {
            var data = LoadCq("CQ035_duogongnengrenxingzuozhanpingtai");
            var e = Find(data, "CQ035_3_ChooseBattleMode");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "进场触发");
            Assert.IsFalse(e.Forced, "「进场触发」非「进场强制触发」⇒ 可选（§8.3.3）");
            Assert.AreEqual(4, e.Modes.Count, "★四个战斗模式");

            // 模式1：黑刀×2 ＋ 创伤2
            var m1 = e.ModeAt(0);
            Assert.AreEqual(2, m1.Actions.Count);
            Assert.AreEqual("黑刀", m1.Actions[0].Args[0], "模式1 第一个图标");
            Assert.AreEqual("2", m1.Actions[0].Args[1], "［黑刀］［黑刀］＝数量 2");
            Assert.AreEqual("创伤", m1.Actions[1].Args[0]);

            // 模式2：黑眼黑星 ＋ 撤回
            var m2 = e.ModeAt(1);
            Assert.AreEqual(3, m2.Actions.Count);
            Assert.AreEqual("撤回", m2.Actions[2].Args[0], "撤回走关键字通道");

            // 模式3：黑刀黑星 ＋ 防御1 ＋ 护卫3
            var m3 = e.ModeAt(2);
            Assert.AreEqual(4, m3.Actions.Count);
            Assert.AreEqual("护卫", m3.Actions[3].Args[0]);
            Assert.AreEqual("3", m3.Actions[3].Args[1], "护卫3");

            // 模式4：白眼白刀白星 ＋ 机动
            var m4 = e.ModeAt(3);
            Assert.AreEqual(4, m4.Actions.Count);
            Assert.AreEqual("机动", m4.Actions[3].Args[0]);
        }

        /// <summary>
        /// ★模式1 结算：黑刀两个 ⇒ 战斗 +2、且**双通道**（图标存在性也记上）；创伤 2。
        /// 注入缺陷（把第一个 Gain 的 "2" 改成 "1"）⇒ 战斗断言红。
        /// </summary>
        [Scenario("SCN-CQ035-BATTLE-MODE-0")]
        public void TestNP68_CQ035_模式一黑刀两份与创伤2()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ035_duogongnengrenxingzuozhanpingtai");
            var src = OnField(game, tmpl, 1, areas[0]);
            var e = Find(tmpl, "CQ035_3_ChooseBattleMode");

            int beforeCombat = src.GetAttribute("战斗");
            game.EffectEngine.ResolveEffect(e, src, null, areas[0], -1, -1, -1, null, 0);

            Assert.AreEqual(beforeCombat + 2, src.GetAttribute("战斗"), "★两个黑刀 ⇒ 战斗 +2");
            Assert.IsTrue(src.HasIcon("黑刀"), "图标存在性也要记（双通道）");
            Assert.AreEqual(2, src.GetAttribute("创伤"), "★创伤2");
            Assert.AreEqual(0, src.GetAttribute("护卫"), "模式1 不该给护卫 ⇒ 模式互斥");
        }

        /// <summary>
        /// ★模式4 结算：三种图标 ＋ 机动关键字。
        /// 注入缺陷（删掉第四个 Gain）⇒ 机动断言红。
        /// </summary>
        [Scenario("SCN-CQ035-BATTLE-MODE-3")]
        public void TestNP68_CQ035_模式四机动()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ035_duogongnengrenxingzuozhanpingtai");
            var src = OnField(game, tmpl, 1, areas[0]);
            var e = Find(tmpl, "CQ035_3_ChooseBattleMode");

            game.EffectEngine.ResolveEffect(e, src, null, areas[0], -1, -1, -1, null, 3);

            Assert.IsTrue(src.HasIcon("白眼") && src.HasIcon("白刀") && src.HasIcon("白星"), "三种图标");
            Assert.IsTrue(src.HasKeyword("机动"), "★机动走关键字通道");
            Assert.AreEqual(0, src.GetAttribute("创伤"), "模式4 没有创伤");
        }

        [Scenario("SCN-CQ035-BATTLE-MODE-1-2")]
        public void TestNP68_CQ035_模式二和模式三分别授予对应效果()
        {
            foreach (int mode in new[] { 1, 2 })
            {
                var game = NewGame();
                var area = Areas(game)[0];
                var template = LoadCq("CQ035_duogongnengrenxingzuozhanpingtai");
                var source = OnField(game, template, 1, area);
                int defense = source.CurrentDefense;
                game.EffectEngine.ResolveEffect(Find(template, "CQ035_3_ChooseBattleMode"), source, null, area, -1, -1, -1, null, mode);
                Assert.IsTrue(source.HasIcon("黑星"));
                Assert.AreEqual(mode == 1, source.HasIcon("黑眼"));
                Assert.AreEqual(mode == 1, source.HasActiveKeyword("撤回"));
                Assert.AreEqual(mode == 2, source.HasIcon("黑刀"));
                Assert.AreEqual(mode == 2 ? 3 : 0, source.GetAttribute("护卫"));
                Assert.AreEqual(defense + (mode == 2 ? 1 : 0), source.CurrentDefense);
            }
        }

        [Scenario("SCN-CQ-PRINTED-PUBLIC-NONASSET")]
        public void TestNP68_CQ035和CQ024_从手牌执行公开和非资产限制()
        {
            var game = BtFixture.Game();
            var area = Areas(game)[0];
            var platform = BtFixture.Hand(game, "CQ035_duogongnengrenxingzuozhanpingtai");
            var carmen = BtFixture.Hand(game, "CQ024_kamen");
            Assert.IsFalse(game.PlayerActionService.DeployCovert(1, platform.UID, area));
            foreach (var card in new[] { platform, carmen })
            {
                Assert.IsFalse(game.PlayerActionService.EstablishAsset(1, card.UID));
                Assert.AreEqual(CardZone.Hand, card.CurrentZone);
            }
            var ordinary = game.CardManager.CreateCardInstance(Probe("cq-ordinary"), 1);
            game.ZoneManager.MoveToHand(ordinary, 1);
            Assert.IsTrue(game.PlayerActionService.EstablishAsset(1, ordinary.UID));
        }

        // ==================== CQ013 命定的薇儿丹迪 ====================

        /// <summary>
        /// ★未毁灭 ⇒ 毁灭该地区（放毁灭标志），**不**放势力标志。
        /// 注入缺陷（把 BranchPredicate 写成 Predicate、ElseBranch 留空）⇒ 本用例红。
        /// </summary>
        [Scenario("SCN-CQ013-DESTROY-AREA")]
        public void TestNP68_CQ013_未毁灭则毁灭()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutProbeCouncil(game, "末日钟");
            var tmpl = LoadCq("CQ013_mingdingdeweierdandi");
            var src = OnField(game, tmpl, 1, areas[0]);
            var e = Find(tmpl, "CQ013_1_DestroyOrPlaceMark");

            var before = game.AreaManager.GetMarks(areas[2]);
            game.EffectEngine.ResolveEffect(e, src, null, areas[2], -1, -1, -1, null, -1);

            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(areas[2]), "★未毁灭 ⇒ 放毁灭标志");
            Assert.AreEqual(before.p1, game.AreaManager.GetMarks(areas[2]).p1, "★不该同时放势力标志（分支互斥）");
        }

        /// <summary>
        /// ★已毁灭 ⇒ 只在那个地区放**本方**势力标志，不再重复毁灭（每地区最多 1 个）。
        /// </summary>
        [Scenario("SCN-CQ013-MARK-DESTROYED-AREA")]
        public void TestNP68_CQ013_已毁灭则放势力标志()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutProbeCouncil(game, "末日钟");
            var tmpl = LoadCq("CQ013_mingdingdeweierdandi");
            var src = OnField(game, tmpl, 1, areas[0]);
            var e = Find(tmpl, "CQ013_1_DestroyOrPlaceMark");

            game.AreaManager.AddDestroyMark(areas[2]);
            int before = game.AreaManager.GetMarks(areas[2]).p1;

            game.EffectEngine.ResolveEffect(e, src, null, areas[2], -1, -1, -1, null, -1);

            Assert.AreEqual(before + 1, game.AreaManager.GetMarks(areas[2]).p1, "★已毁灭 ⇒ 本方 +1 势力标志");
            Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(areas[2]), "毁灭标志仍只有 1 个");
        }

        /// <summary>
        /// ★秘社门禁两侧都断：卡名＝末日钟时成立，别的卡名不成立。
        /// 注入缺陷（把 `秘社是` 写成比组织名的 `秘社为`）⇒ 正例红。
        /// </summary>
        [Scenario("SCN-CQ013-DOOM-COUNCIL")]
        public void TestNP68_CQ013_秘社名门禁()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ013_mingdingdeweierdandi");
            var src = OnField(game, tmpl, 1, areas[0]);

            PutProbeCouncil(game, "末日钟");
            Assert.IsTrue(game.EffectEngine.EvaluateCondition("秘社是", src, null, src, 1, null, "末日钟"),
                "★秘社卡名＝末日钟 ⇒ 成立");

            PutProbeCouncil(game, "哨兵");
            Assert.IsFalse(game.EffectEngine.EvaluateCondition("秘社是", src, null, src, 1, null, "末日钟"),
                "★秘社卡名＝哨兵 ⇒ 不成立（不是任意秘社都过）");
        }

        [Scenario("SCN-CQ013-SAME-DUEL-FLICKER")]
        public void TestNP68_CQ013_仅在自己开启的该次对抗中获胜才闪现()
        {
            foreach (int expectedWinner in new[] { 0, 1, 2 })
            {
                var game = BtFixture.Game();
                var area = Areas(game)[0];
                var template = LoadCq("CQ013_mingdingdeweierdandi");
                var source = OnField(game, template, 1, area);
                var ally = OnField(game, Probe("cq013-flicker-ally"), 1, area);
                var enemy = OnField(game, Probe("cq013-flicker-enemy"), 2, area);
                var outside = OnField(game, Probe("cq013-flicker-outside"), 2, Areas(game)[1]);
                var leftTemplate = Probe("cq013-left");
                var rightTemplate = Probe("cq013-right");
                leftTemplate.SecretValue = expectedWinner == 2 ? 1 : 9;
                rightTemplate.SecretValue = expectedWinner == 1 ? 1 : 9;
                var left = game.CardManager.CreateCardInstance(leftTemplate, 1);
                var right = game.CardManager.CreateCardInstance(rightTemplate, 2);
                game.ZoneManager.MoveToHand(left, 1);
                game.ZoneManager.MoveToHand(right, 2);
                BtFixture.Action(game);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                int version = source.VersionId;
                Assert.IsTrue(game.EffectEngine.ActivateAbility(source, Find(template, "CQ013_2_DuelThenFlicker"), null));
                JzWmFixture.Invoke(game, "ResolveStackTop");
                WmAdmissionCoverageTests.FinishDuel(gateway, left, right);
                Assert.AreEqual(expectedWinner == 1, source.VersionId > version, $"获胜者 {expectedWinner}");
                Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
                Assert.AreEqual(area, source.ZoneDetailId);
                Assert.IsFalse(source.IsCovert, "对抗结束后来源应正面留在原地区");
                int leftCount = game.StackManager.Entries.Count(e => e.SourceCardUid == source.UID
                    && e.EffectDataEffect?.EffectId == "CQ013_3_DestroyOtherCharactersLocal");
                Assert.AreEqual(expectedWinner == 1 ? 1 : 0, leftCount, "闪烁须在整段结束后恰有一次离场强制触发");
                Assert.AreEqual(CardZone.AreaZone, ally.CurrentZone, "入栈不等于结算");
                SettleAll(game);
                Assert.AreEqual(expectedWinner == 1 ? CardZone.Graveyard : CardZone.AreaZone, ally.CurrentZone);
                Assert.AreEqual(expectedWinner == 1 ? CardZone.Graveyard : CardZone.AreaZone, enemy.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, outside.CurrentZone, "不消灭其他地区的角色");
                Assert.AreEqual(CardZone.AreaZone, source.CurrentZone, "闪烁后仍排除来源自己");
            }
        }

        public void TestCQ013_真实变版离场收一次_区间移动不触发()
        {
            foreach (var mode in new[] { "移出游戏", "进堆叠", "附属迁区", "入墓", "回手", "换面", "原地变版", "地区间移动", "不变版夺控" })
            {
                var game = NewGame();
                var areas = Areas(game);
                var source = OnField(game, LoadCq("CQ013_mingdingdeweierdandi"), 1, areas[0]);
                var other = OnField(game, Probe("cq013-version-other"), 2, areas[0]);
                var outside = OnField(game, Probe("cq013-version-outside"), 2, areas[1]);
                int before = source.VersionId;
                switch (mode)
                {
                    case "移出游戏": game.ZoneManager.MoveToExiled(source); break;
                    case "进堆叠": game.ZoneManager.MoveToStack(source, 1); break;
                    case "附属迁区": game.ZoneManager.MoveToAttachedZone(source, areas[1], 1); break;
                    case "入墓": game.CardManager.DestroyInstance(source); break;
                    case "回手": game.ZoneManager.MoveToHand(source, 1); break;
                    case "换面": source.ApplyTransform(Probe("cq013-version-form")); break;
                    case "原地变版": source.BumpVersion(); break;
                    case "地区间移动": game.ZoneManager.MoveToArea(source, areas[1], 1); break;
                    case "不变版夺控": game.ZoneManager.ChangeController(source, 2); break;
                }
                if (mode == "不变版夺控") Assert.AreEqual(2, source.ControllerId);
                bool left = mode is not ("地区间移动" or "不变版夺控");
                Assert.AreEqual(left, source.VersionId != before, mode);
                var entries = game.StackManager.Entries.Where(e => e.SourceCardUid == source.UID
                    && e.EffectDataEffect?.EffectId == "CQ013_3_DestroyOtherCharactersLocal").ToList();
                Assert.AreEqual(left ? 1 : 0, entries.Count, mode);
                if (left) Assert.AreEqual(1, entries[0].ControllerId, "离场按旧版本的控制者收集：" + mode);
                SettleAll(game);
                Assert.AreEqual(left ? CardZone.Graveyard : CardZone.AreaZone, other.CurrentZone, mode);
                Assert.AreEqual(CardZone.AreaZone, outside.CurrentZone, mode);
                Assert.AreEqual(mode == "入墓", source.CurrentZone == CardZone.Graveyard, mode);
            }
        }

        [Scenario("SCN-CQ013-LEAVE-DESTROY-LOCAL")]
        public void TestNP68_CQ013_离场消灭原地区双方的其他角色()
        {
            var game = NewGame();
            var areas = Areas(game);
            var source = OnField(game, LoadCq("CQ013_mingdingdeweierdandi"), 1, areas[0]);
            var ally = OnField(game, Probe("cq013-leave-ally"), 1, areas[0]);
            var enemy = OnField(game, Probe("cq013-leave-enemy"), 2, areas[0]);
            var outside = OnField(game, Probe("cq013-leave-outside"), 1, areas[1]);
            game.ZoneManager.MoveToHand(source, 1);
            Assert.AreEqual("CQ013_3_DestroyOtherCharactersLocal", game.StackManager.Top?.EffectDataEffect?.EffectId);
            SettleAll(game);
            Assert.AreEqual(CardZone.Graveyard, ally.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone);
            Assert.AreEqual(CardZone.Hand, source.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, outside.CurrentZone);
        }

        // ==================== CQ021 舍生刃恭太郎 ====================

        /// <summary>★本卡控制者抓牌 ⇒ 在自己身上放一个［黑刀］标志。</summary>
        [Scenario("SCN-CQ021-3-MARK-ON-OWN-DRAW")]
        public void TestNP68_CQ021_抓牌放黑刀标志()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ021_sheshengrengongtailang");
            var src = OnField(game, tmpl, 1, areas[0]);

            game.TurnManager.DrawCardsForPlayer(1, 1);
            SettleAll(game);

            int n = src.Counters != null && src.Counters.TryGetValue("黑刀", out var v) ? v : 0;
            Assert.AreEqual(1, n, "★每当你抓牌时放一个［黑刀］标志");
        }

        /// <summary>
        /// ★对手抓牌不触发（`TriggerBySelf`）。注入缺陷（改 `TriggerByEnemy`）⇒ 这条红。
        /// </summary>
        [Scenario("SCN-CQ021-3-NO-MARK-ON-OPPONENT-DRAW")]
        public void TestNP68_CQ021_对手抓牌不触发()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ021_sheshengrengongtailang");
            var src = OnField(game, tmpl, 1, areas[0]);

            game.TurnManager.DrawCardsForPlayer(2, 1);
            SettleAll(game);

            int n = src.Counters != null && src.Counters.TryGetValue("黑刀", out var v) ? v : 0;
            Assert.AreEqual(0, n, "★对手抓牌不该触发本卡的「每当你抓牌时」");
        }

        /// <summary>声望/威名都带【隐秘】前提（`PrereqSpec`），不是无条件授予。</summary>
        [Scenario("SCN-CQ021-1-RENOWN-WITH-SECRET")]
        [Scenario("SCN-CQ021-1B-TRIGGER-DECLARED")]
        [Scenario("SCN-CQ021-2-WEIMING-WITH-SECRET")]
        public void TestNP68_CQ021_声望威名带隐秘前提()
        {
            var data = LoadCq("CQ021_sheshengrengongtailang");
            foreach (var id in new[] { "CQ021_1_RenownIfSecret", "CQ021_2_WeiMingIfSecret" })
            {
                var e = Find(data, id);
                Assert.IsNotNull(e.PrereqSpec, $"{id} 必须声明 PrereqSpec");
                Assert.AreEqual(PrereqKind.CouncilMark, e.PrereqSpec.Kind, $"{id} 前提种类＝秘社标志");
                Assert.AreEqual(CouncilMarks.Secret, e.PrereqSpec.Param, $"{id} 前提＝【隐秘】");
            }
            // 声望的**触发形态**必须另挂一条（固有关键字不会被模板合成）
            Assert.IsNotNull(Find(data, "CQ021_1b_RenownTriggerIfSecret"), "★声望须显式挂触发条目");
        }

        // ==================== CQ024 卡门 ====================

        /// <summary>额外费用＝固定 3 点、可选；并且目标只筛印刷费 ≤3 的附属。</summary>
        public void TestNP68_CQ024_额外费用与目标筛选()
        {
            var data = LoadCq("CQ024_kamen");
            Assert.AreEqual(ExtraCostKind.PayFixedMana, data.ExtraCost.Kind, "★新种类：固定金额");
            Assert.AreEqual(3, data.ExtraCost.FixedAmount, "★支付 3");
            Assert.IsFalse(data.ExtraCost.Mandatory, "卡文「**你可以**支付3」⇒ 非强制");

            var e = Find(data, "CQ024_4_GainAttachmentControl");
            Assert.AreEqual(TargetKind.Attachment, e.Target.Kind);
            // 不再断言 `Filter == "费用<=3"` 字面量：那与卡实现共用同一个常量，
            // 改常量时"形态断言"和"行为断言"会同时红，分不清哪层失效。
            // 行为由下面两条 `Matches` 独立钉住（3 费过、4 费不过）。

            var game = NewGame();
            var areas = Areas(game);
            var host = OnField(game, Probe("T68_host_match", cat: CardCategory.Character), 2, areas[0]);
            var cheap = Probe("T68_att3", cat: CardCategory.Attachment, cost: 3);
            var pricey = Probe("T68_att4", cat: CardCategory.Attachment, cost: 4);
            var c3 = AttachTo(game, game.CardManager.CreateCardInstance(cheap, 2), host, areas[0], 2);
            var c4 = AttachTo(game, game.CardManager.CreateCardInstance(pricey, 2), host, areas[0], 2);
            Assert.IsTrue(TargetZonePool.Matches(e.Target, c3, 1), "★3 费附属应是合法目标");
            Assert.IsFalse(TargetZonePool.Matches(e.Target, c4, 1), "★4 费附属不是合法目标");
        }

        /// <summary>
        /// ★已支付额外费用 ⇒ 获得目标附属的操控权（常驻，不是"直到回合结束"）。
        /// 注入缺陷（Args 写成默认期限）⇒ 回合结束后会归还，本条在回合内仍绿 ⇒ 再断 Args[1]=="常驻"。
        /// </summary>
        public void TestNP68_CQ024_已付费用则获得操控权()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ024_kamen");
            var src = OnField(game, tmpl, 1, areas[0]);
            src.ExtraCostPaid = true;

            var hostTmpl = Probe("T68_host_att", cat: CardCategory.Character);
            var host = OnField(game, hostTmpl, 2, areas[0]);
            var attTmpl = Probe("T68_hostile_att", cat: CardCategory.Attachment, cost: 2);
            var att = AttachTo(game, game.CardManager.CreateCardInstance(attTmpl, 2), host, areas[0], 2);

            var e = Find(tmpl, "CQ024_4_GainAttachmentControl");
            Assert.AreEqual("常驻", e.Actions[0].Args[1], "★永久获得，不是直到回合结束");

            int before = att.VersionId;
            game.EffectEngine.ResolveEffect(e, src, att, areas[0], -1, -1, -1, null, -1);

            Assert.AreEqual(1, att.ControllerId, "★操控权由玩家 2 转给玩家 1");
            Assert.AreEqual(before, att.VersionId, "不重选宿主时，附属只换操控者、不变版");
            Assert.AreEqual(host, att.AttachedTo, "夺控本身不解除结附");
        }

        /// <summary>
        /// ★两个前提都不成立 ⇒ 不获得操控权（已付=false 且 隐秘等级不高于）。
        /// 这条同时锁住"不是因为别的原因失败"：先断言附属确实在玩家 2 手里。
        /// </summary>
        public void TestNP68_CQ024_前提不成立则不获得()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ024_kamen");
            var src = OnField(game, tmpl, 1, areas[0]);
            src.ExtraCostPaid = false;

            var attTmpl = Probe("T68_hostile_att2", cat: CardCategory.Attachment, cost: 2);
            var hostTmpl = Probe("T68_host_att2", cat: CardCategory.Character);
            var host = OnField(game, hostTmpl, 2, areas[0]);
            var att = AttachTo(game, game.CardManager.CreateCardInstance(attTmpl, 2), host, areas[0], 2);
            Assert.AreEqual(2, att.ControllerId, "前置：附属原属玩家 2");

            var e = Find(tmpl, "CQ024_4_GainAttachmentControl");
            game.EffectEngine.ResolveEffect(e, src, att, areas[0], -1, -1, -1, null, -1);

            Assert.AreEqual(2, att.ControllerId, "★两个前提都不成立 ⇒ 操控权不变");
        }

        [Scenario("SCN-CQ024-CONTROL-THEN-REATTACH")]
        public void TestNP68_CQ024_先取得操控再可选择合法宿主()
        {
            foreach (bool accepts in new[] { false, true })
            {
                var game = BtFixture.Game();
                var areas = Areas(game);
                var source = BtFixture.Hand(game, "CQ024_kamen");
                var original = OnField(game, Probe("cq024-old"), 2, areas[0]);
                var destination = OnField(game, Probe("cq024-new"), 1, areas[1]);
                var attachmentTemplate = Probe("cq024-attached", cat: CardCategory.Attachment);
                attachmentTemplate.TargetRules.Add(TargetRule.Make(TargetKind.Character));
                var attachment = game.CardManager.CreateCardInstance(attachmentTemplate, 2);
                game.ZoneManager.AttachAndRegister(attachment, original);
                var otherCheap = game.CardManager.CreateCardInstance(attachmentTemplate, 2);
                game.ZoneManager.AttachAndRegister(otherCheap, original);
                var expensive = game.CardManager.CreateCardInstance(Probe("cq024-expensive", cat: CardCategory.Attachment, cost: 4), 2);
                game.ZoneManager.AttachAndRegister(expensive, original);
                Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, areas[0], extraRevealUids: new[] { source.UID }));
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                JzWmFixture.Invoke(game, "ResolveStackTop");
                var target = gateway.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, target?.RequestKind);
                Assert.IsTrue(target.OptionUids.Contains(attachment.UID), "两张合法附属应走实际取目标窗口");
                Assert.IsTrue(target.OptionUids.Contains(otherCheap.UID));
                Assert.IsFalse(target.OptionUids.Contains(expensive.UID), "印刷费用超过三的附属不进入窗口");
                gateway.AnswerAt(0, attachment.UID);
                Assert.AreEqual("CQ024_4_GainAttachmentControl", game.StackManager.Top?.EffectDataEffect?.EffectId);
                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.AreEqual(1, attachment.ControllerId);
                var choice = gateway.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, choice?.RequestKind);
                Assert.IsTrue(choice.OptionUids.Contains(destination.UID));
                Assert.IsFalse(choice.OptionUids.Contains(original.UID));
                gateway.AnswerAt(0, accepts ? destination.UID : null);
                Assert.AreEqual(accepts ? destination : original, attachment.AttachedTo);
                Assert.AreEqual(!accepts, original.AttachedCards.Contains(attachment));
                Assert.AreEqual(accepts, destination.AttachedCards.Contains(attachment));
                Assert.AreEqual(1, attachment.ControllerId);
                Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone);
            }
        }

        [Scenario("SCN-CQ024-WITHDRAW-IF-SECRET")]
        public void TestNP68_CQ024_撤回随本方隐秘变更()
        {
            var game = BtFixture.Game();
            var source = OnField(game, LoadCq("CQ024_kamen"), 1, Areas(game)[0]);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret);
            Assert.IsFalse(source.HasActiveKeyword("撤回"));
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
            Assert.IsTrue(source.HasActiveKeyword("撤回"));
            game.CardManager.RemoveCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), CouncilMarks.Secret, 1);
            Assert.IsFalse(source.HasActiveKeyword("撤回"));
        }

        [Scenario("SCN-CQ024-PAY-OPTIONAL-THREE")]
        public void TestNP68_CQ024_实牌可付三点也能放弃而照常出牌()
        {
            foreach (bool reveal in new[] { false, true })
            foreach (string selection in new[] { "skip", "pay", "invalid" })
            {
                var game = BtFixture.Game();
                var card = BtFixture.Hand(game, "CQ024_kamen");
                var area = Areas(game)[0];
                if (reveal)
                {
                    Assert.IsTrue(game.PlayerActionService.DeployCovert(1, card.UID, area));
                    BtFixture.Action(game);
                }
                int mana = game.PlayerManager.GetAvailableMana(1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(reveal
                    ? game.PlayerActionService.TryBeginRevealCovertExtraCostOnline(1, card.UID)
                    : game.PlayerActionService.TryBeginExtraCostPlayOnline(1, card.UID, area, null));
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, request?.RequestKind);
                Assert.IsTrue(request.OptionUids.Contains("pay") && request.OptionUids.Contains("skip"));
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(reveal ? CardZone.AreaZone : CardZone.Hand, card.CurrentZone);
                gateway.AnswerAt(0, selection);
                if (selection == "invalid")
                {
                    Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                    Assert.AreEqual(reveal ? CardZone.AreaZone : CardZone.Hand, card.CurrentZone);
                    Assert.IsFalse(card.ExtraCostPaid);
                    continue;
                }
                bool pay = selection == "pay";
                Assert.AreEqual(mana - card.PlayerTemplate.Cost - (pay ? 3 : 0), game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(pay, card.ExtraCostPaid);
                BtFixture.AssertStacked(game, card);
            }
        }

        // ==================== CQ022 费卢蒙德抄本 ====================

        /// <summary>
        /// 形态：两种结附形态（借阅＝本方角色 / 收藏＝本方秘社）走 `PlayChoice`；
        /// 展示加成带"结附于秘社"前提与"【白】牌"筛选。
        /// 注入缺陷（把 `PlayChoice` 关掉）⇒ 第一条红；把 Filter 改空 ⇒ 第三条红。
        /// </summary>
        public void TestNP68_CQ022_两种结附形态与展示加成()
        {
            var data = LoadCq("CQ022_feilumengdechaoben");
            Assert.IsTrue(data.PlayChoice, "★「选择一项」走 PlayChoice（打出时先选一项再选目标）");
            Assert.AreEqual(2, data.TargetRules.Count, "两种结附形态");
            Assert.AreEqual(TargetKind.Character, data.TargetRules[0].Kind, "·借阅 ⇒ 角色");
            Assert.AreEqual(TargetKind.Council, data.TargetRules[1].Kind, "·收藏 ⇒ 秘社");

            var e = Find(data, "CQ022_3_ShownWhiteBonusIfCouncil");
            Assert.AreEqual(1, e.SecretDuelShownBonus, "★所展示的【白】牌 +1");
            Assert.AreEqual("派系:白", e.SecretDuelShownBonusFilter, "★只作用于【白】牌");
            Assert.IsNotNull(e.PrereqSpec, "必须有前提");
            Assert.AreEqual(PrereqKind.HostKind, e.PrereqSpec.Kind);
            Assert.AreEqual("秘社", e.PrereqSpec.Param, "★只有收藏形态（结附秘社）才给加成");
        }

        /// <summary>
        /// ★借阅形态（结附角色）不该拿到展示加成：把卡结附到**角色**上，前提不成立。
        /// 这是"前提真的被求值"的行为证据（形态断言只能证明字段写了）。
        /// </summary>
        [Scenario("SCN-CQ022-WHITE-BONUS-HOST")]
        public void TestNP68_CQ022_仅收藏形态的本方白色展示牌获得加成()
        {
            foreach (var (collect, ownWhite, enemyWhite, wins) in new[]
                     { (false, true, true, false), (true, false, true, false), (true, true, true, true) })
            {
                var game = BtFixture.Game();
                var book = BtFixture.Hand(game, "CQ022_feilumengdechaoben");
                var host = collect ? CouncilMarks.GetCouncil(game.ZoneManager, 1)
                    : OnField(game, Probe("cq022_duel_host"), 1, Areas(game)[0]);
                Assert.IsTrue(game.TurnManager.PlayCard(1, book.UID, targetCardUid: host.UID, modeIndex: collect ? 1 : 0));
                SettleAll(game);
                foreach (int seat in new[] { 1, 2 })
                {
                    foreach (var hand in game.TurnManager.GetHandOf(seat).ToArray())
                        game.ZoneManager.MoveToGraveyard(hand, seat);
                    var card = Probe($"cq022_duel_{seat}", cost: 3);
                    card.Colors.Add((seat == 1 ? ownWhite : enemyWhite) ? CardColor.White : CardColor.Brown);
                    game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(card, seat), seat);
                }
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                SettleAll(game);
                Assert.AreEqual(wins ? 1 : 0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
                Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret));
            }
        }

        [Scenario("SCN-CQ022-PLAY-TWO-HOSTS")]
        public void TestNP68_CQ022_两种打出形态各自只能选本方宿主()
        {
            foreach (int mode in new[] { 0, 1 })
            {
                var game = BtFixture.Game();
                var book = BtFixture.Hand(game, "CQ022_feilumengdechaoben");
                var friendly = mode == 0
                    ? OnField(game, Probe("cq022-reader"), 1, Areas(game)[0])
                    : CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var enemy = mode == 0
                    ? OnField(game, Probe("cq022-enemy"), 2, Areas(game)[0])
                    : CouncilMarks.GetCouncil(game.ZoneManager, 2);
                Assert.IsFalse(game.TurnManager.PlayCard(1, book.UID, targetCardUid: enemy.UID, modeIndex: mode));
                var gateway = TestGateway.Install(game, new AutoAnswerGateway { ModeChoice = mode, PreferUid = friendly.UID });
                var play = game.TurnManager.PlayModeCardAsync(1, book.UID);
                Assert.IsTrue(play.IsCompleted && play.Result);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectEffectMode, gateway.Requests[0].RequestKind);
                var targetRequest = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget);
                Assert.IsNotNull(targetRequest);
                Assert.IsTrue(targetRequest.OptionUids.Contains(friendly.UID));
                Assert.IsFalse(targetRequest.OptionUids.Contains(enemy.UID));
                Assert.AreEqual(CardZone.Stack, book.CurrentZone);
                SettleAll(game);
                Assert.AreEqual(friendly, book.AttachedTo);
            }
        }

        // ==================== CQ031 嗜杀怪客 ====================

        [Scenario("SCN-CQ031-RETURN-BY-CONFUSION")]
        public void TestNP68_CQ031_本方赢得对抗后按混乱直接回场()
        {
            var game = NewGame();
            var areas = Areas(game);
            foreach (var area in areas) OnField(game, Probe("cq031-return-host"), 2, area);
            var source = game.CardManager.CreateCardInstance(LoadCq("CQ031_shishaguaike"), 1);
            game.ZoneManager.MoveToGraveyard(source, 1);
            game.TurnManager.EmitPoints.SecretDuelWon(2);
            Assert.IsTrue(game.StackManager.IsEmpty);
            game.TurnManager.EmitPoints.SecretDuelWon(1);
            Assert.AreEqual("CQ031_3_PutIntoPlayFromGraveOnDuelWon", game.StackManager.Top?.EffectDataEffect?.EffectId);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.IsNull(gateway.PendingRequestAt(0));
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
            Assert.IsTrue(areas.Contains(source.ZoneDetailId));
        }

        // ==================== CQ031③ 墓地触发的身份锁（CQ-F11·2026-11-30）====================
        // 卡文：「墓地触发：当你赢得一次隐秘对抗时，将嗜杀怪客**从墓地中**放置进场。」
        // ⇒ 只在登记的**墓地实例**上结算：离墓（进手牌/牌库）或离墓再入墓，旧条目都不得把它从新区域拉回场。

        /// <summary>入栈后、结算前被捞进**手牌** ⇒ 旧条目不回场（fail-closed，留在手牌）。</summary>
        [Scenario("SCN-CQ031-GRAVE-LOCK-HAND")]
        public void TestCQ031_入栈后离墓进手牌_旧条目不回场()
        {
            var game = NewGame();
            foreach (var area in Areas(game)) OnField(game, Probe("cq031-lock-host"), 2, area);
            var source = game.CardManager.CreateCardInstance(LoadCq("CQ031_shishaguaike"), 1);
            game.ZoneManager.MoveToGraveyard(source, 1);
            game.TurnManager.EmitPoints.SecretDuelWon(1);
            Assert.AreEqual("CQ031_3_PutIntoPlayFromGraveOnDuelWon",
                game.StackManager.Top?.EffectDataEffect?.EffectId, "前置：墓地触发已入栈");

            game.ZoneManager.MoveToHand(source, 1);   // 登记后离墓（版本抬升）
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            JzWmFixture.Invoke(game, "ResolveStackTop");

            Assert.IsNull(gateway.PendingRequestAt(0));
            Assert.AreEqual(CardZone.Hand, source.CurrentZone,
                "★登记的墓地实例已离墓 ⇒ 不得从手牌把它拉回场上");
        }

        /// <summary>离墓再入墓 ⇒ 旧条目不得消费（版本号已变，不是"同一张墓地实例"）。</summary>
        [Scenario("SCN-CQ031-GRAVE-LOCK-BACK")]
        public void TestCQ031_离墓再入墓_旧条目不消费()
        {
            var game = NewGame();
            foreach (var area in Areas(game)) OnField(game, Probe("cq031-back-host"), 2, area);
            var source = game.CardManager.CreateCardInstance(LoadCq("CQ031_shishaguaike"), 1);
            game.ZoneManager.MoveToGraveyard(source, 1);
            game.TurnManager.EmitPoints.SecretDuelWon(1);
            Assert.AreEqual("CQ031_3_PutIntoPlayFromGraveOnDuelWon",
                game.StackManager.Top?.EffectDataEffect?.EffectId, "前置：墓地触发已入栈");

            int registered = source.VersionId;
            game.ZoneManager.MoveToHand(source, 1);
            game.ZoneManager.MoveToGraveyard(source, 1);
            Assert.AreNotEqual(registered, source.VersionId, "前置：离墓已抬升版本号");
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "前置：它又回到了墓地");

            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            JzWmFixture.Invoke(game, "ResolveStackTop");

            Assert.IsNull(gateway.PendingRequestAt(0));
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone,
                "★离墓再入墓＝不同实例 ⇒ 旧条目不得把它拉回场");
        }

        [Scenario("SCN-CQ031-DESTROY-PRINTED-MINIMUM")]
        public void TestNP68_CQ031_最低印刷费角色同费可选且地区外不参与()
        {
            foreach (bool tied in new[] { false, true })
            {
                var game = NewGame();
                var areas = Areas(game);
                var data = LoadCq("CQ031_shishaguaike");
                var allies = new System.Collections.Generic.Dictionary<string, CardInstance>();
                var enemies = new System.Collections.Generic.Dictionary<string, CardInstance>();
                foreach (var candidateArea in areas)
                {
                    allies[candidateArea] = OnField(game, Probe("cq031-ally", cost: tied ? 1 : 2), 1, candidateArea);
                    enemies[candidateArea] = OnField(game, Probe("cq031-enemy", cost: 1), 2, candidateArea);
                }
                var source = OnField(game, data, 1, areas[0]);
                var area = source.ZoneDetailId;
                var ally = allies[area];
                var enemy = enemies[area];
                var outside = OnField(game, Probe("cq031-outside", cost: 0), 2, areas.Find(id => id != area));
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                Assert.AreEqual("CQ031_2_DestroyLowestCost", game.StackManager.Top?.EffectDataEffect?.EffectId);
                JzWmFixture.Invoke(game, "ResolveStackTop");
                if (tied)
                {
                    var request = gateway.PendingRequestAt(0);
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
                    Assert.AreEqual(2, request.OptionUids.Count);
                    Assert.IsTrue(request.OptionUids.Contains(ally.UID) && request.OptionUids.Contains(enemy.UID));
                    gateway.AnswerAt(0, ally.UID);
                }
                else Assert.IsNull(gateway.PendingRequestAt(0));
                Assert.AreEqual(tied ? CardZone.Graveyard : CardZone.AreaZone, ally.CurrentZone);
                Assert.AreEqual(tied ? CardZone.AreaZone : CardZone.Graveyard, enemy.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, outside.CurrentZone);
            }
        }

        // ==================== CQ012 深渊惧影盖罗涅 ====================

        /// <summary>
        /// 形态：手牌行动通道（K27）＋先兆＋准备步骤限一次＋目标地区生成邪教徒；额外费用＝牺牲 X 且等量减费。
        /// 注入缺陷：① 把 `Scope` 改成 AreaZone ⇒ 第一条红；② 把 `OnlyPhases` 清空 ⇒ 第二条红；
        /// ③ 把 `DiscountEqualsSacrificeCount` 关掉 ⇒ 第三条红。
        /// </summary>
        public void TestNP68_CQ012_形态()
        {
            var data = LoadCq("CQ012_shenyuanjuyinggailuonie");
            var e = Find(data, "CQ012_1_OmenCultist");

            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "激活能力");
            Assert.AreEqual(ZoneScope.HandZone, e.Scope, "★「行动」是从**手中**发动（K27 手牌通道）");
            Assert.IsTrue(e.OmenReveal, "★先兆＝发动时公开展示本卡");
            Assert.AreEqual(PhaseGateRule.PreparePhaseName, e.OnlyPhases, "★只能在准备步骤发动");
            Assert.AreEqual("准备", e.ActivateWindow,
                "★不能写「行动」：CanEnterBasicActionMask 会要求自己的行动步骤 ⇒ 准备步骤永远发动不了");
            Assert.AreEqual(2, e.Cost, "「，2：」");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "每回合只能发动一次");
            Assert.IsTrue(e.NeedsAreaTarget, "★「在**目标地区**生成」⇒ 需要另选一个地区");
            Assert.AreEqual(TargetKind.None, e.Target.Kind, "不选卡目标（地区走 NeedsAreaTarget）");
            Assert.AreEqual("AssetLoyaltyAtLeast", e.Condition.Predicate, "【红红】＝资产区颜色忠诚");
            Assert.IsFalse(string.IsNullOrEmpty(e.Condition.Param), "★必须带参数（空参数＝恒假）");
            Assert.AreEqual(ActionVerb.GenerateToken, e.Actions[0].Verb);
            Assert.AreEqual("目标地区", e.Actions[0].Args[2], "落点＝本次选定的目标地区");

            var x = data.ExtraCost;
            Assert.IsNotNull(x, "额外费用必须声明");
            Assert.AreEqual(ExtraCostKind.SacrificeMany, x.Kind);
            Assert.AreEqual(0, x.SacrificeCount, "★「牺牲X个」＝任选 X（0 才是「数量由玩家定」，写死 4 就成了另一张牌）");
            Assert.IsTrue(x.DiscountEqualsSacrificeCount, "★「所需费用减少X」⇒ 减费量＝牺牲张数");
            Assert.IsFalse(x.AppliesOnCovert,
                "SacrificeMany 分支本身不看 IsCovert ⇒ 两条通道同口径，不需要这个开关（那是 DynamicDiscount 专用）");
        }

        /// <summary>
        /// ★【红红】门禁的行为两侧：1 张红资产 ⇒ 不成立；2 张 ⇒ 成立；2 张**蓝**资产 ⇒ 不成立。
        /// 注入缺陷（把 `Param` 写成 `颜色:红,1` 或改成蓝色）⇒ 第一条/第三条红。
        /// </summary>
        [Scenario("SCN-CQ012-OMEN-RED-LOYALTY")]
        public void TestNP68_CQ012_红红门禁()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ012_shenyuanjuyinggailuonie");
            var src = OnField(game, tmpl, 1, areas[0]);
            var e = Find(tmpl, "CQ012_1_OmenCultist");

            PutAsset(game, 1, CardColor.Red, "r1", 1);
            Assert.IsFalse(ActivateEligibility.ConditionAllowsActivation(e, src),
                "★只有 1 点红色忠诚 ⇒ 不够【红红】，这条能力不能发动");

            PutAsset(game, 1, CardColor.Red, "r2", 1);
            Assert.IsTrue(ActivateEligibility.ConditionAllowsActivation(e, src),
                "★2 点红色忠诚 ⇒ 【红红】成立");

            // 换一个玩家验"不是任意颜色都过"：玩家 2 摆两张蓝，玩家 1 的红红不受影响
            PutAsset(game, 2, CardColor.Blue, "b1", 2);
            PutAsset(game, 2, CardColor.Blue, "b2", 2);
            var src2 = OnField(game, tmpl, 2, areas[1]);
            Assert.IsFalse(ActivateEligibility.ConditionAllowsActivation(e, src2),
                "★两张蓝资产不算【红红】（判的是红色，不是「有资产」）");
        }

        /// <summary>
        /// ★结算：在**指定的目标地区**生成一个邪教徒角色指示物（不是"本地区"）。
        /// 注入缺陷（Args[2] 写成「本地区」）⇒ 落点跑到来源所在地区，本用例红；
        /// 反过来，把两行 `PutAsset` 去掉 ⇒ 条件不满足、什么都不生成（本用例也红，说明门禁是真求值）。
        /// </summary>
        [Scenario("SCN-CQ012-OMEN-TARGET-AREA")]
        [Scenario("SCN-CQ012-TURN-INSTANCE-LIMIT", "TURN_INSTANCE_LIMIT")]
        public void TestNP68_CQ012_生成邪教徒到目标地区()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ012_shenyuanjuyinggailuonie");
            // 前置：【红红】成立（不然这条能力结算时条件为假、什么都不做）
            PutAsset(game, 1, CardColor.Red, "gen_r1", 1);
            PutAsset(game, 1, CardColor.Red, "gen_r2", 1);

            // 手牌期发动：来源卡本来就在手里，效果不依赖它在场
            var src = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(src, 1);
            var e = Find(tmpl, "CQ012_1_OmenCultist");

            int before = CountTokens(game, areas[2], 1);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            Assert.IsFalse(game.EffectEngine.ActivateAbility(src, e, null, -1, null, areas[2]), "行动步骤不开放先兆");
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.StartPrepare;
            game.TurnManager.PriorityPlayerId = 1;
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(src, e, null, -1, null, areas[2]));
            Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Hand, src.CurrentZone);
            Assert.IsTrue(game.TurnManager.ToSnapshot().RevealLog.Exists(r => r.Card?.Uid == src.UID && r.Note == "先兆"));
            SettleAll(game);
            Assert.AreEqual(1, src.GetAbilityUsesThisTurn(e.EffectId));
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(game.EffectEngine.ActivateAbility(src, e, null, -1, null, areas[2]), "本回合不能再发动");

            Assert.AreEqual(before + 1, CountTokens(game, areas[2], 1),
                "★指示物必须落在**目标地区**；写在「本地区」时这里会是 0（来源卡在手里，没有本地区）");
        }

        /// <summary>
        /// ★额外费用走**真实 `PlayCard`**：牺牲 2 个角色 ⇒ 5 费只需付 3，且两个角色真的进墓地。
        /// 注入缺陷（把 `DiscountEqualsSacrificeCount` 关掉）⇒ 费用断言红（会付满 5）。
        /// </summary>
        [Scenario("SCN-CQ012-SACRIFICE-DISCOUNT-PLAY")]
        public void TestNP68_CQ012_牺牲两个角色减两费()
        {
            var game = NewGame();
            var areas = Areas(game);
            GiveMana(game, 1, 4, "c012a");
            var card = IntoHand(game, "CQ012_shenyuanjuyinggailuonie", 1);
            var v1 = PutCharacter(game, 1, areas[0], "c012_v1");
            var v2 = PutCharacter(game, 1, areas[1], "c012_v2");
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.AreEqual(4, manaBefore, "前置：可用费用低于印刷费用");
            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager, game.ZoneManager,
                1, game.PlayerActionService);
            var offer = view.PlayTargets.Find(row => row.SourceUid == card.UID);
            Assert.IsNotNull(offer?.SacrificeDiscount, "可通过主动牺牲支付的手牌应获得权威报价");
            Assert.AreEqual(5, offer.SacrificeDiscount.BaseCost);
            Assert.AreEqual(1, offer.SacrificeDiscount.PerCard);
            Assert.IsTrue(offer.SacrificeDiscount.Candidates.Contains(v1.UID) && offer.SacrificeDiscount.Candidates.Contains(v2.UID));

            bool ok = game.TurnManager.PlayCard(1, card.UID, areas[0], null, null, -1, null,
                new List<string> { v1.UID, v2.UID });

            Assert.IsTrue(ok, "牺牲 2 个 ⇒ 5-2=3 费，够付 ⇒ 应能打出");
            Assert.AreEqual(manaBefore - 3, game.PlayerManager.GetAvailableMana(1),
                "★付的是 3 费（5 - X=2），不是 5 费");
            Assert.AreEqual(CardZone.Graveyard, v1.CurrentZone, "★牺牲＝死亡 ⇒ 进墓地");
            Assert.AreEqual(CardZone.Graveyard, v2.CurrentZone, "★两个都要死");
            Assert.IsFalse(game.StackManager.IsEmpty, "卡已入堆叠");
        }

        /// <summary>
        /// ★X 可以为 0：一个都不牺牲 ⇒ 全额 5 费照常打出（这是"任选 X"与"必须牺牲 N 个"的分界）。
        /// 注入缺陷（把 `SacrificeCount` 改成 4、或 `Mandatory=true` 的必须支付语义）⇒ 本用例红。
        /// </summary>
        public void TestNP68_CQ012_不牺牲则全额支付()
        {
            var game = NewGame();
            var areas = Areas(game);
            GiveMana(game, 1, 8, "c012b");
            var card = IntoHand(game, "CQ012_shenyuanjuyinggailuonie", 1);
            var keeper = PutCharacter(game, 1, areas[0], "c012_keeper");
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            bool ok = game.TurnManager.PlayCard(1, card.UID, areas[0], null, null, -1, null, null);

            Assert.IsTrue(ok, "★X=0 ⇒ 不减费也照样能打出");
            Assert.AreEqual(manaBefore - 5, game.PlayerManager.GetAvailableMana(1), "★全额 5 费");
            Assert.AreEqual(CardZone.AreaZone, keeper.CurrentZone, "没选它 ⇒ 不该被牺牲");
        }

        /// <summary>
        /// ★旧卡不受影响：WM085「牺牲四个角色」只付代价、**一分钱不减**。
        /// 这条防的是"把 `DiscountEqualsSacrificeCount` 的缺省值写成 true"——
        /// 那会让一批已上线的"纯牺牲"卡悄悄变成减费卡。
        /// </summary>
        public void TestNP68_CQ012_旧牺牲卡不减费()
        {
            var wm085 = LoadWm("WM085_maoshidezhaohuan");
            Assert.IsNotNull(wm085?.ExtraCost, "WM085 应有额外费用");
            Assert.AreEqual(ExtraCostKind.SacrificeMany, wm085.ExtraCost.Kind, "同一族：多张牺牲");
            Assert.IsFalse(wm085.ExtraCost.DiscountEqualsSacrificeCount,
                "★WM085 卡文没有「费用减少X」⇒ 缺省必须是不减费");
        }

        /// <summary>
        /// ★「打出**或付费现身**」两条通道都减费——这条走的是**现身**路径。
        /// 反向验证的是本批补的那两处缺口：把 `RevealCovert` 里 `if (manySacrifice) continue;`
        /// 和后面的 `foreach ResolveDeath` 删掉 ⇒ 角色不死（第一处会让对手收到"展示"通知、第二处直接不减费不牺牲），
        /// 本用例的费用断言与墓地断言都会红。
        /// </summary>
        [Scenario("SCN-CQ012-SACRIFICE-DISCOUNT-REVEAL")]
        public void TestNP68_CQ012_付费现身也减费且真牺牲()
        {
            var game = NewGame();
            var areas = Areas(game);
            GiveMana(game, 1, 8, "c012c");
            var tmpl = LoadCq("CQ012_shenyuanjuyinggailuonie");
            var covert = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(covert, areas[0], 1);
            covert.SetCovert(true);                       // 秘密派遣后背面朝上
            var victim = PutCharacter(game, 1, areas[1], "c012_rv1");
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            bool ok = game.TurnManager.RevealCovert(1, covert.UID, null, new List<string> { victim.UID });

            Assert.IsTrue(ok, "牺牲 1 个 ⇒ 现身 5-1=4 费，够付 ⇒ 应能现身");
            Assert.AreEqual(manaBefore - 4, game.PlayerManager.GetAvailableMana(1),
                "★现身费用也减 X（5 - 1 = 4）");
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone,
                "★牺牲的角色真的死了（旧实现这里只把它当「展示的手牌」通知对手，人还活着）");
            Assert.IsFalse(covert.IsCovert, "已翻面现身");
        }

        // ---------- CQ012 专用小工具 ----------

        private static void PutAsset(GameInitializer game, int playerId, CardColor color, string tag, int owner)
        {
            var tmpl = Probe($"T68_asset_{tag}", cost: 0, cat: CardCategory.Attachment);
            tmpl.Colors = new Array<CardColor> { color };
            game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(tmpl, owner), owner);
        }

        private static void GiveMana(GameInitializer game, int playerId, int n, string tag)
        {
            for (int i = 0; i < n; i++)
            {
                var tmpl = Probe($"T68_{tag}_{i}", cost: 0, cat: CardCategory.Attachment);
                tmpl.Colors = new Array<CardColor> { CardColor.Red };   // 顺带满足红色忠诚 2
                game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(tmpl, playerId), playerId);
            }
        }

        private static CardInstance IntoHand(GameInitializer game, string fileName, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(LoadCq(fileName), playerId);
            game.ZoneManager.MoveToHand(card, playerId);
            return card;
        }

        private static CardInstance PutCharacter(GameInitializer game, int playerId, string area, string uid)
            => OnField(game, Probe(uid, cat: CardCategory.Character), playerId, area);

        /// <summary>卡文「**邪教徒**角色指示物」的模板 UID。
        /// 这里**故意写死字面量**、不引用卡实现里的常量：断言与被测实现共用同一个常量时，
        /// 有人把两边一起改成别的指示物，用例会一起变绿（"生成的是不是邪教徒"就没人验了）。</summary>
        private const string CultistTokenUid = "TK008_xiejiaotu";

        private static int CountTokens(GameInitializer game, string area, int playerId)
        {
            int n = 0;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.AreaZone, playerId))
                if (c != null && c.CurrentZone == CardZone.AreaZone
                    && c.ZoneDetailId == area
                    && c.PlayerTemplate?.UID == CultistTokenUid) n++;
            return n;
        }
    }
}
