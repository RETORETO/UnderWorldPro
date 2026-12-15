using System;
using System.Linq;
using System.Reflection;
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
    /// 【WM 秘社批·2026-12-01】曼纽家族（MSWM01）等 WM 秘社卡的落地校验。
    ///
    /// 与 `CouncilLcBatch1Tests` 同一套夹具口径：真 `.tres` ＋ 真 `ZoneManager` 装配，
    /// 断言走**权威入口**（`ActivateAbility`／`ReevaluateCouncilStaticGrants`／`PersistentDuelBonus`），
    /// 不直接改字段造桩。
    /// </summary>
    public class MswmCouncilTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/CouncilCards/WM/";

        private static CouncilCardData Load(string file)
            => ResourceLoader.Load<CouncilCardData>(Dir + file + ".tres");

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261201 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            TestGateway.Install(game);
            return game;
        }

        private static CardInstance PutCouncil(GameInitializer game, CouncilCardData tmpl, int pid = 1)
        {
            game.ZoneManager.ClearCouncilZone(pid);
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToCouncil(c, pid);
            return c;
        }

        private static PlayerCardData Probe(string uid, string name, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = name, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 2, _effectsInjected = true,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static CardInstance Field(GameInitializer game, PlayerCardData t, int pid = 1, int area = 0)
        {
            var c = game.CardManager.CreateCardInstance(t, pid);
            game.ZoneManager.MoveToArea(c, game.AreaManager.GetOrderedAreaUids()[area], pid);
            return c;
        }

        private static EffectData Opt(CouncilCardData c, int i) => c.ActivationOptions[i].EffectDataList[0];

        private static void RespondWithNonCriminalDiscard(GameInitializer game)
        {
            var responder = Field(game, Probe("other-response", "响应者"), 2);
            var discarded = game.CardManager.CreateCardInstance(Probe("other-response-cost", "不同的代价牌"), 2);
            game.ZoneManager.MoveToHand(discarded, 2);
            var quick = new EffectData
            {
                EffectId = "OtherDiscardResponse",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                Target = null,
                CardCost = new CardCostSpec { FromZone = "手牌", AsDiscard = true, Mandatory = true, Count = 1 },
            };
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.EffectEngine.ActivateAbility(responder, quick, null, -1, null, null, null, null,
                new System.Collections.Generic.List<string> { discarded.UID }));
            Assert.AreEqual(CardZone.Graveyard, discarded.CurrentZone);
        }

        /// <summary>「隐秘对抗时你所展示的阴魂牌获得+1」——直接问持续修正求值（私有一处实现）。</summary>
        private static int ShownBonus(GameInitializer game, CardInstance shown, int playerId)
            => (int)typeof(EffectEngine)
                .GetMethod("PersistentDuelBonus", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(game.EffectEngine, new object[] { shown, playerId, false, null });

        // ==================== MSWM01 曼纽家族 ====================

        [Scenario("SCN-MSWM01-SHOWN-SPIRIT-PLUS1")]
        public void TestMSWM01_隐秘对抗展示的阴魂牌加一()
        {
            var game = NewGame();
            PutCouncil(game, Load("MSWM01_manniujiazu"), 1);
            var spirit = Field(game, Probe("mswm01-spirit", "阴魂角色", "阴魂"), 1);
            var plain = Field(game, Probe("mswm01-plain", "普通角色", "罪犯"), 1);

            Assert.AreEqual(1, ShownBonus(game, spirit, 1), "★展示的阴魂牌 +1");
            Assert.AreEqual(0, ShownBonus(game, plain, 1), "非阴魂牌不加");

            // 秘社离场（被替换）⇒ 修正一并消失
            game.ZoneManager.ClearCouncilZone(1);
            Assert.AreEqual(0, ShownBonus(game, spirit, 1), "★秘社不在场时不提供该修正");
        }

        [Scenario("SCN-MSWM01-GRANT-SPIRIT-AFTER-ACTIVATE")]
        public void TestMSWM01_发动后本方吸血鬼与法师角色获得阴魂类别()
        {
            var game = NewGame();
            var tmpl = Load("MSWM01_manniujiazu");
            var council = PutCouncil(game, tmpl, 1);
            var vamp = Field(game, Probe("mswm01-vamp", "吸血鬼角色", "吸血鬼"), 1, 0);
            var mage = Field(game, Probe("mswm01-mage", "法师角色", "法师"), 1, 1);
            var inHand = game.CardManager.CreateCardInstance(Probe("mswm01-in-hand", "手牌吸血鬼", "吸血鬼"), 1);
            game.ZoneManager.MoveToHand(inHand, 1);
            var thief = Field(game, Probe("mswm01-thief", "罪犯角色", "罪犯"), 1, 0);
            // 对手的吸血鬼不受影响
            var foeVamp = Field(game, Probe("mswm01-foe-vamp", "敌方吸血鬼", "吸血鬼"), 2, 0);

            game.EffectEngine.ReevaluateCouncilStaticGrants();
            Assert.IsFalse(vamp.HasSubCategory("阴魂"), "★未发动 ⇒ 不授予");

            // 真入口：给足费用并发动 ③（行动4，横置）
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.PlayerManager.GrantTemporaryMana(1, 8);
            var eff = Opt(tmpl, 0);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, eff, null), "③ 应能发动（费用/门禁满足）");
            Assert.IsFalse(vamp.HasSubCategory("阴魂"), "能力仍在堆叠时不能提前授予");
            JzWmFixture.Settle(game);

            Assert.IsTrue(inHand.HasSubCategory("阴魂"), "本局授予覆盖未进场的手牌");
            Assert.AreEqual(1, ShownBonus(game, inHand, 1), "手中的合格牌用于展示时参与对抗加值");
            var later = game.CardManager.CreateCardInstance(Probe("mswm01-later", "之后入手的法师", "法师"), 1);
            game.ZoneManager.MoveToHand(later, 1);
            Assert.AreEqual(1, ShownBonus(game, later, 1), "结算后新入手的牌也享受本局授予");
            Assert.IsTrue(vamp.HasSubCategory("阴魂"), "★本方吸血鬼角色获得阴魂");
            Assert.IsTrue(mage.HasSubCategory("阴魂"), "★本方法师角色获得阴魂");
            Assert.IsFalse(thief.HasSubCategory("阴魂"), "非吸血鬼/法师不授予");
            Assert.IsFalse(foeVamp.HasSubCategory("阴魂"), "对手的角色不受影响");

            // 换区（回手再进场）后由静态授予自愈补回：本局不撤销
            game.ZoneManager.MoveToHand(vamp, 1);
            game.ZoneManager.MoveToArea(vamp, game.AreaManager.GetOrderedAreaUids()[0], 1);
            game.EffectEngine.ReevaluateCouncilStaticGrants();
            Assert.IsTrue(vamp.HasSubCategory("阴魂"), "★换区后仍具有（本局游戏）");
        }

        [Scenario("SCN-MSWM01-DRAW-BLOCKED-BY-EXPOSED")]
        public void TestMSWM01_秘社有暴露仍可付费发动但结算不抓牌()
        {
            var game = NewGame();
            var tmpl = Load("MSWM01_manniujiazu");
            var council = PutCouncil(game, tmpl, 1);
            var spirit = Field(game, Probe("mswm01-spirit2", "阴魂角色", "阴魂"), 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            var eff = Opt(tmpl, 1);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            var top = game.CardManager.CreateCardInstance(Probe("mswm01-exposed-top", "牌库卡"), 1);
            game.ZoneManager.MoveToDeckTop(top, 1);

            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, eff.EffectId, null, -1)
                .GetAwaiter().GetResult());
            Assert.IsTrue(spirit.IsTapped);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Deck, top.CurrentZone, "有暴露时只阻止抓牌");
        }

        [Scenario("SCN-MSWM01-DRAW-TAPS-SPIRIT")]
        public void TestMSWM01_发动抓牌能力横置所选阴魂角色并抓一张()
        {
            var game = NewGame();
            var tmpl = Load("MSWM01_manniujiazu");
            var council = PutCouncil(game, tmpl, 1);
            var spirit = Field(game, Probe("mswm01-spirit3", "阴魂角色", "阴魂"), 1);
            for (int i = 0; i < 3; i++)
                game.ZoneManager.MoveToDeckTop(
                    game.CardManager.CreateCardInstance(Probe($"mswm01-draw-{i}", "牌库卡"), 1), 1);
            int hand = game.ZoneManager.GetZoneCards(CardZone.Hand, 1)?.Count ?? 0;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, Opt(tmpl, 1).EffectId, null, -1)
                .GetAwaiter().GetResult(), "④ 应能发动");
            Assert.IsTrue(spirit.IsTapped, "能力入堆叠前已经支付横置代价");
            JzWmFixture.Settle(game);

            Assert.IsTrue(spirit.IsTapped, "★横置所选的本方阴魂角色");
            Assert.AreEqual(hand + 1, game.ZoneManager.GetZoneCards(CardZone.Hand, 1)?.Count ?? 0, "抓一张");
        }

        // ==================== MSWM02 公众安全委员会 ====================

        [Scenario("SCN-MSWM02-CLEAR-COUNCIL-MARKS-ONCE-PER-GAME")]
        public void TestMSWM02_清除目标秘社全部暴露与隐秘每局一次()
        {
            var game = NewGame();
            var tmpl = Load("MSWM02_gongzhonganquanweiyuanhui");
            var council = PutCouncil(game, tmpl, 1);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 2);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            var eff = Opt(tmpl, 0);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, eff, council), "② 应能发动（目标＝秘社）");
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed), "★【暴露】清空");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "★【隐秘】清空");

            // 每局一次：本局第二次发动被拒
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsFalse(game.EffectEngine.ActivateAbility(council, eff, council), "★每局游戏只能发动一次");
            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "被拒后标志不变");
        }

        [Scenario("SCN-MSWM02-CLEAR-SECRET-ONLY")]
        public void TestMSWM02_只有隐秘没有暴露时也能清空()
        {
            // 旧用例先放 2 个【暴露】再放 1 个【隐秘】，生产规则先等量抵消 ⇒ 实际只测到"有暴露"的那一半。
            // 这里**只放【隐秘】**，证明「或」不是只认【暴露】。
            var game = NewGame();
            var tmpl = Load("MSWM02_gongzhonganquanweiyuanhui");
            var council = PutCouncil(game, tmpl, 1);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 2);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            Assert.AreEqual(2, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "前置：两个【隐秘】");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed), "前置：没有【暴露】");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, Opt(tmpl, 0), council), "应能发动");
            JzWmFixture.Settle(game);

            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "★仅【隐秘】也要清空（「或」不是只认【暴露】）");
        }

        [Scenario("SCN-MSWM02-CLEAR-ZERO-MARKS")]
        public void TestMSWM02_零标志时发动不报错也不生成标志()
        {
            var game = NewGame();
            var tmpl = Load("MSWM02_gongzhonganquanweiyuanhui");
            var council = PutCouncil(game, tmpl, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, Opt(tmpl, 0), council),
                "零标志不在发动门禁里（卡文没有这个前提）");
            JzWmFixture.Settle(game);

            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed), "仍是 0");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "仍是 0");
            Assert.IsFalse(game.EffectEngine.ActivateAbility(council, Opt(tmpl, 0), council),
                "★每局一次照常计次：零标志那次已经把本局这一次用掉了");
        }

        [Scenario("SCN-MSWM02-CLEAR-ENEMY-COUNCIL")]
        public void TestMSWM02_清对手秘社不碰本方()
        {
            var game = NewGame();
            var tmpl = Load("MSWM02_gongzhonganquanweiyuanhui");
            var mine = PutCouncil(game, tmpl, 1);
            var foe = PutCouncil(game, Load("MSWM02_gongzhonganquanweiyuanhui"), 2);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 2);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            Assert.IsTrue(game.EffectEngine.ActivateAbility(mine, Opt(tmpl, 0), foe),
                "目标＝任意秘社（卡文没限本方）");
            JzWmFixture.Settle(game);

            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed), "对手【暴露】清空");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret), "对手【隐秘】清空");
            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed),
                "★本方秘社的标志不受影响（只清目标那张）");
        }

        [Scenario("SCN-MSWM02-DISCARD-MEDIA-THEN-SECRET-DUEL")]
        public void TestMSWM02_弃媒体互联网牌发动隐秘对抗()
        {
            var game = NewGame();
            var tmpl = Load("MSWM02_gongzhonganquanweiyuanhui");
            var council = PutCouncil(game, tmpl, 1);
            // 对抗要"各置一张入手"：双方牌库各放几张
            for (int i = 0; i < 3; i++)
            {
                game.ZoneManager.MoveToDeckTop(
                    game.CardManager.CreateCardInstance(Probe($"mswm02-p1-deck-{i}", "牌库卡"), 1), 1);
                game.ZoneManager.MoveToDeckTop(
                    game.CardManager.CreateCardInstance(Probe($"mswm02-p2-deck-{i}", "牌库卡"), 2), 2);
            }
            // 手牌：一张媒体牌（作代价）；不放其它媒体/互联网牌 ⇒ 候选唯一
            var media = Probe("mswm02-media", "媒体牌", "媒体");
            media.Cost = 8;
            var mediaCard = game.CardManager.CreateCardInstance(media, 1);
            game.ZoneManager.MoveToHand(mediaCard, 1);
            game.PlayerManager.GrantTemporaryMana(1, 4);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            var eff = Opt(tmpl, 1);
            // 手牌里没有媒体/互联网牌时不可发动：先验（把手牌暂挪走）
            game.ZoneManager.MoveToDeckTop(mediaCard, 1);
            ActivateEligibility.CheckActivateEffect(council, eff, game.TurnManager, game.PlayerManager,
                game.CardManager, out string noCost, 1);
            Assert.IsTrue(noCost != null && noCost.Contains("牌作代价"), $"★无媒体/互联网牌 ⇒ 不可发动（实际：{noCost}）");
            game.ZoneManager.MoveToHand(mediaCard, 1);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, eff, null,
                -1, null, null, null, null,
                new System.Collections.Generic.List<string> { mediaCard.UID }), "③ 应能发动（弃媒体牌）");
            RespondWithNonCriminalDiscard(game);
            JzWmFixture.Settle(game);

            Assert.IsTrue(mediaCard.CurrentZone == CardZone.Graveyard, "★所弃媒体牌进墓地");
            Assert.AreEqual(2, game.PlayerManager.GetTemporaryMana(1), "★费用 2 照常扣（4 → 2）");
            // 对抗走完：双方秘社合计恰好多 1 个标志（胜者放置）
            int total = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret)
                      + CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed)
                      + CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret)
                      + CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed);
            Assert.AreEqual(1, total, "★隐秘对抗走完：胜者秘社放置 1 个标志");
            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "只读取本条支付的印刷费加值，不能被响应所弃的牌覆盖");
        }

        // ==================== MSWM03 冷山帮 ====================

        [Scenario("SCN-MSWM03-DISCARD-CRIMINAL-LATENT")]
        public void TestMSWM03_弃罪犯牌则被横置的罪犯角色潜伏()
        {
            var game = NewGame();
            var tmpl = Load("MSWM03_lengshanbang");
            var council = PutCouncil(game, tmpl, 1);
            var criminal = Field(game, Probe("mswm03-criminal", "罪犯角色", "罪犯"), 1);
            var criminalCard = game.CardManager.CreateCardInstance(Probe("mswm03-criminal-card", "罪犯手牌", "罪犯"), 1);
            game.ZoneManager.MoveToHand(criminalCard, 1);
            var plainCard = game.CardManager.CreateCardInstance(Probe("mswm03-plain-card", "普通手牌", "武器"), 1);
            game.ZoneManager.MoveToHand(plainCard, 1);
            for (int i = 0; i < 2; i++)
                game.ZoneManager.MoveToDeckTop(
                    game.CardManager.CreateCardInstance(Probe($"mswm03-deck-{i}", "牌库卡"), 1), 1);
            game.PlayerManager.GrantTemporaryMana(1, 4);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            var eff = Opt(tmpl, 0);
            Assert.IsFalse(game.EffectEngine.ActivateAbility(council, eff, null, -1, null, null, null, null,
                new System.Collections.Generic.List<string> { criminalCard.UID },
                null, tapCostUid: criminal.UID, tapCostVersion: criminal.VersionId + 1));
            Assert.IsFalse(council.IsTapped);
            Assert.IsFalse(criminal.IsTapped);
            Assert.AreEqual(CardZone.Hand, criminalCard.CurrentZone);
            Assert.AreEqual(4, game.PlayerManager.GetTemporaryMana(1));
            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, Opt(tmpl, 0), null,
                -1, null, null, null, null, new System.Collections.Generic.List<string> { criminalCard.UID },
                null, tapCostUid: criminal.UID, tapCostVersion: criminal.VersionId), "③ 应能发动");
            Assert.IsTrue(criminal.IsTapped, "入堆叠前已经横置用于支付的罪犯角色");
            RespondWithNonCriminalDiscard(game);
            JzWmFixture.Settle(game);

            Assert.IsTrue(criminal.IsTapped, "横置所选的本方罪犯角色");
            Assert.IsTrue(criminal.IsCovert, "★所弃的是罪犯牌 ⇒ 该角色潜伏（暗藏者）");
            Assert.AreEqual(CardZone.Graveyard, criminalCard.CurrentZone, "所弃罪犯牌进墓地");
            Assert.IsFalse(plainCard.CurrentZone == CardZone.Graveyard, "另一张手牌不受影响");
        }

        [Scenario("SCN-MSWM03-DISCARD-NON-CRIMINAL-NO-LATENT")]
        public void TestMSWM03_弃非罪犯牌不潜伏但抓牌照常()
        {
            var game = NewGame();
            var tmpl = Load("MSWM03_lengshanbang");
            var council = PutCouncil(game, tmpl, 1);
            var criminal = Field(game, Probe("mswm03-criminal2", "罪犯角色", "罪犯"), 1);
            var plainCard = game.CardManager.CreateCardInstance(Probe("mswm03-plain2", "普通手牌", "武器"), 1);
            game.ZoneManager.MoveToHand(plainCard, 1);
            for (int i = 0; i < 2; i++)
                game.ZoneManager.MoveToDeckTop(
                    game.CardManager.CreateCardInstance(Probe($"mswm03-deck2-{i}", "牌库卡"), 1), 1);
            game.PlayerManager.GrantTemporaryMana(1, 4);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            int hand = game.ZoneManager.GetZoneCards(CardZone.Hand, 1)?.Count ?? 0;
            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, Opt(tmpl, 0), null,
                -1, null, null, null, null, new System.Collections.Generic.List<string> { plainCard.UID },
                null, tapCostUid: criminal.UID, tapCostVersion: criminal.VersionId), "③ 应能发动");
            JzWmFixture.Settle(game);

            Assert.IsTrue(criminal.IsTapped, "横置照常");
            Assert.IsFalse(criminal.IsCovert, "★所弃非罪犯牌 ⇒ 不潜伏");
            Assert.AreEqual(hand, game.ZoneManager.GetZoneCards(CardZone.Hand, 1)?.Count ?? 0, "弃 1 抓 1：手牌数不变");
        }

        // ==================== MSWM04 梦魇主母 ====================

        [Scenario("SCN-MSWM04-IGNORE-PURPLE-LOYALTY")]
        public void TestMSWM04_忽略本方卡牌紫色忠诚需求()
        {
            var game = NewGame();
            PutCouncil(game, Load("MSWM04_mengyanzhumu"), 1);

            // 引擎查询口：玩家 1 当前忽略集合含【紫】
            var ignored = game.EffectEngine.GetIgnoredLoyaltyColors(1);
            Assert.IsTrue(ignored.Contains(CardColor.Purple), "★GetIgnoredLoyaltyColors 含【紫】");

            var onlyPurple = new PlayerCardData
            {
                UID = "mswm04-purple-only", CardName = "紫忠诚牌", Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 2, _effectsInjected = true,
            };
            onlyPurple.ColorLoyaltyRequirements.Add(new ColorLoyaltyRequirement { Color = CardColor.Purple, Amount = 2 });
            var purplePlusRed = new PlayerCardData
            {
                UID = "mswm04-purple-red", CardName = "紫红忠诚牌", Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 2, _effectsInjected = true,
            };
            purplePlusRed.ColorLoyaltyRequirements.Add(new ColorLoyaltyRequirement { Color = CardColor.Purple, Amount = 1 });
            purplePlusRed.ColorLoyaltyRequirements.Add(new ColorLoyaltyRequirement { Color = CardColor.Red, Amount = 1 });

            // 场上无任何忠诚来源 ⇒ 精确匹配必不满足
            var pm = game.PlayerManager;
            Assert.IsTrue(pm.CanPayLoyalty(1, onlyPurple), "★只差【紫】⇒ 被忽略 ⇒ 满足");
            Assert.IsFalse(pm.CanPayLoyalty(1, purplePlusRed), "还差【红】⇒ 红不在忽略范围 ⇒ 不满足");

            // 秘社离场 ⇒ 忽略一并失效
            game.ZoneManager.ClearCouncilZone(1);
            Assert.IsFalse(pm.CanPayLoyalty(1, onlyPurple), "★秘社不在场 ⇒ 不再忽略【紫】");
        }

        [Scenario("SCN-MSWM04-PLACE-RECOVERY-MARK-CAP-8")]
        public void TestMSWM04_放置复苏标志且上限八个()
        {
            var game = NewGame();
            var tmpl = Load("MSWM04_mengyanzhumu");
            var council = PutCouncil(game, tmpl, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            var eff = Opt(tmpl, 0);

            for (int i = 0; i < 8; i++)
            {
                Assert.IsTrue(game.EffectEngine.ActivateAbility(council, eff, null), $"第 {i + 1} 个复苏标志应能放置");
                JzWmFixture.Settle(game);
                council.SetTapped(false);   // 复位横置（横置是每次发动的代价）
            }
            Assert.AreEqual(8, CouncilMarks.CountOn(council, "复苏标志"), "★连放 8 个复苏标志");

            // 上限：已有 8 个 ⇒ 该能力不再提供（发动门禁）
            ActivateEligibility.CheckActivateEffect(council, eff, game.TurnManager, game.PlayerManager,
                game.CardManager, out string capReason, 1);
            Assert.IsTrue(capReason != null && capReason.Contains("前置条件"), $"★复苏标志达上限 8 ⇒ 不可发动（实际：{capReason}）");
            Assert.IsFalse(game.EffectEngine.ActivateAbility(council, eff, null), "第 9 个被拒");
            Assert.AreEqual(8, CouncilMarks.CountOn(council, "复苏标志"), "标志数不越上限");
        }

        [Scenario("SCN-MSWM04-FREE-PLAY-OR-UNCOVER")]
        // 【2026-12-01·D05 结论】秘社卡**不能**挂 `admissionProfiles`：导出器只对 `source=player`
        // 的顶层能力节点统计 `printed/declared`（见 `工具/新增工作门禁.py::check_effect_profiles`
        // 的 `if card not in affected_cards or node.get('source') != 'player': continue`，以及
        // `if node['kind'] != 'ability' or node.get('parentNode'): continue` 跳过了 `Options/N/Effects/*`），
        // 而承诺侧要求 `effectId` 非空且场景 ID 以 `SCN-<卡>-` 开头 ⇒ 挂上去必然报
        // `AdmissionProfileEffectMissing`。故「每回合只能发动一次」这条在本卡只作为**普通必要场景**验收。
        public void TestMSWM04_行动零免费打出或现身每回合一次()
        {
            // —— 分支一：免费打出费用≤X 的手牌（复用 JC119 通道）——
            var game = NewGame();
            var tmpl = Load("MSWM04_mengyanzhumu");
            var council = PutCouncil(game, tmpl, 1);
            game.CardManager.AddCounter(council, "复苏标志", 1);   // X=1
            var cheap = game.CardManager.CreateCardInstance(Probe("mswm04-cheap", "低价手牌"), 1);   // Cost=1 ≤ X
            game.ZoneManager.MoveToHand(cheap, 1);
            var priceyCovert = Field(game, Probe("mswm04-pricey", "高价暗藏者"), 1);
            priceyCovert.PlayerTemplate.Cost = 5;                  // > X ⇒ 不应是候选
            priceyCovert.SetCovert(true);
            var gw = TestGateway.Install(game);
            gw.PreferUid = cheap.UID;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            var eff = Opt(tmpl, 1);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, eff, null), "④ 应能发动");
            JzWmFixture.Settle(game);
            // 免费打出照常走打出流程（含免费落点选择），牌应进入争夺区
            Assert.AreEqual(CardZone.AreaZone, cheap.CurrentZone, "★免费打出的牌进入争夺区");
            Assert.IsTrue(priceyCovert.IsCovert, "费用超 X 的暗藏者未被波及");

            // 每回合一次：本回合第二次发动被拒
            Assert.IsFalse(game.EffectEngine.ActivateAbility(council, eff, null), "★每回合只能发动一次");

            // —— 分支二：令费用≤X 的本方暗藏角色现身 ——
            var game2 = NewGame();
            var tmpl2 = Load("MSWM04_mengyanzhumu");
            var council2 = PutCouncil(game2, tmpl2, 1);
            game2.CardManager.AddCounter(council2, "复苏标志", 1);   // X=1
            var covert = Field(game2, Probe("mswm04-covert", "暗藏角色"), 1);
            covert.SetCovert(true);
            var gw2 = TestGateway.Install(game2);
            gw2.PreferUid = covert.UID;
            game2.ZoneManager.MoveToHand(
                game2.CardManager.CreateCardInstance(Probe("mswm04-cheap2", "低价手牌"), 1), 1);
            game2.TurnManager.PriorityPlayerId = 1;
            game2.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            Assert.IsTrue(game2.EffectEngine.ActivateAbility(council2, Opt(tmpl2, 1), null), "④ 应能发动");
            JzWmFixture.Settle(game2);
            Assert.IsFalse(covert.IsCovert, "★暗藏角色免费现身（正面揭示）");
        }

        [Scenario("SCN-R187-FREE-REVEAL")]
        public void TestMSWM04_地区附属潜伏后可按费用门槛免费现身()
        {
            var g = NewGame();
            var tmpl = Load("MSWM04_mengyanzhumu");
            var council = PutCouncil(g, tmpl);
            g.CardManager.AddCounter(council, "复苏标志", 2);
            g.AreaManager.AddPowerMark(JzWmFixture.Area(g), 1, 2);
            CardInstance Hidden(string id)
            {
                var card = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(id), 1);
                g.ZoneManager.AttachAndRegister(card, null, JzWmFixture.Area(g));
                card.SetCovert(true);
                return card;
            }
            var legal = Hidden("JZ072");
            var pricey = Hidden("JZ073");
            var gateway = TestGateway.Install(g);
            gateway.PreferUid = legal.UID;
            BtFixture.Action(g);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(council, Opt(tmpl, 1), null));
            JzWmFixture.Settle(g);
            var choice = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectZoneCard);
            Assert.IsNotNull(choice);
            Assert.IsTrue(choice.OptionUids.Contains(legal.UID));
            Assert.IsFalse(choice.OptionUids.Contains(pricey.UID));
            Assert.IsFalse(legal.IsCovert);
            Assert.IsTrue(pricey.IsCovert);
            Assert.AreEqual(CardZone.AttachedZone, legal.CurrentZone);
        }

        [Scenario("SCN-MSWM04-FREE-UNCOVER-USES-LOCK-TAX")]
        public void TestMSWM04_免费现身仍受临时指挥部锁定税()
        {
            var game = NewGame();
            var tmpl = Load("MSWM04_mengyanzhumu");
            var council = PutCouncil(game, tmpl, 1);
            game.CardManager.AddCounter(council, "复苏标志", 1);
            var hq = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("WM094"), 1);
            game.ZoneManager.AttachAndRegister(hq, council);
            var covert = Field(game, Probe("mswm04-taxed-reveal", "有锁定标志的暗藏者"), 1);
            covert.SetCovert(true);
            int available = game.PlayerManager.GetAvailableMana(1);
            game.CardManager.AddCounter(covert, "锁定标志", available + 1);
            TestGateway.Install(game).PreferUid = covert.UID;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, Opt(tmpl, 1), null));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone);
            Assert.AreEqual(available, game.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-MSWM04-SEARCH-BEILANDANNA-WITH-MARK-COST")]
        public void TestMSWM04_移除复苏标志检索贝兰丹娜()
        {
            var game = NewGame();
            var tmpl = Load("MSWM04_mengyanzhumu");
            var council = PutCouncil(game, tmpl, 1);
            game.CardManager.AddCounter(council, "复苏标志", 2);
            // 牌库：贝兰丹娜（完全相等命中）＋ 贝兰丹娜的抚触（后缀名**不**命中）
            var belan = game.CardManager.CreateCardInstance(
                ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/WM/WM071_beilandanna.tres"), 1);
            game.ZoneManager.MoveToDeckTop(belan, 1);
            var touch = game.CardManager.CreateCardInstance(
                ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/XG/XG032_beilandannadefuchu.tres"), 1);
            game.ZoneManager.MoveToDeckTop(touch, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            var eff = Opt(tmpl, 2);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, eff, null, -1, null, null, council.UID), "⑤ 应能发动（标志代价）");
            JzWmFixture.Settle(game);

            Assert.AreEqual(1, CouncilMarks.CountOn(council, "复苏标志"), "★移除一个复苏标志作代价");
            Assert.AreEqual(CardZone.Hand, belan.CurrentZone, "★检索到的贝兰丹娜展示后置于手中");
            Assert.AreEqual(CardZone.Deck, touch.CurrentZone, "「贝兰丹娜的抚触」不是『名为贝兰丹娜』⇒ 留在牌库");

            // 标志还剩 1 个 ⇒ 仍可发动一次，用尽后不可再发动
            council.SetTapped(false);   // 复位横置（横置秘社是每次发动的代价）
            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, eff, null, -1, null, null, council.UID), "还剩标志 ⇒ 可再发动");
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, CouncilMarks.CountOn(council, "复苏标志"), "标志用尽");
            ActivateEligibility.CheckActivateEffect(council, eff, game.TurnManager, game.PlayerManager,
                game.CardManager, out string reason2, 1);
            Assert.IsTrue(reason2 != null, "复苏标志用尽 ⇒ 不可再发动");
        }

        // ==================== NW07 · 秘社构筑限制权威验收（2026-12-01）====================
        //
        // 旧台账把四条「构筑时…」都标成 `⬜ 未开始`，但限制早已声明在 `.tres` 的 `Restrictions`
        // （`CouncilRestriction{UseWhitelist=true, AllowedColors, ExceptionMaxCount, ExceptionRules}`），
        // 判据是 `CouncilCardData.ValidateDeck / ValidateDeckDetailed`（房间"卡组违规"提示的同一份实现）。
        // 这四条验证的是**声明与判据**，不涉及对局，故不建 Game。

        /// <summary>造一张指定派系的牌（`PlayerCardData.Colors` 默认是中立 Brown，这里显式覆盖）。</summary>
        private static PlayerCardData DeckCard(string uid, CardColor color, params string[] subs)
        {
            var t = Probe(uid, uid, subs);
            t.Colors.Clear();
            t.Colors.Add(color);
            return t;
        }

        [Scenario("SCN-MSWM04-RECOVERY-CAP-EXTERNAL-PLACEMENT")]
        public void TestMSWM04_XG032可从七放到八且不能放第九个复苏标志()
        {
            var game = BtFixture.Game();
            var council = PutCouncil(game, Load("MSWM04_mengyanzhumu"));
            var first = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM067_jianmingtubianti"));
            var second = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM070_siqi"));
            JzWmFixture.Settle(game);
            game.CardManager.AddCounter(council, "复苏标志", 7);
            var input = TestGateway.InstallAny(game, new AutoAnswerGateway { ForceChoiceFirst = true });

            foreach (var target in new[] { first, second })
            {
                BtFixture.Action(game);
                var spell = BtFixture.Hand(game, "XG032_beilandannadefuchu");
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: target.UID, freePlay: true),
                    "前置：应能实际打出贝兰丹娜的抚触");
                JzWmFixture.Settle(game);
                Assert.IsTrue(target.IsTapped, "达到上限也要执行横置");
                Assert.AreEqual(8, CouncilMarks.CountOn(council, "复苏标志"), "秘社上最多八个");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
            Assert.AreEqual(1, input.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "达到上限时无需询问放置");
        }

        private static System.Collections.Generic.List<PlayerCardData> Deck(params PlayerCardData[] cards)
            => new System.Collections.Generic.List<PlayerCardData>(cards);

        /// <summary>
        /// 【NW07】MSWM01 曼纽家族「构筑时你的牌组中只能包含【蓝】【黄】【中立】派系的牌，
        /// 以及其他派系的**吸血鬼或阴魂**牌」。
        /// 判别力：白名单漏掉中立(0) ⇒ 中立牌被判违规；例外规则漏写 ⇒ 红吸血鬼/阴魂被判违规；
        /// 例外放宽成"其他派系全部放行" ⇒ 红人类那条反例变合法。
        /// </summary>
        [Scenario("SCN-MSWM01-DECK-FACTION-EXEMPTION")]
        public void TestMSWM01_构筑白名单蓝黄中立且吸血鬼阴魂豁免()
        {
            var c = Load("MSWM01_manniujiazu");
            Assert.IsTrue(c.HasRestrictions, "MSWM01 必须声明构筑限制");
            var r = c.Restrictions[0];
            Assert.IsTrue(r.UseWhitelist, "白名单模式");
            Assert.AreEqual(0, r.ExceptionMaxCount, "白名单外的牌一张都不许");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Blue) && r.AllowedColors.Contains(CardColor.Yellow)
                          && r.AllowedColors.Contains(CardColor.Brown), "白名单＝蓝/黄/中立（中立＝Brown）");
            Assert.AreEqual(1, r.ExceptionRules.Count, "一条例外条目（吸血鬼/阴魂）");

            Assert.IsTrue(c.ValidateDeck(Deck(
                DeckCard("d_blue", CardColor.Blue), DeckCard("d_yellow", CardColor.Yellow),
                DeckCard("d_neutral", CardColor.Brown))), "蓝/黄/中立的牌合法");
            Assert.IsTrue(c.ValidateDeck(Deck(DeckCard("d_red_vamp", CardColor.Red, "吸血鬼"))),
                "★其他派系的**吸血鬼**牌按例外合法");
            Assert.IsTrue(c.ValidateDeck(Deck(DeckCard("d_green_ghost", CardColor.Green, "阴魂"))),
                "★其他派系的**阴魂**牌按例外合法");

            var bad = Deck(DeckCard("d_red_human", CardColor.Red, "人类"));
            Assert.IsFalse(c.ValidateDeck(bad), "★其他派系且不是吸血鬼/阴魂 ⇒ 违规");
            Assert.AreEqual(1, c.ValidateDeckDetailed(bad).Count, "违规文案要点名那一条限制");
        }

        /// <summary>
        /// 【NW07】MSWM02 公众安全委员会「只能包含【灰】【黄】【中立】派系的牌，以及其他派系的
        /// **特工、媒体或互联网**牌」。
        /// </summary>
        [Scenario("SCN-MSWM02-DECK-FACTION-EXEMPTION")]
        public void TestMSWM02_构筑白名单灰黄中立且特工媒体互联网豁免()
        {
            var c = Load("MSWM02_gongzhonganquanweiyuanhui");
            Assert.IsTrue(c.HasRestrictions, "MSWM02 必须声明构筑限制");
            var r = c.Restrictions[0];
            Assert.IsTrue(r.UseWhitelist, "白名单模式");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Gray) && r.AllowedColors.Contains(CardColor.Yellow)
                          && r.AllowedColors.Contains(CardColor.Brown), "白名单＝灰/黄/中立");
            var subs = r.ExceptionRules[0].TargetSubCategories;
            Assert.IsTrue(subs.Contains("特工") && subs.Contains("媒体") && subs.Contains("互联网"),
                "例外＝特工/媒体/互联网");

            Assert.IsTrue(c.ValidateDeck(Deck(
                DeckCard("d_gray", CardColor.Gray), DeckCard("d_yellow", CardColor.Yellow),
                DeckCard("d_neutral", CardColor.Brown))), "灰/黄/中立的牌合法");
            Assert.IsTrue(c.ValidateDeck(Deck(DeckCard("d_red_agent", CardColor.Red, "特工"))),
                "★其他派系的**特工**牌按例外合法");
            Assert.IsFalse(c.ValidateDeck(Deck(DeckCard("d_blue_criminal", CardColor.Blue, "罪犯"))),
                "★其他派系且不是特工/媒体/互联网 ⇒ 违规");
        }

        /// <summary>
        /// 【NW07】MSWM03 冷山帮「非【黑】且非【中立】派系的牌不能超过 12 张」——**12／13 边界**。
        /// 白名单＝黑＋中立，`ExceptionMaxCount=12` ⇒ 违规牌（非黑非中立）数必须 ≤ 12。
        /// 判别力：上限写成 0（照抄 010/011 的口径）⇒ 11 张也红；写成 13 ⇒ 13 张反例不红。
        /// </summary>
        [Scenario("SCN-MSWM03-DECK-NONBLACK-LIMIT")]
        public void TestMSWM03_构筑非黑非中立不超过十二张()
        {
            var c = Load("MSWM03_lengshanbang");
            Assert.IsTrue(c.HasRestrictions, "MSWM03 必须声明构筑限制");
            var r = c.Restrictions[0];
            Assert.IsTrue(r.UseWhitelist, "白名单模式");
            Assert.AreEqual(12, r.ExceptionMaxCount, "「不能超过 12 张」");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Black) && r.AllowedColors.Contains(CardColor.Brown),
                "白名单＝黑/中立");

            Assert.IsTrue(c.ValidateDeck(Deck(DeckCard("d_black", CardColor.Black))), "黑牌合法");
            Assert.IsTrue(c.ValidateDeck(Deck(DeckCard("d_neutral", CardColor.Brown))), "中立牌合法");

            var twelve = new System.Collections.Generic.List<PlayerCardData>();
            for (int i = 0; i < 12; i++) twelve.Add(DeckCard("d_red" + i, CardColor.Red));
            Assert.IsTrue(c.ValidateDeck(twelve), "★12 张违规牌＝上限，合法");
            Assert.AreEqual(12, r.GetActualCount(twelve), "明细口径＝违规张数（UI 显示『当前 12 张 / 上限 12 张』）");

            twelve.Add(DeckCard("d_red12", CardColor.Red));
            Assert.IsFalse(c.ValidateDeck(twelve), "★13 张违规牌＝超限，必须判违规");
            Assert.AreEqual(13, r.GetActualCount(twelve), "明细口径＝违规张数 13");
        }

        /// <summary>
        /// 【NW07】MSWM04 梦魇主母「构筑时你的牌组中只能包含【紫】派系的牌」——白名单只有紫，
        /// 连**中立**都不许（区别于 01/02/03）。
        /// </summary>
        [Scenario("SCN-MSWM04-DECK-PURPLE-ONLY")]
        public void TestMSWM04_构筑只允许紫派系()
        {
            var c = Load("MSWM04_mengyanzhumu");
            Assert.IsTrue(c.HasRestrictions, "MSWM04 必须声明构筑限制");
            var r = c.Restrictions[0];
            Assert.IsTrue(r.UseWhitelist, "白名单模式");
            Assert.AreEqual(0, r.ExceptionMaxCount, "白名单外一张都不许");
            Assert.AreEqual(1, r.AllowedColors.Count, "白名单只有一项");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Purple), "白名单＝紫");

            Assert.IsTrue(c.ValidateDeck(Deck(DeckCard("d_purple", CardColor.Purple))), "紫牌合法");
            Assert.IsFalse(c.ValidateDeck(Deck(DeckCard("d_neutral", CardColor.Brown))),
                "★中立也不许（与 01/02/03 的『含中立』不同）");
            Assert.IsFalse(c.ValidateDeck(Deck(DeckCard("d_black", CardColor.Black))), "黑牌不合法");
        }

        [Scenario("SCN-MSWM01-ROOM-DECK-FACTION-EXEMPTION")]
        public void TestMSWM01_房间构筑接受跨派系例外且拒绝不符合例外的牌()
            => AssertRoomFactionExemption(Load("MSWM01_manniujiazu"), "LC004");

        [Scenario("SCN-MSWM02-ROOM-DECK-FACTION-EXEMPTION")]
        public void TestMSWM02_房间构筑接受跨派系例外且拒绝不符合例外的牌()
            => AssertRoomFactionExemption(Load("MSWM02_gongzhonganquanweiyuanhui"), "JC016");

        private static void AssertRoomFactionExemption(CouncilCardData council, string exemptCardId)
        {
            var yellow = RoomDeckCards(CardColor.Yellow, council).Take(17).ToArray();
            Assert.AreEqual(17, yellow.Length);
            var entries = yellow.Take(16).Select(card => (card, 3)).ToList();
            entries.Add((yellow[16], 1));
            var exempt = ChoiceSpecTextSource.LoadByCardId(exemptCardId);
            Assert.IsNotNull(exempt);
            entries.Add((exempt, 1));
            AssertRoomDeck(council, entries, true);
            var forbidden = RoomDeckCards(CardColor.Red, council).First();
            entries[17] = (forbidden, 1);
            AssertRoomDeck(council, entries, false);
        }

        [Scenario("SCN-MSWM03-ROOM-DECK-COUNTS-COPIES")]
        public void TestMSWM03_房间构筑校验按份数展开十二与十三()
        {
            var council = Load("MSWM03_lengshanbang");
            var neutral = ChoiceSpecTextSource.LoadByCardId("JC125");
            var red = RoomDeckCards(CardColor.Red, council).Take(5).ToArray();
            Assert.AreEqual(5, red.Length);
            foreach (int outside in new[] { 12, 13 })
            {
                var entries = red.Take(4).Select(c => (c, 3)).ToList();
                if (outside == 13) entries.Add((red[4], 1));
                entries.Add((neutral, 50 - outside));
                AssertRoomDeck(council, entries, outside == 12);
            }
        }

        [Scenario("SCN-MSWM04-ROOM-DECK-PURPLE-ONLY")]
        public void TestMSWM04_房间构筑校验允许全紫并拒绝一张中立()
        {
            var council = Load("MSWM04_mengyanzhumu");
            var purple = RoomDeckCards(CardColor.Purple, council).Take(17).ToArray();
            Assert.AreEqual(17, purple.Length);
            var entries = purple.Take(16).Select(c => (c, 3)).ToList();
            entries.Add((purple[16], 2));
            AssertRoomDeck(council, entries, true);
            entries[16] = (purple[16], 1);
            entries.Add((ChoiceSpecTextSource.LoadByCardId("JC125"), 1));
            AssertRoomDeck(council, entries, false);
        }

        private static System.Collections.Generic.IEnumerable<PlayerCardData> RoomDeckCards(CardColor color, CouncilCardData council)
            => new[] { ("JC", 135), ("WM", 100), ("JZ", 77) }
                .SelectMany(pack => Enumerable.Range(1, pack.Item2)
                    .Select(n => ChoiceSpecTextSource.LoadByCardId($"{pack.Item1}{n:000}")))
                .Where(c => c != null && !c.IsUnique && c.Colors.Count == 1 && c.Colors.Contains(color)
                    && CardCouncilRestriction.Describe(new[] { c }, new[] { council }).Count == 0)
                .GroupBy(c => c.CardName).Select(g => g.First());

        private static void AssertRoomDeck(CouncilCardData council,
            System.Collections.Generic.IEnumerable<(PlayerCardData Card, int Copies)> cards, bool expected)
        {
            var deck = System.Text.Json.JsonSerializer.Serialize(new
            {
                deckName = "秘社构筑边界",
                cards = cards.Select(e => new { templatePath = e.Card.ResourcePath, copies = e.Copies }).ToArray(),
                councils = new[] { new { templatePath = council.ResourcePath, copies = 1 } }
            });
            bool valid = new Script.Net.Godot.GameDeckValidator().Validate(deck, null,
                out _, out _, out int count, out string error);
            Assert.AreEqual(50, count, error);
            Assert.AreEqual(expected, valid, error);
            if (!expected) Assert.IsTrue(error.Contains(council.CardName) && error.Contains("构筑限制"), error);
        }

    }
}
