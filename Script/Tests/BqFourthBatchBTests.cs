using System;
using System.Collections.Generic;
using System.Linq;
using Cards.Effects.PlayerCards.BQ;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【BQ 批 4B（T-IMPL-BQ-B3b）·6 张规则齐备卡及 6 项共享引擎小原语单元测试】
    /// 覆盖：`BQ013 召现雷霆`、`BQ073 安宁`、`BQ075 病理化验室`、`BQ087 赫雀瑟，黄金之蛇`、`BQ089 生化改造手术`、`BQ093 样本陈列室`。
    /// 全部用例走真实打出/触发/网关/结算路径，禁止使用首项兜底应答，多候选窗显式指定非首候选 UID。
    /// </summary>
    public class BqFourthBatchBTests : TestRunner
    {
        private sealed class FixedSequenceRandomSource : IRandomSource
        {
            private readonly Queue<int> _values;
            public FixedSequenceRandomSource(params int[] values)
                => _values = new Queue<int>(values ?? System.Array.Empty<int>());

            public int Next(int maxExclusive)
            {
                if (maxExclusive <= 0) return 0;
                int v = _values.Count > 0 ? _values.Dequeue() : 0;
                return ((v % maxExclusive) + maxExclusive) % maxExclusive;
            }

            public int Next(int minInclusive, int maxExclusive)
            {
                if (maxExclusive <= minInclusive) return minInclusive;
                return minInclusive + Next(maxExclusive - minInclusive);
            }

            public void Shuffle<T>(IList<T> list) { }
        }

        private static void RegisterAllEffects()
        {
            Cards.Effects.AllEffects.RegisterAll();
            BQEffects.RegisterAll();
        }

        private static GameInitializer NewGame(int areas = 3, bool seedAssets = true)
        {
            RegisterAllEffects();
            var g = new GameInitializer { DebugSeed = 20261206 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            if (seedAssets)
            {
                for (int pid = 1; pid <= 2; pid++)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        var t = JzWmFixture.Probe($"bq4b-asset-{pid}-{i}");
                        foreach (CardColor c in Enum.GetValues(typeof(CardColor))) t.Colors.Add(c);
                        t.MagicDomains.Add(MagicDomain.Mind);
                        t.MagicDomains.Add(MagicDomain.Star);
                        t.MagicDomains.Add(MagicDomain.Death);
                        t.MagicDomains.Add(MagicDomain.Blood);
                        var inst = g.CardManager.CreateCardInstance(t, pid);
                        g.ZoneManager.MoveToAsset(inst, pid);
                    }
                }
            }
            g.TurnManager.FirstPlayerId = 1;
            g.PlayerManager.SetFirstPlayer(1);
            g.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static PlayerCardData LoadPlayer(string pack, string uid)
        {
            RegisterAllEffects();
            var t = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/{pack}/{uid}.tres");
            Assert.IsNotNull(t, $"应加载玩家卡模板：{pack}/{uid}");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            var e = tmpl?.EffectDataList?.FirstOrDefault(x => x != null && x.EffectId == effectId);
            Assert.IsNotNull(e, $"模板 {tmpl?.UID} 应包含效果 {effectId}");
            return e;
        }

        private static void ClearHandsAndDecks(GameInitializer g)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(g.CardManager.GetHandCardsByOwner(pid)))
                    g.ZoneManager.MoveToGraveyard(c, pid);
                foreach (var c in new List<CardInstance>(g.TurnManager.GetDeckOf(pid)))
                {
                    g.TurnManager.RemoveCardFromDeckOf(pid, c);
                    g.ZoneManager.MoveToGraveyard(c, pid);
                }
            }
        }

        private static void ClearGraveyards(GameInitializer g)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(g.ZoneManager.GetZoneCards(CardZone.Graveyard, pid)))
                    g.ZoneManager.MoveToDeckBottom(c, pid, false);
            }
        }

        private static CardInstance PutOnDeckTop(GameInitializer g, int pid, PlayerCardData tmpl)
        {
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static PlayerCardData MakeChar(
            string uid,
            string cardName = null,
            int cost = 1,
            int defense = 3,
            int strength = 0,
            int firstStrikeStrength = 0,
            int investigation = 0,
            string subCardName = "",
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                SubCardName = subCardName ?? "",
                Cost = cost,
                Defense = defense,
                Strength = strength,
                FirstStrikeStrength = firstStrikeStrength,
                Investigation = investigation,
                CategoryFlag = CardCategory.Character,
                _effectsInjected = true,
            };
            t.Colors.Add(CardColor.Brown);
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static PlayerCardData MakeSorcery(string uid, string cardName = null, int cost = 1)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                Cost = cost,
                Defense = -1,
                CategoryFlag = CardCategory.Sorcery,
                _effectsInjected = true,
            };
            t.Colors.Add(CardColor.Brown);
            return t;
        }

        private static PlayerCardData MakeAttachment(
            string uid,
            string cardName = null,
            TargetKind attachTarget = TargetKind.Area,
            string subCardName = "",
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                SubCardName = subCardName ?? "",
                Cost = 1,
                Defense = -1,
                CategoryFlag = CardCategory.Attachment,
                _effectsInjected = true,
            };
            t.Colors.Add(CardColor.Brown);
            foreach (var s in subs) t.SubCategories.Add(s);
            t.TargetRules = new Array<TargetRule> { TargetRule.Make(attachTarget) };
            return t;
        }

        // ==================== 1. BQ013 召现雷霆 ====================

        public void TestBQ013_额外费用横置本方法师减费_非本方或非法师不入候选()
        {
            var g = NewGame();
            var tmpl = LoadPlayer("BQ", "BQ013_zhaoxianleiting");
            Assert.IsNotNull(tmpl.ExtraCost, "BQ013 应声明 ExtraCost");
            Assert.AreEqual(ExtraCostKind.TapAnySubCategory, tmpl.ExtraCost.Kind);
            Assert.AreEqual("法师", tmpl.ExtraCost.TapSubCategory);
            Assert.IsFalse(tmpl.ExtraCost.Mandatory, "任意数量法师应允许横置 0 个");

            var mage1 = JzWmFixture.Field(g, MakeChar("bq013-m1", "本方法师甲", 1, 3, 0, 0, 0, "", "人类", "法师"), 1, 0);
            var mage2 = JzWmFixture.Field(g, MakeChar("bq013-m2", "本方法师乙", 1, 3, 0, 0, 0, "", "人类", "法师"), 1, 1);
            var warrior = JzWmFixture.Field(g, MakeChar("bq013-w1", "本方士兵", 1, 3, 1, 0, 0, "", "人类", "士兵"), 1, 0);
            var enemyMage = JzWmFixture.Field(g, MakeChar("bq013-em", "敌方法师", 1, 3, 0, 0, 0, "", "人类", "法师"), 2, 0);

            var cands = g.TurnManager.GetExtraCostTapCandidates(1, "法师");
            Assert.AreEqual(2, cands.Count, "仅未横置的本方法师角色应进入横置减费候选");
            Assert.IsTrue(cands.Contains(mage1));
            Assert.IsTrue(cands.Contains(mage2));
            Assert.IsFalse(cands.Contains(warrior));
            Assert.IsFalse(cands.Contains(enemyMage));

            string area0 = g.AreaManager.GetOrderedAreaUids()[0];
            var spell = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(spell, 1);
            int manaBefore = g.PlayerManager.GetAvailableMana(1);

            // 横置 2 个本方法师：费用从 4 减至 2，两个法师均被实际横置
            bool ok = g.TurnManager.PlayCard(1, spell.UID, area0, null,
                extraRevealUids: new List<string> { mage1.UID, mage2.UID });
            Assert.IsTrue(ok, "横置 2 个本方法师打出召现雷霆应成功");
            Assert.AreEqual(manaBefore - 2, g.PlayerManager.GetAvailableMana(1), "横置 2 个本方法师应使费用从 4 减至 2");
            Assert.IsTrue(mage1.IsTapped, "作为额外费用选中的法师甲应被横置");
            Assert.IsTrue(mage2.IsTapped, "作为额外费用选中的法师乙应被横置");
            JzWmFixture.Settle(g);
        }

        [Scenario("SCN-BQ013-DAMAGE-TAPPED-THEN-TAP-UNTAPPED")]
        public void TestBQ013_顺序群体_先伤已横置4再横置未横置_屏障不阻挡且他区与暗藏不受影响()
        {
            var g = NewGame();
            var tmpl = LoadPlayer("BQ", "BQ013_zhaoxianleiting");
            var areas = g.AreaManager.GetOrderedAreaUids();
            string area0 = areas[0];
            string area1 = areas[1];

            var tappedFragile = JzWmFixture.Field(g, MakeChar("bq013-tf", "已横置脆皮", 1, 3), 2, 0);
            tappedFragile.SetTapped(true);

            var tappedTough = JzWmFixture.Field(g, MakeChar("bq013-tt", "已横置厚血", 1, 5), 2, 0);
            tappedTough.SetTapped(true);

            var untappedBarrier = JzWmFixture.Field(g, MakeChar("bq013-ub", "未横置屏障敌角", 1, 2), 2, 0);
            untappedBarrier.SetGuard(true);

            var covertEnemy = g.CardManager.CreateCardInstance(MakeChar("bq013-cv", "暗藏者", 1, 2), 2);
            covertEnemy.SetCovert(true);
            g.CardManager.MoveCardToArea(covertEnemy, area0);

            var otherAreaChar = JzWmFixture.Field(g, MakeChar("bq013-oa", "邻区角色", 1, 2), 2, 1);

            var spell = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(spell, 1);

            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, area0), "应能正常支付 4 费打出召现雷霆");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Graveyard, tappedFragile.CurrentZone, "已横置的 3 防角色受到 4 点伤害应死亡进墓地");
            Assert.AreEqual(CardZone.AreaZone, tappedTough.CurrentZone, "已横置的 5 防角色受 4 伤后应存活");
            Assert.AreEqual(4, tappedTough.Damage, "已横置的 5 防角色应恰好受到 4 点伤害");
            Assert.IsTrue(tappedTough.IsTapped, "已横置角色仍保持横置");

            Assert.AreEqual(0, untappedBarrier.Damage, "原本未横置的角色不得受到第 1 段的 4 点伤害");
            Assert.IsTrue(untappedBarrier.IsTapped, "第 2 段应横置目标地区未横置角色，且群体动作不受屏障阻挡");

            Assert.IsFalse(covertEnemy.IsTapped, "卡文仅作用于角色，暗藏者不得被横置");
            Assert.IsFalse(otherAreaChar.IsTapped, "其他地区角色不得受影响");
            Assert.AreEqual(0, otherAreaChar.Damage, "其他地区角色不得受伤");
        }

        [Scenario("SCN-BQ013-NO-TAPPED-TARGETS-DOES-NOT-STOP-TAP")]
        public void TestBQ013_无已横置角色时第2段仍横置未横置角色_C_BQ013()
        {
            var g = NewGame();
            var tmpl = LoadPlayer("BQ", "BQ013_zhaoxianleiting");
            var eff = FindEffect(tmpl, "BQ013_1_DamageTappedAndTapUntappedInArea");
            Assert.AreEqual(2, eff.Actions.Count);
            Assert.IsFalse(eff.Actions[1].ThenDependent, "遵循 C-BQ013：第 2 段横置不得标记 ThenDependent");

            string area0 = g.AreaManager.GetOrderedAreaUids()[0];
            var u1 = JzWmFixture.Field(g, MakeChar("bq013-u1", "未横置甲", 1, 2), 1, 0);
            var u2 = JzWmFixture.Field(g, MakeChar("bq013-u2", "未横置乙", 1, 2), 2, 0);

            var spell = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(spell, 1);

            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, area0));
            JzWmFixture.Settle(g);

            Assert.AreEqual(0, u1.Damage, "未横置角色甲不受伤害");
            Assert.AreEqual(0, u2.Damage, "未横置角色乙不受伤害");
            Assert.IsTrue(u1.IsTapped, "无已横置角色时第 2 段仍须横置未横置角色甲");
            Assert.IsTrue(u2.IsTapped, "无已横置角色时第 2 段仍须横置未横置角色乙");
        }

        // ==================== 2. BQ073 安宁 ====================

        [Scenario("SCN-BQ073-QUICK-DURING-ACTION-ONLY")]
        public void TestBQ073_行动阶段白名单门禁_非行动阶段拒打_行动阶段可快速响应堆叠()
        {
            var g = NewGame();
            var tmpl = LoadPlayer("BQ", "BQ073_anning");
            var eff = FindEffect(tmpl, "BQ073_2_QuickActionPhaseShuffleBladeChar");
            Assert.AreEqual(PlayTiming.Response, eff.PlayTiming, "安宁应声明 PlayTiming.Response");
            Assert.AreEqual(PhaseGateRule.ActionPhaseName, eff.OnlyPhases, "安宁应声明 OnlyPhases=行动阶段");

            var bladeEnemy = JzWmFixture.Field(g, MakeChar("bq073-blade", "黑刀敌人", 1, 3, strength: 2), 2, 0);
            var anning = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(anning, 1);

            // 非行动阶段：准备/对抗/结束阶段一律被 PhaseGateRule 拦截，且自动让过不视为可打
            foreach (var badPhase in new[]
            {
                global::TurnManager.TurnPhase.StartPrepare,
                global::TurnManager.TurnPhase.PreCombat,
                global::TurnManager.TurnPhase.CombatStrength,
                global::TurnManager.TurnPhase.EndCleanup,
            })
            {
                g.TurnManager.CurrentPhase = badPhase;
                g.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(PhaseGateRule.IsCardPlayExcluded(tmpl, g.TurnManager),
                    $"非行动阶段 {badPhase} 应被 PhaseGateRule.IsCardPlayExcluded 拦截");
                Assert.IsFalse(g.TurnManager.CheckPlayCardGate(1, anning.UID, out _, out var denyStage),
                    $"非行动阶段 {badPhase} CheckPlayCardGate 应拒绝打出安宁");
                Assert.AreEqual(global::TurnManager.PlayDenyStage.Gate, denyStage);
                Assert.IsFalse(AutoPassRule.HandHasPlayableCandidate(
                    new List<CardInstance> { anning }, 1, g.TurnManager, g.PlayerManager),
                    $"非行动阶段 {badPhase} 自动让过不应视安宁为可打");
            }

            // 对照保护：非 OnSorceryCast 的激活能力白名单（JC117）打出侧不受影响
            var jc117 = LoadPlayer("JC", "JC117_hongyanhangban");
            g.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.PreCombat;
            Assert.IsFalse(PhaseGateRule.IsCardPlayExcluded(jc117, g.TurnManager),
                "非 OnSorceryCast 激活能力的 OnlyPhases 不得影响卡牌打出");

            // 行动阶段（即便是对手行动步骤且堆叠非空）：拥有优先权即可作为快速行动打出响应
            g.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
            g.TurnManager.PriorityPlayerId = 1;
            var dummyStackCard = g.CardManager.CreateCardInstance(MakeSorcery("bq073-stack", "占位事务", 0), 2);
            g.ZoneManager.MoveToStack(dummyStackCard, 2);
            g.StackManager.Push(new StackEntry
            {
                OwnerId = 2,
                ControllerId = 2,
                IsCard = true,
                SourceCard = dummyStackCard,
                SourceCardUid = dummyStackCard.UID,
                EffectText = "占位事务",
            });

            Assert.IsFalse(PhaseGateRule.IsCardPlayExcluded(tmpl, g.TurnManager), "行动阶段应通过阶段白名单");
            Assert.IsTrue(AutoPassRule.HandHasPlayableCandidate(
                new List<CardInstance> { anning }, 1, g.TurnManager, g.PlayerManager),
                "行动阶段堆叠非空且持优先权时，安宁应被视为可响应打出");
            Assert.IsTrue(g.TurnManager.PlayCard(1, anning.UID, null, bladeEnemy.UID),
                "行动阶段应允许快速响应打出安宁");
        }

        [Scenario("SCN-BQ073-BLADE-TARGET-SHUFFLED-INTO-OWNER-DECK")]
        public void TestBQ073_目标黑刀或白刀合法_无刀非法_洗入拥有者牌库含夺控场景()
        {
            var g = NewGame();
            ClearHandsAndDecks(g);
            var tmpl = LoadPlayer("BQ", "BQ073_anning");

            var blackBlade = JzWmFixture.Field(g, MakeChar("bq073-bb", "黑刀角色", 1, 3, strength: 1), 2, 0);
            var whiteBlade = JzWmFixture.Field(g, MakeChar("bq073-wb", "白刀角色", 1, 3, firstStrikeStrength: 1), 2, 1);
            var eyeOnly = JzWmFixture.Field(g, MakeChar("bq073-eye", "纯黑眼角色", 1, 3, investigation: 2), 2, 0);

            var anning1 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(anning1, 1);

            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(anning1, blackBlade), "具有［黑刀］的角色应合法");
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(anning1, whiteBlade), "具有［白刀］的角色应合法");
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(anning1, eyeOnly), "无黑刀/白刀的角色应被拒");

            // 模拟夺控：原属 P2（OwnerId=2）的白刀角色当前由 P1 控制，洗入时须回到拥有者 P2 牌库
            g.ZoneManager.ChangeController(whiteBlade, 1);
            Assert.AreEqual(2, whiteBlade.OwnerId);
            Assert.AreEqual(1, whiteBlade.ControllerId);

            int p1DeckBefore = g.TurnManager.GetDeckOf(1).Count;
            int p2DeckBefore = g.TurnManager.GetDeckOf(2).Count;

            Assert.IsTrue(g.TurnManager.PlayCard(1, anning1.UID, null, whiteBlade.UID));
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Deck, whiteBlade.CurrentZone, "目标白刀角色应被洗入牌库");
            Assert.AreEqual(p1DeckBefore, g.TurnManager.GetDeckOf(1).Count, "控制者 P1 牌库不应增加");
            Assert.AreEqual(p2DeckBefore + 1, g.TurnManager.GetDeckOf(2).Count, "应洗入其拥有者 P2 的牌库");
            Assert.IsTrue(g.TurnManager.GetDeckOf(2).Contains(whiteBlade));
        }

        [Scenario("SCN-BQ073-NONASSET-ONLY-WHILE-EXPOSED")]
        public void TestBQ073_暴露非资产_无暴露可建资产_有暴露拦截()
        {
            var g = NewGame();
            var tmpl = LoadPlayer("BQ", "BQ073_anning");

            var c1 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(c1, 1);
            Assert.IsTrue(EstablishAssetEligibility.IsEligible(c1), "无【暴露】时安宁不具非资产，应可建立资产");
            Assert.IsTrue(g.TurnManager.EstablishAsset(1, c1.UID), "无【暴露】时建立资产应成功");
            Assert.AreEqual(CardZone.AssetZone, c1.CurrentZone);

            // 置入【暴露】并刷新建立资产次数
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            g.PlayerManager.ResetActionCharges(1);
            var c2 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(c2, 1);
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(c2), "有【暴露】时安宁具非资产，应拦截建立资产");
            Assert.IsFalse(g.TurnManager.EstablishAsset(1, c2.UID), "有【暴露】时建立资产应被拒");
            Assert.AreEqual(CardZone.Hand, c2.CurrentZone);
        }

        // ==================== 3. BQ075 病理化验室 ====================

        [Scenario("SCN-BQ075-LEGAL-AREA-ATTACHMENT-AND-SEVEN-GRAVE-DRAW")]
        public void TestBQ075_准备步骤墓地7张抓1_不足7张不触发()
        {
            var g = NewGame();
            ClearHandsAndDecks(g);
            ClearGraveyards(g);

            var tmpl = LoadPlayer("BQ", "BQ075_binglihuayanshi");
            string area0 = g.AreaManager.GetOrderedAreaUids()[0];
            var lab = g.CardManager.CreateCardInstance(tmpl, 1);
            PlayAreaAttachment(g, lab, area0);

            PutOnDeckTop(g, 1, MakeChar("bq075-d1", "牌库一"));
            PutOnDeckTop(g, 1, MakeChar("bq075-d2", "牌库二"));

            // 墓地 6 张：准备步骤不抓牌
            for (int i = 0; i < 6; i++)
            {
                var gc = g.CardManager.CreateCardInstance(MakeChar($"bq075-g{i}"), 1);
                g.ZoneManager.MoveToGraveyard(gc, 1);
            }
            int handBefore6 = g.CardManager.GetHandCardsByOwner(1).Count;
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            JzWmFixture.Settle(g);
            Assert.AreEqual(handBefore6, g.CardManager.GetHandCardsByOwner(1).Count, "本方墓地 6 张时准备步骤不得抓牌");

            // 补至 7 张：准备步骤抓 1 张牌
            var g7 = g.CardManager.CreateCardInstance(MakeChar("bq075-g6"), 1);
            g.ZoneManager.MoveToGraveyard(g7, 1);
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            JzWmFixture.Settle(g);
            Assert.AreEqual(handBefore6 + 1, g.CardManager.GetHandCardsByOwner(1).Count, "本方墓地达到 7 张时准备步骤应抓 1 张牌");
        }

        [Scenario("SCN-BQ075-ENEMY-DISCARD-PLACES-ATTACHMENT-IN-AREA-ONE")]
        public void TestBQ075_敌方令弃置时结附进场地区一_进附属区且激活附属区效果()
        {
            var g = NewGame();
            ClearHandsAndDecks(g);
            ClearGraveyards(g);

            var tmpl = LoadPlayer("BQ", "BQ075_binglihuayanshi");
            string area1 = g.AreaManager.GetOrderedAreaUids()[0];
            var lab = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(lab, 1);

            // 敌方（P2）卡牌或能力令 P1 弃掉病理化验室
            g.TurnManager.DiscardCards(1, new List<CardInstance> { lab }, causePlayerId: 2, byEffect: true);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AttachedZone, lab.CurrentZone,
                "地区附属经 MoveToZone 置入地区一时必须走 AttachedZone（绝不误入 AreaZone 角色区）");
            Assert.AreEqual(area1, lab.ZoneDetailId, "病理化验室应结附于地区一");
            Assert.IsTrue(lab.IsAttached, "IsAttached 应为 true");
            Assert.IsNull(lab.AttachedTo, "地区附属 AttachedTo 应为 null");

            // 进场后附属区准备步骤效果立即有效
            PutOnDeckTop(g, 1, MakeChar("bq075-draw", "补牌"));
            for (int i = 0; i < 7; i++)
            {
                var gc = g.CardManager.CreateCardInstance(MakeChar($"bq075-gy-{i}"), 1);
                g.ZoneManager.MoveToGraveyard(gc, 1);
            }
            int handBefore = g.CardManager.GetHandCardsByOwner(1).Count;
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            JzWmFixture.Settle(g);
            Assert.AreEqual(handBefore + 1, g.CardManager.GetHandCardsByOwner(1).Count,
                "以地区附属身份落地区一后，准备步骤墓地>=7抓1效果应正常激活");
        }

        [Scenario("SCN-BQ075-SELF-DISCARD-AND-STALE-ATTACHMENT-REJECTED")]
        public void TestBQ075_己方主动弃牌或无致因不触发_结算前离墓受版本锁保护()
        {
            // 分支 A：己方主动弃牌（causePlayerId=1）与无致因弃牌（NoPlayer）均不触发
            {
                var g = NewGame();
                ClearHandsAndDecks(g);
                ClearGraveyards(g);

                var tmpl = LoadPlayer("BQ", "BQ075_binglihuayanshi");
                var labSelf = g.CardManager.CreateCardInstance(tmpl, 1);
                var labRule = g.CardManager.CreateCardInstance(tmpl, 1);
                g.ZoneManager.MoveToHand(labSelf, 1);
                g.ZoneManager.MoveToHand(labRule, 1);

                g.TurnManager.DiscardCards(1, new List<CardInstance> { labSelf }, causePlayerId: 1, byEffect: true);
                g.TurnManager.DiscardCards(1, new List<CardInstance> { labRule }, causePlayerId: TriggerContext.NoPlayer, byEffect: false);
                JzWmFixture.Settle(g);

                Assert.AreEqual(CardZone.Graveyard, labSelf.CurrentZone, "己方造成弃置不得触发进场");
                Assert.AreEqual(CardZone.Graveyard, labRule.CurrentZone, "无对手致因的规则弃牌不得触发进场");
            }

            // 分支 B：敌方令弃置触发入栈后、结算前被移入牌库底（版本变更）→ 不得从牌库拉进场
            {
                var g = NewGame();
                ClearHandsAndDecks(g);
                ClearGraveyards(g);

                var tmpl = LoadPlayer("BQ", "BQ075_binglihuayanshi");
                var lab = g.CardManager.CreateCardInstance(tmpl, 1);
                g.ZoneManager.MoveToHand(lab, 1);

                g.TurnManager.DiscardCards(1, new List<CardInstance> { lab }, causePlayerId: 2, byEffect: true);
                Assert.IsFalse(g.StackManager.IsEmpty, "敌方令弃置应将病理化验室触发压入堆叠");

                // 响应移出墓地导致版本号变动
                g.TurnManager.ReturnCardToDeck(lab, 1, toTop: false);
                JzWmFixture.Settle(g);

                Assert.AreEqual(CardZone.Deck, lab.CurrentZone, "结算前已离墓变版，版本锁应拦截不得再进场");
            }
        }

        // ==================== 4. BQ087 赫雀瑟，黄金之蛇 ====================

        [Scenario("SCN-BQ087-REAL-PREPARE-REVIVAL-SELECTS-RANDOM-AREA")]
        public void TestBQ087_准备阶段复活墓地目标角色至随机地区_可控随机源覆盖多地区且显式选非首候选()
        {
            var g = NewGame(areas: 3);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);
            ClearGraveyards(g);

            var areas = g.AreaManager.GetOrderedAreaUids();
            g.TurnManager.SetRandomSource(new FixedSequenceRandomSource(2, 0, 1));

            var bq087 = JzWmFixture.Field(g, LoadPlayer("BQ", "BQ087_hequesehuangjinzhishe"), 1, 0);
            Assert.IsNotNull(bq087);

            // 墓地放置：敌方角色（排除）、本方附属（排除）、本方角色 A/B/C（合法）
            var enemyChar = g.CardManager.CreateCardInstance(MakeChar("bq087-ec", "敌墓角色"), 2);
            var myAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq087-att", "本方附属"), 1);
            var c1 = g.CardManager.CreateCardInstance(MakeChar("bq087-c1", "墓地角色一"), 1);
            var c2 = g.CardManager.CreateCardInstance(MakeChar("bq087-c2", "墓地角色二"), 1);
            var c3 = g.CardManager.CreateCardInstance(MakeChar("bq087-c3", "墓地角色三"), 1);
            g.ZoneManager.MoveToGraveyard(enemyChar, 2);
            g.ZoneManager.MoveToGraveyard(myAtt, 1);
            g.ZoneManager.MoveToGraveyard(c1, 1);
            g.ZoneManager.MoveToGraveyard(c2, 1);
            g.ZoneManager.MoveToGraveyard(c3, 1);

            // 第 1 次准备阶段：显式选第 2 个候选 c2，随机序列首值=2 → 落地区 areas[2]
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            var req1 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req1, "准备阶段应弹出墓地目标角色选择窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, req1.RequestKind);
            Assert.AreEqual(3, req1.OptionUids.Count, "仅本方墓地中的 3 张角色牌应入候选");
            Assert.IsFalse(req1.OptionUids.Contains(enemyChar.UID));
            Assert.IsFalse(req1.OptionUids.Contains(myAtt.UID));
            gw.AnswerAt(0, c2.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, c2.CurrentZone, "c2 应正面放置进场");
            Assert.IsFalse(c2.IsCovert);
            Assert.AreEqual(areas[2], c2.ZoneDetailId, "可控随机源第 1 次返回 2 → 应落地区 3");

            // 第 2 次准备阶段：显式选第 2 个剩余候选 c3，随机序列次值=0 → 落地区 areas[0]
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            var req2 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req2);
            Assert.AreEqual(2, req2.OptionUids.Count);
            gw.AnswerAt(0, c3.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, c3.CurrentZone);
            Assert.AreEqual(areas[0], c3.ZoneDetailId, "可控随机源第 2 次返回 0 → 应落地区 1");

            // 第 3 次准备阶段：仅剩 c1，随机序列末值=1 → 落地区 areas[1]
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            var req3 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req3);
            gw.AnswerAt(0, c1.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, c1.CurrentZone);
            Assert.AreEqual(areas[1], c1.ZoneDetailId, "可控随机源第 3 次返回 1 → 应落地区 2");
        }

        [Scenario("SCN-BQ087-EXPOSURE-LEADER-STATE")]
        public void TestBQ087_暴露领袖_无暴露不成立_有暴露成立()
        {
            var g = NewGame();
            var bq087 = JzWmFixture.Field(g, LoadPlayer("BQ", "BQ087_hequesehuangjinzhishe"), 1, 0);

            Assert.IsFalse(LeaderRule.IsLeader(bq087), "无【暴露】标志时赫雀瑟不应具有领袖");
            Assert.IsFalse(bq087.HasActiveKeyword("领袖"), "无【暴露】时 HasActiveKeyword(领袖) 应为 false");

            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            g.EffectEngine.ReevaluatePrereqs(1);

            Assert.IsTrue(LeaderRule.IsLeader(bq087), "本方秘社有【暴露】标志时赫雀瑟应具有领袖");
            Assert.IsTrue(bq087.HasActiveKeyword("领袖"), "有【暴露】时 HasActiveKeyword(领袖) 应为 true");
        }

        [Scenario("SCN-BQ087-SECRET-RUMOR-ON-ACTUAL-DISCARD")]
        public void TestBQ087_隐秘传闻_无隐秘不触发_有隐秘效果弃牌触发封印至目标角色()
        {
            // 分支 A：无【隐秘】标志 → 效果弃牌进墓地不触发传闻
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);
                ClearGraveyards(g);

                JzWmFixture.Field(g, MakeChar("bq087-h0", "场上角色"), 1, 0);
                var bq087 = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ087_hequesehuangjinzhishe"), 1);
                g.ZoneManager.MoveToHand(bq087, 1);

                Assert.IsFalse(FamousKeywordRule.HasEffectiveFamous(bq087), "无【隐秘】时不应具有传闻");
                g.TurnManager.DiscardCards(1, new List<CardInstance> { bq087 }, causePlayerId: 2, byEffect: true);
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectTarget), "无【隐秘】时传闻不得弹出选角色窗");
                Assert.AreEqual(CardZone.Graveyard, bq087.CurrentZone);
            }

            // 分支 B：有【隐秘】标志 → 效果弃牌进墓地触发传闻，显式选第 2 个角色封印其上
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);
                ClearGraveyards(g);

                CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
                var host1 = JzWmFixture.Field(g, MakeChar("bq087-h1", "角色甲"), 1, 0);
                var host2 = JzWmFixture.Field(g, MakeChar("bq087-h2", "角色乙"), 2, 1);

                var bq087 = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ087_hequesehuangjinzhishe"), 1);
                g.ZoneManager.MoveToHand(bq087, 1);

                Assert.IsTrue(FamousKeywordRule.HasEffectiveFamous(bq087), "有【隐秘】时应具有传闻");
                g.TurnManager.DiscardCards(1, new List<CardInstance> { bq087 }, causePlayerId: 2, byEffect: true);

                var req = gw.PendingRequestAt(0);
                Assert.IsNotNull(req, "有【隐秘】且被效果弃置时传闻应弹出 SelectTarget 选角色窗");
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, req.RequestKind);
                Assert.IsTrue(req.OptionUids.Contains(host1.UID));
                Assert.IsTrue(req.OptionUids.Contains(host2.UID));

                gw.AnswerAt(0, host2.UID);
                JzWmFixture.Settle(g);

                Assert.AreEqual(CardZone.SealedZone, bq087.CurrentZone, "赫雀瑟应从墓地封印至所选角色乙上");
                Assert.IsTrue(ReferenceEquals(bq087.SealedBy, host2));
            }
        }

        // ==================== 5. BQ089 生化改造手术 ====================

        [Scenario("SCN-BQ089-CONDITIONAL-COST-REANIMATE-CAP")]
        public void TestBQ089_二段阶跃费用上限_无隐秘限3费_1或3枚隐秘均严格限5费()
        {
            var g = NewGame();
            ClearHandsAndDecks(g);
            ClearGraveyards(g);

            var tmpl = LoadPlayer("BQ", "BQ089_shenghuagaizaoshoushu");
            var eff = FindEffect(tmpl, "BQ089_2_ReviveGraveyardCharacterByHiddenCap");
            var areas = g.AreaManager.GetOrderedAreaUids();
            string area1 = areas[1];

            var c3 = g.CardManager.CreateCardInstance(MakeChar("bq089-c3", "三费角", cost: 3), 1);
            var c4 = g.CardManager.CreateCardInstance(MakeChar("bq089-c4", "四费角", cost: 4), 1);
            var c5 = g.CardManager.CreateCardInstance(MakeChar("bq089-c5", "五费角", cost: 5), 1);
            var c6 = g.CardManager.CreateCardInstance(MakeChar("bq089-c6", "六费角", cost: 6), 1);
            g.ZoneManager.MoveToGraveyard(c3, 1);
            g.ZoneManager.MoveToGraveyard(c4, 1);
            g.ZoneManager.MoveToGraveyard(c5, 1);
            g.ZoneManager.MoveToGraveyard(c6, 1);

            // 1) 无【隐秘】标志：仅费用 <= 3 合法（c3 合法，c4/c5/c6 均不入候选）
            var slot0 = new List<TargetChoice> { TargetChoice.Area(area1) };
            var candNoHidden = MultiTargetSlots.CollectSlot(eff, 1, 1, slot0, g.ZoneManager, g.CardManager,
                g.PlayerManager, null, g.AreaManager);
            Assert.IsTrue(candNoHidden.Cards.Contains(c3), "无【隐秘】时 3 费角色应合法");
            Assert.IsFalse(candNoHidden.Cards.Contains(c4), "无【隐秘】时 4 费角色不得合法");
            Assert.IsFalse(candNoHidden.Cards.Contains(c5), "无【隐秘】时 5 费角色不得合法");
            Assert.IsFalse(candNoHidden.Cards.Contains(c6), "无【隐秘】时 6 费角色不得合法");

            // 实际打出：无【隐秘】选 c4 被拒，选 c3 成功复活至目标地区
            var castNoHiddenBad = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(castNoHiddenBad, 1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, castNoHiddenBad.UID, null, null,
                new List<TargetChoice> { TargetChoice.Area(area1), TargetChoice.Card(c4.UID) }),
                "无【隐秘】时指定 4 费角色打出必须被拒");

            Assert.IsTrue(g.TurnManager.PlayCard(1, castNoHiddenBad.UID, null, null,
                new List<TargetChoice> { TargetChoice.Area(area1), TargetChoice.Card(c3.UID) }),
                "无【隐秘】时指定 3 费角色打出应成功");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, c3.CurrentZone, "c3 应正面进场");
            Assert.AreEqual(area1, c3.ZoneDetailId, "c3 应落于选定目标地区");
            Assert.IsFalse(c3.IsCovert);

            // 2) 本方秘社置入 1 枚【隐秘】标志：c4/c5 均合法，c6 仍不合法
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            var candOneHidden = MultiTargetSlots.CollectSlot(eff, 1, 1, slot0, g.ZoneManager, g.CardManager,
                g.PlayerManager, null, g.AreaManager);
            Assert.IsTrue(candOneHidden.Cards.Contains(c4), "有 1 枚【隐秘】时 4 费角色应合法");
            Assert.IsTrue(candOneHidden.Cards.Contains(c5), "有 1 枚【隐秘】时 5 费角色应合法");
            Assert.IsFalse(candOneHidden.Cards.Contains(c6), "有 1 枚【隐秘】时 6 费角色仍不得合法");

            // 3) 叠至 3 枚【隐秘】标志：仍为阶跃上限 5（非 3+3=6 线性累加）
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 2);
            Assert.AreEqual(3, g.PlayerManager.CountCouncilMarks(1, CouncilMarks.Secret));
            var candThreeHidden = MultiTargetSlots.CollectSlot(eff, 1, 1, slot0, g.ZoneManager, g.CardManager,
                g.PlayerManager, null, g.AreaManager);
            Assert.IsTrue(candThreeHidden.Cards.Contains(c5), "有 3 枚【隐秘】时 5 费角色仍合法");
            Assert.IsFalse(candThreeHidden.Cards.Contains(c6), "有 3 枚【隐秘】时上限不得线性增长到 6");

            // 实际打出复活 5 费角色 c5
            var castWithHidden = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(castWithHidden, 1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, castWithHidden.UID, null, null,
                new List<TargetChoice> { TargetChoice.Area(areas[2]), TargetChoice.Card(c5.UID) }),
                "有【隐秘】时指定 5 费角色打出应成功");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, c5.CurrentZone, "c5 应正面进场");
            Assert.AreEqual(areas[2], c5.ZoneDetailId, "c5 应落于选定目标地区");
        }

        [Scenario("SCN-BQ089-NONASSET-AND-OWN-GRAVEYARD-CHARACTER")]
        public void TestBQ089_非资产常驻生效_排除对手墓地与非角色牌()
        {
            var g = NewGame();
            ClearHandsAndDecks(g);
            ClearGraveyards(g);

            var tmpl = LoadPlayer("BQ", "BQ089_shenghuagaizaoshoushu");
            var eff = FindEffect(tmpl, "BQ089_2_ReviveGraveyardCharacterByHiddenCap");
            var card = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(card, 1);

            Assert.IsFalse(EstablishAssetEligibility.IsEligible(card), "生化改造手术具有常驻非资产，不能建立资产");
            Assert.IsFalse(g.TurnManager.EstablishAsset(1, card.UID));

            var enemyChar = g.CardManager.CreateCardInstance(MakeChar("bq089-ec", "敌方2费角", cost: 2), 2);
            var myAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq089-att", "本方1费附属"), 1);
            g.ZoneManager.MoveToGraveyard(enemyChar, 2);
            g.ZoneManager.MoveToGraveyard(myAtt, 1);

            var slot0 = new List<TargetChoice> { TargetChoice.Area(g.AreaManager.GetOrderedAreaUids()[0]) };
            var cand = MultiTargetSlots.CollectSlot(eff, 1, 1, slot0, g.ZoneManager, g.CardManager,
                g.PlayerManager, null, g.AreaManager);
            Assert.IsFalse(cand.Cards.Contains(enemyChar), "敌方墓地角色不得入候选");
            Assert.IsFalse(cand.Cards.Contains(myAtt), "本方墓地非角色牌不得入候选");
        }

        // ==================== 6. BQ093 样本陈列室 ====================

        [Scenario("SCN-BQ093-LEGAL-AREA-ATTACHMENT-AND-FRIENDLY-SCARAB-MILL")]
        public void TestBQ093_圣甲虫产业本方附属进场磨1_自身进场与其他均触发_非圣甲虫与敌方不触发_C_BQ093()
        {
            var g = NewGame();
            ClearHandsAndDecks(g);
            ClearGraveyards(g);

            string area0 = g.AreaManager.GetOrderedAreaUids()[0];
            string area1 = g.AreaManager.GetOrderedAreaUids()[1];
            PutOnDeckTop(g, 1, MakeChar("bq093-m1", "牌库一"));
            PutOnDeckTop(g, 1, MakeChar("bq093-m2", "牌库二"));
            PutOnDeckTop(g, 1, MakeChar("bq093-m3", "牌库三"));

            // 1) 样本陈列室自身进场（C-BQ093：卡文未写「其他」，自身亦为副名圣甲虫产业的本方附属 → 磨 1）
            var room = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ093_yangbenchenlieshi"), 1);
            PlayAreaAttachment(g, room, area0);
            Assert.AreEqual(1, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                "遵循 C-BQ093：样本陈列室自身进场应触发磨 1");

            // 2) 另一张本方圣甲虫产业附属（BQ091 废弃收容所）进场 → 再磨 1
            var otherScarab = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ091_feiqishourongsuo"), 1);
            g.ZoneManager.AttachAndRegister(otherScarab, null, area1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                "其他本方圣甲虫产业附属进场应再触发磨 1");

            // 3) 负例：本方非圣甲虫产业附属 & 敌方圣甲虫产业附属进场 → 均不触发
            var nonScarab = g.CardManager.CreateCardInstance(MakeAttachment("bq093-ns", "普通设施", TargetKind.Area, "其他副名", "设施"), 1);
            g.ZoneManager.AttachAndRegister(nonScarab, null, area0);
            var enemyScarab = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ091_feiqishourongsuo"), 2);
            g.ZoneManager.AttachAndRegister(enemyScarab, null, area1);
            JzWmFixture.Settle(g);

            Assert.AreEqual(2, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                "非圣甲虫产业附属或敌方圣甲虫产业附属进场不得触发样本陈列室磨牌");
        }

        [Scenario("SCN-BQ093-FRIENDLY-SCARAB-HOST-GAINS-BLACK-EYE-UNTIL-END")]
        public void TestBQ093_角色牌封印在本方圣甲虫产业附属授予黑眼至回合结束_负例过滤与到期回退()
        {
            var g = NewGame();
            ClearHandsAndDecks(g);
            ClearGraveyards(g);

            string area0 = g.AreaManager.GetOrderedAreaUids()[0];
            string area1 = g.AreaManager.GetOrderedAreaUids()[1];

            var room = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ093_yangbenchenlieshi"), 1);
            g.ZoneManager.AttachAndRegister(room, null, area0);
            var targetScarab = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ091_feiqishourongsuo"), 1);
            g.ZoneManager.AttachAndRegister(targetScarab, null, area1);
            var nonScarabAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq093-other-att", "普通附属", TargetKind.Area, "普通"), 1);
            g.ZoneManager.AttachAndRegister(nonScarabAtt, null, area0);
            var enemyScarab = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ091_feiqishourongsuo"), 2);
            g.ZoneManager.AttachAndRegister(enemyScarab, null, area1);
            var friendlyCharHost = JzWmFixture.Field(g, MakeChar("bq093-ch", "本方角色宿主"), 1, 0);
            JzWmFixture.Settle(g);

            int invBefore = targetScarab.CurrentInvestigation;
            Assert.IsFalse(targetScarab.HasIcon("黑眼"), "封印前目标圣甲虫附属不应具有［黑眼］");

            // 负例 1：封印【非角色牌（事务）】在本方圣甲虫产业附属上 → 不触发
            var sorcerySeal = g.CardManager.CreateCardInstance(MakeSorcery("bq093-ss", "非角色事务"), 1);
            g.ZoneManager.MoveToHand(sorcerySeal, 1);
            g.TurnManager.SealCard(sorcerySeal, targetScarab);
            JzWmFixture.Settle(g);
            Assert.IsFalse(targetScarab.HasIcon("黑眼"), "封印非角色牌不得触发授予［黑眼］");
            Assert.AreEqual(invBefore, targetScarab.CurrentInvestigation);

            // 负例 2：封印角色牌在本方非圣甲虫产业附属 / 敌方圣甲虫附属 / 本方角色上 → 均不触发
            var chSeal1 = g.CardManager.CreateCardInstance(MakeChar("bq093-cs1", "被封角一"), 1);
            var chSeal2 = g.CardManager.CreateCardInstance(MakeChar("bq093-cs2", "被封角二"), 1);
            var chSeal3 = g.CardManager.CreateCardInstance(MakeChar("bq093-cs3", "被封角三"), 1);
            g.ZoneManager.MoveToGraveyard(chSeal1, 1);
            g.ZoneManager.MoveToGraveyard(chSeal2, 1);
            g.ZoneManager.MoveToGraveyard(chSeal3, 1);
            g.TurnManager.SealCard(chSeal1, nonScarabAtt);
            g.TurnManager.SealCard(chSeal2, enemyScarab);
            g.TurnManager.SealCard(chSeal3, friendlyCharHost);
            JzWmFixture.Settle(g);
            Assert.IsFalse(nonScarabAtt.HasIcon("黑眼"), "非圣甲虫产业附属不得获［黑眼］");
            Assert.IsFalse(enemyScarab.HasIcon("黑眼"), "敌方圣甲虫产业附属不得获［黑眼］");
            Assert.IsFalse(friendlyCharHost.HasIcon("黑眼"), "角色宿主不得获［黑眼］");
            Assert.IsFalse(room.HasIcon("黑眼"), "样本陈列室自身也不得被错误授予");

            // 正例：封印角色牌在本方圣甲虫产业附属 targetScarab 上 → 该附属获［黑眼］（图标与调查双通道），样本陈列室本身不获
            var chSealGood = g.CardManager.CreateCardInstance(MakeChar("bq093-cs-good", "被封合格角色"), 1);
            g.ZoneManager.MoveToGraveyard(chSealGood, 1);
            g.TurnManager.SealCard(chSealGood, targetScarab);
            JzWmFixture.Settle(g);

            Assert.IsTrue(targetScarab.HasIcon("黑眼"), "该本方圣甲虫产业附属应获得［黑眼］图标");
            Assert.AreEqual(invBefore + 1, targetScarab.CurrentInvestigation, "该附属调查属性应 +1");
            Assert.IsFalse(room.HasIcon("黑眼"), "获得［黑眼］的应是事件封印宿主，而非旁观者样本陈列室自身");

            // 回合结束时效自动清除
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.IsFalse(targetScarab.HasIcon("黑眼"), "回合结束后［黑眼］图标应回退");
            Assert.AreEqual(invBefore, targetScarab.CurrentInvestigation, "回合结束后调查属性应还原");
        }

        [Scenario("SCN-BQ093-STALE-SCARAB-HOST-DOES-NOT-GAIN-BLACK-EYE")]
        public void TestBQ093_事件封印宿主版本锁_结算前宿主离场不授予也不回落自身()
        {
            var g = NewGame();
            ClearHandsAndDecks(g);
            ClearGraveyards(g);

            string area0 = g.AreaManager.GetOrderedAreaUids()[0];
            string area1 = g.AreaManager.GetOrderedAreaUids()[1];

            var room = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ093_yangbenchenlieshi"), 1);
            g.ZoneManager.AttachAndRegister(room, null, area0);
            var targetScarab = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ091_feiqishourongsuo"), 1);
            g.ZoneManager.AttachAndRegister(targetScarab, null, area1);
            JzWmFixture.Settle(g);

            var chSeal = g.CardManager.CreateCardInstance(MakeChar("bq093-cs-lock", "待封角色"), 1);
            g.ZoneManager.MoveToGraveyard(chSeal, 1);

            g.TurnManager.SealCard(chSeal, targetScarab);
            Assert.IsFalse(g.StackManager.IsEmpty, "样本陈列室的旁观封印触发应已入栈");

            // 结算前令封印宿主离场回手（版本号变更）
            g.ZoneManager.MoveToHand(targetScarab, 1);
            JzWmFixture.Settle(g);

            Assert.IsFalse(targetScarab.HasIcon("黑眼"), "事件封印宿主离场变版后不得授予［黑眼］");
            Assert.IsFalse(room.HasIcon("黑眼"), "宿主失配时不得错误回落授予样本陈列室自身");
        }

        private static void PlayAreaAttachment(GameInitializer game, CardInstance attachment, string area)
        {
            game.ZoneManager.MoveToHand(attachment, 1);
            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, attachment.UID));
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, attachment.UID, targetUid: "not-an-area"));
            Assert.AreEqual(before, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Hand, attachment.CurrentZone);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, attachment.UID, targetUid: area));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone);
            Assert.AreEqual(area, attachment.ZoneDetailId);
            Assert.IsNull(attachment.AttachedTo);
        }
    }
}
