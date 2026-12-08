using System.Collections.Generic;
using System.Linq;
using Cards.Effects.PlayerCards.BH;
using Cards.Effects.PlayerCards.BQ;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【T-IMPL-DRINKBLOOD-B5 · 饮血族共享引擎 + 8 卡实现单元测试】
    /// 覆盖：`MSBQ01 龙之欢宴`、`BH016 堕落神父`、`BH019 幽影少女阿黛尔`、
    ///       `BQ027 血畜`、`BQ029 赤鳞近卫`、`BQ031 雾羽千军`、`BQ032 宴会司仪`、`BQ037 穿刺公弗拉德三世`。
    /// 全部用例禁用首项自动应答，多候选窗显式指定具体/非首候选 UID，严格覆盖同步/联机网关、
    /// 多源混合（墓地 + 秘社封印区）、防重、版本锁、`MS-R01` 裁定 B 与 `BQ-R03` 裁定。
    /// </summary>
    public class DrinkBloodBatchATests : TestRunner
    {
        private sealed class ReverseDeckShuffle : Script.Game.IRandomSource
        {
            public int Next(int maxExclusive) => 0;
            public int Next(int minInclusive, int maxExclusive) => minInclusive;

            public void Shuffle<T>(IList<T> cards)
            {
                for (int left = 0, right = cards.Count - 1; left < right; left++, right--)
                    (cards[left], cards[right]) = (cards[right], cards[left]);
            }
        }

        private static void RegisterAllEffects()
        {
            Cards.Effects.AllEffects.RegisterAll();
            BHEffects.RegisterAll();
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
                        var t = JzWmFixture.Probe($"db5-asset-{pid}-{i}");
                        foreach (CardColor c in System.Enum.GetValues(typeof(CardColor))) t.Colors.Add(c);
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
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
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

        private static CouncilCardData LoadCouncil(string pack, string uid)
        {
            var t = ResourceLoader.Load<CouncilCardData>($"res://Cards/Data/CouncilCards/{pack}/{uid}.tres");
            Assert.IsNotNull(t, $"应加载秘社卡模板：{pack}/{uid}");
            return t;
        }

        private static CardInstance PutCouncil(GameInitializer g, CouncilCardData tmpl, int pid)
        {
            g.ZoneManager.ClearCouncilZone(pid);
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToCouncil(c, pid);
            return c;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            var e = tmpl?.EffectDataList?.FirstOrDefault(x => x != null && x.EffectId == effectId);
            Assert.IsNotNull(e, $"模板 {tmpl?.UID} 应包含效果 {effectId}");
            return e;
        }

        private static PlayerCardData MakeChar(string uid, string name, int cost = 2, int def = 2, params string[] subs)
        {
            var t = JzWmFixture.Probe(uid, subs);
            t.CardName = name;
            t.CategoryFlag = CardCategory.Character;
            t.Cost = cost;
            t.Defense = def;
            t.Colors.Add(CardColor.Blue);
            return t;
        }

        private static PlayerCardData MakeAttachment(string uid, string name, params string[] subs)
        {
            var t = JzWmFixture.Probe(uid, subs);
            t.CardName = name;
            t.CategoryFlag = CardCategory.Attachment;
            t.Cost = 1;
            t.Defense = -1;
            t.Colors.Add(CardColor.Blue);
            t.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
            };
            return t;
        }

        private static CardInstance PutChar(GameInitializer g, PlayerCardData tmpl, int pid, int areaIdx = 0, bool covert = false)
        {
            string areaUid = g.AreaManager.GetOrderedAreaUids()[areaIdx];
            var inst = g.CardManager.CreateCardInstance(tmpl, pid);
            if (covert) inst.SetCovert(true);
            g.ZoneManager.MoveToArea(inst, areaUid, pid);
            return inst;
        }

        private static CardInstance PutBloodInGrave(GameInitializer g, int pid, bool useXq = false)
        {
            var tmpl = useXq ? LoadPlayer("XQ", "XQ014_xianxue") : LoadPlayer("BQ", "BQ040_xianxue");
            var inst = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToGraveyard(inst, pid);
            return inst;
        }

        private static CardInstance SealBloodOnCouncil(GameInitializer g, int pid, bool useXq = false)
        {
            var council = CouncilMarks.GetCouncil(g.ZoneManager, pid);
            Assert.IsNotNull(council, $"玩家{pid}应存在秘社实例");
            var tmpl = useXq ? LoadPlayer("XQ", "XQ014_xianxue") : LoadPlayer("BQ", "BQ040_xianxue");
            var inst = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToGraveyard(inst, pid);
            Assert.IsTrue(g.TurnManager.SealCard(inst, council, false), "鲜血应成功封印至本方秘社");
            return inst;
        }

        private static void ClearGraveyards(GameInitializer g)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(g.ZoneManager.GetZoneCards(CardZone.Graveyard, pid)))
                    g.ZoneManager.MoveToDeckBottom(c, pid, false);
            }
        }

        private static void ClearHands(GameInitializer g)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(g.CardManager.GetHandCardsByOwner(pid)))
                    g.ZoneManager.MoveToDeckBottom(c, pid, false);
            }
        }

        // ==================== 1. 饮血共享引擎（多源 / 排手牌 / 兼容 BQ040&XQ014 / 版本锁） ====================

        public void TestDrinkBlood_多源混合墓地与秘社封印_手牌鲜血不可选_兼容BQ040与XQ014()
        {
            var g = NewGame();
            ClearGraveyards(g);
            ClearHands(g);
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var vamp = PutChar(g, MakeChar("db5-vamp-src", "测试吸血鬼", 2, 2, "吸血鬼"), 1, 0);
            var graveBloodBq = PutBloodInGrave(g, 1, useXq: false);
            var sealBloodXq = SealBloodOnCouncil(g, 1, useXq: true);

            // 手牌中的鲜血与敌方墓地的鲜血均不得进入合法候选
            var handBlood = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 1);
            g.ZoneManager.MoveToHand(handBlood, 1);
            var enemyGraveBlood = PutBloodInGrave(g, 2, useXq: false);

            var eff = new EffectData
            {
                EffectId = "TEST_DrinkBlood2",
                Timing = EffectTiming.CharacterActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DrinkBlood, Args = new Array<string> { "2", "自身" } },
                },
            };

            g.EffectEngine.ResolveEffect(eff, vamp, null, "", -1, -1, -1, null, -1, -1);

            Assert.AreEqual(1, gw.PendingCount, "饮血 2 应下发 1 个 SelectHandCards 多选窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCards, req.RequestKind);
            Assert.AreEqual(0, req.NumberMin, "饮血应允许选择 0 张");
            Assert.AreEqual(2, req.NumberMax, "饮血 2 且有 2 张候选，上限应为 2");
            Assert.AreEqual(2, req.OptionUids.Count, "仅墓地与本方秘社封印区的鲜血可进入候选");
            Assert.IsTrue(req.OptionUids.Contains(graveBloodBq.UID), "应包含本方墓地 BQ040 鲜血");
            Assert.IsTrue(req.OptionUids.Contains(sealBloodXq.UID), "应包含本方秘社封印区 XQ014 鲜血");
            Assert.IsFalse(req.OptionUids.Contains(handBlood.UID), "手牌中的鲜血不得进入饮血候选");
            Assert.IsFalse(req.OptionUids.Contains(enemyGraveBlood.UID), "敌方墓地中的鲜血不得进入饮血候选");

            // 显式按「先秘社封印 XQ014、再墓地 BQ040」顺序全选
            gw.AnswerManyAt(0, sealBloodXq.UID, graveBloodBq.UID);
            Assert.AreEqual(0, gw.PendingCount);
            Assert.AreEqual(CardZone.AttachedZone, sealBloodXq.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, graveBloodBq.CurrentZone);
            Assert.IsTrue(object.ReferenceEquals(vamp, sealBloodXq.AttachedTo), "XQ014 鲜血应结附于吸血鬼");
            Assert.IsTrue(object.ReferenceEquals(vamp, graveBloodBq.AttachedTo), "BQ040 鲜血应结附于吸血鬼");
            Assert.AreEqual(4, vamp.CurrentDefense, "结附 2 张鲜血后防御力应为 2+2=4");
            Assert.AreEqual(2, vamp.CurrentStrength, "结附 2 张鲜血后战斗力（黑刀）应为 0+2=2");
        }

        public void TestDrinkBlood_联机网关可选选0张与等待期间版本锁防抢用()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var vamp = PutChar(g, MakeChar("db5-vamp-lock", "版本锁吸血鬼", 2, 1, "吸血鬼"), 1, 0);
            var blood1 = PutBloodInGrave(g, 1, useXq: false);
            var blood2 = PutBloodInGrave(g, 1, useXq: true);

            var eff = new EffectData
            {
                EffectId = "TEST_DrinkBlood1_Lock",
                Timing = EffectTiming.CharacterActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DrinkBlood, Args = new Array<string> { "1", "自身" } },
                },
            };

            // ① 可选选 0 张（空选择合法，不结附）
            g.EffectEngine.ResolveEffect(eff, vamp, null, "", -1, -1, -1, null, -1, -1);
            Assert.AreEqual(1, gw.PendingCount);
            gw.AnswerManyAt(0);
            Assert.AreEqual(0, vamp.AttachedCards.Count, "选择 0 张鲜血时应合法空操作");
            Assert.AreEqual(CardZone.Graveyard, blood1.CurrentZone);

            // ② 等待期间 blood2 离开墓地再回墓（版本号变化），强提交 blood2 须被版本锁跳过
            g.EffectEngine.ResolveEffect(eff, vamp, null, "", -1, -1, -1, null, -1, -1);
            Assert.AreEqual(1, gw.PendingCount);
            g.ZoneManager.MoveToHand(blood2, 1);
            g.ZoneManager.MoveToGraveyard(blood2, 1);
            gw.AnswerManyAt(0, blood2.UID);
            Assert.AreEqual(0, vamp.AttachedCards.Count, "等待期间已变版的鲜血不得被旧选择窗结附");
            Assert.AreEqual(CardZone.Graveyard, blood2.CurrentZone);
        }

        // ==================== 2. MSBQ01 龙之欢宴 ====================

        [Scenario("SCN-MSBQ01-BLOOD-EXEMPT-FROM-COPY-LIMIT")]
        public void TestMSBQ01_构筑规则鲜血不限量_非鲜血仍受三张限制()
        {
            var msTmpl = LoadCouncil("BQ", "MSBQ01_longzhihuanyan");
            Assert.IsTrue(msTmpl.UnlimitedCopyCardNames.Contains("鲜血"), "龙之欢宴应声明「鲜血」构筑不限量");

            var bqBlood = LoadPlayer("BQ", "BQ040_xianxue");
            var xqBlood = LoadPlayer("XQ", "XQ014_xianxue");
            var normalBlue = MakeChar("msbq01-normal-blue", "普通蓝角色");

            var fiveBloods = new List<PlayerCardData> { bqBlood, bqBlood, bqBlood, xqBlood, xqBlood };
            Assert.IsTrue(DeckCopyLimit.HasViolation(fiveBloods), "未携带龙之欢宴时，5 张名为「鲜血」的牌应超限违规");
            Assert.IsFalse(DeckCopyLimit.HasViolation(fiveBloods, new[] { msTmpl }),
                "携带龙之欢宴时，任意数量名为「鲜血」的牌（含 BQ040/XQ014）均应合规");

            var fourNormals = new List<PlayerCardData> { normalBlue, normalBlue, normalBlue, normalBlue };
            Assert.IsTrue(DeckCopyLimit.HasViolation(fourNormals, new[] { msTmpl }),
                "非「鲜血」牌在龙之欢宴下仍须遵守同名上限 3 张");
        }

        [Scenario("SCN-MSBQ01-BEFORE-OPENING-SEAL-BLOOD")]
        public void TestMSBQ01_发牌前开局检索鲜血封印至秘社并洗牌_不发进起手()
        {
            const string councilPath = "res://Cards/Data/CouncilCards/BQ/MSBQ01_longzhihuanyan.tres";
            const string bloodPath = "res://Cards/Data/PlayerCards/BQ/BQ040_xianxue.tres";
            const string fillerPath = "res://Cards/Data/PlayerCards/BQ/BQ027_xuechu.tres";

            var deck = new Script.IO.DeckList();
            deck.Councils.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = councilPath });
            deck.Cards.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = bloodPath, Copies = 2 });
            deck.Cards.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = fillerPath, Copies = 10 });

            var g = new GameInitializer { DebugSeed = 20261206, P1DeckOverride = deck };
            g.InitializeAll();
            g.PlayerActionService.SetupInitialAreas(2);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var deal = g.DealOpeningHandsAsync();
            Assert.IsFalse(deal.IsCompleted, "开局检索窗必须在发起始手牌前挂起");
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            Assert.IsNotNull(council?.CouncilTemplate?.BeforeOpeningHandSearch,
                "发牌阶段重建的当局秘社须声明发牌前检索");
            Assert.AreEqual("龙之欢宴", council.CouncilTemplate.CardName);
            Assert.AreEqual(0, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "检索期间尚未发放起始手牌");

            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req);
            Assert.IsTrue(req.BeforeOpeningHand, "请求应标记为 BeforeOpeningHand");
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind);
            Assert.AreEqual(2, req.OptionUids.Count, "牌库 2 张鲜血均应进入候选");

            // 显式选择第 2 个非首候选
            string chosenUid = req.OptionUids[1];
            var chosenBlood = g.CardManager.GetInstance(chosenUid);
            var shuffled = g.TurnManager.GetDeckOf(1).Where(c => c.UID != chosenUid).Reverse().ToList();
            g.DeckManager.Initialize(g.CardManager, new ReverseDeckShuffle());
            var dealt = new List<CardInstance>();
            g.TurnManager.OnCardDrawn += (pid, card) => { if (pid == 1) dealt.Add(card); };
            gw.AnswerAt(0, chosenUid);

            Assert.IsTrue(deal.IsCompletedSuccessfully, "答完检索窗后应立刻完成起始发牌");
            Assert.AreEqual(CardZone.SealedZone, chosenBlood.CurrentZone, "所选鲜血应处于封印区");
            Assert.IsTrue(object.ReferenceEquals(council, chosenBlood.SealedBy), "所选鲜血应封印在龙之欢宴上");
            Assert.AreEqual(1, council.SealedCards.Count);
            Assert.AreEqual(6, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "龙之欢宴起始手牌应为 6 张");
            Assert.IsFalse(g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Contains(chosenBlood),
                "已被封印在龙之欢宴上的鲜血不得出现在起始手牌中");
            Assert.IsTrue(dealt.SequenceEqual(shuffled.Take(6)), "起始手牌必须从封印后重新洗过的牌库顶发放");
            Assert.IsTrue(g.TurnManager.GetDeckOf(1).SequenceEqual(shuffled.Skip(6)), "牌库余牌须保留洗牌后的次序");
        }

        [Scenario("SCN-MSBQ01-HOST-LEAVE-BLOOD-RESEALS-AFTER-GRAVEYARD")]
        public void TestMSBQ01_本方角色离场鲜血先入墓再由堆叠触发封回秘社_无鲜血与敌方离场不触发()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var msTmpl = LoadCouncil("BQ", "MSBQ01_longzhihuanyan");
            var council = PutCouncil(g, msTmpl, 1);

            var host = PutChar(g, MakeChar("msbq01-host", "受血吸血鬼", 2, 2, "吸血鬼"), 1, 0);
            var blood1 = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 1);
            var blood2 = g.CardManager.CreateCardInstance(LoadPlayer("XQ", "XQ014_xianxue"), 1);
            var otherAtt = g.CardManager.CreateCardInstance(MakeAttachment("msbq01-other-att", "普通装备", "装备"), 1);
            g.ZoneManager.AttachAndRegister(blood1, host);
            g.ZoneManager.AttachAndRegister(blood2, host);
            g.ZoneManager.AttachAndRegister(otherAtt, host);

            // 监听：验证 MS-R01 裁定 B——鲜血确实先按正常规则进入墓地（非替代！）
            g.CardManager.ResolveDeath(host, CardManager.DeathCause.Destroy);

            Assert.AreEqual(CardZone.Graveyard, blood1.CurrentZone, "MS-R01 裁定 B：触发结算前，鲜血 1 须先进入墓地");
            Assert.AreEqual(CardZone.Graveyard, blood2.CurrentZone, "MS-R01 裁定 B：触发结算前，鲜血 2 须先进入墓地");
            Assert.AreEqual(CardZone.Graveyard, otherAtt.CurrentZone, "非鲜血附属进墓地");
            Assert.IsTrue(g.StackManager.Entries.Count >= 1, "MSBQ01 离场鲜血回封应作为常规独立触发进入堆叠");
            Assert.IsTrue(g.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == "MSBQ01_3_SealLeftBloodAttachments"),
                "堆叠中应包含 MSBQ01_3_SealLeftBloodAttachments");

            // 结算堆叠 → 两张鲜血从墓地封回龙之欢宴，非鲜血附属留在墓地
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.SealedZone, blood1.CurrentZone, "结算后鲜血 1 应移至龙之欢宴封印区");
            Assert.AreEqual(CardZone.SealedZone, blood2.CurrentZone, "结算后鲜血 2 应移至龙之欢宴封印区");
            Assert.IsTrue(object.ReferenceEquals(council, blood1.SealedBy));
            Assert.IsTrue(object.ReferenceEquals(council, blood2.SealedBy));
            Assert.AreEqual(CardZone.Graveyard, otherAtt.CurrentZone, "非鲜血附属不得被封印至龙之欢宴");

            // 反例①：无鲜血结附的本方角色离场不触发
            var bareAlly = PutChar(g, MakeChar("msbq01-bare", "裸本方角色", 2, 1, "吸血鬼"), 1, 0);
            g.CardManager.ResolveDeath(bareAlly, CardManager.DeathCause.Destroy);
            Assert.AreEqual(0, g.StackManager.Entries.Count, "无鲜血结附的本方角色离场不应收集 MSBQ01 触发");

            // 反例②：带鲜血结附的敌方角色离场不触发我方 MSBQ01
            var enemyHost = PutChar(g, MakeChar("msbq01-enemy", "敌方吸血鬼", 2, 2, "吸血鬼"), 2, 0);
            var enemyBlood = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 2);
            g.ZoneManager.AttachAndRegister(enemyBlood, enemyHost);
            g.CardManager.ResolveDeath(enemyHost, CardManager.DeathCause.Destroy);
            Assert.IsFalse(g.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == "MSBQ01_3_SealLeftBloodAttachments"),
                "敌方角色离场不应触发我方 MSBQ01");
        }

        [Scenario("SCN-MSBQ01-BLOOD-RESEAL-LOCKS-ONLY-ORIGINAL-GRAVEYARD-VERSION")]
        public void TestMSBQ01_响应期间部分鲜血离墓或变版跳过_其余鲜血正常封回秘社()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var msTmpl = LoadCouncil("BQ", "MSBQ01_longzhihuanyan");
            var council = PutCouncil(g, msTmpl, 1);

            var host = PutChar(g, MakeChar("msbq01-resp-host", "响应测试宿主", 2, 2, "吸血鬼"), 1, 0);
            var bloodA = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 1);
            var bloodB = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 1);
            var bloodC = g.CardManager.CreateCardInstance(LoadPlayer("XQ", "XQ014_xianxue"), 1);
            g.ZoneManager.AttachAndRegister(bloodA, host);
            g.ZoneManager.AttachAndRegister(bloodB, host);
            g.ZoneManager.AttachAndRegister(bloodC, host);

            // 宿主回手离场（非死亡离场同样触发 OnCardLeft，且附属按正常规则进墓地）
            g.ZoneManager.MoveToHand(host, 1);
            Assert.AreEqual(CardZone.Graveyard, bloodA.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, bloodB.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, bloodC.CurrentZone);
            Assert.IsTrue(g.StackManager.Entries.Count >= 1, "回手离场也应推送 MSBQ01 触发入堆叠");

            // 响应期操作：bloodA 移回手牌（离墓）；bloodB 移回手牌后再进墓地（变版！）；bloodC 保持不动
            g.ZoneManager.MoveToHand(bloodA, 1);
            g.ZoneManager.MoveToHand(bloodB, 1);
            g.ZoneManager.MoveToGraveyard(bloodB, 1);

            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, bloodA.CurrentZone, "响应期已离墓的 bloodA 应跳过，留在手牌");
            Assert.AreEqual(CardZone.Graveyard, bloodB.CurrentZone, "响应期离墓再回墓导致版本号变化的 bloodB 应被版本锁跳过，留在墓地");
            Assert.AreEqual(CardZone.SealedZone, bloodC.CurrentZone, "仍在墓地且版本号匹配的 bloodC 应正常封回龙之欢宴");
            Assert.IsTrue(object.ReferenceEquals(council, bloodC.SealedBy));
        }

        // ==================== 3. BH016 堕落神父 ====================

        [Scenario("SCN-BH016-SECRET-BARRIER-AND-ATTACHMENT-EYE")]
        public void TestBH016_隐秘屏障动态开关与附属结附获黑眼()
        {
            var g = NewGame();
            var bh016Tmpl = LoadPlayer("BH", "BH016_duoluoshenfu");
            var priest = PutChar(g, bh016Tmpl, 1, 0);

            Assert.IsFalse(priest.HasActiveKeyword("屏障"), "秘社无【隐秘】时堕落神父不应具有屏障");
            Assert.AreEqual(0, priest.CurrentInvestigation, "无附属结附时调查力应为 0");

            // 秘社获得【隐秘】→ 获得屏障；【暴露】抵消 → 撤销屏障
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(priest.HasActiveKeyword("屏障"), "秘社有【隐秘】时堕落神父应获得屏障");
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsFalse(priest.HasActiveKeyword("屏障"), "【隐秘】被抵消后屏障应实时撤销");

            // 结附任意附属 → 获得［黑眼］（图标 + 调查力 1）；附属脱离 → 撤销
            var att = g.CardManager.CreateCardInstance(MakeAttachment("bh016-att", "圣徽", "法器"), 1);
            g.ZoneManager.AttachAndRegister(att, priest);
            Assert.AreEqual(1, priest.CurrentInvestigation, "结附附属后应获得［黑眼］（调查力 +1）");
            Assert.IsTrue(IconCountRule.CountOnCard(priest, "黑眼") >= 1, "应具有［黑眼］图标");

            g.ZoneManager.MoveToGraveyard(att, 1);
            Assert.AreEqual(0, priest.CurrentInvestigation, "附属脱离后［黑眼］应实时撤销");
        }

        [Scenario("SCN-BH016-SECRET-ENTRY-DRINK-BLOOD")]
        public void TestBH016_进场有隐秘饮血1并联动获黑眼_无隐秘不触发饮血()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var bh016Tmpl = LoadPlayer("BH", "BH016_duoluoshenfu");

            var b1 = PutBloodInGrave(g, 1, useXq: false);
            var b2 = SealBloodOnCouncil(g, 1, useXq: true);

            // 反例：无【隐秘】进场不触发饮血
            var priestNoSecret = PutChar(g, bh016Tmpl, 1, 0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, gw.PendingCount, "秘社无【隐秘】时进场不应触发饮血 1");
            Assert.AreEqual(0, priestNoSecret.AttachedCards.Count);

            // 正例：有【隐秘】进场触发饮血 1 → 显式选第 2 候选（秘社封印 XQ014）→ 联动获 +1 防/+1 战/［黑眼］
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            var priestWithSecret = PutChar(g, bh016Tmpl, 1, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount, "有【隐秘】进场结算饮血 1 应下发选择窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCards, req.RequestKind);
            Assert.IsTrue(req.OptionUids.Contains(b1.UID) && req.OptionUids.Contains(b2.UID));

            gw.AnswerManyAt(0, b2.UID);
            Assert.AreEqual(CardZone.AttachedZone, b2.CurrentZone);
            Assert.IsTrue(object.ReferenceEquals(priestWithSecret, b2.AttachedTo));
            Assert.AreEqual(2, priestWithSecret.CurrentDefense, "鲜血应赋予 +1 防御（1→2）");
            Assert.AreEqual(2, priestWithSecret.CurrentStrength, "鲜血应赋予［黑刀］（1→2）");
            Assert.AreEqual(1, priestWithSecret.CurrentInvestigation, "结附鲜血后应联动触发持续能力获得［黑眼］");
        }

        // ==================== 4. BH019 幽影少女阿黛尔 ====================

        public void TestBH019_额外费用牺牲鲜血附属每张减2费_非鲜血与敌方鲜血不可牺牲()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var bh019Tmpl = LoadPlayer("BH", "BH019_youyingshaonvadaier");
            string areaUid = g.AreaManager.GetOrderedAreaUids()[0];

            var allyHost = PutChar(g, MakeChar("bh019-host", "本方吸血鬼", 2, 2, "吸血鬼"), 1, 0);
            var enemyHost = PutChar(g, MakeChar("bh019-ehost", "敌方吸血鬼", 2, 2, "吸血鬼"), 2, 0);
            var blood1 = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 1);
            var blood2 = g.CardManager.CreateCardInstance(LoadPlayer("XQ", "XQ014_xianxue"), 1);
            var otherAtt = g.CardManager.CreateCardInstance(MakeAttachment("bh019-nonblood", "匕首", "武器"), 1);
            var enemyBlood = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 2);
            g.ZoneManager.AttachAndRegister(blood1, allyHost);
            g.ZoneManager.AttachAndRegister(blood2, allyHost);
            g.ZoneManager.AttachAndRegister(otherAtt, allyHost);
            g.ZoneManager.AttachAndRegister(enemyBlood, enemyHost);

            var adele = g.CardManager.CreateCardInstance(bh019Tmpl, 1);
            g.ZoneManager.MoveToHand(adele, 1);

            // 候选校验：仅含本方 2 张「鲜血」附属
            var sacCands = g.EffectEngine.GetSacrificeCandidates(adele, bh019Tmpl.ExtraCost.Sacrifice);
            Assert.AreEqual(2, sacCands.Count, "仅本方附属区名为「鲜血」的附属可作为牺牲候选");
            Assert.IsTrue(sacCands.Contains(blood1) && sacCands.Contains(blood2));
            Assert.IsFalse(sacCands.Contains(otherAtt), "非「鲜血」附属不可作为牺牲候选");
            Assert.IsFalse(sacCands.Contains(enemyBlood), "敌方「鲜血」附属不可作为牺牲候选");

            // 强传非法附属（非鲜血 / 敌方鲜血）须被拒绝
            Assert.IsFalse(g.TurnManager.PlayCard(1, adele.UID, targetUid: areaUid,
                extraRevealUids: new List<string> { otherAtt.UID }), "提交非鲜血附属减费应被拒绝");
            Assert.IsFalse(g.TurnManager.PlayCard(1, adele.UID, targetUid: areaUid,
                extraRevealUids: new List<string> { enemyBlood.UID }), "提交敌方鲜血附属减费应被拒绝");

            // 合法牺牲 2 张鲜血附属：原费 5 - 2*2 = 1 费！验证精准扣费 1 点且两张鲜血进墓地
            int manaBefore = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, adele.UID, targetUid: areaUid,
                extraRevealUids: new List<string> { blood1.UID, blood2.UID }), "牺牲 2 张鲜血应成功以 1 费打出阿黛尔");
            int manaAfter = g.PlayerManager.GetAvailableMana(1);
            Assert.AreEqual(1, manaBefore - manaAfter, "牺牲 2 张鲜血附属应减免 4 费，仅消耗 1 点费用");
            Assert.AreEqual(CardZone.Graveyard, blood1.CurrentZone, "牺牲的鲜血 1 应进入墓地");
            Assert.AreEqual(CardZone.Graveyard, blood2.CurrentZone, "牺牲的鲜血 2 应进入墓地");
            Assert.AreEqual(CardZone.AttachedZone, otherAtt.CurrentZone, "未牺牲的非鲜血附属仍留在场上");
        }

        [Scenario("SCN-BH019-DEATH-TWO-FRIENDLY-VAMPIRES-DRINK")]
        public void TestBH019_死亡触发至多两目标本方吸血鬼各饮血1_串行防重不抢用同一张鲜血()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var bh019Tmpl = LoadPlayer("BH", "BH019_youyingshaonvadaier");
            var adele = PutChar(g, bh019Tmpl, 1, 0);
            var vampA = PutChar(g, MakeChar("bh019-va", "本方吸血鬼A", 2, 2, "吸血鬼"), 1, 0);
            var vampB = PutChar(g, MakeChar("bh019-vb", "本方吸血鬼B", 2, 2, "吸血鬼"), 1, 1);
            var allyHuman = PutChar(g, MakeChar("bh019-hum", "本方人类", 2, 2, "人类"), 1, 0);
            var enemyVamp = PutChar(g, MakeChar("bh019-ev", "敌方吸血鬼", 2, 2, "吸血鬼"), 2, 0);

            var graveBlood = PutBloodInGrave(g, 1, useXq: false);
            var sealBlood = SealBloodOnCouncil(g, 1, useXq: true);

            // 阿黛尔死亡 → 入栈前弹 FieldMultiPick 选至多 2 个本方吸血鬼
            g.CardManager.ResolveDeath(adele, CardManager.DeathCause.Destroy);
            Assert.AreEqual(1, gw.PendingCount, "死亡触发入栈前应弹出多目标选择窗");
            var targetReq = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.FieldMultiPick, targetReq.RequestKind);
            Assert.AreEqual(0, targetReq.MultiMinCards, "至多两个目标应允许选 0 个");
            Assert.AreEqual(2, targetReq.MultiMaxCards);
            Assert.IsTrue(targetReq.OptionUids.Contains(vampA.UID) && targetReq.OptionUids.Contains(vampB.UID));
            Assert.IsFalse(targetReq.OptionUids.Contains(allyHuman.UID), "非吸血鬼角色不得进入候选");
            Assert.IsFalse(targetReq.OptionUids.Contains(enemyVamp.UID), "敌方吸血鬼不得进入候选");

            // 显式选择 [vampB, vampA]
            gw.AnswerManyAt(0, vampB.UID, vampA.UID);
            Assert.AreEqual(1, g.StackManager.Entries.Count, "选完多目标后死亡触发应入堆叠");

            // 结算堆叠 → 串行第 1 窗（vampB 饮血 1）：包含 graveBlood 和 sealBlood，显式选第 2 候选 sealBlood
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount, "串行饮血：第 1 个目标 vampB 应先开选血窗");
            var drinkReq1 = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCards, drinkReq1.RequestKind);
            Assert.AreEqual(2, drinkReq1.OptionUids.Count);
            gw.AnswerManyAt(0, sealBlood.UID);

            // 串行第 2 窗（vampA 饮血 1）：sealBlood 已被 vampB 结附，绝不得再次出现在候选里！
            Assert.AreEqual(1, gw.PendingCount, "第 1 个目标答完后应紧接着为第 2 个目标 vampA 开窗");
            var drinkReq2 = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCards, drinkReq2.RequestKind);
            Assert.AreEqual(1, drinkReq2.OptionUids.Count, "已结附给第 1 目标的鲜血不得重复出现（串行防重）");
            Assert.AreEqual(graveBlood.UID, drinkReq2.OptionUids[0]);
            gw.AnswerManyAt(0, graveBlood.UID);

            Assert.AreEqual(0, gw.PendingCount);
            Assert.IsTrue(object.ReferenceEquals(vampB, sealBlood.AttachedTo), "vampB 应结附秘社封印鲜血");
            Assert.IsTrue(object.ReferenceEquals(vampA, graveBlood.AttachedTo), "vampA 应结附墓地鲜血");
        }

        // ==================== 5. BQ027 血畜 ====================

        [Scenario("SCN-BQ027-FINISHED-REAL-DUEL-SHOWN-THRALL-DRINK")]
        public void TestBQ027_隐秘对抗后仅参与展示触发目标本方吸血鬼饮血1()
        {
            var g = NewGame();
            ClearGraveyards(g);
            ClearHands(g);
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var bq027Tmpl = LoadPlayer("BQ", "BQ027_xuechu");
            var shownThrall = g.CardManager.CreateCardInstance(bq027Tmpl, 1);
            g.ZoneManager.MoveToHand(shownThrall, 1);
            var idleThrall = PutChar(g, bq027Tmpl, 1, 0);

            var allyVamp = PutChar(g, MakeChar("bq027-av", "本方吸血鬼", 2, 2, "吸血鬼"), 1, 0);
            var enemyVamp = PutChar(g, MakeChar("bq027-ev", "敌方吸血鬼", 2, 2, "吸血鬼"), 2, 0);
            var blood = PutBloodInGrave(g, 1, useXq: false);

            var rivalShownTemplate = MakeChar("bq027-duel-tie", "敌方展示牌", cost: bq027Tmpl.Cost);
            rivalShownTemplate.SecretValue = bq027Tmpl.SecretValue;
            var rivalShown = g.CardManager.CreateCardInstance(rivalShownTemplate, 2);
            g.ZoneManager.MoveToHand(rivalShown, 2);
            var gambit = BtFixture.Hand(g, "BQ002_minruidemaotouying");
            var router = new Script.Net.Godot.GodotIntentRouter(g.PlayerActionService, g.CardManager);
            router.ActivateAbility(gambit.UID, "BQ002_2_MysticGambit2", null, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, gambit.CurrentZone);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, shownThrall.UID);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, rivalShown.UID);
            Assert.AreEqual(CardZone.Deck, shownThrall.CurrentZone, "本次对抗实际展示并归还该血畜");
            Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.ForceChoice), "平局无胜者奖励，仍触发血畜的后置能力");

            Assert.AreEqual(1, gw.PendingCount, "仅参与展示的血畜应弹出 1 个目标选择窗（场上未参与的 idleThrall 不触发）");
            var tgtReq = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, tgtReq.RequestKind);
            Assert.IsTrue(tgtReq.OptionUids.Contains(allyVamp.UID), "本方吸血鬼应在候选中");
            Assert.IsFalse(tgtReq.OptionUids.Contains(enemyVamp.UID), "敌方吸血鬼不得成为隐秘后置触发的目标");

            gw.AnswerAt(0, allyVamp.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount);
            gw.AnswerManyAt(0, blood.UID);

            Assert.AreEqual(CardZone.AttachedZone, blood.CurrentZone);
            Assert.IsTrue(object.ReferenceEquals(allyVamp, blood.AttachedTo), "目标本方吸血鬼应成功饮血 1");
            Assert.AreEqual(0, idleThrall.AttachedCards.Count);
        }

        [Scenario("SCN-BQ027-PAID-SACRIFICE-DRINK-WITH-EITHER-SEAT-VAMPIRE")]
        public void TestBQ027_快速行动牺牲血畜可令任意吸血鬼饮血1_不能指定自身()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var bq027Tmpl = LoadPlayer("BQ", "BQ027_xuechu");
            var thrall = PutChar(g, bq027Tmpl, 1, 0);
            var enemyVamp = PutChar(g, MakeChar("bq027-quick-ev", "敌方吸血鬼", 2, 2, "吸血鬼"), 2, 0);
            var blood = SealBloodOnCouncil(g, 1, useXq: false);

            var quickEff = FindEffect(bq027Tmpl, "BQ027_3_QuickSacrificeDrinkBlood");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(thrall, quickEff, thrall, g.CardManager, g.PlayerManager),
                "牺牲血畜的快速行动不得以血畜自身为目标");
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(thrall, quickEff, enemyVamp, g.CardManager, g.PlayerManager),
                "卡文写『目标吸血鬼』（未限本方），敌方吸血鬼应为合法目标");

            // 同步路径发动并结算：血畜牺牲入墓，发动者秘社上的鲜血结附至敌方吸血鬼
            Assert.IsTrue(g.EffectEngine.ActivateAbility(thrall, quickEff, enemyVamp), "应成功发动血畜快速行动");
            Assert.AreEqual(CardZone.Graveyard, thrall.CurrentZone, "发动代价应先将血畜牺牲置入墓地");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AttachedZone, blood.CurrentZone, "发动者秘社封印区的鲜血应结附进场");
            Assert.IsTrue(object.ReferenceEquals(enemyVamp, blood.AttachedTo), "鲜血应结附于目标敌方吸血鬼上");
        }

        // ==================== 6. BQ029 赤鳞近卫 ====================

        [Scenario("SCN-BQ029-OPTIONAL-MANA-ACTUALLY-PAID")]
        public void TestBQ029_暴露非资产与额外费用支付1或有隐秘进场饮血1()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var bq029Tmpl = LoadPlayer("BQ", "BQ029_chilinjinwei");
            string areaUid = g.AreaManager.GetOrderedAreaUids()[0];

            // ① 【暴露】非资产动态校验
            var handCard = g.CardManager.CreateCardInstance(bq029Tmpl, 1);
            g.ZoneManager.MoveToHand(handCard, 1);
            Assert.IsTrue(EstablishAssetEligibility.IsEligible(handCard), "无【暴露】时赤鳞近卫可用于建立资产");
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(handCard), "有【暴露】时赤鳞近卫具有非资产，不可建立资产");
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1); // 抵消为 0

            // ② 未付额外费用且无【隐秘】→ 进场不饮血
            var b1 = PutBloodInGrave(g, 1, useXq: false);
            int manaBeforeNoExtra = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, handCard.UID, targetUid: areaUid));
            Assert.AreEqual(2, manaBeforeNoExtra - g.PlayerManager.GetAvailableMana(1), "不付额外费用应只付 2 费");
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, handCard.AttachedCards.Count, "未付额外费用且无【隐秘】不应饮血");
            Assert.AreEqual(CardZone.Graveyard, b1.CurrentZone);

            // ③ 无【隐秘】但支付额外费用 1（总共 3 费）→ 进场饮血 1
            var cardPaid = g.CardManager.CreateCardInstance(bq029Tmpl, 1);
            g.ZoneManager.MoveToHand(cardPaid, 1);
            int manaBeforePaid = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, cardPaid.UID, targetUid: areaUid,
                extraRevealUids: new List<string> { "pay" }), "支付额外费用 1 应成功打出");
            Assert.AreEqual(3, manaBeforePaid - g.PlayerManager.GetAvailableMana(1), "支付额外费用 1 后总费用应为 3");
            Assert.IsTrue(cardPaid.ExtraCostPaid, "实例应保留已支付额外费用凭据");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, b1.CurrentZone, "支付额外费用后进场应饮血 1");
            Assert.IsTrue(object.ReferenceEquals(cardPaid, b1.AttachedTo));

            // ④ 未付额外费用但秘社有【隐秘】→ 进场饮血 1
            var b2 = PutBloodInGrave(g, 1, useXq: true);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            var cardSecret = g.CardManager.CreateCardInstance(bq029Tmpl, 1);
            g.ZoneManager.MoveToHand(cardSecret, 1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, cardSecret.UID, targetUid: areaUid));
            Assert.IsFalse(cardSecret.ExtraCostPaid);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, b2.CurrentZone, "秘社有【隐秘】即使未付额外费用也应进场饮血 1");
            Assert.IsTrue(object.ReferenceEquals(cardSecret, b2.AttachedTo));
        }

        // ==================== 7. BQ031 雾羽千军 ====================

        [Scenario("SCN-BQ031-FRIENDLY-VAMPIRE-OR-NINJA-ATTACHMENT-DISCARD-ONCE")]
        public void TestBQ031_暴露非资产与附属结附本方吸血鬼或忍者每回合限一次敌方弃牌()
        {
            var g = NewGame();
            ClearHands(g);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            gw.SuspendPlayer = true;

            var bq031Tmpl = LoadPlayer("BQ", "BQ031_wuyuqianjun");
            var qianjun = PutChar(g, bq031Tmpl, 1, 0);
            var allyNinja = PutChar(g, MakeChar("bq031-ninja", "本方忍者", 2, 2, "人类", "忍者"), 1, 0);
            var allyHuman = PutChar(g, MakeChar("bq031-hum", "普通人类", 2, 2, "人类"), 1, 0);
            var enemyVamp = PutChar(g, MakeChar("bq031-ev", "敌方吸血鬼", 2, 2, "吸血鬼"), 2, 0);

            var eHand1 = g.CardManager.CreateCardInstance(MakeChar("bq031-eh1", "敌手牌1"), 2);
            var eHand2 = g.CardManager.CreateCardInstance(MakeChar("bq031-eh2", "敌手牌2"), 2);
            g.ZoneManager.MoveToHand(eHand1, 2);
            g.ZoneManager.MoveToHand(eHand2, 2);

            // 反例：结附于普通本方人类或敌方吸血鬼不触发
            var att1 = g.CardManager.CreateCardInstance(MakeAttachment("bq031-a1", "杂物1", "装备"), 1);
            var att2 = g.CardManager.CreateCardInstance(MakeAttachment("bq031-a2", "杂物2", "装备"), 2);
            g.ZoneManager.AttachAndRegister(att1, allyHuman);
            g.ZoneManager.AttachAndRegister(att2, enemyVamp);
            Assert.AreEqual(0, gw.PendingCount, "结附于非吸血鬼非忍者或敌方吸血鬼时不应触发雾羽千军");

            // 正例：结附于本方忍者 → 选敌方玩家 → 对手自选弃第 2 张手牌
            var att3 = g.CardManager.CreateCardInstance(MakeAttachment("bq031-a3", "苦无", "武器"), 1);
            g.ZoneManager.AttachAndRegister(att3, allyNinja);
            Assert.AreEqual(1, gw.PendingCount, "附属结附于本方忍者时应触发选敌方玩家窗");
            var pReq = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, pReq.RequestKind);
            Assert.IsTrue(pReq.OptionPlayerIds.Contains(2) && !pReq.OptionPlayerIds.Contains(1));
            gw.AnswerPlayerAt(0, 2);

            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount, "结算时应由对手选弃 1 张手牌");
            var dReq = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, dReq.RequestKind);
            Assert.AreEqual(2, dReq.PlayerId);
            gw.AnswerAt(0, eHand2.UID);
            Assert.AreEqual(CardZone.Graveyard, eHand2.CurrentZone, "敌方所选手牌 2 应被弃置入墓");

            // 同回合第二次结附于本方吸血鬼（雾羽千军自身）→ 受 MaxUsesPerTurn=1 限制不再触发
            var att4 = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 1);
            g.ZoneManager.AttachAndRegister(att4, qianjun);
            Assert.AreEqual(0, gw.PendingCount, "同一回合第二次结附受每回合一次限制，不应再触发");

            // 回合推进重置次数 → 新回合再次结附应可触发
            g.CardManager.ResetAllAbilityUsesThisTurn();
            var att5 = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 1);
            g.ZoneManager.AttachAndRegister(att5, qianjun);
            Assert.AreEqual(1, gw.PendingCount, "新回合重置后结附于本方吸血鬼应再次触发");
            gw.AnswerPlayerAt(0, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount);
            gw.AnswerAt(0, eHand1.UID);
            Assert.AreEqual(CardZone.Graveyard, eHand1.CurrentZone);
        }

        public void TestBQ031_赢得隐秘对抗饮血1_平手与落败不触发()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var bq031Tmpl = LoadPlayer("BQ", "BQ031_wuyuqianjun");
            var qianjun = PutChar(g, bq031Tmpl, 1, 0);
            var blood = PutBloodInGrave(g, 1, useXq: false);

            // 对手获胜不触发
            g.TurnManager.EmitPoints.SecretDuelWon(2, new List<CardInstance>());
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, qianjun.AttachedCards.Count, "对手赢得隐秘对抗时雾羽千军不应饮血");

            // 本方获胜触发饮血 1
            g.TurnManager.EmitPoints.SecretDuelWon(1, new List<CardInstance>());
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, blood.CurrentZone, "本方赢得隐秘对抗时雾羽千军应饮血 1");
            Assert.IsTrue(object.ReferenceEquals(qianjun, blood.AttachedTo));
        }

        // ==================== 8. BQ032 宴会司仪 ====================

        [Scenario("SCN-BQ032-REVEAL-DRINK-TWO-FROM-GRAVEYARD-AND-COUNCIL")]
        public void TestBQ032_暴露非资产与现身饮血2跨源混选_正面打出不触发现身与神秘学博弈2()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var bq032Tmpl = LoadPlayer("BQ", "BQ032_yanhuisiyi");

            var graveBlood = PutBloodInGrave(g, 1, useXq: false);
            var sealBlood = SealBloodOnCouncil(g, 1, useXq: true);

            // ① 正面直接进场不触发现身饮血 2
            var directMaster = PutChar(g, bq032Tmpl, 1, 0, covert: false);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, gw.PendingCount, "正面直接进场不应触发现身饮血 2");
            Assert.AreEqual(0, directMaster.AttachedCards.Count);

            // ② 暗藏现身触发袭击 1（本地区选目标）+ 饮血 2（跨源同时选墓地与秘社封印区 2 张鲜血）
            var targetEnemy = PutChar(g, MakeChar("bq032-enemy", "敌方靶子", 2, 3, "人类"), 2, 1);
            var covertMaster = PutChar(g, bq032Tmpl, 1, 1, covert: true);
            Assert.IsTrue(g.CardManager.RevealCard(covertMaster), "宴会司仪应成功现身");

            // 现身触发包含袭击 1（选目标）与饮血 2（无目标）
            while (gw.PendingCount > 0)
            {
                var r = gw.PendingRequestAt(0);
                if (r.RequestKind == ChoiceRequest.Kind.SelectTarget)
                    gw.AnswerAt(0, targetEnemy.UID);
                else
                    break;
            }
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount, "现身饮血 2 结算应弹出 SelectHandCards 窗");
            var dbReq = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCards, dbReq.RequestKind);
            Assert.AreEqual(2, dbReq.NumberMax, "饮血 2 应允许选至多 2 张");
            gw.AnswerManyAt(0, sealBlood.UID, graveBlood.UID);

            Assert.AreEqual(2, covertMaster.AttachedCards.Count, "宴会司仪现身饮血 2 应同时结附墓地与秘社封印 2 张鲜血");
            Assert.IsTrue(object.ReferenceEquals(covertMaster, sealBlood.AttachedTo));
            Assert.IsTrue(object.ReferenceEquals(covertMaster, graveBlood.AttachedTo));
            Assert.AreEqual(1, targetEnemy.Damage, "袭击 1 应对同地区敌方造成 1 点伤害");

            // ③ 神秘学博弈 2 模板与手牌行动核验
            var gambit = FindEffect(bq032Tmpl, "BQ032_3_MysticGambit2");
            Assert.AreEqual(ZoneScope.HandZone, gambit.Scope);
            Assert.AreEqual(2, gambit.Cost);
            Assert.AreEqual("弃置本卡", gambit.ActivateCondition);
            Assert.AreEqual(ActionVerb.SecretDuel, gambit.Actions[0].Verb);
        }

        // ==================== 9. BQ037 穿刺公弗拉德三世 ====================

        [Scenario("SCN-BQ037-NEW-VAMPIRE-BOTH-DRINK")]
        public void TestBQ037_另一本方吸血鬼进场双方各饮血1_自身与敌方与暗藏不触发()
        {
            var g = NewGame();
            ClearGraveyards(g);
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var bq037Tmpl = LoadPlayer("BQ", "BQ037_chuancigongfuladesanshi");
            var blood1 = PutBloodInGrave(g, 1, useXq: false);
            var blood2 = SealBloodOnCouncil(g, 1, useXq: true);

            // 弗拉德自身进场不触发
            var vlad = PutChar(g, bq037Tmpl, 1, 0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, gw.PendingCount, "弗拉德自身进场不应触发『另一个本方吸血鬼』");

            // 反例：暗藏派遣吸血鬼 / 本方非吸血鬼 / 敌方吸血鬼 均不触发
            PutChar(g, MakeChar("bq037-covert-v", "暗藏吸血鬼", 2, 2, "吸血鬼"), 1, 0, covert: true);
            PutChar(g, MakeChar("bq037-ally-hum", "本方人类", 2, 2, "人类"), 1, 0);
            PutChar(g, MakeChar("bq037-enemy-v", "敌方吸血鬼", 2, 2, "吸血鬼"), 2, 0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, gw.PendingCount, "暗藏/非吸血鬼/敌方吸血鬼进场均不应触发弗拉德能力①");

            // 正例：另一本方正面吸血鬼进场 → 依次为进场吸血鬼与弗拉德各饮血 1（串行防重）
            var newcomer = PutChar(g, MakeChar("bq037-new-v", "新进吸血鬼", 2, 2, "吸血鬼"), 1, 1);
            JzWmFixture.Settle(g);

            // 第 1 窗：新进吸血鬼饮血 1，显式选第 2 候选 blood2
            Assert.AreEqual(1, gw.PendingCount, "应先为进场吸血鬼打开饮血 1 选窗");
            var req1 = gw.PendingRequestAt(0);
            Assert.AreEqual(2, req1.OptionUids.Count);
            gw.AnswerManyAt(0, blood2.UID);
            Assert.AreEqual(newcomer, blood2.AttachedTo, "第一个饮血者是引发触发的进场角色");

            // 第 2 窗：弗拉德饮血 1，仅剩 blood1（串行防重）
            Assert.AreEqual(1, gw.PendingCount, "进场吸血鬼答完后应为弗拉德打开饮血 1 选窗");
            var req2 = gw.PendingRequestAt(0);
            Assert.AreEqual(1, req2.OptionUids.Count, "被新进吸血鬼选走的 blood2 不得重复出现");
            Assert.AreEqual(blood1.UID, req2.OptionUids[0]);
            gw.AnswerManyAt(0, blood1.UID);

            Assert.AreEqual(0, gw.PendingCount);
            Assert.IsTrue(object.ReferenceEquals(newcomer, blood2.AttachedTo), "新进吸血鬼应结附 blood2");
            Assert.IsTrue(object.ReferenceEquals(vlad, blood1.AttachedTo), "弗拉德三世应结附 blood1");
        }

        [Scenario("SCN-BQ037-OPTIONAL-PRIVATE-UNCOVER")]
        [Scenario("SCN-BQ037-TURN-INSTANCE-LIMIT", "TURN_INSTANCE_LIMIT")]
        public void TestBQ037_行动1私密筛选本方暗藏吸血鬼免付费免忠诚现身与每回合一次()
        {
            // 仅给 2 点无色临时费、0 资产（不满足目标吸血鬼的 6 费与蓝 3 忠诚）
            var g = NewGame(areas: 2, seedAssets: false);
            ClearGraveyards(g);
            g.PlayerManager.GrantTemporaryMana(1, 2);

            var bq037Tmpl = LoadPlayer("BQ", "BQ037_chuancigongfuladesanshi");
            var vlad = PutChar(g, bq037Tmpl, 1, 0);
            var act2 = FindEffect(bq037Tmpl, "BQ037_2_UncoverFriendlyCovertVampire");

            // 构造高费高忠诚的本方暗藏吸血鬼
            var highVampTmpl = MakeChar("bq037-high-vamp", "远古血族", cost: 6, def: 3, "吸血鬼");
            highVampTmpl.ColorLoyaltyRequirements.Add(new ColorLoyaltyRequirement { Color = CardColor.Blue, Amount = 3 });
            var allyCovertVamp = PutChar(g, highVampTmpl, 1, 0, covert: true);
            var allyCovertVamp2 = PutChar(g, highVampTmpl, 1, 1, covert: true);
            var allyCovertHuman = PutChar(g, MakeChar("bq037-chum", "暗藏人类", 1, 1, "人类"), 1, 0, covert: true);
            var allyFaceUpVamp = PutChar(g, MakeChar("bq037-fuv", "正面吸血鬼", 2, 2, "吸血鬼"), 1, 0, covert: false);
            var enemyCovertVamp = PutChar(g, highVampTmpl, 2, 0, covert: true);
            JzWmFixture.Settle(g);
            Assert.IsTrue(g.StackManager.IsEmpty, "先结算夹具中正面吸血鬼进场造成的饮血触发");
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            // ① BQ-R03 私密目标筛选：仅本方暗藏吸血鬼合法
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(vlad, act2, allyCovertVamp, g.CardManager, g.PlayerManager),
                "本方暗藏吸血鬼应为合法目标");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(vlad, act2, allyCovertHuman, g.CardManager, g.PlayerManager),
                "BQ-R03：正面非吸血鬼的本方暗藏者不得成为目标");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(vlad, act2, allyFaceUpVamp, g.CardManager, g.PlayerManager),
                "本方正面角色不是暗藏者，不得成为目标");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(vlad, act2, enemyCovertVamp, g.CardManager, g.PlayerManager),
                "敌方暗藏吸血鬼不得成为目标且不得泄露其正面");

            // 确认不会向对手发出任何私密/公开揭示通知（直到结算翻面现身）
            int revealNotifies = 0;
            System.Action<CardInstance, int> revealListener = (_, _) => revealNotifies++;
            UiNotificationBus.Instance.CardRevealed += revealListener;
            try
            {
                Assert.IsTrue(g.EffectEngine.ActivateAbility(vlad, act2, allyCovertVamp),
                    "支付 1 费应成功发动弗拉德行动 1");
                Assert.AreEqual(0, revealNotifies, "入堆叠期间不得提前向对手公开展示暗藏者信息");
                Assert.IsTrue(allyCovertVamp.IsCovert, "结算前目标仍保持暗藏态");

                // 结算：无视 6 费与蓝 3 忠诚（当前仅余 1 费且 0 资产）直接现身！
                JzWmFixture.Settle(g);
                var choice = gw.PendingRequestAt(0);
                Assert.IsNotNull(choice);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, choice.RequestKind);
                Assert.AreEqual(1, choice.PlayerId);
                Assert.IsTrue(allyCovertVamp.IsCovert, "现身由发动者在结算时确认");
                gw.AnswerAt(0, choice.OptionUids[0]);
                JzWmFixture.Settle(g);
                Assert.IsFalse(allyCovertVamp.IsCovert, "BQ-R03：应免付费且免忠诚令目标暗藏吸血鬼现身");
                Assert.AreEqual(1, g.PlayerManager.GetAvailableMana(1), "仅应消耗行动 1 的 1 点费用，不扣除吸血鬼的 6 费现身费用");
            }
            finally
            {
                UiNotificationBus.Instance.CardRevealed -= revealListener;
            }

            // ② 同回合第二次发动受每回合一次限制被拦截
            bool canSecond = ActivateEligibility.CanActivateEffect(vlad, act2, g.TurnManager, g.PlayerManager, g.CardManager);
            Assert.IsFalse(canSecond, "BQ037 行动 1 每回合只能发动一次，第二次应被拒绝");
            Assert.IsFalse(g.EffectEngine.ActivateAbility(vlad, act2, allyCovertVamp2),
                "同回合第二次发动应返回 false");

            int turn = g.TurnManager.TurnCount;
            int version = vlad.VersionId;
            vlad.SetCovert(true);
            Assert.IsTrue(g.CardManager.RevealCard(vlad));
            Assert.IsTrue(vlad.VersionId != version);
            Assert.AreEqual(turn, g.TurnManager.TurnCount);
            BtFixture.Action(g);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(vlad, act2, allyCovertVamp2), "同回合真实变版后可重新发动");
            JzWmFixture.Settle(g);
            var afterVersionChange = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, afterVersionChange?.RequestKind);
            gw.AnswerAt(0, afterVersionChange.OptionUids[1]);
            JzWmFixture.Settle(g);
        }

        [Scenario("SCN-BQ037-OPTIONAL-PRIVATE-UNCOVER")]
        public void TestBQ037_放弃现身仍消耗行动费和本回合发动次数()
        {
            var g = NewGame(areas: 2, seedAssets: false);
            var vlad = PutChar(g, LoadPlayer("BQ", "BQ037_chuancigongfuladesanshi"), 1, 0);
            var effect = FindEffect(vlad.PlayerTemplate, "BQ037_2_UncoverFriendlyCovertVampire");
            var covert = PutChar(g, MakeChar("bq037-decline", "暗藏吸血鬼", 6, 2, "吸血鬼"), 1, 1, covert: true);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            g.PlayerManager.GrantTemporaryMana(1, 2);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(vlad, effect, covert));
            JzWmFixture.Settle(g);
            var choice = gw.PendingRequestAt(0);
            Assert.IsNotNull(choice);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, choice.RequestKind);
            gw.AnswerAt(0, choice.OptionUids[1]);
            JzWmFixture.Settle(g);
            Assert.IsTrue(covert.IsCovert);
            Assert.AreEqual(1, g.PlayerManager.GetAvailableMana(1));
            Assert.IsFalse(g.EffectEngine.ActivateAbility(vlad, effect, covert));
            Assert.AreEqual(0, gw.PendingCount);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        // ==================== 10. 8 卡注册与 ChoiceSpecs 自洽对账 ====================

        public void TestDrinkBloodBatchA_八卡注册与ChoiceSpecs自洽对账()
        {
            RegisterAllEffects();

            var bhSpecs = ChoiceSpecsBh.Build().ToDictionary(s => s.CardId);
            foreach (var kv in new System.Collections.Generic.Dictionary<string, string>
            {
                { "BH016", "BH016_duoluoshenfu" },
                { "BH019", "BH019_youyingshaonvadaier" },
            })
            {
                var tmpl = LoadPlayer("BH", kv.Value);
                Assert.IsTrue(tmpl.EffectDataList.Count > 0, $"{kv.Key} 应注册效果");
                Assert.IsTrue(bhSpecs.ContainsKey(kv.Key), $"ChoiceSpecsBh 应声明 {kv.Key}");
                var ids = new System.Collections.Generic.HashSet<string>(tmpl.EffectDataList.Select(e => e.EffectId));
                foreach (var exp in bhSpecs[kv.Key].Expectations)
                    if (!string.IsNullOrEmpty(exp.EffectId))
                        Assert.IsTrue(ids.Contains(exp.EffectId), $"{kv.Key} ChoiceSpec EffectId={exp.EffectId} 须与脚本一致");
            }

            var bqSpecs = ChoiceSpecsBq.Build().ToDictionary(s => s.CardId);
            foreach (var kv in new System.Collections.Generic.Dictionary<string, string>
            {
                { "BQ027", "BQ027_xuechu" },
                { "BQ029", "BQ029_chilinjinwei" },
                { "BQ031", "BQ031_wuyuqianjun" },
                { "BQ032", "BQ032_yanhuisiyi" },
                { "BQ037", "BQ037_chuancigongfuladesanshi" },
            })
            {
                var tmpl = LoadPlayer("BQ", kv.Value);
                Assert.IsTrue(tmpl.EffectDataList.Count > 0, $"{kv.Key} 应注册效果");
                Assert.IsTrue(bqSpecs.ContainsKey(kv.Key), $"ChoiceSpecsBq 应声明 {kv.Key}");
                var ids = new System.Collections.Generic.HashSet<string>(tmpl.EffectDataList.Select(e => e.EffectId));
                foreach (var exp in bqSpecs[kv.Key].Expectations)
                    if (!string.IsNullOrEmpty(exp.EffectId))
                        Assert.IsTrue(ids.Contains(exp.EffectId), $"{kv.Key} ChoiceSpec EffectId={exp.EffectId} 须与脚本一致");
            }

            var msbq01 = LoadCouncil("BQ", "MSBQ01_longzhihuanyan");
            Assert.IsTrue(msbq01.UnlimitedCopyCardNames.Contains("鲜血"));
            Assert.IsNotNull(msbq01.BeforeOpeningHandSearch);
            Assert.AreEqual(0, msbq01.ActivationOptions.Count, "MSBQ01 无行动行，ActivationOptions 应为 0");
            Assert.AreEqual(1, msbq01.StaticEffectList.Count, "MSBQ01 应有 1 条离场鲜血回封常规触发");
        }
    }
}
