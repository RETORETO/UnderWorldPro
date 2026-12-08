using System.Collections.Generic;
using System.Linq;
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
    /// 【BQ 首批第二组（B0b）·10 张 A 类卡单元测试】
    /// 覆盖：`BQ078, BQ080, BQ083, BQ091, BQ094, BQ103, BQ104, BQ105, BQ108, BQ110`。
    /// 每张卡均含正例与边界/反例，且全部走真实生产触发/网关/结算路径，禁用 `AnswerOldest()`。
    /// </summary>
    public class BqFirstBatchBTests : TestRunner
    {
        private static void RegisterBatchB()
        {
            Cards.Effects.AllEffects.RegisterAll();
            BQ078_zhuanyeqingliyuan_Effects.Register();
            BQ080_huishouzhuanyuan_Effects.Register();
            BQ083_suomingkulou_Effects.Register();
            BQ091_feiqishourongsuo_Effects.Register();
            BQ094_feigemabianliangshiyanshi_Effects.Register();
            BQ103_xueyuanlang_Effects.Register();
            BQ104_lietouguwen_Effects.Register();
            BQ105_jingsuanshiaiwa_Effects.Register();
            BQ108_shanhuo_Effects.Register();
            BQ110_M16buqiang_Effects.Register();
        }

        private static GameInitializer NewGame(int areas = 3)
        {
            RegisterBatchB();
            var g = new GameInitializer { DebugSeed = 20261206 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            for (int pid = 1; pid <= 2; pid++)
            {
                for (int i = 0; i < 8; i++)
                {
                    var t = JzWmFixture.Probe($"bqb-asset-{pid}-{i}");
                    foreach (CardColor c in System.Enum.GetValues(typeof(CardColor))) t.Colors.Add(c);
                    var inst = g.CardManager.CreateCardInstance(t, pid);
                    g.ZoneManager.MoveToAsset(inst, pid);
                }
            }
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static PlayerCardData LoadBq(string uid)
        {
            RegisterBatchB();
            var t = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/BQ/{uid}.tres");
            Assert.IsNotNull(t, $"应加载 BQ 卡模板：{uid}");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static PlayerCardData LoadPack(string pack, string uid)
        {
            RegisterBatchB();
            var t = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/{pack}/{uid}.tres");
            Assert.IsNotNull(t, $"应加载卡模板：{pack}/{uid}");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static CardInstance PutOnDeckTop(GameInitializer g, int pid, PlayerCardData tmpl)
        {
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static void AssertPublicHandRejectsDeployment(GameInitializer g, CardInstance card, string area)
        {
            Assert.AreEqual(CardZone.Hand, card.CurrentZone);
            Assert.IsTrue(card.HasPublicKeyword, "手牌中的公开词条应生效");
            Assert.IsTrue(g.PlayerManager.HasDeployCovertCharge(1), "前置：仍有秘密派遣次数");
            int manaBefore = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.DeployCovert(1, card.UID, area), "正式派遣入口应拒绝公开牌");
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "拒绝后留在手牌");
            Assert.AreEqual(manaBefore, g.PlayerManager.GetAvailableMana(1), "拒绝不扣费");
            Assert.IsTrue(g.PlayerManager.HasDeployCovertCharge(1), "拒绝不消耗派遣次数");
        }

        private static PlayerCardData MakeAttachmentProbe(string uid, string subCardName = "", params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = uid,
                SubCardName = subCardName,
                Cost = 3,
                Defense = -1,
                CategoryFlag = CardCategory.Attachment,
                _effectsInjected = true,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            return t;
        }

        private static PlayerCardData MakeCharacterProbe(string uid, int cost = 2, string subCardName = "", params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = uid,
                SubCardName = subCardName,
                Cost = cost,
                Defense = 3,
                CategoryFlag = CardCategory.Character,
                _effectsInjected = true,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        // ==================== 1. BQ078 专业清理员 ====================

        [Scenario("SCN-BQ078-EXPOSED-PUBLIC-AND-PLAYER-MILL-FOUR")]
        public void TestBQ078_暴露公开门控与进场目标玩家磨四()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendPlayer = true });

            // 准备 P1 与 P2 牌库各 5 张牌
            for (int i = 0; i < 5; i++)
            {
                PutOnDeckTop(g, 1, MakeCharacterProbe($"bq078-p1-d{i}"));
                PutOnDeckTop(g, 2, MakeCharacterProbe($"bq078-p2-d{i}"));
            }
            int p1GraveBefore = g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count;
            int p2GraveBefore = g.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count;

            // 手牌期无【暴露】⇒ 不具有「公开」；加上【暴露】⇒ 具有「公开」；撤掉即失去
            var template = LoadBq("BQ078_zhuanyeqingliyuan");
            var bq078 = g.CardManager.CreateCardInstance(template, 1);
            g.ZoneManager.MoveToHand(bq078, 1);
            Assert.IsFalse(bq078.HasActiveKeyword("公开"), "无【暴露】标志时 BQ078 不得具有「公开」");

            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsTrue(bq078.HasActiveKeyword("公开"), "有【暴露】标志时 BQ078 应获得「公开」");
            string area = JzWmFixture.Area(g, 0);
            AssertPublicHandRejectsDeployment(g, bq078, area);

            CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsFalse(bq078.HasActiveKeyword("公开"), "移除【暴露】标志后 BQ078 应失去「公开」");
            Assert.IsTrue(g.TurnManager.DeployCovert(1, bq078.UID, area), "撤销公开后，同一张手牌可以秘密派遣");
            Assert.AreEqual(CardZone.AreaZone, bq078.CurrentZone);
            Assert.AreEqual(area, bq078.ZoneDetailId);
            Assert.IsTrue(bq078.IsCovert);
            Assert.AreEqual(0, gw.PendingCount, "秘密派遣不发动印刷进场触发");

            // 进场触发：选择目标玩家 P2 磨 4
            JzWmFixture.Field(g, template, 1, 0);
            Assert.AreEqual(1, gw.PendingCount, "BQ078 进场应打开 SelectPlayer 选择窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, req.RequestKind);
            gw.AnswerPlayerAt(0, 2);
            JzWmFixture.Settle(g);

            Assert.AreEqual(p2GraveBefore + 4, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count,
                "目标玩家 P2 应磨牌库顶 4 张进入其墓地");
            Assert.AreEqual(p1GraveBefore, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                "未指定的 P1 牌库不应被磨");
        }

        [Scenario("SCN-BQ078-ACTUAL-DEATH-RETURN-OWN-UNNAMED-CORPSE")]
        public void TestBQ078_死亡触发取回本方墓地无名尸体_他人死亡或无同名不生效()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var bq078 = JzWmFixture.Field(g, LoadBq("BQ078_zhuanyeqingliyuan"), 1, 0);
            JzWmFixture.Settle(g); // 消化进场触发

            var otherAlly = JzWmFixture.Field(g, MakeCharacterProbe("bq078-other-ally"), 1, 0);
            var corpse = g.CardManager.CreateCardInstance(LoadPack("XQ", "XQ046_wumingshiti"), 1);
            var nonCorpse = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq078-not-corpse"), 1);
            g.ZoneManager.MoveToGraveyard(nonCorpse, 1);
            g.ZoneManager.MoveToGraveyard(corpse, 1);

            // 反例：其他本方角色死亡不得触发 BQ078 死亡触发
            Assert.IsTrue(g.CardManager.ResolveDeath(otherAlly, CardManager.DeathCause.Destroy));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, corpse.CurrentZone, "其他角色死亡不得触发 BQ078 取回无名尸体");

            // 正例：BQ078 自身死亡 → 仅「无名尸体」成为候选，回手成功
            Assert.IsTrue(g.CardManager.ResolveDeath(bq078, CardManager.DeathCause.Destroy));
            JzWmFixture.Settle(g);
            if (gw.PendingCount > 0)
            {
                var req = gw.PendingRequestAt(0);
                Assert.IsTrue(req.OptionUids.Contains(corpse.UID), "候选应包含无名尸体");
                Assert.IsFalse(req.OptionUids.Contains(nonCorpse.UID), "候选不得包含非无名尸体");
                gw.AnswerOnlyCandidate();
                JzWmFixture.Settle(g);
            }
            Assert.AreEqual(CardZone.Hand, corpse.CurrentZone, "BQ078 死亡后应将墓地中的无名尸体置于手中");
            Assert.AreEqual(CardZone.Graveyard, nonCorpse.CurrentZone, "非无名尸体应留在墓地");

            // 边界：墓地无「无名尸体」时第二张 BQ078 死亡不捞杂牌
            var bq078b = JzWmFixture.Field(g, LoadBq("BQ078_zhuanyeqingliyuan"), 1, 0);
            JzWmFixture.Settle(g);
            Assert.IsTrue(g.CardManager.ResolveDeath(bq078b, CardManager.DeathCause.Destroy));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, nonCorpse.CurrentZone, "无无名尸体时不得捞回其他墓地牌");
        }

        // ==================== 2. BQ080 回收专员 ====================

        [Scenario("SCN-BQ080-WITHDRAW-TO-OWNER-HAND-ON-REAL-AREA-WIN")]
        public void TestBQ080_公开撤回与进场墓地角色回手()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var tmpl = LoadBq("BQ080_huishouzhuanyuan");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("公开"), "BQ080 应有无条件公开");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("撤回"), "BQ080 应有无条件撤回");

            var graveAtt = g.CardManager.CreateCardInstance(MakeAttachmentProbe("bq080-grave-att"), 1);
            var graveChar1 = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq080-grave-c1"), 1);
            var graveChar2 = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq080-grave-c2"), 1);
            g.ZoneManager.MoveToGraveyard(graveAtt, 1);
            g.ZoneManager.MoveToGraveyard(graveChar1, 1);
            g.ZoneManager.MoveToGraveyard(graveChar2, 1);

            string area = JzWmFixture.Area(g, 0);
            var bq080 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bq080, 1);
            AssertPublicHandRejectsDeployment(g, bq080, area);
            g.ZoneManager.MoveToArea(bq080, area, 1);
            Assert.AreEqual(1, gw.PendingCount, "BQ080 进场应询问墓地目标角色牌");
            var req = gw.PendingRequestAt(0);
            Assert.IsTrue(req.OptionUids.Contains(graveChar1.UID), "候选应包含墓地角色 1");
            Assert.IsTrue(req.OptionUids.Contains(graveChar2.UID), "候选应包含墓地角色 2");
            Assert.IsFalse(req.OptionUids.Contains(graveAtt.UID), "候选不得包含墓地附属牌");

            // 显式选第二张候选（非首候选验证）
            gw.AnswerAt(0, graveChar2.UID);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Hand, graveChar2.CurrentZone, "被选中的墓地角色 2 应回到手牌");
            Assert.AreEqual(CardZone.Graveyard, graveChar1.CurrentZone, "未选中的角色 1 应留在墓地");
            Assert.AreEqual(CardZone.Graveyard, graveAtt.CurrentZone, "墓地附属牌应留在墓地");
            Assert.IsTrue(bq080.HasActiveKeyword("撤回"), "BQ080 在场时应具有撤回");
            var ordinary = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC125_wuzhiluren"));
            g.AreaManager.RequestAreaWin(area, 2);
            g.AreaManager.TryStartAreaWin(g.StackManager);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, bq080.CurrentZone, "被敌方赢取时撤回仍回到其拥有者手中");
            Assert.IsTrue(g.TurnManager.GetHandOf(1).Contains(bq080));
            Assert.AreEqual(CardZone.Deck, ordinary.CurrentZone, "普通角色照常归位");
            Assert.AreEqual(ordinary, g.TurnManager.GetDeckOf(1).Last());
        }

        [Scenario("SCN-BQ080-FRIENDLY-ENTERING-SCARAB-ATTACHMENT-LATENTS-SELF")]
        public void TestBQ080_本方圣甲虫产业附属进场潜伏自身_敌方或非圣甲虫不触发()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var bq080 = JzWmFixture.Field(g, LoadBq("BQ080_huishouzhuanyuan"), 1, 0);
            JzWmFixture.Settle(g);
            Assert.IsFalse(bq080.IsCovert, "前置：BQ080 正面在场");

            // 反例 1：本方非圣甲虫产业附属进场 ⇒ 不潜伏
            var nonScarab = g.CardManager.CreateCardInstance(MakeAttachmentProbe("bq080-other-att", subCardName: "其他产业"), 1);
            g.ZoneManager.AttachAndRegister(nonScarab, null, JzWmFixture.Area(g, 0));
            JzWmFixture.Settle(g);
            Assert.IsFalse(bq080.IsCovert, "非圣甲虫产业附属进场不得触发 BQ080 潜伏");

            // 反例 2：敌方副名为圣甲虫产业的附属进场 ⇒ 不潜伏
            var enemyScarab = g.CardManager.CreateCardInstance(LoadBq("BQ091_feiqishourongsuo"), 2);
            g.ZoneManager.AttachAndRegister(enemyScarab, null, JzWmFixture.Area(g, 0));
            JzWmFixture.Settle(g);
            Assert.IsFalse(bq080.IsCovert, "敌方圣甲虫产业附属进场不得触发 BQ080 潜伏");

            // 正例：本方副名为圣甲虫产业的附属进场 ⇒ 令 BQ080 潜伏
            var friendlyScarab = g.CardManager.CreateCardInstance(LoadBq("BQ091_feiqishourongsuo"), 1);
            g.ZoneManager.AttachAndRegister(friendlyScarab, null, JzWmFixture.Area(g, 0));
            JzWmFixture.Settle(g);
            Assert.IsTrue(bq080.IsCovert, "本方圣甲虫产业附属进场后 BQ080 应潜伏（翻面为暗藏者）");
        }

        // ==================== 3. BQ083 索命骷髅 ====================

        [Scenario("SCN-BQ083-LOCAL-FACEUP-DESTROY-ELIGIBILITY")]
        public void TestBQ083_进场触发可指定自身并限定本地区正面角色()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var tmpl = LoadBq("BQ083_suomingkulou");
            var eff = tmpl.EffectDataList.First(e => e.EffectId == "BQ083_1_EnterDestroyLocalCharacter");
            Assert.IsTrue(eff.Target.CanTargetSelf, "十问§4.4：未写『其他』，BQ083 必须显式 CanTargetSelf = true");
            Assert.IsTrue(eff.Target.IsLocalZone, "卡文『本地区』必须 IsLocalZone = true");

            var localAlly = JzWmFixture.Field(g, MakeCharacterProbe("bq083-local-ally"), 1, 0);
            var localEnemy = JzWmFixture.Field(g, MakeCharacterProbe("bq083-local-enemy"), 2, 0);
            var localCovert = JzWmFixture.Field(g, MakeCharacterProbe("bq083-local-covert"), 2, 0);
            localCovert.SetCovert(true);
            var farEnemy = JzWmFixture.Field(g, MakeCharacterProbe("bq083-far-enemy"), 2, 1);

            var bq083 = JzWmFixture.Field(g, tmpl, 1, 0);
            Assert.AreEqual(1, gw.PendingCount, "BQ083 进场应打开目标选择窗");
            var req = gw.PendingRequestAt(0);
            Assert.IsTrue(req.OptionUids.Contains(bq083.UID), "合法目标必须包含 BQ083 自身");
            Assert.IsTrue(req.OptionUids.Contains(localAlly.UID), "合法目标必须包含本地区友方角色");
            Assert.IsTrue(req.OptionUids.Contains(localEnemy.UID), "合法目标必须包含本地区敌方角色");
            Assert.IsFalse(req.OptionUids.Contains(localCovert.UID), "暗藏者不得成为角色目标");
            Assert.IsFalse(req.OptionUids.Contains(farEnemy.UID), "外地区角色不得成为本地区目标");

            // 选择自身 ⇒ 消灭自身
            gw.AnswerAt(0, bq083.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, bq083.CurrentZone, "指定自身为目标时 BQ083 应被消灭");
            Assert.AreEqual(CardZone.AreaZone, localEnemy.CurrentZone, "未选中的敌方角色应存活");
        }

        [Scenario("SCN-BQ083-LOCAL-ENEMY-CHARACTER-DESTROY")]
        public void TestBQ083_进场消灭本地区敌方角色()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var enemy = JzWmFixture.Field(g, MakeCharacterProbe("bq083-victim"), 2, 0);
            var bq083 = JzWmFixture.Field(g, LoadBq("BQ083_suomingkulou"), 1, 0);
            Assert.AreEqual(1, gw.PendingCount);
            gw.AnswerAt(0, enemy.UID);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone, "选中的本地区敌方角色应被消灭");
            Assert.AreEqual(CardZone.AreaZone, bq083.CurrentZone, "BQ083 自身应留在场上");
        }

        // ==================== 5. BQ091 废弃收容所 ====================

        [Scenario("SCN-BQ091-REAL-PREPARE-MILL-ONE")]
        public void TestBQ091_结附地区与准备阶段触发磨一()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var tmpl = LoadBq("BQ091_feiqishourongsuo");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "BQ091 应有结附地区目标规则");
            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules[0].Kind, "BQ091 应结附于目标地区");

            var bq091 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(bq091, null, JzWmFixture.Area(g, 0));

            var secondCard = PutOnDeckTop(g, 1, MakeCharacterProbe("bq091-d1"));
            var topCard = PutOnDeckTop(g, 1, MakeCharacterProbe("bq091-d2"));
            int graveBefore = g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count;

            g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            JzWmFixture.Settle(g);

            Assert.AreEqual(graveBefore + 1, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                "准备阶段触发应将本方牌库顶 1 张牌置于墓地");
            Assert.AreEqual(CardZone.Graveyard, topCard.CurrentZone, "实际磨入墓地的是原牌库顶");
            Assert.AreEqual(CardZone.Deck, secondCard.CurrentZone, "第二张牌仍须留在牌库");
        }

        [Scenario("SCN-BQ091-LIVE-GRAVEYARD-SEVEN-GRANTS-EYE")]
        public void TestBQ091_墓地七张阈值切换黑眼双通道()
        {
            var g = NewGame();
            var bq091 = g.CardManager.CreateCardInstance(LoadBq("BQ091_feiqishourongsuo"), 1);
            g.ZoneManager.AttachAndRegister(bq091, null, JzWmFixture.Area(g, 0));

            var graveCards = new List<CardInstance>();
            for (int i = 0; i < 6; i++)
            {
                var c = g.CardManager.CreateCardInstance(MakeCharacterProbe($"bq091-g{i}"), 1);
                g.ZoneManager.MoveToGraveyard(c, 1);
                graveCards.Add(c);
            }
            Assert.AreEqual(0, IconCountRule.CountOnCard(bq091, "黑眼"), "墓地 6 张时不得获得［黑眼］图标");
            Assert.AreEqual(0, bq091.CurrentInvestigation, "墓地 6 张时调查属性应为 0");

            // 第 7 张入墓 ⇒ 立即获得［黑眼］（图标 + 调查双通道）
            var seventh = g.CardManager.CreateCardInstance(MakeAttachmentProbe("bq091-g7"), 1);
            g.ZoneManager.MoveToGraveyard(seventh, 1);
            Assert.AreEqual(1, IconCountRule.CountOnCard(bq091, "黑眼"), "墓地达 7 张（含非角色）时应获得［黑眼］图标");
            Assert.AreEqual(1, bq091.CurrentInvestigation, "墓地达 7 张时调查属性应 +1");

            // 跌回 6 张 ⇒ 立即失去［黑眼］
            g.ZoneManager.MoveToHand(seventh, 1);
            Assert.AreEqual(0, IconCountRule.CountOnCard(bq091, "黑眼"), "墓地跌回 6 张后应立即失去［黑眼］图标");
            Assert.AreEqual(0, bq091.CurrentInvestigation, "墓地跌回 6 张后调查属性应归 0");
        }

        // ==================== 6. BQ094 费格马变量实验室 ====================

        [Scenario("SCN-BQ094-AUTHORITATIVE-NONASSET-AND-PURE-AREA-ATTACHMENT")]
        public void TestBQ094_非资产与白眼不双算()
        {
            var g = NewGame();
            var tmpl = LoadBq("BQ094_feigemabianliangshiyanshi");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("非资产"), "BQ094 应具有非资产");
            Assert.AreEqual(1, tmpl.FirstStrikeInvestigation, ".tres 已有印刷白眼 FirstStrikeInvestigation = 1");

            var bq094 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bq094, 1);
            string area = JzWmFixture.Area(g, 1);
            var router = new Script.Net.Godot.GodotIntentRouter(g.PlayerActionService, g.CardManager);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.PlayerManager.HasEstablishAssetCharge(1));
            Assert.IsFalse(router.EstablishAsset(1, bq094.UID, out _));
            Assert.IsTrue(g.PlayerManager.HasEstablishAssetCharge(1));
            Assert.IsFalse(router.PlayCard(1, bq094.UID, null, null, out _));
            Assert.IsFalse(router.PlayCard(1, bq094.UID, "expired-area", null, out _));
            var character = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 1, 1);
            Assert.IsFalse(router.PlayCard(1, bq094.UID, null, character.UID, out _));
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Hand, bq094.CurrentZone);
            Assert.IsTrue(router.PlayCard(1, bq094.UID, area, null, out string reason), reason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, bq094.CurrentZone);
            Assert.AreEqual(area, bq094.ZoneDetailId);
            Assert.IsNull(bq094.AttachedTo);

            Assert.AreEqual(1, bq094.FirstStrikeInvestigationTotal, "印刷［白眼］不得被持续效果重复授予成 2");
            Assert.AreEqual(1, IconCountRule.CountOnCard(bq094, "白眼"), "［白眼］图标计数应恰为 1");
        }

        [Scenario("SCN-BQ094-ONLY-LOCAL-FRIENDLY-CHARACTER-DEATH-PLACES-POWER")]
        public void TestBQ094_强制触发本地区本方角色死亡放势力标志_敌方或外地区不触发()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            string area0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadBq("BQ094_feigemabianliangshiyanshi");
            var eff = tmpl.EffectDataList.First(e => e.EffectId == "BQ094_2_ForcedPlaceTokenOnLocalAllyDied");
            Assert.IsTrue(eff.Forced, "BQ094 触发必须为强制触发（Forced = true）");

            var bq094 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(bq094, null, area0);

            // 反例 1：本地区敌方角色死亡 ⇒ 不放势力标志
            var localEnemy = JzWmFixture.Field(g, MakeCharacterProbe("bq094-local-enemy"), 2, 0);
            Assert.IsTrue(g.CardManager.ResolveDeath(localEnemy, CardManager.DeathCause.Destroy));
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(area0, 1), "本地区敌方角色死亡不得放标志");

            // 反例 2：外地区本方角色死亡 ⇒ 不放势力标志
            var farAlly = JzWmFixture.Field(g, MakeCharacterProbe("bq094-far-ally"), 1, 1);
            Assert.IsTrue(g.CardManager.ResolveDeath(farAlly, CardManager.DeathCause.Destroy));
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(area0, 1), "外地区本方角色死亡不得放标志");

            // 正例：本地区本方角色死亡 ⇒ 强制在受结附地区放置 1 个本方势力标志
            var localAlly = JzWmFixture.Field(g, MakeCharacterProbe("bq094-local-ally"), 1, 0);
            Assert.IsTrue(g.CardManager.ResolveDeath(localAlly, CardManager.DeathCause.Destroy));
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(area0, 1), "本地区本方角色死亡应在受结附地区放 1 势力标志");
        }

        // ==================== 7. BQ103 雪原狼 ====================

        [Scenario("SCN-BQ103-REAL-ASSET-AND-EQUIPMENT-GATES-SECRET-MANEUVER")]
        public void TestBQ103_非资产与不能被装备结附与隐秘机动切换不双触()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var tmpl = LoadBq("BQ103_xueyuanlang");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("非资产"), "BQ103 应具有非资产");
            Assert.AreEqual(0, tmpl.EffectDataList.Count(e => e != null && e.Timing == EffectTiming.ManeuverTrigger),
                "BQ103 不得显式写 ManeuverTrigger（应由持续 Keyword=\"机动\" 经 RuntimeTriggerTemplates 合成以防绕开前提或双触）");

            string area0 = JzWmFixture.Area(g, 0);
            string area1 = JzWmFixture.Area(g, 1);
            var bq103 = BtFixture.Hand(g, tmpl.UID);
            Assert.IsTrue(g.PlayerManager.HasEstablishAssetCharge(1));
            Assert.IsFalse(g.TurnManager.EstablishAsset(1, bq103.UID));
            Assert.AreEqual(CardZone.Hand, bq103.CurrentZone);
            Assert.IsTrue(g.PlayerManager.HasEstablishAssetCharge(1));
            Assert.IsTrue(g.TurnManager.PlayCard(1, bq103.UID, targetUid: area0), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.IsTrue(bq103.HasStaticFlag(StaticKind.CannotBeAttached), "BQ103 在场时应具有 CannotBeAttached 静止标记");
            var equipment = BtFixture.Hand(g, "JC019_mierdundezhenmoqiang");
            Assert.IsFalse(g.TurnManager.PlayCard(1, equipment.UID, targetCardUid: bq103.UID));
            Assert.AreEqual(TurnManager.PlayDenyStage.Target, g.TurnManager.LastPlayDenyStage);
            Assert.AreEqual(CardZone.Hand, equipment.CurrentZone);
            var status = BtFixture.Hand(g, "BH013_xingyedejueyi");
            Assert.IsTrue(g.TurnManager.PlayCard(1, status.UID, targetCardUid: bq103.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(bq103, status.AttachedTo);

            // 无【隐秘】⇒ 无机动，对抗前不产生机动触发
            Assert.IsFalse(bq103.HasActiveKeyword("机动"), "无【隐秘】标志时不应具有机动");
            JzWmFixture.Invoke(g, "DoPreCombat");
            Assert.AreEqual(0, gw.PendingCount, "无【隐秘】标志时 DoPreCombat 不得弹出机动选择窗");
            Assert.IsTrue(g.StackManager.IsEmpty, "无【隐秘】标志时不得入栈机动效果");

            // 加【隐秘】⇒ 获得机动，DoPreCombat 仅合成 1 次机动并可移动到 area1
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(bq103.HasActiveKeyword("机动"), "有【隐秘】标志时应获得机动");
            JzWmFixture.Invoke(g, "DoPreCombat");
            Assert.AreEqual(1, gw.PendingCount, "有【隐秘】标志时 DoPreCombat 应仅弹出 1 个机动地区选择窗（不双触）");
            gw.AnswerAt(0, area1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(area1, bq103.ZoneDetailId, "机动结算后 BQ103 应移动至所选地区 area1");

            // 撤掉【隐秘】⇒ 立即失去机动
            CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsFalse(bq103.HasActiveKeyword("机动"), "移除【隐秘】标志后应立即失去机动");
        }

        [Scenario("SCN-BQ103-PAID-REVEAL-NAMED-SEARCH-PUBLIC-SHOW-THEN-SHUFFLE")]
        public void TestBQ103_现身触发精确检索雪原狼入手()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var tmpl = LoadBq("BQ103_xueyuanlang");
            var wolfInDeck = PutOnDeckTop(g, 1, tmpl);
            var otherInDeck = PutOnDeckTop(g, 1, MakeCharacterProbe("bq103-not-wolf", 1, "", "狼"));

            var fieldWolf = BtFixture.Hand(g, tmpl.UID);
            Assert.IsTrue(g.TurnManager.DeployCovert(1, fieldWolf.UID, JzWmFixture.Area(g)));
            JzWmFixture.Settle(g);

            bool shownBeforeHand = false;
            g.ZoneManager.OnCardMoved += (card, zone, _, _) =>
            {
                if (card == wolfInDeck && zone == CardZone.Hand)
                    shownBeforeHand = g.BuildSnapshotFor(2).RevealLog.Any(reveal => reveal.Card?.Uid == wolfInDeck.UID);
            };
            int shuffles = 0;
            g.DeckManager.Initialize(g.CardManager, new ShuffleObserver(() =>
            {
                shuffles++;
                Assert.AreEqual(CardZone.Hand, wolfInDeck.CurrentZone, "牌应先置入手中，然后洗剩余牌库");
                Assert.IsFalse(g.TurnManager.GetDeckOf(1).Contains(wolfInDeck));
            }));
            BtFixture.Action(g);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.TurnManager.RevealCovert(1, fieldWolf.UID), "暗藏雪原狼应能通过权威入口付费现身");
            Assert.AreEqual(mana - tmpl.Cost, g.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(g);
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req?.RequestKind);
            Assert.IsTrue(req.OptionUids.Contains(wolfInDeck.UID), "牌库中的雪原狼应在候选内");
            Assert.IsFalse(req.OptionUids.Contains(otherInDeck.UID), "非雪原狼牌不得混入候选");
            gw.AnswerOnlyCandidate();
            JzWmFixture.Settle(g);

            Assert.IsTrue(shownBeforeHand);
            Assert.AreEqual(1, shuffles);
            Assert.AreEqual(CardZone.Hand, wolfInDeck.CurrentZone, "检索到的雪原狼应置入手牌");
            Assert.AreEqual(CardZone.Deck, otherInDeck.CurrentZone, "非同名牌应留在牌库");
        }

        private sealed class ShuffleObserver(System.Action onShuffle) : Script.Game.IRandomSource
        {
            private readonly Script.Game.IRandomSource _rng = new Script.Game.SeededRandomSource(103);
            public int Next(int maxExclusive) => _rng.Next(maxExclusive);
            public int Next(int minInclusive, int maxExclusive) => _rng.Next(minInclusive, maxExclusive);
            public void Shuffle<T>(IList<T> cards)
            {
                onShuffle();
                _rng.Shuffle(cards);
            }
        }

        // ==================== 8. BQ104 猎头顾问 ====================

        [Scenario("SCN-BQ104-PRINTED-EMPLOYEE-SEARCH-REVEAL-LOCAL-COVERT-AND-SHUFFLE")]
        public void TestBQ104_公开与进场检索三费以下雇员角色暗藏进场()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var tmpl = LoadBq("BQ104_lietouguwen");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("公开"), "BQ104 应有无条件公开");

            // 构造牌库：2 个合法候选（2 费/3 费雇员角色）+ 3 个不合法干扰项（4 费雇员、2 费非雇员、2 费雇员附属）
            var emp2 = PutOnDeckTop(g, 1, LoadBq("BQ078_zhuanyeqingliyuan"));
            var emp3 = PutOnDeckTop(g, 1, LoadBq("BQ080_huishouzhuanyuan"));
            var emp4 = PutOnDeckTop(g, 1, MakeCharacterProbe("bq104-emp4", cost: 4, subs: new[] { "雇员" }));
            var nonEmp = PutOnDeckTop(g, 1, MakeCharacterProbe("bq104-nonemp", cost: 2, subs: new[] { "人类" }));
            var empAttTmpl = MakeAttachmentProbe("bq104-emp-att", "", "雇员");
            empAttTmpl.Cost = 2;
            var empAtt = PutOnDeckTop(g, 1, empAttTmpl);

            string area0 = JzWmFixture.Area(g, 0);
            var bq104 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bq104, 1);
            AssertPublicHandRejectsDeployment(g, bq104, area0);
            var router = new Script.Net.Godot.GodotIntentRouter(g.PlayerActionService, g.CardManager);
            Assert.IsTrue(router.PlayCard(1, bq104.UID, area0, null, out string reason), reason);
            JzWmFixture.Settle(g);

            Assert.AreEqual(1, gw.PendingCount, "进场检索应打开选牌窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(2, req.OptionUids.Count, "仅印刷费用 <= 3 的雇员角色牌合法");
            Assert.IsTrue(req.OptionUids.Contains(emp2.UID), "2 费雇员角色应合法");
            Assert.IsTrue(req.OptionUids.Contains(emp3.UID), "3 费雇员角色（边界）应合法");
            Assert.IsFalse(req.OptionUids.Contains(emp4.UID), "4 费雇员角色超费不得入选");
            Assert.IsFalse(req.OptionUids.Contains(nonEmp.UID), "非雇员角色不得入选");
            Assert.IsFalse(req.OptionUids.Contains(empAtt.UID), "雇员附属牌不是角色不得入选");

            // 显式选边界 3 费候选 emp3
            var before = g.TurnManager.GetDeckOf(1).Where(card => card != emp3).Select(card => card.UID).ToArray();
            gw.AnswerAt(0, emp3.UID);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AreaZone, emp3.CurrentZone, "检索到的雇员角色应进入争夺区");
            Assert.AreEqual(area0, emp3.ZoneDetailId, "应置于 BQ104 所在本地区");
            Assert.IsTrue(emp3.IsCovert, "必须以暗藏者状态置于本地区");
            Assert.IsTrue(g.BuildSnapshotFor(2).RevealLog.Any(reveal => reveal.Card?.Uid == emp3.UID));
            Assert.IsFalse(before.SequenceEqual(g.TurnManager.GetDeckOf(1).Select(card => card.UID)));
        }

        // ==================== 9. BQ105 精算师爱娃 ====================

        [Scenario("SCN-BQ105-NONASSET-PUBLIC-AND-UNIQUE-APPLICABLE-DISCOUNT")]
        public void TestBQ105_非资产公开与设施或圣甲虫产业附属持续减费不双减()
        {
            var g = NewGame();
            var tmpl = LoadBq("BQ105_jingsuanshiaiwa");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("非资产"), "BQ105 应有非资产");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("公开"), "BQ105 应有公开");

            var costEff = tmpl.EffectDataList.First(e => e.EffectId == "BQ105_3_ReduceFacilityOrScarabAttachmentCost");
            Assert.IsFalse(costEff.ContinuousCostMod.PerTurn, "卡文无『每回合第一张』，PerTurn 必须为 false");

            var bq105 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bq105, 1);
            Assert.IsTrue(g.PlayerManager.HasEstablishAssetCharge(1));
            Assert.IsFalse(g.TurnManager.EstablishAsset(1, bq105.UID), "非资产应在真实建立资产入口被拒绝");
            Assert.AreEqual(CardZone.Hand, bq105.CurrentZone);
            var area = JzWmFixture.Area(g, 0);
            AssertPublicHandRejectsDeployment(g, bq105, area);
            g.ZoneManager.MoveToArea(bq105, area, 1);

            // 候选矩阵
            var pureFacilityAtt = g.CardManager.CreateCardInstance(MakeAttachmentProbe("bq105-fac-only", "", "设施"), 1);
            var pureScarabAtt = g.CardManager.CreateCardInstance(MakeAttachmentProbe("bq105-scarab-only", "圣甲虫产业", "研究"), 1);
            var bothAtt = g.CardManager.CreateCardInstance(LoadBq("BQ091_feiqishourongsuo"), 1); // 既是设施附属又副名圣甲虫产业
            var weaponAtt = g.CardManager.CreateCardInstance(LoadBq("BQ110_M16buqiang"), 1);
            var scarabChar = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq105-scarab-char", 2, "圣甲虫产业", "设施"), 1);

            Assert.AreEqual(1, g.EffectEngine.GetCostModification(1, pureFacilityAtt, pureFacilityAtt.PlayerTemplate.CardName, "", "打出"),
                "纯设施附属打出应减 1 费");
            Assert.AreEqual(1, g.EffectEngine.GetCostModification(1, pureScarabAtt, pureScarabAtt.PlayerTemplate.CardName, "", "打出"),
                "纯副名圣甲虫产业附属打出应减 1 费");
            Assert.AreEqual(1, g.EffectEngine.GetCostModification(1, bothAtt, bothAtt.PlayerTemplate.CardName, "", "打出"),
                "同时满足设施与圣甲虫产业的附属应只减 1 费（不得叠加成 2）");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, weaponAtt, weaponAtt.PlayerTemplate.CardName, "", "打出"),
                "非设施且非圣甲虫产业的附属不得减费");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, scarabChar, scarabChar.PlayerTemplate.CardName, "", "打出"),
                "角色牌（非附属）即使带副名/设施子类别也不得减费");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, bothAtt, bothAtt.PlayerTemplate.CardName, "", "现身"),
                "减费仅作用于『打出』通道，不得串到『现身』");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(2, bothAtt, bothAtt.PlayerTemplate.CardName, "", "打出"),
                "不得惠及对手");

            g.ZoneManager.MoveToHand(bothAtt, 1);
            int manaBefore = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, bothAtt.UID, area), "真实打出兼具两项条件的废弃收容所");
            Assert.AreEqual(manaBefore - (bothAtt.PlayerTemplate.Cost - 1), g.PlayerManager.GetAvailableMana(1),
                "真实费用只减少 1");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, bothAtt.CurrentZone);

            // BQ105 离场 ⇒ 减费撤销
            g.ZoneManager.MoveToGraveyard(bq105, 1);
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, bothAtt, bothAtt.PlayerTemplate.CardName, "", "打出"),
                "BQ105 离场后持续减费应立即撤销");
        }

        // ==================== 10. BQ108 山火 ====================

        [Scenario("SCN-BQ108-EACH-SEAT-SACRIFICES-OWN-ATTACHMENT")]
        public void TestBQ108_快速事务双方各牺牲一附属并遏制一()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var tmpl = LoadBq("BQ108_shanhuo");
            Assert.IsTrue(tmpl.CanPlayAsResponse(), "BQ108 为快速行动事务，应允许响应打出（PlayTiming.Response）");

            string area0 = JzWmFixture.Area(g, 0);
            var p1a1 = g.CardManager.CreateCardInstance(MakeAttachmentProbe("bq108-p1a1"), 1);
            var p1a2 = g.CardManager.CreateCardInstance(MakeAttachmentProbe("bq108-p1a2"), 1);
            var p2a1 = g.CardManager.CreateCardInstance(MakeAttachmentProbe("bq108-p2a1"), 2);
            var p2a2 = g.CardManager.CreateCardInstance(MakeAttachmentProbe("bq108-p2a2"), 2);
            g.ZoneManager.AttachAndRegister(p1a1, null, area0);
            g.ZoneManager.AttachAndRegister(p1a2, null, area0);
            g.ZoneManager.AttachAndRegister(p2a1, null, area0);
            g.ZoneManager.AttachAndRegister(p2a2, null, area0);
            g.AreaManager.AddPowerMark(area0, 2, 2);

            var sorcery = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(sorcery, 1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, sorcery.UID), "真实打出山火并结算");
            JzWmFixture.Invoke(g, "ResolveStackTop");

            // 按先手依次询问 P1、P2 牺牲附属，然后询问 P2 遏制 1
            int safety = 0;
            while (gw.PendingCount > 0 && safety++ < 10)
            {
                var req = gw.PendingRequestAt(0);
                if (req.RequestKind == ChoiceRequest.Kind.CurbMarks)
                {
                    gw.AnswerAllocationAt(0, (area0, 1));
                }
                else if (req.OptionUids.Contains(p1a2.UID))
                {
                    gw.AnswerAt(0, p1a2.UID);
                }
                else if (req.OptionUids.Contains(p2a2.UID))
                {
                    gw.AnswerAt(0, p2a2.UID);
                }
                else
                {
                    gw.AnswerLast();
                }
            }
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Graveyard, p1a2.CurrentZone, "P1 选择牺牲的附属应进墓地");
            Assert.AreEqual(CardZone.AttachedZone, p1a1.CurrentZone, "P1 未选中的附属应留场");
            Assert.AreEqual(CardZone.Graveyard, p2a2.CurrentZone, "P2 选择牺牲的附属应进墓地");
            Assert.AreEqual(CardZone.AttachedZone, p2a1.CurrentZone, "P2 未选中的附属应留场");
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(area0, 2), "遏制 1 应移除对手 1 枚势力标志（2→1）");
        }

        [Scenario("SCN-BQ108-NO-ATTACHMENT-STILL-CURBS")]
        public void TestBQ108_无附属可牺牲时遏制一仍独立结算()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            string area0 = JzWmFixture.Area(g, 0);
            g.AreaManager.AddPowerMark(area0, 2, 1);

            var tmpl = LoadBq("BQ108_shanhuo");
            var sorcery = g.CardManager.CreateCardInstance(tmpl, 1);
            var eff = tmpl.EffectDataList.First(e => e.EffectId == "BQ108_1_EachSacrificeAttachmentAndCurb1");
            Assert.IsFalse(eff.Actions[1].ThenDependent, "遏制 1 为独立句，不得标 ThenDependent");

            g.ZoneManager.MoveToHand(sorcery, 1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, sorcery.UID), "场上无附属时也能打出山火");
            JzWmFixture.Settle(g);

            Assert.AreEqual(0, g.AreaManager.GetPowerMark(area0, 2),
                "即使双方均无附属可牺牲，遏制 1 仍应正常移除对手 1 枚势力标志");
        }

        // ==================== 11. BQ110 M16步枪 ====================

        [Scenario("SCN-BQ110-HOST-GRANTS-AND-REMOVAL")]
        public void TestBQ110_持续授予宿主黑刀白星创伤一并随离场撤销()
        {
            var g = NewGame();
            var host = JzWmFixture.Field(g, MakeCharacterProbe("bq110-host"), 1, 0);
            int baseStr = host.CurrentStrength;

            var rifle = g.CardManager.CreateCardInstance(LoadBq("BQ110_M16buqiang"), 1);
            g.ZoneManager.AttachAndRegister(rifle, host, host.ZoneDetailId);

            Assert.AreEqual(1, IconCountRule.CountOnCard(host, "黑刀"), "宿主应获得［黑刀］图标");
            Assert.AreEqual(baseStr + 1, host.CurrentStrength, "宿主战斗属性应 +1");
            Assert.AreEqual(1, IconCountRule.CountOnCard(host, "白星"), "宿主应获得［白星］图标");
            Assert.AreEqual(1, host.FirstStrikePowerTotal, "宿主先手势力应 +1");
            Assert.AreEqual(1, host.GetAttribute("创伤"), "宿主应获得创伤 1");

            // M16步枪离场 ⇒ 全部授予撤销
            g.ZoneManager.MoveToGraveyard(rifle, 1);
            Assert.AreEqual(0, IconCountRule.CountOnCard(host, "黑刀"), "离场后宿主失去［黑刀］");
            Assert.AreEqual(baseStr, host.CurrentStrength, "离场后宿主战斗属性恢复");
            Assert.AreEqual(0, IconCountRule.CountOnCard(host, "白星"), "离场后宿主失去［白星］");
            Assert.AreEqual(0, host.FirstStrikePowerTotal, "离场后宿主先手势力归 0");
            Assert.AreEqual(0, host.GetAttribute("创伤"), "离场后宿主失去创伤 1");
        }

        public void TestBQ110_回收覆盖宿主死亡潜伏与非死亡离场_非宿主不触发()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var tmpl = LoadBq("BQ110_M16buqiang");
            Assert.AreEqual(0, tmpl.EffectDataList.Count(e => e != null && e.Timing == EffectTiming.OnCardDied),
                "回收只挂 OnCardLeft（A13 已覆盖死亡），不得重复挂 OnCardDied");

            var rifle = g.CardManager.CreateCardInstance(tmpl, 1);
            var host1 = JzWmFixture.Field(g, MakeCharacterProbe("bq110-host1"), 1, 0);
            var bystander = JzWmFixture.Field(g, MakeCharacterProbe("bq110-bystander"), 1, 0);
            g.ZoneManager.AttachAndRegister(rifle, host1, host1.ZoneDetailId);

            // 反例：非宿主离场/死亡不触发回收
            Assert.IsTrue(g.CardManager.ResolveDeath(bystander, CardManager.DeathCause.Destroy));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, rifle.CurrentZone, "非宿主死亡时 M16 步枪不得回手");

            // 路径 1：宿主死亡 ⇒ 回收回手
            Assert.IsTrue(g.CardManager.ResolveDeath(host1, CardManager.DeathCause.Destroy));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, rifle.CurrentZone, "宿主死亡时回收应将 M16 步枪移回手牌");

            // 路径 2：宿主潜伏（正面翻面为暗藏者）⇒ 回收回手
            var host2 = JzWmFixture.Field(g, MakeCharacterProbe("bq110-host2"), 1, 0);
            g.ZoneManager.AttachAndRegister(rifle, host2, host2.ZoneDetailId);
            host2.SetCovert(true);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, rifle.CurrentZone, "宿主潜伏翻背时回收应将 M16 步枪移回手牌");

            // 路径 3：宿主非死亡离场（回手）⇒ 回收回手
            var host3 = JzWmFixture.Field(g, MakeCharacterProbe("bq110-host3"), 1, 0);
            g.ZoneManager.AttachAndRegister(rifle, host3, host3.ZoneDetailId);
            g.ZoneManager.MoveToHand(host3, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, rifle.CurrentZone, "宿主非死亡离场（回手）时回收应将 M16 步枪移回手牌");
        }
    }
}
