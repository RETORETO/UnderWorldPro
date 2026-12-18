using System.Collections.Generic;
using System.Reflection;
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
    /// 【BH 第三批·T-IMPL-BH-B2】覆盖 2 项既有引擎缺陷修复 + 9 张 BH 卡正反用例（零 `AnswerOldest()`）：
    ///  · 缺陷修复 1：`TurnManager.GetValidTargetUidsForTrigger` 仅对机动（`ManeuverTrigger`）或显式
    ///    `AreaTargetExcludesCardArea` 排除来源所在地区，普通 `NeedsAreaTarget` 触发包含来源所在地区；
    ///  · 缺陷修复 2：`EffectEngine.SealFromHandViaGatewayAsync` 在空手牌 / 空筛选候选 / 玩家取消分支补调
    ///    `MarkActionIneffective`，保障后续 `ThenDependent` 从属段正确跳过；
    ///  · BH018 异化鳄龟（隐匿 / 袭击1 / 不能被装备结附 / 含自身 `IncludeSelf` 持续授予［黑眼］［黑星］ / 快速弃「鲜血」潜伏）；
    ///  · BH020 计划：避世密约（秘密计划背面 `DisableWhenPlanFaceDown` 隐秘对抗加成失效、正面 +2 / 达成推进3 牺牲不取目标潜伏 0～3 个本方角色含屏障）；
    ///  · BH030 引咎辞职（快速行动指定目标敌方玩家，敌方自选角色潜伏 + 独立获得 1 名誉点；无角色仍得 1 名誉点）；
    ///  · BH033 物种管控中心（结附本方秘社；强制旁观进场：印刷费用 > 操控者资产数时牺牲本卡然后消灭该角色含屏障；费用≤资产不触发；响应离场阻断消灭）；
    ///  · BH034 思维同步仪（结附敌方角色；`AttachAndRegister` 进场触发宿主上下文；模式1 放锁定+抓1；模式2 无锁定不夺控、有锁定夺控直至离场且夺控后不脱落）；
    ///  · BH037 赛伊拉的运势风暴（手牌≥4 隐秘 +3；行动弃全部手牌抓等量；有【隐秘】独立额外抓 1 张；0 手牌仍抓额外 1 张）；
    ///  · BH039 运河畔的流浪儿（秘社每【隐秘】+1［白眼］；从死亡/弃牌/磨牌任意入墓且操控副名「圣甲虫产业」附属时于目标地区放本方势力标志）；
    ///  · BH050 摩登女郎（进场选目标角色含自身/附属/本方秘社，拒绝敌方秘社；展示牌库顶确认后可选封印；每封印在其上 +1［黑眼］；空牌库不问封印）；
    ///  · BH053 晨光熹微（不能被响应；横置全场双方暗藏者；本回合禁付费/效果现身但不禁潜伏；回合末清理恢复现身）。
    /// </summary>
    public class BhThirdBatchTests : TestRunner
    {
        private static GameInitializer NewGame(int areas = 2, bool withCoreAreas = false)
        {
            var g = new GameInitializer { DebugSeed = 20261206 };
            if (withCoreAreas)
            {
                g.P1DeckOverride = BqCoreAreaTests.ShoggothDeck();
                g.P2DeckOverride = BqCoreAreaTests.ShoggothDeck();
            }
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            for (int pid = 1; pid <= 2; pid++)
            {
                for (int i = 0; i < 8; i++)
                {
                    var t = JzWmFixture.Probe($"bh3-asset-{pid}-{i}");
                    foreach (CardColor c in System.Enum.GetValues(typeof(CardColor)))
                        t.Colors.Add(c);
                    var inst = g.CardManager.CreateCardInstance(t, pid);
                    g.ZoneManager.MoveToAsset(inst, pid);
                }
            }
            g.TurnManager.FirstPlayerId = 1;
            g.PlayerManager.SetFirstPlayer(1);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static PlayerCardData LoadCard(string pack, string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            Cards.Effects.PlayerCards.BH.BHEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/{pack}/{uid}.tres");
            Assert.IsNotNull(tmpl, $"应加载玩家卡资源：{pack}/{uid}");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            Assert.IsNotNull(tmpl, "卡模板不能为空");
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            Assert.IsTrue(false, $"缺少预期效果：{effectId}");
            return null;
        }

        private static CardInstance CouncilOf(GameInitializer g, int pid)
        {
            var list = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, pid);
            Assert.IsTrue(list != null && list.Count > 0, $"玩家{pid} 应有秘社在场");
            return list[0];
        }

        private static void ClearHand(GameInitializer g, int pid)
        {
            foreach (var c in new List<CardInstance>(g.CardManager.GetHandCardsByOwner(pid)))
                g.ZoneManager.MoveToGraveyard(c, pid);
        }

        private static void ClearDeck(GameInitializer g, int pid)
        {
            foreach (var c in new List<CardInstance>(g.TurnManager.GetDeckOf(pid)))
                g.TurnManager.RemoveCardFromDeckOf(pid, c);
        }

        private static void ClearAssets(GameInitializer g, int pid)
        {
            foreach (var c in new List<CardInstance>(g.ZoneManager.GetZoneCards(CardZone.AssetZone, pid)))
                g.ZoneManager.MoveToGraveyard(c, pid);
        }

        private static CardInstance PutOnDeckTop(GameInitializer g, int pid, PlayerCardData tmpl)
        {
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static PlayerCardData CharacterProbe(string uid, string name = null, int cost = 1,
            int inv = 0, int str = 1, int pow = 0, int def = 2, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name ?? uid,
                Cost = cost,
                Investigation = inv,
                Strength = str,
                Power = pow,
                Defense = def,
                CategoryFlag = CardCategory.Character,
                Colors = new Array<CardColor> { CardColor.Brown },
                _effectsInjected = true,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static PlayerCardData AttachmentProbe(string uid, string name = null, int cost = 1,
            string subCardName = "", params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name ?? uid,
                SubCardName = subCardName,
                Cost = cost,
                Defense = -1,
                CategoryFlag = CardCategory.Attachment,
                Colors = new Array<CardColor> { CardColor.Brown },
                _effectsInjected = true,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static PlayerCardData SorceryProbe(string uid, string name = null, int cost = 1, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name ?? uid,
                Cost = cost,
                Defense = -1,
                CategoryFlag = CardCategory.Sorcery,
                Colors = new Array<CardColor> { CardColor.Brown },
                _effectsInjected = true,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static List<string> InvokeValidAreaTargetsForTrigger(GameInitializer g, StackEffectInstance trigger)
        {
            var mi = typeof(TurnManager).GetMethod("GetValidTargetUidsForTrigger",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(mi, "TurnManager 应存在 GetValidTargetUidsForTrigger");
            return (List<string>)mi.Invoke(g.TurnManager, new object[] { trigger });
        }

        private static int ConditionalSecretBonusOf(GameInitializer g, CardInstance shown)
        {
            var mi = typeof(EffectEngine).GetMethod("ConditionalSecretOf",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(mi, "EffectEngine 应存在 ConditionalSecretOf");
            return (int)mi.Invoke(g.EffectEngine, new object[] { shown, false });
        }

        // ==================== 1. 引擎缺陷修复 1：GetValidTargetUidsForTrigger ====================

        public void TestFix1_普通NeedsAreaTarget触发包含自身地区_机动与Excludes仍排除自身地区()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            string a1 = JzWmFixture.Area(g, 1);
            var src = JzWmFixture.Field(g, CharacterProbe("fix1-src"), 1, 0);

            // ① 普通 NeedsAreaTarget 触发（如 BQ006 / BH039）应包含来源所在地区 a0
            var normalEff = new EffectData
            {
                EffectId = "FIX1_NormalAreaTrigger",
                Timing = EffectTiming.EnterTrigger,
                NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
            };
            var normalInst = new StackEffectInstance
            {
                Source = src,
                EffectDataRef = normalEff,
                IsAreaTarget = true,
            };
            var normalAreas = InvokeValidAreaTargetsForTrigger(g, normalInst);
            Assert.IsTrue(normalAreas.Contains(a0), "普通 NeedsAreaTarget 触发必须允许选择来源所在地区 a0");
            Assert.IsTrue(normalAreas.Contains(a1), "普通 NeedsAreaTarget 触发必须包含其他合法地区 a1");

            // ② 机动触发（ManeuverTrigger）仍必须排除来源所在地区 a0
            var maneuverEff = new EffectData
            {
                EffectId = "FIX1_Maneuver",
                Timing = EffectTiming.ManeuverTrigger,
                NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
            };
            var maneuverInst = new StackEffectInstance
            {
                Source = src,
                EffectDataRef = maneuverEff,
                IsAreaTarget = true,
            };
            var maneuverAreas = InvokeValidAreaTargetsForTrigger(g, maneuverInst);
            Assert.IsFalse(maneuverAreas.Contains(a0), "机动触发必须排除来源所在地区 a0");
            Assert.IsTrue(maneuverAreas.Contains(a1), "机动触发应保留其他地区 a1");

            // ③ 显式 AreaTargetExcludesCardArea 触发也必须排除来源所在地区 a0
            var exclEff = new EffectData
            {
                EffectId = "FIX1_ExcludesOwn",
                Timing = EffectTiming.EnterTrigger,
                NeedsAreaTarget = true,
                AreaTargetExcludesCardArea = true,
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
            };
            var exclInst = new StackEffectInstance
            {
                Source = src,
                EffectDataRef = exclEff,
                IsAreaTarget = true,
            };
            var exclAreas = InvokeValidAreaTargetsForTrigger(g, exclInst);
            Assert.IsFalse(exclAreas.Contains(a0), "显式 AreaTargetExcludesCardArea 触发必须排除来源所在地区 a0");
            Assert.IsTrue(exclAreas.Contains(a1), "显式 AreaTargetExcludesCardArea 触发应保留其他地区 a1");
        }

        // ==================== 2. 引擎缺陷修复 2：SealFromHandViaGatewayAsync ====================

        public void TestFix2_联机手牌封印空手空筛选或取消均阻断ThenDependent_选牌成功才放行()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var host = JzWmFixture.Field(g, CharacterProbe("fix2-host"), 1, 0);

            var sealThenDraw = new EffectData
            {
                EffectId = "FIX2_SealHandThenDraw",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "手牌", "自身", "", "子类别:梦境" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        ThenDependent = true,
                    },
                },
            };

            // 准备牌库，用于验证 Draw 是否被阻断
            ClearDeck(g, 1);
            PutOnDeckTop(g, 1, CharacterProbe("fix2-deck-1"));
            PutOnDeckTop(g, 1, CharacterProbe("fix2-deck-2"));

            // ① 空手牌 → 阻断 ThenDependent（不抓牌）
            ClearHand(g, 1);
            int deckBefore = g.TurnManager.GetDeckOf(1).Count;
            g.EffectEngine.ResolveEffect(sealThenDraw, host, null);
            Assert.AreEqual(0, gw.PendingCount, "空手牌不应弹出选牌窗");
            Assert.AreEqual(deckBefore, g.TurnManager.GetDeckOf(1).Count, "空手牌时 Seal 应标记无效并阻断 ThenDependent 抓牌");

            // ② 手牌存在但不满足筛选（非梦境）→ 阻断 ThenDependent（不抓牌）
            var nonDream = g.CardManager.CreateCardInstance(CharacterProbe("fix2-nondream", subs: new[] { "人类" }), 1);
            g.ZoneManager.MoveToHand(nonDream, 1);
            g.EffectEngine.ResolveEffect(sealThenDraw, host, null);
            Assert.AreEqual(0, gw.PendingCount, "空筛选候选不应弹出选牌窗");
            Assert.AreEqual(deckBefore, g.TurnManager.GetDeckOf(1).Count, "空筛选候选时 Seal 应标记无效并阻断 ThenDependent 抓牌");

            // ③ 有合格梦境手牌但玩家取消 → 阻断 ThenDependent（不抓牌）
            var dream = g.CardManager.CreateCardInstance(CharacterProbe("fix2-dream", subs: new[] { "梦境" }), 1);
            g.ZoneManager.MoveToHand(dream, 1);
            g.EffectEngine.ResolveEffect(sealThenDraw, host, null);
            Assert.AreEqual(1, gw.PendingCount, "有合格候选时应弹出 SelectHandCard 窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0).RequestKind);
            gw.CancelAt(0);
            Assert.AreEqual(0, host.SealedCards.Count, "取消后不应封印");
            Assert.AreEqual(deckBefore, g.TurnManager.GetDeckOf(1).Count, "取消后 Seal 应标记无效并阻断 ThenDependent 抓牌");

            // ④ 正常选中梦境手牌 → 封印成功并放行 ThenDependent 抓 1 张
            g.EffectEngine.ResolveEffect(sealThenDraw, host, null);
            Assert.AreEqual(1, gw.PendingCount);
            gw.AnswerAt(0, dream.UID);
            Assert.AreEqual(1, host.SealedCards.Count, "应成功封印梦境牌到宿主上");
            Assert.AreEqual(deckBefore - 1, g.TurnManager.GetDeckOf(1).Count, "封印成功后 ThenDependent 抓 1 张应执行");
        }

        // ==================== 3. BH018 异化鳄龟 ====================

        [Scenario("SCN-BH018-LOCAL-FRIENDLY-MAGE-OR-VAMPIRE")]
        public void TestBH018_隐匿不可装备结附_含自身持续加成与弃鲜血潜伏()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadCard("BH", "BH018_yihuaegui");

            // ① 隐匿：从手牌付费正面打出应被拦
            var inHand = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(inHand, 1);
            Assert.IsTrue(inHand.HasActiveKeyword("隐匿"), "异化鳄龟应具有隐匿关键字");
            Assert.IsFalse(g.TurnManager.PlayCard(1, inHand.UID, a0), "隐匿角色不能从手牌付费正面打出到争夺区");

            // ② 落地争夺区：检查「不能被装备结附」
            var turtle = JzWmFixture.Field(g, tmpl, 1, 0);
            var equip = g.CardManager.CreateCardInstance(AttachmentProbe("bh018-equip", subs: new[] { "装备" }), 1);
            var state = g.CardManager.CreateCardInstance(AttachmentProbe("bh018-state", subs: new[] { "状态" }), 1);
            Assert.IsTrue(EffectEngine.IsAttachmentBlocked(equip, turtle), "异化鳄龟不能被装备结附");
            Assert.IsFalse(EffectEngine.IsAttachmentBlocked(state, turtle), "非装备附属不应被异化鳄龟阻拦");

            // ③ 持续：无本方法师/吸血鬼时，调查=0、势力=0
            Assert.AreEqual(0, turtle.CurrentInvestigation, "初始无本方法师/吸血鬼时调查应为 0");
            Assert.AreEqual(0, turtle.CurrentPower, "初始无本方法师/吸血鬼时势力应为 0");

            // 敌方法师在同地区 + 本方法师在异区 → 均不满足
            JzWmFixture.Field(g, CharacterProbe("bh018-enemy-mage", subs: new[] { "法师" }), 2, 0);
            JzWmFixture.Field(g, CharacterProbe("bh018-other-mage", subs: new[] { "法师" }), 1, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(0, turtle.CurrentInvestigation, "敌方法师或外区本方法师不应触发异化鳄龟加成");
            Assert.AreEqual(0, turtle.CurrentPower);

            // 本地区本方吸血鬼进场 → 获得［黑眼］［黑星］
            var vamp = JzWmFixture.Field(g, CharacterProbe("bh018-vamp", subs: new[] { "吸血鬼" }), 1, 0);
            Assert.AreEqual(1, turtle.CurrentInvestigation, "本地区有本方吸血鬼时应 +1 调查［黑眼］");
            Assert.AreEqual(1, turtle.CurrentPower, "本地区有本方吸血鬼时应 +1 势力［黑星］");

            // 再加一名本地区本方法师 → AnyOf 不翻倍
            var mage = JzWmFixture.Field(g, CharacterProbe("bh018-mage", subs: new[] { "法师" }), 1, 0);
            Assert.AreEqual(1, turtle.CurrentInvestigation, "同时有法师和吸血鬼时加成不得翻倍");
            Assert.AreEqual(1, turtle.CurrentPower);

            // 移走法师与吸血鬼，改为授予异化鳄龟自身「法师」类别 → IncludeSelf=true 仍满足
            g.ZoneManager.MoveToGraveyard(vamp, 1);
            g.ZoneManager.MoveToGraveyard(mage, 1);
            Assert.AreEqual(0, turtle.CurrentInvestigation, "同伴离场后加成应撤销");
            turtle.Grant("SubCategory", "法师", 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(1, turtle.CurrentInvestigation, "IncludeSelf=true：自身成为本方法师角色时应满足持续前提");
            Assert.AreEqual(1, turtle.CurrentPower);

            // ④ 快速行动，弃一张名为「鲜血」的牌：潜伏
            var quickEff = FindEffect(tmpl, "BH018_5_QuickDiscardBloodLatent");
            ClearHand(g, 1);
            var fakeBlood = g.CardManager.CreateCardInstance(SorceryProbe("bh018-fake", "鲜血之刃"), 1);
            g.ZoneManager.MoveToHand(fakeBlood, 1);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(turtle, quickEff, null),
                "手牌只有「鲜血之刃」（非精确名称「鲜血」）时不得发动快速潜伏");

            var realBlood = g.CardManager.CreateCardInstance(SorceryProbe("bh018-blood", "鲜血"), 1);
            g.ZoneManager.MoveToHand(realBlood, 1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(turtle, quickEff, null, -1, null, null, null, null,
                new List<string> { realBlood.UID }), "弃置精确名称为「鲜血」的手牌应可发动潜伏");
            Assert.AreEqual(CardZone.Graveyard, realBlood.CurrentZone, "代价牌「鲜血」应在入堆叠前弃入墓地");
            JzWmFixture.Settle(g);
            Assert.IsTrue(turtle.IsCovert, "结算后异化鳄龟应翻面潜伏为暗藏者");
        }

        // ==================== 4. BH020 计划：避世密约 ====================

        [Scenario("SCN-BH020-PLAN-FACE-DUEL-BONUS")]
        public void TestBH020_实卡隐秘对抗中仅正面的计划为吸血鬼与阴谋加二()
        {
            foreach (bool faceDown in new[] { true, false })
            {
                var g = NewGame();
                var council = CouncilOf(g, 1);
                var plan = BtFixture.Hand(g, "BH020_jihuabishimiyue");
                Assert.IsTrue(g.TurnManager.PlayCard(1, plan.UID, targetCardUid: council.UID, playFaceDown: faceDown),
                    g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                Assert.AreEqual(council, plan.AttachedTo);
                Assert.AreEqual(faceDown, SecretPlanRule.IsFaceDown(plan));

                var gw = TestGateway.InstallAny(g, new PendingGateway());
                foreach (var (first, second, matches) in new[]
                {
                    ("BH016_duoluoshenfu", "BH001_xunilangyouzhe", true), // 2 对 3
                    ("BH020_jihuabishimiyue", "BH013_xingyedejueyi", true), // 1 对 2
                    ("BH007_quanjishou", "BH013_xingyedejueyi", false), // 1 对 2
                })
                {
                    var shown = new[] { BtFixture.Hand(g, first), BtFixture.Hand(g, second, 2) };
                    var duel = BtFixture.Hand(g, "WM083_yinmiduikang");
                    g.TurnManager.PriorityPlayerId = 1;
                    Assert.IsTrue(g.TurnManager.PlayCard(1, duel.UID), g.TurnManager.LastPlayDenyReason);
                    JzWmFixture.Settle(g);
                    foreach (var card in shown)
                    {
                        var pick = gw.PendingRequestAt(0);
                        Assert.IsNotNull(pick);
                        Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, pick.RequestKind);
                        Assert.AreEqual(card.OwnerId, pick.PlayerId);
                        Assert.IsTrue(pick.OptionUids.Contains(card.UID));
                        gw.AnswerAt(0, card.UID);
                    }
                    var reward = gw.PendingRequestAt(0);
                    Assert.IsNotNull(reward);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward.RequestKind);
                    Assert.AreEqual(!faceDown && matches ? 1 : 2, reward.PlayerId, $"{first} 对 {second}，计划背面={faceDown}");
                    gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                    JzWmFixture.Settle(g);
                    Assert.AreEqual(0, gw.PendingCount);
                    Assert.IsFalse(g.TurnManager.IsAtomicLocked);
                }
            }
        }

        [Scenario("SCN-BH020-ADVANCE-THREE-SACRIFICE-LATENT")]
        public void TestBH020_推进3牺牲潜伏至多3个含0选与屏障()
        {
            var g = NewGame();
            var tmpl = LoadCard("BH", "BH020_jihuabishimiyue");
            Assert.IsTrue(tmpl.SecretPlan, "BH020 应为秘密计划");
            Assert.IsFalse(tmpl.SecretPlanNeedsCovertMark, "BH020 为普通秘密计划（非【隐秘】秘密计划）");
            Assert.IsTrue(tmpl.CanAdvance, "BH020 应可推进");

            var council = CouncilOf(g, 1);
            var plan = BtFixture.Hand(g, "BH020_jihuabishimiyue");
            Assert.IsFalse(g.TurnManager.PlayCard(1, plan.UID, targetCardUid: CouncilOf(g, 2).UID, playFaceDown: true));
            Assert.IsTrue(g.TurnManager.PlayCard(1, plan.UID, targetCardUid: council.UID, playFaceDown: true), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(council, plan.AttachedTo);
            Assert.IsTrue(SecretPlanRule.IsFaceDown(plan));

            // ② 推进不足 3：不可发动牺牲潜伏
            var sacEff = FindEffect(tmpl, "BH020_3_QuickSacrificeLatentUpTo3");
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.AdvancePlan(1, plan.UID, out string first), first);
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.AdvancePlan(1, plan.UID, out string second), second);
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(g.EffectEngine.ActivateAbility(plan, sacEff, null), "推进仅 2 时不得发动 BH020 快速牺牲能力");
            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone);

            // 推进达到 3 + 联机选 2 个（其中 1 个带屏障，且允许选 0 个）
            Assert.IsTrue(g.TurnManager.AdvancePlan(1, plan.UID, out string third), third);
            g.TurnManager.PriorityPlayerId = 1;
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var c1 = JzWmFixture.Field(g, CharacterProbe("bh020-c1"), 1, 0);
            var c2 = JzWmFixture.Field(g, CharacterProbe("bh020-c2"), 1, 0);
            c2.Grant("Keyword", "屏障", 1);
            var c3 = JzWmFixture.Field(g, CharacterProbe("bh020-c3"), 1, 0);
            var enemy = JzWmFixture.Field(g, CharacterProbe("bh020-e1"), 2, 0);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(plan, sacEff, null), "推进达成 3 应可发动牺牲能力");
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone, "发动代价应将计划牺牲进墓地");
            JzWmFixture.Settle(g);

            Assert.AreEqual(1, gw.PendingCount, "结算时应弹出 FieldMultiPick 窗选择至多 3 个本方角色");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.FieldMultiPick, req.RequestKind);
            Assert.AreEqual(0, req.MultiMinCards, "允许选 0 个本方角色（C-BH020）");
            Assert.AreEqual(3, req.MultiMaxCards);
            Assert.IsFalse(req.OptionUids.Contains(enemy.UID), "敌方角色不得进入候选");
            Assert.IsTrue(req.OptionUids.Contains(c2.UID), "不取目标：带屏障的本方角色应在候选中");
            gw.AnswerManyAt(0, c1.UID, c2.UID);

            Assert.IsTrue(c1.IsCovert, "选中的 c1 应潜伏");
            Assert.IsTrue(c2.IsCovert, "选中的带屏障 c2 应潜伏");
            Assert.IsFalse(c3.IsCovert, "未选中的 c3 应保持正面");
            Assert.IsFalse(enemy.IsCovert, "敌方角色不受影响");

            // ③ 再测一次选择 0 个（合法无副作用）
            var plan2 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(plan2, council);
            g.CardManager.AddCounter(plan2, "推进标志", 3);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(plan2, sacEff, null));
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount);
            gw.AnswerManyAt(0); // 选 0 个
            Assert.IsFalse(c3.IsCovert, "选择 0 个时剩余正面角色不应潜伏");
            Assert.AreEqual(0, gw.PendingCount);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BH021-ENTER-TIME-AND-OWN-CORE-REST-ON-DEATH")]
        public void TestBH021_进场获两个时间标志且仅自身死亡移除本方核心休整()
        {
            var g = NewGame(withCoreAreas: true);
            string area = JzWmFixture.Area(g);
            var gateway = TestGateway.InstallAny(g, new PendingGateway());
            var ourCore = g.ZoneManager.GetCoreCharacter(1);
            var opposingCore = g.ZoneManager.GetCoreCharacter(2);

            foreach (var core in new[] { ourCore, opposingCore, ourCore })
            {
                Assert.IsNotNull(core);
                Assert.IsTrue(g.CardManager.MoveCardToArea(core, area));
                Assert.IsTrue(g.CardManager.DestroyInstance(core, 3 - core.OwnerId));
                gateway.AnswerAt(0, TurnManager.ReturnCoreUid);
                JzWmFixture.Settle(g);
            }
            Assert.AreEqual(2, g.ZoneManager.GetCoreRestMarks(1));
            Assert.AreEqual(1, g.ZoneManager.GetCoreRestMarks(2));

            CardInstance EnterClockwork(bool playNormally = true)
            {
                var card = BtFixture.Hand(g, "BH021_fatiao");
                if (playNormally)
                {
                    g.TurnManager.PriorityPlayerId = 1;
                    Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
                }
                else Assert.IsTrue(g.CardManager.MoveCardToArea(card, area));
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AreaZone, card.CurrentZone);
                Assert.AreEqual(2, card.Counters[GameMarkers.Time]);
                return card;
            }

            var clockwork = EnterClockwork();
            var other = JzWmFixture.Field(g, CharacterProbe("bh021-other-death"), 1);
            Assert.IsTrue(g.CardManager.DestroyInstance(other, 2));
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.ZoneManager.GetCoreRestMarks(1));
            g.ZoneManager.MoveToHand(clockwork, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.ZoneManager.GetCoreRestMarks(1));

            foreach (var (expectedRest, playNormally) in new[] { (1, true), (0, true), (0, false) })
            {
                Assert.IsTrue(g.CardManager.DestroyInstance(EnterClockwork(playNormally), 2));
                JzWmFixture.Settle(g);
                Assert.AreEqual(expectedRest, g.ZoneManager.GetCoreRestMarks(1));
                Assert.AreEqual(1, g.ZoneManager.GetCoreRestMarks(2));
            }
            Assert.AreEqual(CardZone.CoreZone, ourCore.CurrentZone);
            Assert.AreEqual(CardZone.CoreZone, opposingCore.CurrentZone);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BH024-DUEL-AND-INDEPENDENT-TARGETS")]
        public void TestBH024_两个目标在打出时锁定_红牌胜出毁区且单目标丢失不挡另一段()
        {
            foreach (var (red, loseCard, loseArea, useAttachment) in new[]
                     { (true, false, false, false), (true, true, false, false), (true, false, true, false), (false, false, false, true) })
            {
                var g = NewGame();
                string area = JzWmFixture.Area(g, 1);
                var target = JzWmFixture.Field(g, CharacterProbe("bh024-target"), 2, 0);
                if (useAttachment)
                {
                    var attachment = g.CardManager.CreateCardInstance(AttachmentProbe("bh024-attachment"), 2);
                    g.ZoneManager.AttachAndRegister(attachment, target);
                    target = attachment;
                }
                var spell = BtFixture.Hand(g, "BH024_yuguodeshijianliu");
                CouncilMarks.Add(CouncilOf(g, 1), g.CardManager, CouncilMarks.Exposed, 1);
                Assert.IsFalse(g.TurnManager.EstablishAsset(1, spell.UID));
                CouncilMarks.Remove(CouncilOf(g, 1), g.CardManager, CouncilMarks.Exposed, 1);
                var show1 = CharacterProbe("bh024-shown1", cost: 1);
                if (red) show1.Colors.Add(CardColor.Red);
                var p1 = g.CardManager.CreateCardInstance(show1, 1);
                var p2 = g.CardManager.CreateCardInstance(CharacterProbe("bh024-shown2", cost: 2), 2);
                g.ZoneManager.MoveToHand(p1, 1);
                g.ZoneManager.MoveToHand(p2, 2);
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: target.UID), "缺地区不得打出");
                Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, targetUid: area), "缺角色或附属不得打出");
                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetUid: area, targetCardUid: target.UID),
                    g.TurnManager.LastPlayDenyReason);
                if (loseCard) g.ZoneManager.MoveToGraveyard(target, 2);
                if (loseArea)
                {
                    string replacement = WorldDeckManager.AreaNumberOf(g.WorldDeckManager.GetAllAreas()[0].AreaTemplate.UID);
                    Assert.IsTrue(g.AreaManager.TryReplaceAreaCard(2, replacement, g.WorldDeckManager, out string error), error);
                    Assert.AreEqual(0, g.AreaManager.GetSlotIndex(area));
                }
                JzWmFixture.Settle(g);
                AnswerDuel(gw, p1, p2, red ? 1 : 2);
                JzWmFixture.Settle(g);

                Assert.AreEqual(red && !loseArea, g.AreaManager.IsAreaDestroyed(area), "只在本次赢得隐秘对抗时毁灭仍在场的指定地区");
                if (loseArea) Assert.IsFalse(g.AreaManager.IsAreaDestroyed(JzWmFixture.Area(g, 1)), "不得毁灭同槽位的新地区");
                Assert.AreEqual(loseCard ? 0 : 2, target.Counters.TryGetValue(GameMarkers.Time, out int marks) ? marks : 0);
                Assert.AreEqual(0, gw.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH051-DUEL-TOP-SEVEN-SEAL-ONE-OR-TWO")]
        public void TestBH051_星空牌胜出封两张在同一目标_落败封一张且仅范围内余牌置底()
        {
            foreach (bool star in new[] { false, true })
            {
                var g = NewGame();
                ClearDeck(g, 1);
                var deck = new List<CardInstance>();
                for (int i = 8; i >= 0; i--)
                    deck.Insert(0, PutOnDeckTop(g, 1, CharacterProbe($"bh051-deck-{i}")));
                var duelTop = PutOnDeckTop(g, 1, CharacterProbe("bh051-duel-top"));
                var host = CouncilOf(g, 1);
                var spell = BtFixture.Hand(g, "BH051_yuanchulieyanzengli");
                var show1 = CharacterProbe("bh051-shown1", cost: 1);
                if (star) show1.MagicDomains.Add(MagicDomain.Star);
                var p1 = g.CardManager.CreateCardInstance(show1, 1);
                var p2 = g.CardManager.CreateCardInstance(CharacterProbe("bh051-shown2", cost: 2), 2);
                g.ZoneManager.MoveToHand(p1, 1);
                g.ZoneManager.MoveToHand(p2, 2);
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: CouncilOf(g, 2).UID));
                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: host.UID), g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                AnswerDuel(gw, p1, p2, star ? 1 : 2);
                Assert.AreEqual(CardZone.Hand, duelTop.CurrentZone, "隐秘对抗先将牌库顶置入手牌");
                var search = gw.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, search?.RequestKind);
                Assert.AreEqual(7, search.OptionUids.Count);
                Assert.AreEqual(star ? 2 : 1, search.SelectMin);
                Assert.IsFalse(search.OptionUids.Contains(deck[7].UID), "只可在对抗后的牌库顶七张中找牌");
                Assert.IsFalse(search.OptionUids.Contains(p1.UID));
                if (star) gw.AnswerManyAt(0, deck[5].UID, deck[3].UID);
                else gw.AnswerAt(0, deck[5].UID);
                JzWmFixture.Settle(g);

                Assert.AreEqual(star ? 2 : 1, host.SealedCards.Count);
                Assert.AreEqual(host, deck[5].SealedBy);
                Assert.AreEqual(star ? CardZone.SealedZone : CardZone.Deck, deck[3].CurrentZone);
                if (star) Assert.AreEqual(host, deck[3].SealedBy);
                Assert.AreEqual(deck[7], g.TurnManager.GetDeckOf(1)[0]);
                Assert.AreEqual(deck[8], g.TurnManager.GetDeckOf(1)[1]);
                Assert.AreEqual(0, gw.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH051-LOST-HOST-CANCELS-DUEL-AND-SEARCH")]
        public void TestBH051_原目标结算前离场则隐秘对抗和检索均不发生()
        {
            var g = NewGame();
            var host = JzWmFixture.Field(g, CharacterProbe("bh051-lost-target"), 2, 0);
            var spell = BtFixture.Hand(g, "BH051_yuanchulieyanzengli");
            var deckTop = PutOnDeckTop(g, 1, CharacterProbe("bh051-lost-top"));
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: host.UID), g.TurnManager.LastPlayDenyReason);
            g.ZoneManager.MoveToGraveyard(host, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.AreEqual(deckTop, g.TurnManager.GetDeckOf(1)[0]);
            Assert.AreEqual(0, gw.PendingCount);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BH058-PLAY-TASK-AREA-MOVE-COVERT-AND-WIN")]
        public void TestBH058_原牌新建末位地区并移动暗藏者_三势力赢取一分且销槽()
        {
            foreach (bool accept in new[] { false, true })
            {
                var g = NewGame(3);
                var task = BtFixture.Hand(g, "BH058_huangjiaojiayouzhan");
                var ownCovert = JzWmFixture.Field(g, CharacterProbe("bh058-own-covert"), 1);
                var enemyCovert = JzWmFixture.Field(g, CharacterProbe("bh058-enemy-covert"), 2);
                var faceUp = JzWmFixture.Field(g, CharacterProbe("bh058-own-faceup"), 1);
                ownCovert.SetCovert(true);
                enemyCovert.SetCovert(true);
                string oldArea = ownCovert.ZoneDetailId;
                int oldVersion = ownCovert.VersionId;
                var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
                int mana = g.PlayerManager.GetAvailableMana(1);

                var router = new Script.Net.Godot.GodotIntentRouter(g.PlayerActionService, g.CardManager);
                Assert.IsTrue(router.PlayCard(1, task.UID, null, null, out string error), error);
                Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(CardZone.Stack, task.CurrentZone);
                Assert.AreEqual(3, g.AreaManager.GetOrderedAreaUids().Count);
                JzWmFixture.Settle(g);
                Assert.IsTrue(ReferenceEquals(task, g.AreaManager.GetAreaInstance(task.UID)));
                Assert.AreEqual(CardZone.AreaZone, task.CurrentZone);
                Assert.AreEqual(4, g.AreaManager.GetSlotIndex(task.UID));
                Assert.AreEqual(3, task.AreaTemplate.RequiredPower);
                Assert.AreEqual(1, task.AreaTemplate.Score);
                Assert.IsFalse(g.ZoneManager.GetAreaCardsBySlot(task.UID).Contains(task));
                var snapshot = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(g.BuildSnapshotFor(2)));
                var publicTask = snapshot.AreaCards.Find(card => card.Uid == task.UID);
                Assert.IsNotNull(publicTask);
                Assert.AreEqual(task.StableId, publicTask.StableId);
                Assert.AreEqual(task.VersionId, publicTask.VersionId);
                Assert.AreEqual(1, publicTask.ControllerId);
                Assert.AreEqual("4", publicTask.ZoneDetailId);
                if (accept)
                {
                    using var client = new Script.Net.Godot.ClientMatchView(
                        new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                    client.ApplySnapshot(snapshot);
                    var projectedTask = client.ClientAreaManager.GetAreaInstance(task.UID);
                    Assert.IsNotNull(projectedTask);
                    Assert.AreEqual(task.UID, projectedTask.ZoneDetailId);
                    Assert.AreEqual(3, projectedTask.AreaTemplate.RequiredPower);
                    Assert.AreEqual(4, client.ClientAreaManager.GetSlotIndex(projectedTask.UID));
                }

                var order = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                Assert.IsFalse(order.OptionForced[0]);
                if (accept)
                {
                    gateway.AnswerOrderAt(0, 0);
                    var select = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, select?.RequestKind);
                    Assert.IsTrue(select.OptionUids.Contains(ownCovert.UID));
                    Assert.IsFalse(select.OptionUids.Contains(enemyCovert.UID));
                    Assert.IsFalse(select.OptionUids.Contains(faceUp.UID));
                    gateway.AnswerAt(0, ownCovert.UID);
                }
                else gateway.CancelAt(0);
                JzWmFixture.Settle(g);
                Assert.AreEqual(accept ? task.UID : oldArea, ownCovert.ZoneDetailId);
                Assert.AreEqual(oldArea, enemyCovert.ZoneDetailId);
                Assert.IsTrue(ownCovert.IsCovert);
                Assert.AreEqual(oldVersion, ownCovert.VersionId);

                int wins = 0;
                g.AreaManager.OnTaskAreaWonResolved += (won, seat) =>
                {
                    Assert.AreEqual(task, won);
                    Assert.AreEqual(1, seat);
                    Assert.AreEqual(CardZone.ScoreZone, won.CurrentZone);
                    Assert.AreEqual(0, g.AreaManager.GetSlotIndex(won.UID));
                    wins++;
                };
                var direct = BtFixture.Hand(g, "BH058_huangjiaojiayouzhan");
                var directScore = new EffectData
                {
                    Timing = EffectTiming.OnSorceryCast,
                    Actions = new Array<EffectAction>
                    {
                        new() { Verb = ActionVerb.MoveToZone, Args = new Array<string> { "自身", "计分区" } },
                    },
                };
                g.EffectEngine.ResolveEffect(directScore, direct, null);
                Assert.AreEqual(CardZone.ScoreZone, direct.CurrentZone);
                Assert.AreEqual(0, wins, "效果直入计分区没有产生赢取事件");

                int score = g.PlayerManager.GetScoreTotal(1);
                int world = g.AreaManager.WorldDeckCount;
                g.AreaManager.AddPowerMark(task.UID, 1, 2);
                g.AreaManager.TryStartAreaWin(g.StackManager);
                Assert.IsTrue(g.StackManager.IsEmpty);
                Assert.AreEqual(0, wins);
                g.AreaManager.AddPowerMark(task.UID, 1, 1);
                g.AreaManager.TryStartAreaWin(g.StackManager);
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, wins);
                Assert.AreEqual(CardZone.ScoreZone, task.CurrentZone);
                Assert.AreEqual(score + 1, g.PlayerManager.GetScoreTotal(1));
                Assert.AreEqual(3, g.AreaManager.GetOrderedAreaUids().Count);
                Assert.AreEqual(world, g.AreaManager.WorldDeckCount);
                Assert.AreEqual(accept ? CardZone.Deck : CardZone.AreaZone, ownCovert.CurrentZone);
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-MSBQ02-THREE-WON-TASK-AREAS-ALTERNATE-VICTORY")]
        public void TestMSBQ02_只累计本方真实赢取任务_可放弃第三次并于第四次取胜_换局清空()
        {
            var g = NewGame(withCoreAreas: true);
            var gateway = TestGateway.InstallAny(g, new PendingGateway());
            var router = new Script.Net.Godot.GodotIntentRouter(g.PlayerActionService, g.CardManager);
            int winner = 0;
            g.PlayerManager.OnGameOver += seat => winner = seat;

            void WinTask(int seat)
            {
                gateway.SuspendTriggerOrder = false;
                var task = BtFixture.Hand(g, "BH058_huangjiaojiayouzhan");
                g.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(router.PlayCard(1, task.UID, null, null, out string error), error);
                JzWmFixture.Settle(g);
                gateway.SuspendTriggerOrder = true;
                g.AreaManager.AddPowerMark(task.UID, seat, 3);
                g.AreaManager.TryStartAreaWin(g.StackManager);
                var coreOrder = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, coreOrder?.RequestKind);
                Assert.AreEqual(seat, coreOrder.PlayerId);
                Assert.AreEqual(g.ZoneManager.GetCoreAreaEffectSource(seat).UID, coreOrder.OptionUids[0]);
                gateway.CancelAt(0);
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.ScoreZone, task.CurrentZone);
                Assert.AreEqual(seat, task.ControllerId);
            }

            WinTask(2);
            Assert.AreEqual(0, g.AreaManager.GetTaskAreaWinCount(1));
            Assert.AreEqual(1, g.AreaManager.GetTaskAreaWinCount(2));
            WinTask(1);
            WinTask(1);
            Assert.AreEqual(2, g.AreaManager.GetTaskAreaWinCount(1));
            Assert.AreEqual(0, gateway.PendingCount);

            var direct = BtFixture.Hand(g, "BH058_huangjiaojiayouzhan");
            g.ZoneManager.MoveToScore(direct, 1);
            Assert.AreEqual(3, g.PlayerManager.GetScoreTotal(1));
            Assert.AreEqual(2, g.AreaManager.GetTaskAreaWinCount(1));
            Assert.IsFalse(g.PlayerManager.IsGameOver);
            Assert.AreEqual(0, gateway.PendingCount);

            WinTask(1);
            Assert.AreEqual(3, g.AreaManager.GetTaskAreaWinCount(1));
            var third = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, third?.RequestKind);
            Assert.AreEqual(1, third.PlayerId);
            Assert.AreEqual(CouncilOf(g, 1).UID, third.OptionUids[0]);
            Assert.IsFalse(third.OptionForced[0]);
            gateway.CancelAt(0);
            JzWmFixture.Settle(g);
            Assert.IsFalse(g.PlayerManager.IsGameOver);

            WinTask(1);
            Assert.AreEqual(4, g.AreaManager.GetTaskAreaWinCount(1));
            Assert.AreEqual(5, g.PlayerManager.GetScoreTotal(1));
            Assert.IsFalse(g.PlayerManager.IsGameOver, "接受触发并结算前仍未获胜");
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerOrderAt(0, 0);
            Assert.IsFalse(g.PlayerManager.IsGameOver);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, winner);
            Assert.IsTrue(g.PlayerManager.IsGameOver);

            var snapshot = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(g.BuildSnapshotFor(2)));
            Assert.AreEqual(4, snapshot.TaskAreaWins[1]);
            Assert.AreEqual(1, snapshot.TaskAreaWins[2]);
            g.ResetMatch();
            Assert.AreEqual(0, g.AreaManager.GetTaskAreaWinCount(1));
            Assert.AreEqual(0, g.AreaManager.GetTaskAreaWinCount(2));
            Assert.IsFalse(g.PlayerManager.IsGameOver);
        }

        [Scenario("SCN-BH038-THREE-INDEPENDENT-CATEGORY-REVEALS")]
        public void TestBH038_逐轮重选类别并公开确认_命中入手否则入墓且不算抓牌()
        {
            foreach (int count in new[] { 0, 1, 3 })
            {
                var g = NewGame();
                ClearDeck(g, 1);
                var templates = new[]
                {
                    CharacterProbe("bh038-character"),
                    LoadCard("BH", "BH026_yuguodesushizhuangzhi"),
                    LoadCard("BH", "BH030_yinjiucizhi"),
                };
                var revealed = new CardInstance[count];
                for (int idx = count - 1; idx >= 0; idx--)
                    revealed[idx] = PutOnDeckTop(g, 1, templates[idx]);
                var spell = BtFixture.Hand(g, "BH038_sangeyuanwang");
                var gateway = TestGateway.InstallAny(g, new PendingGateway
                {
                    SuspendEffectMode = true,
                    SuspendInspect = true,
                });
                int draws = 0;
                g.TurnManager.OnCardDrawn += (_, _) => draws++;
                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID), g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);

                for (int round = 0; round < count; round++)
                {
                    var mode = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, mode?.RequestKind);
                    Assert.AreEqual(1, mode.PlayerId);
                    Assert.AreEqual(3, mode.OptionLabels.Count);
                    Assert.AreEqual(CardZone.Deck, revealed[round].CurrentZone);
                    gateway.AnswerModeAt(0, round == 0 ? 0 : 2);
                    for (int seat = 1; seat <= 2; seat++)
                    {
                        var show = gateway.PendingRequestAt(0);
                        Assert.AreEqual(ChoiceRequest.Kind.InspectCards, show?.RequestKind);
                        Assert.AreEqual(seat, show.PlayerId);
                        Assert.AreEqual(revealed[round].UID, show.OptionUids[0]);
                        Assert.AreEqual(CardZone.Deck, revealed[round].CurrentZone);
                        gateway.AnswerManyAt(0);
                    }
                    Assert.AreEqual(round == 1 ? CardZone.Graveyard : CardZone.Hand, revealed[round].CurrentZone);
                }
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                Assert.AreEqual(0, draws);
                Assert.AreEqual(count, gateway.CountOf(ChoiceRequest.Kind.SelectEffectMode));
                Assert.AreEqual(count * 2, gateway.CountOf(ChoiceRequest.Kind.InspectCards));
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH038-RUMOR-EFFECT-SENT-TO-GRAVE")]
        public void TestBH038_只在受效果从手牌或牌库入墓时能传闻封印()
        {
            foreach (bool fromDeck in new[] { false, true })
            {
                var g = NewGame();
                var host = JzWmFixture.Field(g, CharacterProbe("bh038-rumor-host"), 2);
                var normal = BtFixture.Hand(g, "BH038_sangeyuanwang");
                var spell = fromDeck ? PutOnDeckTop(g, 1, normal.PlayerTemplate)
                    : BtFixture.Hand(g, "BH038_sangeyuanwang");
                var gateway = TestGateway.InstallAny(g, new PendingGateway());

                g.ZoneManager.MoveToGraveyard(normal, 1, GraveyardEntryCause.Discard, byEffect: false);
                Assert.AreEqual(0, gateway.PendingCount);
                g.ZoneManager.MoveToGraveyard(spell, 1, GraveyardEntryCause.Effect, byEffect: true);
                var choose = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, choose?.RequestKind);
                Assert.AreEqual(1, choose.PlayerId);
                Assert.IsTrue(choose.OptionUids.Contains(host.UID));
                gateway.AnswerAt(0, host.UID);
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.SealedZone, spell.CurrentZone);
                Assert.AreEqual(host, spell.SealedBy);
                Assert.AreEqual(CardZone.Graveyard, normal.CurrentZone);
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BH041-BQ079-PREPARE-GRAVE-UPKEEP-OR-SACRIFICE")]
        public void TestBH041BQ079_准备强制发动_实际置底才保留角色()
        {
            foreach (string uid in new[] { "BH041_tubianshishigui", "BQ079_wanghaoshishigui" })
            foreach (string branch in new[] { "bottom", "decline", "empty", "new-grave-version" })
            {
                var g = NewGame();
                string area = JzWmFixture.Area(g);
                var ghoul = BtFixture.Hand(g, uid);
                Assert.IsTrue(g.TurnManager.PlayCard(1, ghoul.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                var enemy = g.CardManager.CreateCardInstance(CharacterProbe("ghoul-enemy-grave"), 2);
                g.ZoneManager.MoveToGraveyard(enemy, 2);
                var own = branch == "empty" ? null : BtFixture.Grave(g, CharacterProbe("ghoul-own-grave"));
                var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
                g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
                var order = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                Assert.AreEqual(ghoul.UID, order.OptionUids[0]);
                Assert.IsTrue(order.OptionForced[0]);
                gateway.AnswerOrderAt(0, 0);
                JzWmFixture.Settle(g);
                if (own != null)
                {
                    var choose = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, choose?.RequestKind);
                    Assert.IsFalse(choose.ForceChoice);
                    Assert.AreEqual(own.UID, choose.OptionUids[0]);
                    Assert.IsFalse(choose.OptionUids.Contains(enemy.UID));
                    if (branch == "new-grave-version")
                    {
                        g.ZoneManager.MoveToHand(own, 1);
                        g.ZoneManager.MoveToGraveyard(own, 1);
                    }
                    if (branch == "decline") gateway.CancelAt(0);
                    else gateway.AnswerAt(0, own.UID);
                }
                JzWmFixture.Settle(g);
                Assert.AreEqual(branch == "bottom" ? CardZone.AreaZone : CardZone.Graveyard, ghoul.CurrentZone);
                if (branch == "bottom")
                    Assert.AreEqual(own, g.TurnManager.GetDeckOf(1)[g.TurnManager.GetDeckOf(1).Count - 1]);
                else if (own != null) Assert.AreEqual(CardZone.Graveyard, own.CurrentZone);
                Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone);
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH041-END-SCARAB-OR-OWN-CHARACTER-GRAVE-DEPARTURE")]
        public void TestBH041_结束步骤按本回合本方角色离墓或本地区本方产业判定且只抓一张()
        {
            foreach (string branch in new[] { "top", "hand", "old-turn", "wrong", "scarab", "both" })
            {
                var g = NewGame();
                string area = JzWmFixture.Area(g);
                string far = JzWmFixture.Area(g, 1);
                var ghoul = BtFixture.Hand(g, "BH041_tubianshishigui");
                Assert.IsTrue(g.TurnManager.PlayCard(1, ghoul.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);

                if (branch is "top" or "hand" or "both" or "old-turn")
                {
                    var own = BtFixture.Grave(g, CharacterProbe("bh041-own-departure"));
                    if (branch == "top") g.ZoneManager.MoveToDeckTop(own, 1);
                    else g.ZoneManager.MoveToHand(own, 1);
                    Assert.IsTrue(g.ZoneManager.CharacterLeftGraveyardThisTurn(1));
                    var snapshot = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(g.BuildSnapshotFor(2)));
                    Assert.IsTrue(snapshot.Players.Find(player => player.PlayerId == 1).CharacterLeftGraveyardThisTurn);
                    if (branch == "old-turn") g.TurnManager.TurnCount++;
                }
                if (branch is "scarab" or "both" or "wrong")
                {
                    var scarab = BtFixture.Hand(g, "BQ075_binglihuayanshi");
                    g.ZoneManager.AttachAndRegister(scarab, null, branch == "wrong" ? far : area);
                    if (branch == "wrong")
                    {
                        var enemyScarab = BtFixture.Hand(g, "BQ075_binglihuayanshi", 2);
                        g.ZoneManager.AttachAndRegister(enemyScarab, null, area);
                        var nonCharacter = BtFixture.Grave(g, LoadCard("BH", "BH030_yinjiucizhi"));
                        g.ZoneManager.MoveToHand(nonCharacter, 1);
                        var enemy = g.CardManager.CreateCardInstance(CharacterProbe("bh041-enemy-departure"), 2);
                        g.ZoneManager.MoveToGraveyard(enemy, 2);
                        g.ZoneManager.MoveToHand(enemy, 2);
                        Assert.IsFalse(g.ZoneManager.CharacterLeftGraveyardThisTurn(1));
                        Assert.IsTrue(g.ZoneManager.CharacterLeftGraveyardThisTurn(2));
                    }
                }

                var draw = PutOnDeckTop(g, 1, CharacterProbe("bh041-draw"));
                int draws = 0;
                g.TurnManager.OnCardDrawn += (_, _) => draws++;
                var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
                g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndCleanup);
                bool valid = branch is not ("old-turn" or "wrong");
                if (valid)
                {
                    var order = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind, branch);
                    Assert.AreEqual(ghoul.UID, order.OptionUids[0]);
                    Assert.IsFalse(order.OptionForced[0]);
                    gateway.AnswerOrderAt(0, 0);
                }
                JzWmFixture.Settle(g);
                Assert.AreEqual(valid ? CardZone.Hand : CardZone.Deck, draw.CurrentZone, branch);
                Assert.AreEqual(valid ? 1 : 0, draws);
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BQ079-OWN-UNNAMED-CORPSE-SETS-TWO-INDEPENDENT-MARKERS")]
        public void TestBQ079_本方无名尸体入墓分别放黑刀和防御标志_两枚能独立移除()
        {
            var g = NewGame();
            var ghoul = BtFixture.Hand(g, "BQ079_wanghaoshishigui");
            Assert.IsTrue(g.TurnManager.PlayCard(1, ghoul.UID, targetUid: JzWmFixture.Area(g)), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
            var corpseTemplate = LoadCard("XQ", "XQ046_wumingshiti");
            var enemy = g.CardManager.CreateCardInstance(corpseTemplate, 2);
            g.ZoneManager.MoveToGraveyard(enemy, 2);
            BtFixture.Grave(g, CharacterProbe("bq079-not-corpse"));
            Assert.AreEqual(0, gateway.PendingCount);
            var own = g.CardManager.CreateCardInstance(corpseTemplate, 1);
            g.ZoneManager.MoveToGraveyard(own, 1);
            int enteredVersion = own.VersionId;
            g.ZoneManager.MoveToGraveyard(own, 1);
            Assert.AreEqual(enteredVersion, own.VersionId, "同一墓地重送不能制造第二次旁观触发");
            var order = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
            Assert.AreEqual(ghoul.UID, order.OptionUids[0]);
            Assert.IsFalse(order.OptionForced[0]);
            gateway.AnswerOrderAt(0, 0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, ghoul.Counters[GameMarkers.IconBlade]);
            Assert.AreEqual(1, ghoul.Counters[GameMarkers.Defense]);
            Assert.AreEqual(ghoul.PlayerTemplate.Strength + 1, ghoul.CurrentStrength);
            Assert.AreEqual(ghoul.PlayerTemplate.Defense + 1, ghoul.CurrentDefense);
            g.CardManager.RemoveCounter(ghoul, GameMarkers.IconBlade, 1);
            Assert.AreEqual(ghoul.PlayerTemplate.Strength, ghoul.CurrentStrength);
            Assert.AreEqual(ghoul.PlayerTemplate.Defense + 1, ghoul.CurrentDefense);
            g.CardManager.RemoveCounter(ghoul, GameMarkers.Defense, 1);
            Assert.AreEqual(ghoul.PlayerTemplate.Defense, ghoul.CurrentDefense);
            Assert.AreEqual(0, gateway.PendingCount);

            // 此前的防御标志先移除：这里验新的入墓有结算，不额外假定同类标志可叠加。
            g.CardManager.RemoveCounter(ghoul, GameMarkers.Defense, 1);
            var next = g.CardManager.CreateCardInstance(corpseTemplate, 1);
            g.ZoneManager.MoveToGraveyard(next, 1);
            Assert.AreEqual(1, gateway.PendingCount, "新的合格入墓仍应触发旁观者");
            Assert.AreEqual(ghoul.UID, gateway.PendingRequestAt(0).OptionUids[0]);
            gateway.AnswerOrderAt(0, 0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, ghoul.Counters[GameMarkers.IconBlade]);
            Assert.AreEqual(1, ghoul.Counters[GameMarkers.Defense]);
        }

        [Scenario("SCN-BH054-ENEMY-STACK-TARGET-FLICKERS-LOCKED-HOST")]
        public void TestBH054_敌方卡或能力真实指定才强制闪烁并锁原宿主()
        {
            foreach (string branch in new[] { "enemy-card", "enemy-ability", "friendly", "mass", "changed-host" })
            {
                var g = NewGame();
                string area = JzWmFixture.Area(g);
                var host = JzWmFixture.Field(g, CharacterProbe("bh054-host"));
                var opposing = JzWmFixture.Field(g, CharacterProbe("bh054-opposing-character"), 2);
                var hidden = JzWmFixture.Field(g, CharacterProbe("bh054-hidden-bystander"));
                hidden.SetCovert(true);
                var blessing = BtFixture.Hand(g, "BH054_adaierdejiushu");
                Assert.IsFalse(g.TurnManager.PlayCard(1, blessing.UID, targetCardUid: opposing.UID));
                Assert.IsTrue(g.TurnManager.PlayCard(1, blessing.UID, targetCardUid: host.UID),
                    g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                Assert.AreEqual(host, blessing.AttachedTo);

                bool shouldTrigger = branch is "enemy-card" or "enemy-ability" or "changed-host";
                if (shouldTrigger) host.SetTapped(true);
                g.CardManager.AddCounter(host, GameMarkers.Time, 1);
                int hostVersion = host.VersionId;
                var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
                int player = branch == "friendly" ? 1 : 2;
                g.TurnManager.CurrentPhase = player == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
                g.TurnManager.PriorityPlayerId = player;
                string playedUid = branch == "enemy-card" ? "BH034_siweitongbuyi"
                    : branch == "mass" ? "BH053_chenguangxiwei" : null;
                if (playedUid != null)
                {
                    var card = BtFixture.Hand(g, playedUid, player);
                    Assert.IsTrue(g.TurnManager.PlayCard(player, card.UID,
                        targetCardUid: branch == "enemy-card" ? host.UID : null), g.TurnManager.LastPlayDenyReason);
                }
                else
                {
                    var caster = JzWmFixture.Field(g, LoadCard("JC", "JC003_weimuhuwei"), player);
                    Assert.IsTrue(g.PlayerActionService.ActivateAbility(caster, BtFixture.Effect(caster, "JC003_1_Tap"), host));
                }

                if (shouldTrigger)
                {
                    var order = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind, branch);
                    Assert.AreEqual(1, order.PlayerId);
                    Assert.AreEqual(1, order.OptionUids.Count);
                    Assert.AreEqual(blessing.UID, order.OptionUids[0]);
                    Assert.IsTrue(order.OptionForced[0]);
                    gateway.AnswerOrderAt(0, 0);
                    if (branch == "changed-host")
                    {
                        g.ZoneManager.MoveToHand(host, 1);
                        Assert.IsTrue(g.CardManager.MoveCardToArea(host, area));
                        hostVersion = host.VersionId;
                        g.CardManager.AddCounter(host, GameMarkers.Time, 1);
                    }
                }
                JzWmFixture.Settle(g);

                bool flickers = branch is "enemy-card" or "enemy-ability";
                Assert.AreEqual(flickers ? hostVersion + 2 : hostVersion, host.VersionId, branch);
                Assert.IsFalse(host.IsCovert);
                Assert.AreEqual(area, host.ZoneDetailId);
                Assert.AreEqual(!flickers, host.Counters.ContainsKey(GameMarkers.Time), branch);
                if (flickers) Assert.IsTrue(host.IsTapped, "闪烁保留宿主横置");
                Assert.AreEqual(flickers || branch == "changed-host" ? CardZone.Graveyard : CardZone.AttachedZone,
                    blessing.CurrentZone);
                Assert.AreEqual(shouldTrigger ? 1 : 0, gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder));
                if (branch == "mass") Assert.IsTrue(hidden.IsTapped, "群体效果正常结算且不取宿主目标");
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH054-HAND-ACTION-PAYS-THEN-CHECKS-SECRET")]
        public void TestBH054_手牌行动先付费弃牌_结算有隐秘才闪烁本方目标()
        {
            foreach (bool secret in new[] { false, true })
            {
                var g = NewGame();
                var ally = JzWmFixture.Field(g, CharacterProbe("bh054-hand-friendly"));
                var enemy = JzWmFixture.Field(g, CharacterProbe("bh054-hand-enemy"), 2);
                var blessing = BtFixture.Hand(g, "BH054_adaierdejiushu");
                var gateway = TestGateway.InstallAny(g, new PendingGateway());
                int mana = g.PlayerManager.GetAvailableMana(1);
                int version = ally.VersionId;
                var activation = g.TurnManager.ActivateAbilityWithChoicesAsync(1, blessing.UID,
                    "BH054_3_QuickHandFlickerWithSecret", null, -1);
                var target = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target?.RequestKind);
                Assert.IsTrue(target.OptionUids.Contains(ally.UID));
                Assert.IsFalse(target.OptionUids.Contains(enemy.UID));
                gateway.AnswerAt(0, ally.UID);
                Assert.IsTrue(activation.GetAwaiter().GetResult());
                Assert.AreEqual(mana - 2, g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(CardZone.Graveyard, blessing.CurrentZone);
                if (secret) CouncilMarks.Add(CouncilOf(g, 1), g.CardManager, CouncilMarks.Secret, 1);
                JzWmFixture.Settle(g);
                Assert.AreEqual(secret ? version + 2 : version, ally.VersionId);
                Assert.IsFalse(ally.IsCovert);
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH025-EXCLUDES-LIVE-CORE-AND-PREPARES-TRAUMA-RUINS-DRAW")]
        public void TestBH025_换秘社仍排除实际核心且毁灭地区致死创伤后独立抓牌()
        {
            foreach (bool ruined in new[] { false, true })
            {
                var g = NewGame(withCoreAreas: true);
                string area = JzWmFixture.Area(g);
                var ourCore = g.ZoneManager.GetCoreCharacter(1);
                var otherCore = g.ZoneManager.GetCoreCharacter(2);
                Assert.IsTrue(g.CardManager.MoveCardToArea(ourCore, area));
                Assert.IsTrue(g.CardManager.MoveCardToArea(otherCore, area));
                var attachment = BtFixture.Hand(g, "BH025_zhudingdeweixian");
                Assert.IsFalse(g.TurnManager.PlayCard(1, attachment.UID, targetCardUid: ourCore.UID));
                Assert.IsFalse(g.TurnManager.PlayCard(1, attachment.UID, targetCardUid: otherCore.UID));
                var replacement = Script.IO.CardTemplateLookup.LoadCouncilByPath("res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres");
                Assert.IsTrue(g.EffectEngine.ReplaceCouncil(2, replacement));
                Assert.AreEqual(otherCore, g.ZoneManager.GetCoreCharacter(2));
                Assert.IsFalse(g.TurnManager.PlayCard(1, attachment.UID, targetCardUid: otherCore.UID));
                g.ZoneManager.MoveToHand(otherCore, 2);
                var samePrinting = JzWmFixture.Field(g, otherCore.PlayerTemplate, 2);
                Assert.IsTrue(g.CardManager.IsLegalPlayTarget(attachment, samePrinting));
                var host = JzWmFixture.Field(g, CharacterProbe("bh025-non-core", def: ruined ? 1 : 3), 2);
                Assert.IsTrue(g.TurnManager.PlayCard(1, attachment.UID, targetCardUid: host.UID),
                    g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                Assert.AreEqual(host, attachment.AttachedTo);
                if (ruined) Assert.IsTrue(g.AreaManager.AddDestroyMark(area));

                var top = PutOnDeckTop(g, 1, CharacterProbe("bh025-draw"));
                var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
                g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
                var order = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                Assert.AreEqual(attachment.UID, order.OptionUids[0]);
                Assert.IsTrue(order.OptionForced[0]);
                gateway.AnswerOrderAt(0, 0);
                JzWmFixture.Settle(g);
                Assert.AreEqual(ruined ? CardZone.Graveyard : CardZone.AreaZone, host.CurrentZone);
                if (!ruined) Assert.AreEqual(1, host.Trauma);
                Assert.AreEqual(ruined ? CardZone.Hand : CardZone.Deck, top.CurrentZone);
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BH028-ENTER-TARGET-PAYS-OR-TRANSFERS-ACTUAL-SECRET")]
        public void TestBH028_入栈锁定可任选玩家_目标支付才阻断实际隐秘转移()
        {
            foreach (string branch in new[] { "pay", "decline", "cannot-pay", "no-secret", "self" })
            {
                var g = NewGame();
                int seat = branch == "self" ? 1 : 2;
                var ownCouncil = CouncilOf(g, 1);
                var opposingCouncil = CouncilOf(g, 2);
                if (branch != "no-secret")
                    CouncilMarks.Add(CouncilOf(g, seat), g.CardManager, CouncilMarks.Secret, 1);
                if (branch is "cannot-pay" or "no-secret")
                    Assert.IsTrue(g.PlayerManager.SpendMana(2, g.PlayerManager.GetAvailableMana(2) - 1));
                var source = BtFixture.Hand(g, "BH028_shujuqiequzhe");
                var gateway = TestGateway.InstallAny(g, new PendingGateway
                {
                    SuspendTriggerOrder = true,
                    SuspendPlayer = true,
                });
                Assert.IsTrue(g.TurnManager.PlayCard(1, source.UID, targetUid: JzWmFixture.Area(g)),
                    g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                var order = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                Assert.IsFalse(order.OptionForced[0]);
                gateway.AnswerOrderAt(0, 0);
                var pick = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, pick?.RequestKind);
                Assert.AreEqual(1, pick.PlayerId);
                Assert.IsTrue(pick.OptionPlayerIds.Contains(1) && pick.OptionPlayerIds.Contains(2));
                gateway.AnswerPlayerAt(0, seat);
                int mana = g.PlayerManager.GetAvailableMana(seat);
                JzWmFixture.Settle(g);
                if (branch is "pay" or "decline" or "self")
                {
                    var payment = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, payment?.RequestKind);
                    Assert.AreEqual(seat, payment.PlayerId);
                    gateway.AnswerAt(0, branch == "pay" ? EffectEngine.DirectAskYesUid : EffectEngine.DirectAskNoUid);
                }
                JzWmFixture.Settle(g);
                Assert.AreEqual(mana - (branch == "pay" ? 2 : 0), g.PlayerManager.GetAvailableMana(seat));
                Assert.AreEqual(branch is "decline" or "cannot-pay" or "self" ? 1 : 0, CouncilMarks.CountOn(ownCouncil, CouncilMarks.Secret));
                Assert.AreEqual(branch == "pay" ? 1 : 0, CouncilMarks.CountOn(opposingCouncil, CouncilMarks.Secret));
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH028-QUICK-LATENT-PAYS-TWO-RENOWN")]
        public void TestBH028_快速行动正好支付两点名誉后潜伏()
        {
            var g = NewGame();
            var source = BtFixture.Hand(g, "BH028_shujuqiequzhe");
            var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
            Assert.IsTrue(g.TurnManager.PlayCard(1, source.UID, targetUid: JzWmFixture.Area(g)),
                g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.CancelAt(0);
            JzWmFixture.Settle(g);
            var ability = BtFixture.Effect(source, "BH028_2_QuickRenownLatent");
            Assert.IsFalse(g.PlayerActionService.ActivateAbility(source, ability, null));
            Assert.IsTrue(g.StackManager.IsEmpty);
            g.CardManager.AddCounter(CouncilOf(g, 1), EffectEngine.RenownMarker, 2);
            Assert.IsTrue(g.PlayerActionService.ActivateAbility(source, ability, null));
            Assert.AreEqual(0, g.EffectEngine.GetRenown(1));
            Assert.IsFalse(source.IsCovert);
            JzWmFixture.Settle(g);
            Assert.IsTrue(source.IsCovert);
        }

        [Scenario("SCN-BH028-FLICKER-INVALIDATES-QUICK-LATENT")]
        public void TestBH028_闪烁响应后旧快速行动不潜伏新版本()
        {
            var g = NewGame();
            var source = BtFixture.Hand(g, "BH028_shujuqiequzhe");
            var rescue = BtFixture.Hand(g, "BH054_adaierdejiushu");
            var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
            string area = JzWmFixture.Area(g);
            Assert.IsTrue(g.TurnManager.PlayCard(1, source.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.CancelAt(0);

            var council = CouncilOf(g, 1);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            g.CardManager.AddCounter(council, EffectEngine.RenownMarker, 2);
            var latent = BtFixture.Effect(source, "BH028_2_QuickRenownLatent");
            Assert.IsTrue(g.PlayerActionService.ActivateAbility(source, latent, null));
            Assert.AreEqual(0, g.EffectEngine.GetRenown(1));
            var entry = g.StackManager.Top;
            Assert.AreEqual(latent.EffectId, entry?.EffectDataEffect?.EffectId);
            Assert.AreEqual(source.VersionId, entry.SourceVersionId);

            if (g.TurnManager.PriorityPlayerId == 2) g.TurnManager.Pass(2);
            Assert.AreEqual(1, g.TurnManager.PriorityPlayerId);
            var flicker = BtFixture.Effect(rescue, "BH054_3_QuickHandFlickerWithSecret");
            Assert.IsTrue(g.PlayerActionService.ActivateAbility(rescue, flicker, source));
            Assert.AreEqual(flicker.EffectId, g.StackManager.Top?.EffectDataEffect?.EffectId);
            Assert.AreEqual(CardZone.Graveyard, rescue.CurrentZone);
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.IsTrue(source.VersionId > entry.SourceVersionId);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.CancelAt(0);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
            Assert.AreEqual(area, source.ZoneDetailId);
            Assert.IsFalse(source.IsCovert);
            Assert.AreEqual(0, g.EffectEngine.GetRenown(1));
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BH014-LOCKS-FRIENDLY-DESTRUCTION-PROTECTION-SNAPSHOT")]
        public void TestBH014_猎手代价与保护快照_新进场夺控换版创伤牺牲均按实际判定()
        {
            var g = NewGame();
            var host = JzWmFixture.Field(g, CharacterProbe("bh014-host", def: 3));
            var hunter = JzWmFixture.Field(g, CharacterProbe("bh014-cost", subs: new[] { "猎手" }));
            var victim = JzWmFixture.Field(g, CharacterProbe("bh014-protected", def: 3));
            var directTrauma = JzWmFixture.Field(g, CharacterProbe("bh014-direct-trauma", def: 3));
            var returning = JzWmFixture.Field(g, CharacterProbe("bh014-returning"));
            var ruleSacrifice = JzWmFixture.Field(g, CharacterProbe("bh014-rule-sacrifice"));
            var opposing = JzWmFixture.Field(g, CharacterProbe("bh014-opposing"), 2);
            var tattoo = BtFixture.Hand(g, "BH014_budongmingwangwenshen");
            Assert.IsFalse(g.TurnManager.PlayCard(1, tattoo.UID, targetCardUid: opposing.UID));
            Assert.IsTrue(g.TurnManager.PlayCard(1, tattoo.UID, targetCardUid: host.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(host, tattoo.AttachedTo);
            Assert.IsTrue(host.HasActiveKeyword("屏障"));
            Assert.IsTrue(host.HasActiveKeyword("威名"));
            Assert.IsTrue(host.HasSubCategory("猎手"));
            Assert.AreEqual(1, host.CurrentPower);
            Assert.AreEqual(4, host.CurrentDefense);

            var gateway = TestGateway.InstallAny(g, new PendingGateway());
            int mana = g.PlayerManager.GetAvailableMana(1);
            var activate = g.TurnManager.ActivateAbilityWithChoicesAsync(1, tattoo.UID,
                "BH014_3_FriendlyDestructionProtectionSnapshot", null, -1);
            var pay = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, pay?.RequestKind);
            Assert.IsTrue(pay.OptionUids.Contains(hunter.UID) && pay.OptionUids.Contains(host.UID));
            Assert.IsFalse(pay.OptionUids.Contains(victim.UID));
            gateway.AnswerAt(0, hunter.UID);
            Assert.IsTrue(activate.GetAwaiter().GetResult());
            Assert.AreEqual(CardZone.Graveyard, hunter.CurrentZone);
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(tattoo.IsTapped);
            Assert.IsFalse(g.EffectEngine.HasDestructionProtection(victim));
            JzWmFixture.Settle(g);
            Assert.IsTrue(g.EffectEngine.HasDestructionProtection(host));
            Assert.IsTrue(g.EffectEngine.HasDestructionProtection(victim));
            Assert.IsFalse(g.CardManager.DestroyInstance(victim, 2));

            g.CardManager.BeginDeathBatch();
            g.CardManager.DealDamageToInstance(victim, 3);
            Assert.IsFalse(victim.IsDying);
            g.CardManager.EndDeathBatch();
            Assert.AreEqual(3, victim.Damage);
            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone);

            g.CardManager.BeginDeathBatch();
            g.CardManager.DealDamageToInstance(victim, 1, isTrauma: true);
            g.CardManager.EndDeathBatch();
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone);
            g.CardManager.DealDamageToInstance(directTrauma, 2);
            g.CardManager.AddCounter(directTrauma, CardInstance.TraumaMarkCounter);
            Assert.AreEqual(CardZone.Graveyard, directTrauma.CurrentZone);
            g.CardManager.ResolveRuleSacrifice(ruleSacrifice);
            Assert.AreEqual(CardZone.Graveyard, ruleSacrifice.CurrentZone);

            var late = JzWmFixture.Field(g, CharacterProbe("bh014-new"));
            Assert.IsTrue(g.CardManager.DestroyInstance(late, 2));
            g.ZoneManager.ChangeController(opposing, 1);
            Assert.IsTrue(g.CardManager.DestroyInstance(opposing, 2));
            string oldArea = returning.ZoneDetailId;
            g.ZoneManager.MoveToHand(returning, 1);
            g.ZoneManager.MoveToArea(returning, oldArea, 1);
            Assert.IsTrue(g.CardManager.DestroyInstance(returning, 2));
            Assert.IsFalse(g.CardManager.DestroyInstance(host, 2));
            g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
            Assert.IsTrue(g.CardManager.DestroyInstance(host, 2));
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BH014-FRIENDLY-HOST-PRINTED-GRANTS-FIRST-PLAYER-BARRIER")]
        public void TestBH014_只能结附本方角色_实际属性与威名猎手_随换先手更新屏障()
        {
            var game = NewGame();
            var host = JzWmFixture.Field(game, CharacterProbe("bh014-printed-host", def: 3));
            var enemy = JzWmFixture.Field(game, CharacterProbe("bh014-printed-enemy"), 2);
            var tattoo = BtFixture.Hand(game, "BH014_budongmingwangwenshen");
            Assert.IsFalse(game.TurnManager.PlayCard(1, tattoo.UID, targetCardUid: enemy.UID));
            Assert.IsFalse(game.TurnManager.PlayCard(1, tattoo.UID, targetCardUid: CouncilOf(game, 1).UID));
            Assert.IsFalse(host.HasIcon("黑星"));
            Assert.IsTrue(game.TurnManager.PlayCard(1, tattoo.UID, targetCardUid: host.UID), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, tattoo.AttachedTo);
            Assert.IsTrue(host.HasIcon("黑星"));
            Assert.AreEqual(4, host.CurrentDefense);
            Assert.IsTrue(host.HasActiveKeyword("威名"));
            Assert.IsTrue(host.HasSubCategory("猎手"));
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(host, 2));
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(host, 1));
            game.TurnManager.NextTurn();
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(host, 2));
            Assert.AreEqual(4, host.CurrentDefense);
            game.CardManager.MoveCardToGraveyard(tattoo);
            Assert.IsFalse(host.HasIcon("黑星"));
            Assert.AreEqual(3, host.CurrentDefense);
            Assert.IsFalse(host.HasActiveKeyword("威名"));
            Assert.IsFalse(host.HasSubCategory("猎手"));
        }

        [Scenario("SCN-BQ019-BARRIER-AND-ATTACHED-DESTRUCTION-PROTECTION")]
        public void TestBQ019_屏障总获授且仅结算时有附属的角色获得当回合防消灭()
        {
            foreach (bool attached in new[] { false, true })
            {
                var g = NewGame();
                var target = JzWmFixture.Field(g, CharacterProbe("bq019-target", def: 3));
                var enemy = JzWmFixture.Field(g, CharacterProbe("bq019-enemy"), 2);
                if (attached)
                {
                    var equipment = BtFixture.Hand(g, "BH054_adaierdejiushu");
                    g.ZoneManager.AttachAndRegister(equipment, target);
                }
                var spell = BtFixture.Hand(g, "BQ019_chaoyuejixian");
                Assert.IsFalse(g.TurnManager.EstablishAsset(1, spell.UID));
                Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: enemy.UID));
                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: target.UID), g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                Assert.IsTrue(TargetValidity.IsBarrierBlocking(target, 2));
                Assert.AreEqual(attached, g.EffectEngine.HasDestructionProtection(target));
                Assert.AreEqual(!attached, g.CardManager.DestroyInstance(target, 2));
                if (!attached) continue;
                Assert.IsTrue(g.CardManager.ResolveDeath(target, CardManager.DeathCause.Sacrifice));
                Assert.AreEqual(CardZone.Graveyard, target.CurrentZone);
            }
        }

        [Scenario("SCN-BQ019-PAID-HAND-MYSTIC-GAMBIT")]
        public void TestBQ019_手牌神秘学博弈实扣两费并弃本卡后才选择展示()
        {
            var game = NewGame();
            var gambit = BtFixture.Hand(game, "BQ019_chaoyuejixian");
            var own = BtFixture.Hand(game, "BH029_yitizhiyuanzu");
            var other = BtFixture.Hand(game, "BH031_shuixiazuoye", 2);
            var effect = FindEffect(gambit.PlayerTemplate, "BQ019_3_MysticGambit2");
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
            int mana = game.PlayerManager.GetAvailableMana(1);
            router.ActivateAbility(gambit.UID, effect.EffectId, null, 1);
            Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Graveyard, gambit.CurrentZone);
            Assert.AreEqual(0, gateway.PendingCount);
            JzWmFixture.Settle(game);
            Assert.IsFalse(gateway.PendingRequestAt(0).OptionUids.Contains(gambit.UID));
            AnswerDuel(gateway, own, other, 1);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BH029-OWN-ENEMY-LOCK-AND-RENOWN-CORE")]
        public void TestBH029_灵体隐秘护盾_本方锁定敌方触发_支付名誉发动实际核心能力()
        {
            foreach (bool secret in new[] { false, true })
            {
                var game = NewGame(withCoreAreas: true);
                if (secret) game.CardManager.AddCounter(CouncilOf(game, 1), CouncilMarks.Secret);
                var ally = BtFixture.Hand(game, "BH029_yitizhiyuanzu");
                string home = JzWmFixture.Area(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, ally.UID, targetUid: home), game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                Assert.IsTrue(ally.HasActiveKeyword("灵体"));
                Assert.AreEqual(secret ? 1 : 0, ally.Counters.GetValueOrDefault(GameMarkers.Shield));

                var enemy = JzWmFixture.Field(game, CharacterProbe("bh029-enemy"), 2, 1);
                var friendly = JzWmFixture.Field(game, CharacterProbe("bh029-friend"), 1, 1);
                var covert = JzWmFixture.Field(game, SorceryProbe("bh029-covert"), 2, 1);
                covert.SetCovert(true);
                var action = FindEffect(ally.PlayerTemplate, "BH029_4_PayRenownInvokeCore");
                Assert.IsFalse(game.PlayerActionService.ActivateAbility(ally, action, null));

                var marker = new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { GameMarkers.Lock, "1", "目标" } };
                var place = new EffectData { Actions = new Array<EffectAction> { marker } };
                game.EffectEngine.ResolveEffect(place, enemy, enemy);
                game.EffectEngine.ResolveEffect(place, ally, friendly);
                game.CardManager.AddCounter(enemy, GameMarkers.Lock);
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, game.EffectEngine.GetRenown(1));

                int homePower = game.AreaManager.GetPowerMark(home, 1);
                int otherPower = game.AreaManager.GetPowerMark(enemy.ZoneDetailId, 1);
                foreach (var target in new[] { enemy, covert })
                {
                    game.EffectEngine.ResolveEffect(place, ally, target);
                    JzWmFixture.Settle(game);
                }
                Assert.AreEqual(2, game.EffectEngine.GetRenown(1));
                Assert.AreEqual(homePower + 2, game.AreaManager.GetPowerMark(home, 1));
                Assert.AreEqual(otherPower, game.AreaManager.GetPowerMark(enemy.ZoneDetailId, 1));
                Assert.IsTrue(covert.IsCovert);

                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(ally, action, null));
                Assert.AreEqual(0, game.EffectEngine.GetRenown(1));
                JzWmFixture.Settle(game);
                Assert.AreEqual(ChoiceRequest.Kind.Prediction, gateway.PendingRequestAt(0)?.RequestKind);
                Assert.AreEqual(1, gateway.PendingRequestAt(0).PlayerId);
                Assert.AreEqual(3, gateway.PendingRequestAt(0).OptionUids.Count);
                gateway.AnswerManyAt(0);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH031-MODES-CORE-WATER-AND-SECRET-DUEL")]
        [Scenario("SCN-R187-WATER")]
        public void TestBH031_三种真实选择分别保护核心_锁定水域_仅本方机构对抗加成()
        {
            for (int mode = 0; mode < 3; mode++)
            {
                var game = NewGame(3, withCoreAreas: true);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
                var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
                var spell = BtFixture.Hand(game, "BH031_shuixiazuoye");
                var core = game.ZoneManager.GetCoreCharacter(1);
                var otherCore = game.ZoneManager.GetCoreCharacter(2);
                if (!game.AreaManager.AreaHasSubCategory(JzWmFixture.Area(game), "水域"))
                    Assert.IsTrue(game.AreaManager.TryReplaceAreaCard(1, "DQ001", game.WorldDeckManager, out string waterError), waterError);
                if (game.AreaManager.AreaHasSubCategory(JzWmFixture.Area(game, 1), "水域"))
                    Assert.IsTrue(game.AreaManager.TryReplaceAreaCard(2, "DQ002", game.WorldDeckManager, out string dryError), dryError);
                string water = JzWmFixture.Area(game);
                string dry = JzWmFixture.Area(game, 1);
                Assert.IsTrue(game.AreaManager.AreaHasSubCategory(water, "水域"));
                Assert.IsFalse(game.AreaManager.AreaHasSubCategory(dry, "水域"));
                Assert.IsTrue(game.CardManager.MoveCardToArea(core, dry));
                Assert.IsTrue(game.CardManager.MoveCardToArea(otherCore, dry));
                int defense = core.CurrentDefense;
                int opposingDefense = otherCore.CurrentDefense;
                var foe = JzWmFixture.Field(game, CharacterProbe("bh031-foe"), 2);
                var covert = JzWmFixture.Field(game, SorceryProbe("bh031-covert"), 2);
                covert.SetCovert(true);
                var attachedCovert = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 2);
                game.ZoneManager.AttachAndRegister(attachedCovert, null, water);
                attachedCovert.SetCovert(true);
                Assert.AreEqual(CardZone.AttachedZone, attachedCovert.CurrentZone);
                var pureAttachment = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("BQ094"), 2);
                game.ZoneManager.AttachAndRegister(pureAttachment, null, water);
                var friend = JzWmFixture.Field(game, CharacterProbe("bh031-friend"));
                var outside = JzWmFixture.Field(game, CharacterProbe("bh031-outside"), 2, 1);
                var immune = JzWmFixture.Field(game, LoadCard("BH", "BH043_diyage"), 2);
                var ours = game.CardManager.CreateCardInstance(CharacterProbe("bh031-own-institution", cost: 1), 1);
                var theirs = game.CardManager.CreateCardInstance(CharacterProbe("bh031-other-institution", cost: 2), 2);
                ours.PlayerTemplate.Organization = theirs.PlayerTemplate.Organization = "国家机构";
                game.ZoneManager.MoveToHand(ours, 1);
                game.ZoneManager.MoveToHand(theirs, 2);

                Assert.IsTrue(router.PlayCard(1, spell.UID, null, null, out string reason), reason);
                var choice = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, choice?.RequestKind);
                Assert.AreEqual(3, choice.OptionLabels.Count);
                gateway.AnswerModeAt(0, mode);
                JzWmFixture.Settle(game);
                if (mode == 2) AnswerDuel(gateway, ours, theirs, 1);

                Assert.AreEqual(defense + (mode == 0 ? 1 : 0), core.CurrentDefense);
                Assert.AreEqual(opposingDefense, otherCore.CurrentDefense);
                Assert.AreEqual(mode == 0, TargetValidity.IsBarrierBlocking(core, 2));
                Assert.AreEqual(mode == 1 ? 1 : 0, foe.Counters.GetValueOrDefault(GameMarkers.Lock));
                Assert.AreEqual(mode == 1 ? 1 : 0, covert.Counters.GetValueOrDefault(GameMarkers.Lock));
                Assert.AreEqual(mode == 1 ? 1 : 0, attachedCovert.Counters.GetValueOrDefault(GameMarkers.Lock),
                    "水域中的敌方地区附属潜伏后也应按暗藏者锁定一次");
                Assert.AreEqual(0, pureAttachment.Counters.GetValueOrDefault(GameMarkers.Lock), "不锁定纯附属");
                Assert.AreEqual(0, friend.Counters.GetValueOrDefault(GameMarkers.Lock));
                Assert.AreEqual(0, outside.Counters.GetValueOrDefault(GameMarkers.Lock));
                Assert.AreEqual(0, immune.Counters.GetValueOrDefault(GameMarkers.Lock));
                Assert.AreEqual(mode == 1 ? 2 : mode == 2 ? 1 : 0, game.EffectEngine.GetRenown(1));
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
                Assert.AreEqual(defense, core.CurrentDefense);
                Assert.IsFalse(TargetValidity.IsBarrierBlocking(core, 2));
            }
        }

        [Scenario("SCN-BH036-AURA-AND-STACK-TERMINATION")]
        public void TestBH036_本方附属资产获屏障_本方事务和激活能力免终止直到来源离场()
        {
            foreach (bool keepSource in new[] { true, false })
            {
                var game = NewGame();
                var source = BtFixture.Hand(game, "BH036_saiyilazhebizhe");
                var host = JzWmFixture.Field(game, CharacterProbe("bh036-host"));
                var enemy = JzWmFixture.Field(game, CharacterProbe("bh036-enemy"), 2);
                var gear = game.CardManager.CreateCardInstance(AttachmentProbe("bh036-gear"), 1);
                var theirGear = game.CardManager.CreateCardInstance(AttachmentProbe("bh036-their-gear"), 2);
                game.ZoneManager.AttachAndRegister(gear, host);
                game.ZoneManager.AttachAndRegister(theirGear, enemy);
                Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetUid: JzWmFixture.Area(game)), game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                var asset = JzWmFixture.Asset(game, 1, CardColor.Yellow);
                var otherAsset = JzWmFixture.Asset(game, 2, CardColor.Yellow);
                Assert.IsTrue(TargetValidity.IsBarrierBlocking(gear, 2));
                Assert.IsTrue(TargetValidity.IsBarrierBlocking(asset, 2));
                Assert.IsFalse(TargetValidity.IsBarrierBlocking(host, 2));
                Assert.IsFalse(TargetValidity.IsBarrierBlocking(theirGear, 1));
                Assert.IsFalse(TargetValidity.IsBarrierBlocking(otherAsset, 1));

                var spell = BtFixture.Hand(game, "BH031_shuixiazuoye");
                var counter = BtFixture.Hand(game, "XQ004_mochuxianshi", 2);
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, modeIndex: 1), game.TurnManager.LastPlayDenyReason);
                game.TurnManager.PriorityPlayerId = 2;
                Assert.IsTrue(game.TurnManager.PlayCard(2, counter.UID, targetCardUid: spell.UID), game.TurnManager.LastPlayDenyReason);
                var before = game.StackManager.ToSnapshot();
                Assert.IsTrue(before[0].TerminationProtectors?.Contains(source.UID) == true,
                    "本方条目应投影友方终止保护来源");
                Assert.IsTrue(before[1].TerminationProtectors == null, "敌方响应不得继承本方保护");
                if (!keepSource) game.CardManager.MoveCardToGraveyard(source);
                var after = game.StackManager.ToSnapshot();
                Assert.AreEqual(keepSource, after[0].TerminationProtectors?.Contains(source.UID) == true,
                    "前一份快照的保护来源不得跨快照复用");
                Assert.IsTrue(before[0].TerminationProtectors.Contains(source.UID), "旧快照必须保持独立");
                Assert.AreEqual(keepSource, TargetValidity.IsBarrierBlocking(gear, 2));
                Assert.AreEqual(keepSource, TargetValidity.IsBarrierBlocking(asset, 2));
                JzWmFixture.Settle(game);
                Assert.AreEqual(keepSource ? 2 : 0, game.EffectEngine.GetRenown(1));

                var caster = JzWmFixture.Field(game, LoadCard("JC", "JC003_weimuhuwei"));
                game.CardManager.AddCounter(enemy, GameMarkers.Shield);
                game.PlayerManager.GrantTemporaryMana(1, 3);
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(caster, caster.PlayerTemplate.EffectDataList[0], enemy));
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, enemy.Counters.GetValueOrDefault(GameMarkers.Shield));
                Assert.AreEqual(keepSource, enemy.IsTapped);
            }
        }

        [Scenario("SCN-BH036-HAND-GAMBIT-TAPS-FRIENDLY-ATTACHMENT")]
        public void TestBH036_手牌博弈只能横置本方未横置附属或取消_真弃牌后进行隐秘对抗()
        {
            var game = NewGame();
            var source = BtFixture.Hand(game, "BH036_saiyilazhebizhe");
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var support = game.CardManager.CreateCardInstance(AttachmentProbe("bh036-council-gear"), 1);
            var exhausted = game.CardManager.CreateCardInstance(AttachmentProbe("bh036-exhausted-gear"), 1);
            var hostile = game.CardManager.CreateCardInstance(AttachmentProbe("bh036-enemy-gear"), 2);
            game.ZoneManager.AttachAndRegister(support, CouncilOf(game, 1));
            game.ZoneManager.AttachAndRegister(exhausted, CouncilOf(game, 1));
            game.ZoneManager.AttachAndRegister(hostile, CouncilOf(game, 2));
            exhausted.SetTapped(true);
            var effect = FindEffect(source.PlayerTemplate, "BH036_3_MysticGambitTapAttachment");
            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
            router.ActivateAbility(source.UID, effect.EffectId, null, 1);
            var cost = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, cost?.RequestKind);
            Assert.AreEqual(1, cost.OptionUids.Count);
            Assert.AreEqual(support.UID, cost.OptionUids[0]);
            gateway.CancelAt(0);
            Assert.AreEqual(CardZone.Hand, source.CurrentZone);
            Assert.IsFalse(support.IsTapped);
            Assert.IsTrue(game.StackManager.IsEmpty);

            var shown = BtFixture.Hand(game, "BH029_yitizhiyuanzu");
            var rival = BtFixture.Hand(game, "BH031_shuixiazuoye", 2);
            router.ActivateAbility(source.UID, effect.EffectId, null, 1);
            gateway.AnswerAt(0, support.UID);
            Assert.IsTrue(support.IsTapped);
            Assert.IsFalse(hostile.IsTapped);
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
            JzWmFixture.Settle(game);
            AnswerDuel(gateway, shown, rival, 1);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BH036-HAND-GAMBIT-TAPS-FACE-DOWN-SECRET-PLAN")]
        public void TestBH036_横置本方背面秘密计划支付博弈代价且不展示()
        {
            var game = NewGame();
            var plan = PlaySecretPlan(1);
            var tappedPlan = PlaySecretPlan(1);
            tappedPlan.SetTapped(true);
            var rivalPlan = PlaySecretPlan(2);
            game.CardManager.AddCounter(plan, GameMarkers.Advance, 3);
            var source = BtFixture.Hand(game, "BH036_saiyilazhebizhe");
            var shown = BtFixture.Hand(game, "BH029_yitizhiyuanzu");
            var rival = BtFixture.Hand(game, "BH031_shuixiazuoye", 2);
            var effect = FindEffect(source.PlayerTemplate, "BH036_3_MysticGambitTapAttachment");
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
            int version = plan.VersionId;

            foreach (var illegal in new[] { tappedPlan, rivalPlan })
            {
                var cost = RequestCost();
                Assert.IsFalse(cost.OptionUids.Contains(illegal.UID));
                gateway.AnswerAt(0, illegal.UID);
                Assert.AreEqual(CardZone.Hand, source.CurrentZone);
                Assert.IsFalse(plan.IsTapped);
                Assert.IsFalse(rivalPlan.IsTapped);
                Assert.IsTrue(game.StackManager.IsEmpty);
            }

            var ownCost = RequestCost();
            Assert.AreEqual(1, ownCost.PlayerId);
            Assert.AreEqual(1, ownCost.OptionUids.Count);
            Assert.AreEqual(plan.UID, ownCost.OptionUids[0]);
            Assert.AreEqual(plan.PlayerTemplate.UID, ownCost.OptionCardRefs[0].TemplateUid);
            Assert.AreEqual(plan.PlayerTemplate.CardName, ownCost.OptionLabels[0]);
            gateway.AnswerAt(0, plan.UID);

            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
            Assert.AreEqual(1, game.StackManager.Entries.Count);
            Assert.AreEqual(source.UID, game.StackManager.Entries[0].SourceCardUid);
            var owner = System.Linq.Enumerable.Single(game.BuildSnapshotFor(1).Zones, card => card.StableId == plan.StableId);
            Assert.IsTrue(owner.IsPlanFaceDown && owner.IsTapped);
            Assert.AreEqual(plan.PlayerTemplate.UID, owner.TemplateUid);
            string wire = SnapshotSerializer.Serialize(game.BuildSnapshotFor(2));
            var hidden = System.Linq.Enumerable.Single(SnapshotSerializer.Deserialize(wire).Zones, card => card.StableId == plan.StableId);
            Assert.IsTrue(hidden.IsHidden && hidden.IsPlanFaceDown);
            Assert.IsTrue(string.IsNullOrEmpty(hidden.TemplateUid));
            Assert.IsFalse(wire.Contains("\"" + plan.UID + "\""));
            JzWmFixture.Settle(game);
            AnswerDuel(gateway, shown, rival, 1);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsTrue(plan.IsTapped && SecretPlanRule.IsFaceDown(plan));
            Assert.AreEqual(version, plan.VersionId);
            Assert.AreEqual(3, plan.Counters.GetValueOrDefault(GameMarkers.Advance));
            Assert.AreEqual(CouncilOf(game, 1), plan.AttachedTo);

            CardInstance PlaySecretPlan(int seat)
            {
                var card = BtFixture.Hand(game, "BH020_jihuabishimiyue", seat);
                var council = CouncilOf(game, seat);
                game.TurnManager.CurrentPhase = seat == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
                game.TurnManager.PriorityPlayerId = seat;
                Assert.IsTrue(game.TurnManager.PlayCard(seat, card.UID, targetCardUid: council.UID, playFaceDown: true),
                    game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                Assert.IsTrue(SecretPlanRule.IsFaceDown(card));
                Assert.AreEqual(council, card.AttachedTo);
                return card;
            }

            ChoiceRequest RequestCost()
            {
                BtFixture.Action(game);
                router.ActivateAbility(source.UID, effect.EffectId, null, 1);
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, request?.RequestKind);
                return ChoiceSerializer.DeserializeRequest(ChoiceSerializer.Serialize(
                    SnapshotFilter.ProjectChoiceTargets(request, 1, game.CardManager)));
            }
        }

        [Scenario("SCN-BH056-END-STEP-COUNTDOWN-AND-REVEALED-FACILITY")]
        public void TestBH056_实际时间倒计时_公开到首张设施_只在成功结附后重新放标志()
        {
            foreach (string branch in new[] { "countdown", "placed", "no-match", "no-host", "host-left" })
            {
                var game = NewGame();
                var structure = BtFixture.Hand(game, "BH056_jiuchanjiegou");
                Assert.AreEqual("圣甲虫产业", structure.PlayerTemplate.SubCardName);
                Assert.IsFalse(game.TurnManager.EstablishAsset(1, structure.UID));
                Assert.IsFalse(game.TurnManager.PlayCard(1, structure.UID, targetCardUid: CouncilOf(game, 2).UID));
                Assert.IsTrue(game.TurnManager.PlayCard(1, structure.UID, targetCardUid: CouncilOf(game, 1).UID),
                    game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                Assert.AreEqual(CouncilOf(game, 1), structure.AttachedTo);
                Assert.AreEqual(2, structure.Counters.GetValueOrDefault(GameMarkers.Time));
                if (branch != "countdown") game.CardManager.RemoveCounter(structure, GameMarkers.Time, 2);
                ClearDeck(game, 1);
                var bottom = PutOnDeckTop(game, 1, CharacterProbe("bh056-below"));
                var facility = branch == "no-match" ? null
                    : PutOnDeckTop(game, 1, LoadCard("BQ", "BQ075_binglihuayanshi"));
                var decoy = PutOnDeckTop(game, 1, CharacterProbe("bh056-not-an-attachment", subs: new[] { "设施" }));
                var other = PutOnDeckTop(game, 1, SorceryProbe("bh056-top"));
                string chosenArea = JzWmFixture.Area(game, 1);
                if (branch == "no-host")
                    foreach (string area in game.AreaManager.GetOrderedAreaUids()) game.AreaManager.UnregisterArea(area);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true, SuspendInspect = true });
                game.TurnManager.EnterPhase(TurnManager.TurnPhase.EndCleanup);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind, branch);
                gateway.AnswerOrderAt(0, 0);
                JzWmFixture.Settle(game);
                if (branch == "countdown")
                {
                    Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.InspectCards));
                    Assert.AreEqual(1, structure.Counters.GetValueOrDefault(GameMarkers.Time));
                    Assert.AreEqual(other, game.TurnManager.PeekDeckOf(1, 1)[0]);
                    continue;
                }
                foreach (int seat in new[] { 1, 2 })
                {
                    var display = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.InspectCards, display?.RequestKind, branch);
                    Assert.AreEqual(seat, display.PlayerId);
                    Assert.AreEqual(3, display.OptionUids.Count);
                    Assert.AreEqual(other.UID, display.OptionUids[0]);
                    Assert.AreEqual(decoy.UID, display.OptionUids[1]);
                    Assert.AreEqual((facility ?? bottom).UID, display.OptionUids[2]);
                    gateway.AnswerManyAt(0);
                }
                if (branch is "placed" or "host-left")
                {
                    var pick = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, pick?.RequestKind);
                    Assert.AreEqual(2, pick.OptionUids.Count);
                    Assert.IsTrue(pick.OptionUids.Contains(chosenArea));
                    if (branch == "host-left") game.AreaManager.UnregisterArea(chosenArea);
                    gateway.AnswerAt(0, chosenArea);
                }
                Assert.AreEqual(0, gateway.PendingCount, branch);
                Assert.AreEqual(branch == "placed" ? 2 : 0, structure.Counters.GetValueOrDefault(GameMarkers.Time), branch);
                if (facility != null)
                {
                    Assert.AreEqual(bottom, game.TurnManager.PeekDeckOf(1, 1)[0], branch);
                    Assert.AreEqual(branch == "placed" ? CardZone.AttachedZone : CardZone.Deck, facility.CurrentZone);
                    if (branch == "placed") Assert.AreEqual(chosenArea, facility.ZoneDetailId);
                }
                Assert.AreEqual(CardZone.Deck, decoy.CurrentZone);
                Assert.AreEqual(CardZone.Deck, other.CurrentZone);
            }
        }

        [Scenario("SCN-BH005-SECRET-ADVANCE-TRANSFORM-ENTER-DRAW")]
        public void TestBH005_秘密打出后第一推进保持背面_第二选区公开_以转变面进场并清标志再抓()
        {
            foreach (bool targetLost in new[] { false, true })
            {
                var game = NewGame();
                var plan = BtFixture.Hand(game, "BH005_jihuaxunidaoshi");
                var council = CouncilOf(game, 1);
                Assert.IsFalse(game.TurnManager.PlayCard(1, plan.UID, targetCardUid: council.UID, playFaceDown: true));
                game.CardManager.AddCounter(council, CouncilMarks.Secret);
                Assert.IsFalse(game.TurnManager.PlayCard(1, plan.UID, targetCardUid: CouncilOf(game, 2).UID, playFaceDown: true));
                Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, targetCardUid: council.UID, playFaceDown: true),
                    game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                Assert.AreEqual(council, plan.AttachedTo);
                Assert.IsTrue(plan.IsPlanFaceDown);
                int version = plan.VersionId;
                string area = JzWmFixture.Area(game, 1);
                var draw = PutOnDeckTop(game, 1, CharacterProbe("bh005-draw"));
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
                var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(router.AdvancePlan(1, plan.UID, out string first), first);
                Assert.IsTrue(plan.IsPlanFaceDown);
                Assert.AreEqual(1, plan.Counters.GetValueOrDefault(GameMarkers.Advance));
                game.CardManager.AddCounter(plan, GameMarkers.Time);
                Assert.AreEqual(0, gateway.PendingCount);
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(router.AdvancePlan(1, plan.UID, out string second), second);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerOrderAt(0, 0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
                Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(area));
                gateway.AnswerAt(0, area);
                Assert.IsFalse(plan.IsPlanFaceDown);
                Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone);
                int beforeMove = plan.VersionId;

                bool entered = false;
                int? versionAtEntry = null;
                game.ZoneManager.OnCardEnteredArea += card =>
                {
                    if (!ReferenceEquals(card, plan)) return;
                    entered = true;
                    versionAtEntry = card.VersionId;
                    Assert.AreEqual("ZHBH005_jihuaxunidaoshi", card.PlayerTemplate.UID);
                    Assert.AreEqual(CardCategory.Character, card.EffectiveCategoryFlag);
                    Assert.AreEqual(0, card.Counters.Count);
                    Assert.AreEqual(CardZone.Deck, draw.CurrentZone);
                };
                if (targetLost) game.AreaManager.UnregisterArea(area);
                var bus = (GameEventBus)typeof(TurnManager).GetField("_gameEventBus",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(game.TurnManager);
                var dispatch = (System.Action<GameEvent, TriggerContext>)typeof(GameEventBus).GetField("_dispatch",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(bus);
                var departures = new List<(TriggerContext Context, bool WasAttached)>();
                bus.SetDispatch((evt, ctx) =>
                {
                    if (evt == GameEvent.OnCardLeft && ReferenceEquals(ctx.ContextCard, plan))
                        departures.Add((ctx, plan.IsAttached));
                    dispatch(evt, ctx);
                });
                try { JzWmFixture.Settle(game); }
                finally { bus.SetDispatch(dispatch); }
                Assert.AreEqual(targetLost ? 0 : 1, departures.Count, "真实迁区只收一次旧身份；无合法落点时不收");
                if (!targetLost)
                {
                    Assert.IsTrue(departures[0].WasAttached, "先收旧身份，不能先清除旧结附状态");
                    Assert.AreEqual(CardZone.AttachedZone, departures[0].Context.SourceZoneAtTrigger);
                    Assert.AreEqual(2, departures[0].Context.LeftCounters.GetValueOrDefault(GameMarkers.Advance),
                        "离场快照仍看得到原来两枚推进标志");
                    Assert.AreEqual(1, departures[0].Context.LeftCounters.GetValueOrDefault(GameMarkers.Time));
                }
                Assert.AreEqual(!targetLost, entered);
                Assert.AreEqual(targetLost ? (int?)null : beforeMove + 1, versionAtEntry,
                    "进场时已按实际换区变版，准备角色面不另加一次");
                Assert.AreEqual(beforeMove + (targetLost ? 0 : 1), plan.VersionId,
                    "没有合法落点不变版；成功只为实际换区变版一次");
                Assert.AreEqual(targetLost ? CardZone.Deck : CardZone.Hand, draw.CurrentZone);
                if (targetLost)
                {
                    Assert.AreEqual("BH005_jihuaxunidaoshi", plan.PlayerTemplate.UID);
                    Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone);
                    game.CardManager.AddCounter(plan, GameMarkers.Advance);
                    Assert.AreEqual(0, gateway.PendingCount);
                    continue;
                }
                Assert.IsTrue(version < plan.VersionId);
                Assert.AreEqual(area, plan.ZoneDetailId);
                Assert.IsNull(plan.AttachedTo);
                Assert.IsFalse(council.AttachedCards.Contains(plan));
                Assert.AreEqual(0, plan.CurrentFirstStrikeInvestigation);
                game.TurnManager.PriorityPlayerId = 1;
                var legality = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager, game.ZoneManager, 1);
                Assert.IsTrue(legality.AdvancePlanUids.Contains(plan.UID));
                Assert.IsTrue(router.AdvancePlan(1, plan.UID, out string third), third);
                Assert.AreEqual(1, plan.CurrentFirstStrikeInvestigation);
                Assert.IsTrue(plan.HasIcon("白眼"));
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(router.AdvancePlan(1, plan.UID, out string fourth), fourth);
                Assert.AreEqual(2, plan.CurrentFirstStrikeInvestigation);
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsTrue(CombatManager.ParticipatedInCombat(plan, 1, area));
                int power = game.AreaManager.GetPowerMark(area, 1);
                game.CombatManager.InputGateway = gateway;
                game.TurnManager.CurrentPhase = TurnManager.TurnPhase.CombatInvestigation;
                var investigation = game.CombatManager.ResolveAreaCombatAsync(CombatManager.CombatType.Investigation,
                    area, game.AreaManager.GetSlotIndex(area));
                var distribution = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.CombatInvestigation, distribution?.RequestKind);
                Assert.AreEqual(1, distribution.PlayerId);
                Assert.AreEqual(2, distribution.Amount);
                gateway.AnswerManyAt(0, distribution.OptionUids[0]);
                investigation.GetAwaiter().GetResult();
                var wit = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, wit?.RequestKind);
                Assert.AreEqual(1, wit.OptionUids.Count);
                gateway.AnswerOrderAt(0, 0);
                JzWmFixture.Settle(game);
                Assert.AreEqual(power + 1, game.AreaManager.GetPowerMark(area, 1));
                game.CardManager.MoveCardToGraveyard(plan);
                Assert.AreEqual("BH005_jihuaxunidaoshi", plan.PlayerTemplate.UID);
                Assert.AreEqual(0, plan.Counters.Count);
            }
        }

        [Scenario("SCN-BH015-PAID-VAMPIRE-FORMS-DRINK-AND-DRAW")]
        public void TestBH015_真付费改变两种形态_饮血选择与条件抓牌_离场还原()
        {
            var game = NewGame();
            var apprentice = BtFixture.Hand(game, "BH015_yexinxuetu");
            Assert.IsTrue(game.TurnManager.PlayCard(1, apprentice.UID, targetUid: JzWmFixture.Area(game)), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            var first = FindEffect(apprentice.PlayerTemplate, "BH015_1_BecomeVampireThenDrink");
            var second = FindEffect(apprentice.PlayerTemplate, "BH015_2_BecomeVampireMageThenDraw");
            var draw = PutOnDeckTop(game, 1, CharacterProbe("bh015-draw"));
            var blood = BtFixture.Hand(game, "BQ040_xianxue");
            game.ZoneManager.MoveToGraveyard(blood, 1);

            int mana = game.PlayerManager.GetAvailableMana(1);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(apprentice, second, null));
            Assert.AreEqual(mana - 3, game.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(game);
            Assert.IsTrue(apprentice.HasSubCategory("人类"));
            Assert.AreEqual(CardZone.Deck, draw.CurrentZone);

            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(apprentice, first, null));
            Assert.AreEqual(mana - 5, game.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(game);
            Assert.IsTrue(apprentice.HasSubCategory("吸血鬼"));
            Assert.IsFalse(apprentice.HasSubCategory("人类"));
            Assert.IsFalse(apprentice.HasSubCategory("奴仆"));
            Assert.AreEqual(1, apprentice.CurrentFirstStrikeStrength);
            Assert.AreEqual(1, apprentice.CurrentPower);
            Assert.AreEqual(1, apprentice.CurrentDefense);
            var choice = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCards, choice?.RequestKind);
            Assert.IsTrue(choice.OptionUids.Contains(blood.UID));
            gateway.AnswerManyAt(0, blood.UID);
            Assert.AreEqual(apprentice, blood.AttachedTo);
            game.CardManager.MoveCardToGraveyard(blood);

            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(apprentice, second, null));
            Assert.AreEqual(mana - 8, game.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(game);
            Assert.IsTrue(apprentice.HasSubCategory("吸血鬼"));
            Assert.IsTrue(apprentice.HasSubCategory("法师"));
            Assert.AreEqual(0, apprentice.CurrentFirstStrikeStrength);
            Assert.AreEqual(2, apprentice.CurrentInvestigation);
            Assert.AreEqual(1, apprentice.CurrentStrength);
            Assert.AreEqual(1, apprentice.CurrentPower);
            Assert.AreEqual(2, apprentice.CurrentDefense);
            Assert.AreEqual(CardZone.Hand, draw.CurrentZone);
            game.CardManager.MoveCardToGraveyard(apprentice);
            Assert.IsFalse(apprentice.HasSubCategory("法师"));
            Assert.IsFalse(apprentice.HasSubCategory("吸血鬼"));
            Assert.IsTrue(apprentice.HasSubCategory("人类"));
        }

        [Scenario("SCN-BH018-DEPLOY-REVEAL-STRIKE-AND-BLOOD-LATENT")]
        public void TestBH018_秘密派遣现身锁同区袭击_装备打出被拒_鲜血代价后真潜伏()
        {
            var game = NewGame();
            var turtle = BtFixture.Hand(game, "BH018_yihuaegui");
            var foe = JzWmFixture.Field(game, CharacterProbe("bh018-strike-foe", def: 4), 2);
            var elsewhere = JzWmFixture.Field(game, CharacterProbe("bh018-strike-away", def: 4), 2, 1);
            var area = JzWmFixture.Area(game);
            Assert.IsFalse(game.TurnManager.PlayCard(1, turtle.UID, targetUid: area));
            Assert.IsTrue(game.TurnManager.DeployCovert(1, turtle.UID, area));
            Assert.IsTrue(turtle.IsCovert);
            Assert.AreEqual(0, foe.Damage);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.RevealCovert(1, turtle.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerOrderAt(0, 0);
            var strike = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, strike?.RequestKind);
            Assert.IsTrue(strike.OptionUids.Contains(foe.UID));
            Assert.IsFalse(strike.OptionUids.Contains(elsewhere.UID));
            gateway.AnswerAt(0, foe.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, foe.Damage);
            Assert.AreEqual(0, elsewhere.Damage);
            var gear = BtFixture.Hand(game, "JC019_mierdundezhenmoqiang");
            Assert.IsTrue(gear.HasSubCategory("装备"));
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(game.TurnManager.PlayCard(1, gear.UID, targetCardUid: turtle.UID));
            Assert.AreEqual(CardZone.Hand, gear.CurrentZone);

            ClearHand(game, 1);
            var blood = BtFixture.Hand(game, "BQ040_xianxue");
            var quick = FindEffect(turtle.PlayerTemplate, "BH018_5_QuickDiscardBloodLatent");
            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
            router.ActivateAbility(turtle.UID, quick.EffectId, null, 1);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, blood.UID);
            Assert.AreEqual(CardZone.Graveyard, blood.CurrentZone);
            Assert.IsFalse(turtle.IsCovert);
            JzWmFixture.Settle(game);
            Assert.IsTrue(turtle.IsCovert);
        }

        [Scenario("SCN-BH042-SECRET-WITHDRAW-AFTER-REAL-AREA-WIN")]
        public void TestBH042_有隐秘时实际赢区撤回_无标志时置底()
        {
            foreach (bool secret in new[] { false, true })
            {
                var game = NewGame();
                string area = JzWmFixture.Area(game);
                var card = BtFixture.Hand(game, "BH042_weilianfufu");
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetUid: area), game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                if (secret) game.CardManager.AddCounter(CouncilOf(game, 1), CouncilMarks.Secret);
                bool arrivedAtBottom = false;
                game.ZoneManager.OnCardMoved += (moved, zone, _, _) =>
                {
                    if (moved != card || zone != CardZone.Deck) return;
                    var deck = game.TurnManager.PeekDeckOf(1, game.TurnManager.GetDeckOf(1).Count);
                    arrivedAtBottom |= deck[deck.Count - 1] == card;
                };
                var areaCard = game.AreaManager.GetAreaInstance(area);
                game.AreaManager.AddPowerMark(area, 2, areaCard.AreaTemplate.RequiredPower);
                game.AreaManager.TryStartAreaWin(game.StackManager);
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.ScoreZone, areaCard.CurrentZone);
                Assert.AreEqual(secret ? CardZone.Hand : CardZone.Deck, card.CurrentZone);
                Assert.AreEqual(!secret, arrivedAtBottom, "在地区赢取后续触发前核对归位时的实际库底");
            }
        }

        [Scenario("SCN-BH044-GRAVEYARD-PLAY-DOMAIN-AND-NESTED-ATTACHMENT")]
        public void TestBH044_只能墓地实打_角色拦双方死领域_圣甲虫二级附属同步离场()
        {
            var game = NewGame();
            string region = JzWmFixture.Area(game);
            var host = JzWmFixture.Field(game, CharacterProbe("bh044-character", def: 3));
            var rival = JzWmFixture.Field(game, CharacterProbe("bh044-enemy"));
            game.ZoneManager.ChangeController(rival, 2);
            var sample = BtFixture.Hand(game, "BH044_mianyitiyangben");
            Assert.IsFalse(game.TurnManager.PlayCard(1, sample.UID, targetCardUid: host.UID));
            Assert.AreEqual(CardZone.Hand, sample.CurrentZone);
            game.ZoneManager.MoveToGraveyard(sample, 1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, sample.UID, targetCardUid: rival.UID));
            Assert.IsTrue(game.TurnManager.PlayCard(1, sample.UID, targetCardUid: host.UID), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, sample.AttachedTo);
            Assert.AreEqual(4, host.CurrentDefense);

            foreach (int seat in new[] { 1, 2 })
            {
                game.TurnManager.CurrentPhase = seat == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
                game.TurnManager.PriorityPlayerId = seat;
                var deathGear = BtFixture.Hand(game, "JC093_yuanlingzhouren", seat);
                Assert.IsFalse(game.TurnManager.PlayCard(seat, deathGear.UID, targetCardUid: host.UID));
                Assert.AreEqual(CardZone.Hand, deathGear.CurrentZone);
                var deathCaster = JzWmFixture.Field(game, LoadCard("JC", "JC123_yinhunzhezhudi"), seat);
                Assert.IsFalse(game.PlayerActionService.ActivateAbility(deathCaster, deathCaster.PlayerTemplate.EffectDataList[0], host));
            }
            var ordinaryGear = BtFixture.Hand(game, "JC019_mierdundezhenmoqiang", 2);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, ordinaryGear.UID, targetCardUid: host.UID), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, ordinaryGear.AttachedTo);

            var factory = BtFixture.Hand(game, "BQ075_binglihuayanshi");
            var otherFactory = BtFixture.Hand(game, "XQ025_jiankongtantou");
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.PlayCard(1, factory.UID, targetUid: region), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.PlayCard(1, otherFactory.UID, targetUid: region), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            game.CardManager.MoveCardToGraveyard(sample);
            Assert.AreEqual(3, host.CurrentDefense);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(game.TurnManager.PlayCard(1, sample.UID, targetCardUid: otherFactory.UID));
            Assert.IsTrue(game.TurnManager.PlayCard(1, sample.UID, targetCardUid: factory.UID), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(factory, sample.AttachedTo);
            Assert.IsTrue(factory.HasIcon("黑眼"));
            Assert.AreEqual(1, factory.CurrentInvestigation);
            var watcherCard = CharacterProbe("bh044-leave-event-watcher");
            watcherCard.EffectDataList.Add(new EffectData
            {
                EffectId = "TestWatchSampleLeave",
                Timing = EffectTiming.OnCardLeft,
                Scope = ZoneScope.AreaZone,
                EventCardFilter = "名称:免疫体样本",
                Forced = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { GameMarkers.Time, "1" } },
                },
            });
            var watcher = JzWmFixture.Field(game, watcherCard);
            game.CardManager.MoveCardToGraveyard(factory);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, factory.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, sample.CurrentZone);
            Assert.IsNull(sample.AttachedTo);
            Assert.AreEqual(1, watcher.Counters.GetValueOrDefault(GameMarkers.Time));
        }

        [Scenario("SCN-BH057-BOTH-CHOOSE-CATEGORIES-ENTER-OPPONENT-PAYS")]
        public void TestBH057_双方各选角色类别_双命中只一次_入场敌方实付或放弃抓牌()
        {
            var game = NewGame();
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true, SuspendNumberInput = true });
            var feud = BtFixture.Hand(game, "BH057_yuangusudi");
            Assert.IsFalse(game.TurnManager.PlayCard(1, feud.UID, targetCardUid: CouncilOf(game, 2).UID));
            Assert.IsTrue(game.TurnManager.PlayCard(1, feud.UID, targetCardUid: CouncilOf(game, 1).UID), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerOrderAt(0, 0);
            JzWmFixture.Settle(game);
            foreach (int seat in new[] { 1, 2 })
            {
                var pick = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, pick?.RequestKind);
                Assert.AreEqual(seat, pick.PlayerId);
                Assert.IsTrue(pick.OptionUids.Contains("人类"));
                Assert.IsTrue(pick.OptionUids.Contains("法师"));
                gateway.AnswerAt(0, seat == 1 ? "人类" : "法师");
            }
            Assert.AreEqual("人类|法师", feud.ChosenSubCategory);

            foreach (int seat in new[] { 1, 2 })
            {
                int payer = 3 - seat;
                int available = game.PlayerManager.GetAvailableMana(payer);
                var top = PutOnDeckTop(game, payer, CharacterProbe($"bh057-pay-draw-{payer}"));
                var incoming = game.CardManager.CreateCardInstance(CharacterProbe($"bh057-dual-entry-{seat}",
                    subs: new[] { "人类", "法师" }), seat);
                game.ZoneManager.MoveToHand(incoming, seat);
                game.TurnManager.CurrentPhase = seat == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
                game.TurnManager.PriorityPlayerId = seat;
                Assert.IsTrue(game.TurnManager.PlayCard(seat, incoming.UID, targetUid: JzWmFixture.Area(game)), game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                var order = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                Assert.AreEqual(1, order.OptionUids.Count);
                gateway.AnswerOrderAt(0, 0);
                JzWmFixture.Settle(game);
                var pay = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.NumberInput, pay?.RequestKind);
                Assert.AreEqual(payer, pay.PlayerId);
                gateway.AnswerAmountAt(0, seat == 1 ? 1 : 0);
                Assert.AreEqual(seat == 1 ? CardZone.Hand : CardZone.Deck, top.CurrentZone);
                Assert.AreEqual(available - (seat == 1 ? 1 : 0), game.PlayerManager.GetAvailableMana(payer));
            }
            var other = game.CardManager.CreateCardInstance(CharacterProbe("bh057-unselected", subs: new[] { "工程师" }), 1);
            game.ZoneManager.MoveToHand(other, 1);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.PlayCard(1, other.UID, targetUid: JzWmFixture.Area(game)));
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BH023-TIME-FOUR-ORDERED-ZERO-TO-TWO-MODES")]
        public void TestBH023_隐秘额外时间_零至二项按所选顺序_离场后仍用入栈地区()
        {
            foreach (string branch in new[] { "zero", "one", "cancel", "move-damage", "sacrifice-destroy" })
            {
                var game = NewGame();
                var source = BtFixture.Hand(game, "BH023_yuguolaolunsi");
                string area = JzWmFixture.Area(game);
                var local = JzWmFixture.Field(game, CharacterProbe("bh023-local", def: 4), 2);
                var away = JzWmFixture.Field(game, CharacterProbe("bh023-away", def: 4), 2, 1);
                var helper = JzWmFixture.Field(game, CharacterProbe("bh023-friendly-time"));
                bool secret = branch == "one";
                if (secret) game.CardManager.AddCounter(CouncilOf(game, 1), CouncilMarks.Secret);
                Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetUid: area), game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                Assert.AreEqual(secret ? 4 : 2, source.Counters.GetValueOrDefault(GameMarkers.Time));
                game.CardManager.AddCounter(helper, GameMarkers.Time, 2);
                game.CardManager.AddCounter(local, GameMarkers.Time, 6);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
                var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
                var ability = FindEffect(source.PlayerTemplate, "BH023_3_PayFourTimeChooseUpToTwo");
                game.TurnManager.PriorityPlayerId = 1;
                router.ActivateAbility(source.UID, ability.EffectId, null, 1);
                var first = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, first?.RequestKind, branch);
                Assert.AreEqual(5, first.OptionLabels.Count);
                if (branch == "cancel")
                {
                    gateway.CancelAt(0);
                    Assert.IsTrue(game.StackManager.IsEmpty);
                    Assert.AreEqual(2, source.Counters.GetValueOrDefault(GameMarkers.Time));
                    Assert.AreEqual(2, helper.Counters.GetValueOrDefault(GameMarkers.Time));
                    continue;
                }
                int firstPick = branch switch { "zero" => 4, "move-damage" => 0, "sacrifice-destroy" => 2, _ => 3 };
                gateway.AnswerModeAt(0, firstPick);
                if (branch != "zero")
                {
                    var second = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, second?.RequestKind);
                    Assert.AreEqual(4, second.OptionLabels.Count);
                    Assert.IsFalse(second.OptionLabels.Contains(first.OptionLabels[firstPick]));
                    gateway.AnswerModeAt(0, branch switch { "move-damage" => 0, "sacrifice-destroy" => 2, _ => 3 });
                }
                var payment = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, payment?.RequestKind);
                Assert.AreEqual(4, payment.NumberMax);
                Assert.IsTrue(payment.OptionUids.Contains(source.UID));
                Assert.IsTrue(payment.OptionUids.Contains(helper.UID));
                Assert.IsFalse(payment.OptionUids.Contains(local.UID));
                gateway.AnswerAllocationAt(0, (source.UID, 2), (helper.UID, 2));
                Assert.AreEqual(secret ? 2 : 0, source.Counters.GetValueOrDefault(GameMarkers.Time));
                Assert.AreEqual(0, helper.Counters.GetValueOrDefault(GameMarkers.Time));
                Assert.AreEqual(6, local.Counters.GetValueOrDefault(GameMarkers.Time));
                var entry = game.StackManager.Top;
                Assert.AreEqual(branch == "zero" ? 0 : branch == "one" ? 1 : 2, entry.OrderedActivationModes.Count);
                if (branch == "move-damage")
                {
                    Assert.AreEqual(ActionVerb.PutCardOnDeckTop, entry.OrderedActivationModes[0].Actions[0].Verb);
                    Assert.AreEqual(ActionVerb.DealDamage, entry.OrderedActivationModes[1].Actions[0].Verb);
                }
                JzWmFixture.Settle(game);
                if (branch == "sacrifice-destroy")
                {
                    foreach (int player in new[] { 1, 2 })
                    {
                        var sacrifice = gateway.PendingRequestAt(0);
                        Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, sacrifice?.RequestKind);
                        Assert.AreEqual(player, sacrifice.PlayerId);
                        Assert.IsFalse(game.AreaManager.IsAreaDestroyed(area));
                        gateway.AnswerAt(0, sacrifice.OptionUids[0]);
                        Assert.AreEqual(7, game.ZoneManager.GetZoneCards(CardZone.AssetZone, player).Count);
                    }
                }
                Assert.AreEqual(branch is "one" or "sacrifice-destroy", game.AreaManager.IsAreaDestroyed(area));
                Assert.AreEqual(branch == "move-damage" ? CardZone.Deck : CardZone.AreaZone, source.CurrentZone);
                if (branch == "move-damage") Assert.AreEqual(source, game.TurnManager.PeekDeckOf(1, 1)[0]);
                Assert.AreEqual(branch == "move-damage" ? 1 : 0, local.Damage);
                Assert.AreEqual(0, away.Damage);
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        private static void AnswerDuel(PendingGateway gw, CardInstance first, CardInstance second, int winner)
        {
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, first.UID);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, second.UID);
            var reward = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward?.RequestKind);
            Assert.AreEqual(winner, reward.PlayerId);
            gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);
        }

        [Scenario("SCN-BH026-ATTACH-OWN-COUNCIL-PREPARE-TIME")]
        public void TestBH026_只结附本方秘社_准备步骤可选放时间标志()
        {
            foreach (bool accept in new[] { false, true })
            {
                var g = NewGame();
                var device = BtFixture.Hand(g, "BH026_yuguodesushizhuangzhi");
                var friendly = CouncilOf(g, 1);
                var enemy = CouncilOf(g, 2);
                Assert.IsFalse(g.TurnManager.PlayCard(1, device.UID, targetCardUid: enemy.UID));
                Assert.IsTrue(g.TurnManager.PlayCard(1, device.UID, targetCardUid: friendly.UID),
                    g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AttachedZone, device.CurrentZone);
                Assert.AreEqual(friendly, device.AttachedTo);
                Assert.IsFalse(device.Counters.ContainsKey(GameMarkers.Time), "打出时不放时间标志");

                var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
                g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
                var order = gw.PendingRequestAt(0);
                Assert.IsNotNull(order);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order.RequestKind);
                Assert.AreEqual(1, order.OptionUids.Count);
                Assert.AreEqual(device.UID, order.OptionUids[0]);
                Assert.IsFalse(order.OptionForced[0]);
                if (accept) gw.AnswerOrderAt(0, 0);
                else gw.CancelAt(0);
                JzWmFixture.Settle(g);

                Assert.AreEqual(accept ? 1 : 0, device.Counters.TryGetValue(GameMarkers.Time, out int time) ? time : 0);
                Assert.IsFalse(friendly.Counters.ContainsKey(GameMarkers.Time), "放在装置上，不放在秘社上");
                Assert.AreEqual(0, gw.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH026-SPLIT-COST-REVEAL-ENTER-AND-LATENT")]
        public void TestBH026_两卡恰付两个时间标志_确认展示后可置入且回合末潜伏原版本()
        {
            foreach (string branch in new[] { "entry", "decline", "non-character", "changed-version" })
            {
                var g = NewGame();
                var device = BtFixture.Hand(g, "BH026_yuguodesushizhuangzhi");
                Assert.IsTrue(g.TurnManager.PlayCard(1, device.UID, targetCardUid: CouncilOf(g, 1).UID));
                JzWmFixture.Settle(g);
                BtFixture.Action(g);
                var first = JzWmFixture.Field(g, CharacterProbe("bh026-cost-first"), 1, 0);
                var second = JzWmFixture.Field(g, CharacterProbe("bh026-cost-second"), 1, 1);
                var enemy = JzWmFixture.Field(g, CharacterProbe("bh026-cost-enemy"), 2, 0);
                g.CardManager.AddCounter(first, GameMarkers.Time, 1);
                g.CardManager.AddCounter(second, GameMarkers.Time, 1);
                g.CardManager.AddCounter(enemy, GameMarkers.Time, 2);
                var top = PutOnDeckTop(g, 1, branch == "non-character"
                    ? LoadCard("BH", "BH030_yinjiucizhi") : CharacterProbe("bh026-top"));
                string area = JzWmFixture.Area(g, 1);
                var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendInspect = true });
                int manaBefore = g.PlayerManager.GetAvailableMana(1);

                System.Threading.Tasks.Task<bool> Begin()
                {
                    var activation = g.TurnManager.ActivateAbilityWithChoicesAsync(1, device.UID,
                        "BH026_3_RevealTopOptionalEntryThenLatent", null, -1);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gw.PendingRequestAt(0)?.RequestKind);
                    gw.AnswerAt(0, area);
                    var allocation = gw.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, allocation?.RequestKind);
                    Assert.AreEqual(2, allocation.NumberMax);
                    Assert.IsTrue(allocation.OptionUids.Contains(first.UID) && allocation.OptionUids.Contains(second.UID));
                    Assert.IsFalse(allocation.OptionUids.Contains(enemy.UID));
                    return activation;
                }

                var invalid = Begin();
                gw.AnswerAllocationAt(0, (first.UID, 1));
                Assert.IsFalse(invalid.GetAwaiter().GetResult());
                var exceedsCapacity = Begin();
                gw.AnswerAllocationAt(0, (first.UID, 2), (second.UID, 1));
                Assert.IsFalse(exceedsCapacity.GetAwaiter().GetResult());
                var cancelled = Begin();
                gw.CancelAt(0);
                Assert.IsFalse(cancelled.GetAwaiter().GetResult());
                Assert.IsFalse(device.IsTapped);
                Assert.AreEqual(manaBefore, g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(1, first.Counters[GameMarkers.Time]);
                Assert.AreEqual(1, second.Counters[GameMarkers.Time]);
                Assert.IsTrue(g.StackManager.IsEmpty);

                var valid = Begin();
                gw.AnswerAllocationAt(0, (first.UID, 1), (second.UID, 1));
                Assert.IsTrue(valid.GetAwaiter().GetResult());
                Assert.IsTrue(device.IsTapped, "正确支付两个时间标志后横置发动本卡");
                Assert.AreEqual(manaBefore - 1, g.PlayerManager.GetAvailableMana(1));
                Assert.IsFalse(first.Counters.ContainsKey(GameMarkers.Time));
                Assert.IsFalse(second.Counters.ContainsKey(GameMarkers.Time));
                Assert.AreEqual(2, enemy.Counters[GameMarkers.Time]);
                JzWmFixture.Settle(g);

                for (int seat = 1; seat <= 2; seat++)
                {
                    var display = gw.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.InspectCards, display?.RequestKind);
                    Assert.AreEqual(seat, display.PlayerId);
                    Assert.AreEqual(top.UID, display.OptionUids[0]);
                    Assert.AreEqual(CardZone.Deck, top.CurrentZone);
                    gw.AnswerManyAt(0);
                }
                bool enters = branch is "entry" or "changed-version";
                if (branch != "non-character")
                {
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gw.PendingRequestAt(0)?.RequestKind);
                    gw.AnswerAt(0, enters ? EffectEngine.DirectAskYesUid : EffectEngine.DirectAskNoUid);
                }
                JzWmFixture.Settle(g);
                Assert.AreEqual(enters ? CardZone.AreaZone : CardZone.Deck, top.CurrentZone);
                if (enters) Assert.AreEqual(area, top.ZoneDetailId);
                Assert.IsFalse(top.IsCovert, "效果进场后先保持正面");
                if (branch == "changed-version")
                {
                    top.SetCovert(true);
                    Assert.IsTrue(g.CardManager.RevealCard(top));
                }
                g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndCleanup);
                JzWmFixture.Settle(g);
                Assert.AreEqual(branch == "entry", top.IsCovert);
                Assert.AreEqual(0, gw.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH027-PREPARE-OUT-OF-CONTROL-MARK")]
        public void TestBH027_准备强制造成创伤并移除本方失控_其后才可选择抓牌()
        {
            foreach (var (ownMarks, draw) in new[] { (0, false), (2, false), (2, true) })
            {
                var g = NewGame();
                var card = BtFixture.Hand(g, "BH027_juejuedeshiguan");
                var council = CouncilOf(g, 1);
                var enemyCouncil = CouncilOf(g, 2);
                int manaBefore = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, targetUid: JzWmFixture.Area(g)), g.TurnManager.LastPlayDenyReason);
                Assert.AreEqual(manaBefore - card.PlayerTemplate.Cost, g.PlayerManager.GetAvailableMana(1));
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AreaZone, card.CurrentZone);
                g.CardManager.AddCounter(enemyCouncil, "失控标志", 1);
                if (ownMarks > 0) g.CardManager.AddCounter(council, "失控标志", ownMarks);
                var top = PutOnDeckTop(g, 1, LoadCard("BH", "BH001_xunilangyouzhe"));
                var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });

                g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
                if (ownMarks > 0)
                {
                    var order = gw.PendingRequestAt(0);
                    Assert.IsNotNull(order);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order.RequestKind);
                    Assert.AreEqual(1, order.OptionUids.Count);
                    Assert.AreEqual(card.UID, order.OptionUids[0]);
                    Assert.IsTrue(order.OptionForced[0]);
                    gw.CancelAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gw.PendingRequestAt(0)?.RequestKind);
                    gw.AnswerOrderAt(0, 0);
                    Assert.AreEqual(card.UID, g.StackManager.Top?.SourceCardUid);
                    JzWmFixture.Settle(g);
                    var opt = gw.PendingRequestAt(0);
                    Assert.IsNotNull(opt);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, opt.RequestKind);
                    Assert.AreEqual(1, opt.PlayerId);
                    Assert.AreEqual(1, card.Trauma, "弹出可选抓牌之前已经造成创伤");
                    Assert.AreEqual(1, CouncilMarks.CountOn(council, "失控标志"));
                    Assert.AreEqual(CardZone.Deck, top.CurrentZone, "未应答前不能抓牌");
                    gw.AnswerAt(0, opt.OptionUids[draw ? 0 : 1]);
                }
                JzWmFixture.Settle(g);
                Assert.AreEqual(ownMarks > 0 ? 1 : 0, card.Trauma);
                Assert.AreEqual(0, card.Damage);
                Assert.AreEqual(ownMarks > 0 ? ownMarks - 1 : 0, CouncilMarks.CountOn(council, "失控标志"));
                Assert.AreEqual(1, CouncilMarks.CountOn(enemyCouncil, "失控标志"));
                Assert.AreEqual(draw ? CardZone.Hand : CardZone.Deck, top.CurrentZone);
                Assert.AreEqual(0, gw.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH027-STALE-SOURCE-CANCELS-WHOLE-TRIGGER")]
        public void TestBH027_来源变版后整条准备触发不结算()
        {
            foreach (bool returnToSameArea in new[] { false, true })
            {
                var g = NewGame();
                var source = JzWmFixture.Field(g, LoadCard("BH", "BH027_juejuedeshiguan"));
                var council = CouncilOf(g, 1);
                g.CardManager.AddCounter(council, "失控标志", 1);
                var top = PutOnDeckTop(g, 1, LoadCard("BH", "BH001_xunilangyouzhe"));
                var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });

                g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerOrderAt(0, 0);
                var entry = g.StackManager.Top;
                Assert.AreEqual("BH027_1_PrepareTraumaRemoveOutOfControlOptionalDraw", entry?.EffectDataEffect?.EffectId);
                Assert.AreEqual(source.VersionId, entry.SourceVersionId);

                string area = source.ZoneDetailId;
                g.ZoneManager.MoveToHand(source, 1);
                if (returnToSameArea) Assert.IsTrue(g.CardManager.MoveCardToArea(source, area));
                Assert.IsTrue(source.VersionId > entry.SourceVersionId);
                JzWmFixture.Settle(g);

                Assert.AreEqual(returnToSameArea ? CardZone.AreaZone : CardZone.Hand, source.CurrentZone);
                Assert.AreEqual(0, source.Trauma);
                Assert.AreEqual(1, CouncilMarks.CountOn(council, "失控标志"));
                Assert.AreEqual(CardZone.Deck, top.CurrentZone);
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        // ==================== 5. BH030 引咎辞职 ====================

        [Scenario("SCN-BH030-PLAY-ENEMY-CHOOSES-LATENT")]
        public void TestBH030_敌方玩家自选角色潜伏并独立获名誉点_无角色仍获名誉点()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var e1 = JzWmFixture.Field(g, CharacterProbe("bh030-e1"), 2, 0);
            var e2 = JzWmFixture.Field(g, CharacterProbe("bh030-e2"), 2, 0);
            var ally = JzWmFixture.Field(g, CharacterProbe("bh030-a1"), 1, 0);

            var card = BtFixture.Hand(g, "BH030_yinjiucizhi");
            var secondCopy = BtFixture.Hand(g, "BH030_yinjiucizhi");
            int renownBefore = g.EffectEngine.GetRenown(1);
            int enemyRenownBefore = g.EffectEngine.GetRenown(2);
            int manaBefore = g.PlayerManager.GetAvailableMana(1);

            // ① 目标玩家为敌方 P2：由 P2 选择 e2 潜伏，P1 获得 1 名誉点
            Assert.IsFalse(g.TurnManager.PlayCard(1, card.UID, targetPlayerId: 1), "不得指定自己");
            Assert.AreEqual(manaBefore, g.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Hand, card.CurrentZone);
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, targetPlayerId: 2), g.TurnManager.LastPlayDenyReason);
            Assert.AreEqual(manaBefore - card.PlayerTemplate.Cost, g.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount, "应向目标敌方玩家 P2 弹出选角色窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(2, req.PlayerId, "选择者必须是目标敌方玩家 P2");
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, req.RequestKind);
            Assert.IsTrue(req.OptionUids.Contains(e1.UID) && req.OptionUids.Contains(e2.UID));
            Assert.IsFalse(req.OptionUids.Contains(ally.UID), "本方角色不得出现在敌方候选中");
            gw.AnswerAt(0, e2.UID);
            JzWmFixture.Settle(g);

            Assert.IsTrue(e2.IsCovert, "敌方选择的 e2 应潜伏");
            Assert.IsFalse(e1.IsCovert, "未选中的 e1 应保持正面");
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone);
            Assert.AreEqual(renownBefore + 1, g.EffectEngine.GetRenown(1), "施放者 P1 应获得 1 点名誉点");

            // ② 敌方无正面角色时：潜伏段跳过，独立第二句仍授予 1 点名誉点
            g.ZoneManager.MoveToGraveyard(e1, 2);
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.PlayCard(1, secondCopy.UID, targetPlayerId: 2), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, gw.PendingCount, "敌方无正面角色时不应弹选角色窗");
            Assert.AreEqual(CardZone.Graveyard, secondCopy.CurrentZone);
            Assert.AreEqual(renownBefore + 2, g.EffectEngine.GetRenown(1), "敌方无角色可潜伏时，你仍应独立获得 1 点名誉点");
            Assert.AreEqual(enemyRenownBefore, g.EffectEngine.GetRenown(2));
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BQ076-ATTACH-SEAL-AND-REPLACE-STEP-DRAW")]
        public void TestBQ076_实打结附后封印本墓角色_抓牌步骤可以取封印牌()
        {
            var g = NewGame();
            string area = JzWmFixture.Area(g);
            var lab = BtFixture.Hand(g, "BQ076_xinnaoxitongzhongsushiyanshi");
            var own1 = g.CardManager.CreateCardInstance(CharacterProbe("bq076-own1"), 1);
            var own2 = g.CardManager.CreateCardInstance(CharacterProbe("bq076-own2"), 1);
            var enemy = g.CardManager.CreateCardInstance(CharacterProbe("bq076-enemy"), 2);
            var spell = BtFixture.Hand(g, "BH030_yinjiucizhi");
            g.ZoneManager.MoveToGraveyard(own1, 1);
            g.ZoneManager.MoveToGraveyard(own2, 1);
            g.ZoneManager.MoveToGraveyard(enemy, 2);
            g.ZoneManager.MoveToGraveyard(spell, 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            Assert.IsTrue(g.TurnManager.PlayCard(1, lab.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, lab.CurrentZone);
            Assert.AreEqual(area, lab.ZoneDetailId);
            var seal = gw.PendingRequestAt(0);
            Assert.IsNotNull(seal);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, seal.RequestKind);
            Assert.IsTrue(seal.OptionUids.Contains(own1.UID) && seal.OptionUids.Contains(own2.UID));
            Assert.IsFalse(seal.OptionUids.Contains(enemy.UID) || seal.OptionUids.Contains(spell.UID));
            gw.AnswerAt(0, own2.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(lab, own2.SealedBy);
            Assert.AreEqual(CardZone.Graveyard, own1.CurrentZone);

            var firstTop = PutOnDeckTop(g, 1, CharacterProbe("bq076-first-top"));
            var secondTop = PutOnDeckTop(g, 2, CharacterProbe("bq076-second-top"));
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartDraw);
            var take = gw.PendingRequestAt(0);
            Assert.IsNotNull(take);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, take.RequestKind);
            Assert.AreEqual(1, take.PlayerId);
            Assert.AreEqual("BQ076_2_ReplaceDrawWithOwnSeal", take.SourceEffectId);
            Assert.IsTrue(g.TurnManager.IsAtomicLocked);
            Assert.AreEqual(CardZone.Deck, firstTop.CurrentZone);
            Assert.AreEqual(CardZone.Deck, secondTop.CurrentZone);
            gw.AnswerAt(0, own2.UID);
            Assert.AreEqual(CardZone.Hand, own2.CurrentZone);
            Assert.IsNull(own2.SealedBy);
            Assert.AreEqual(CardZone.Deck, firstTop.CurrentZone, "取封印牌替代本次抓牌");
            Assert.AreEqual(CardZone.Hand, secondTop.CurrentZone, "敌方仍执行其普通抓牌");
            Assert.AreEqual(0, gw.PendingCount);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);

            Assert.IsTrue(g.TurnManager.SealCard(own1, lab));
            BtFixture.Action(g);
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartDraw);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gw.PendingRequestAt(0)?.RequestKind);
            g.ZoneManager.MoveToGraveyard(own1, 1);
            gw.AnswerAt(0, own1.UID);
            Assert.AreEqual(CardZone.Graveyard, own1.CurrentZone, "过期选项不能从选窗以外的区域取回");
            Assert.AreEqual(CardZone.Hand, firstTop.CurrentZone, "替代未成功则继续原抓牌");
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BQ076-FRIENDLY-SCARAB-ENTERS")]
        public void TestBQ076_其他本方圣甲虫产业附属进场触发_敌方和不同副名不触发()
        {
            var g = NewGame();
            string area = JzWmFixture.Area(g);
            var lab = BtFixture.Hand(g, "BQ076_xinnaoxitongzhongsushiyanshi");
            Assert.IsTrue(g.TurnManager.PlayCard(1, lab.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, lab.CurrentZone);

            var graveCharacter = g.CardManager.CreateCardInstance(CharacterProbe("bq076-scarab-grave"), 1);
            g.ZoneManager.MoveToGraveyard(graveCharacter, 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var wrongSubtitle = BtFixture.Hand(g, "BH055_minglichang");
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.PlayCard(1, wrongSubtitle.UID, targetCardUid: CouncilOf(g, 1).UID),
                g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, wrongSubtitle.CurrentZone);
            Assert.AreEqual(0, gw.PendingCount, "不同副名的本方附属不触发");

            var enemyScarab = BtFixture.Hand(g, "BQ075_binglihuayanshi", 2);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(g.TurnManager.PlayCard(2, enemyScarab.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, enemyScarab.CurrentZone);
            Assert.AreEqual(0, gw.PendingCount, "敌方同副名附属不触发");
            Assert.AreEqual(CardZone.Graveyard, graveCharacter.CurrentZone);

            var friendlyScarab = BtFixture.Hand(g, "BQ075_binglihuayanshi");
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.PlayCard(1, friendlyScarab.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, friendlyScarab.CurrentZone);
            var choice = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, choice?.RequestKind);
            Assert.IsTrue(choice.OptionUids.Contains(graveCharacter.UID));
            gw.AnswerAt(0, graveCharacter.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(lab, graveCharacter.SealedBy, "角色封印在实验室上");
            Assert.AreEqual(0, gw.PendingCount);
        }

        [Scenario("SCN-WM001-NO-DISCARD-WHEN-BH048-SKIPS-DRAW")]
        public void TestWM001_BH048实际略过进场抓牌_保留现有手牌()
        {
            var game = NewGame();
            string area = JzWmFixture.Area(game);
            var monster = BtFixture.Hand(game, "BH048_sangdiyamutunyiguai");
            Assert.IsTrue(game.TurnManager.DeployCovert(1, monster.UID, area));
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, monster.UID));
            JzWmFixture.Settle(game);
            Assert.IsFalse(monster.IsCovert);

            var top = PutOnDeckTop(game, 1, CharacterProbe("wm001-bh048-skipped-top"));
            var existing = BtFixture.Hand(game, "BH030_yinjiucizhi");
            var student = BtFixture.Hand(game, "WM001_cuxinxuesheng");
            var gate = TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, student.UID, targetUid: area), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Deck, top.CurrentZone);
            Assert.AreEqual(0, gate.CountOf(ChoiceRequest.Kind.SelectHandCard));
            Assert.AreEqual(CardZone.Hand, existing.CurrentZone);
            Assert.AreEqual(top, game.TurnManager.GetDeckOf(1)[0]);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            Assert.AreEqual(1, game.TurnManager.DrawCardsForPlayer(1, 1), "本次已消耗略过，下一次正常抓牌");
            Assert.AreEqual(CardZone.Hand, top.CurrentZone);
        }

        [Scenario("SCN-BH048-BQ076-DRAW-REPLACEMENT-ORDER")]
        public void TestBH048_两次现身共同略过整批抓牌_替代成功时保留至下一次()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var monsterTemplate = LoadCard("BH", "BH048_sangdiyamutunyiguai");
            var assetCandidate = BtFixture.Hand(g, "BH048_sangdiyamutunyiguai");
            Assert.IsFalse(assetCandidate.HasCurrentKeyword("非资产"));
            CouncilMarks.Add(CouncilOf(g, 1), g.CardManager, CouncilMarks.Exposed, 1);
            Assert.IsTrue(assetCandidate.HasCurrentKeyword("非资产"));
            Assert.IsFalse(g.TurnManager.EstablishAsset(1, assetCandidate.UID));
            CouncilMarks.Remove(CouncilOf(g, 1), g.CardManager, CouncilMarks.Exposed, 1);
            Assert.IsFalse(assetCandidate.HasCurrentKeyword("非资产"));
            for (int i = 0; i < 2; i++)
            {
                var monster = g.CardManager.CreateCardInstance(monsterTemplate, 1);
                monster.SetCovert(true);
                g.ZoneManager.MoveToArea(monster, JzWmFixture.Area(g), 1);
                g.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(g.TurnManager.RevealCovert(1, monster.UID));
                JzWmFixture.Settle(g);
                Assert.IsFalse(monster.IsCovert);
                Assert.IsTrue(monster.HasCurrentKeyword("灵体"));
            }

            var stepTop = PutOnDeckTop(g, 1, CharacterProbe("bh048-step-top"));
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartDraw);
            Assert.AreEqual(CardZone.Hand, stepTop.CurrentZone, "抓牌步骤照常抓牌，也不消耗略过");
            g.PlayerManager.GrantTemporaryMana(1, 12);

            var lab = BtFixture.Hand(g, "BQ076_xinnaoxitongzhongsushiyanshi");
            var seal1 = BtFixture.Hand(g, "BH030_yinjiucizhi");
            var seal2 = BtFixture.Hand(g, "BH030_yinjiucizhi");
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.PlayCard(1, lab.UID, targetUid: JzWmFixture.Area(g)), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, lab.CurrentZone);
            Assert.IsTrue(g.TurnManager.SealCard(seal1, lab));
            Assert.IsTrue(g.TurnManager.SealCard(seal2, lab));
            var top = PutOnDeckTop(g, 1, CharacterProbe("bh048-top"));
            var bottom = g.CardManager.CreateCardInstance(CharacterProbe("bh048-bottom"), 1);
            g.ZoneManager.MoveToDeckBottom(bottom, 1);
            Assert.AreEqual(1, g.TurnManager.DrawFromBottomForPlayer(1, 1, countAsDraw: false));
            Assert.AreEqual(CardZone.Hand, bottom.CurrentZone, "非抓牌搬运不消耗略过");

            void PlayDrawThree()
            {
                var drawSpell = BtFixture.Hand(g, "BQ074_binglitanjiu");
                BtFixture.Action(g);
                Assert.IsTrue(g.TurnManager.PlayCard(1, drawSpell.UID), g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
            }

            PlayDrawThree();
            var chooseFirst = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, chooseFirst?.RequestKind);
            Assert.AreEqual(2, chooseFirst.OptionUids.Count);
            Assert.AreEqual(CardZone.Deck, top.CurrentZone);
            gw.AnswerAt(0, seal2.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, seal2.CurrentZone);
            Assert.AreEqual(CardZone.Deck, top.CurrentZone);
            Assert.AreEqual(0, gw.PendingCount, "未实际抓三张，后续弃牌不发生");

            PlayDrawThree();
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.CancelAt(0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Deck, top.CurrentZone, "拒绝替代后两份现身登记同时略过抓三张");
            Assert.AreEqual(CardZone.SealedZone, seal1.CurrentZone);
            Assert.AreEqual(0, gw.PendingCount);

            PlayDrawThree();
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.CancelAt(0);
            Assert.AreEqual(CardZone.Hand, top.CurrentZone, "同次已消费两份登记，随后照常抓牌");
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, bottom.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, bottom.CurrentZone, "抓满三张后才继续弃牌");
            Assert.AreEqual(0, gw.PendingCount);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BQ076-RESET-PENDING-DRAW")]
        public void TestBQ076_换局后旧抓牌替代回包不能移动新局牌或释放新锁()
        {
            foreach (bool drawStep in new[] { false, true })
            {
                var g = NewGame();
                var lab = BtFixture.Hand(g, "BQ076_xinnaoxitongzhongsushiyanshi");
                Assert.IsTrue(g.TurnManager.PlayCard(1, lab.UID, targetUid: JzWmFixture.Area(g)), g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                var seal = BtFixture.Hand(g, "BH030_yinjiucizhi");
                Assert.IsTrue(g.TurnManager.SealCard(seal, lab));
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                if (drawStep)
                {
                    g.TurnManager.EnterPhase(TurnManager.TurnPhase.StartDraw);
                }
                else
                {
                    BtFixture.Action(g);
                    var drawSpell = BtFixture.Hand(g, "BQ074_binglitanjiu");
                    Assert.IsTrue(g.TurnManager.PlayCard(1, drawSpell.UID), g.TurnManager.LastPlayDenyReason);
                    JzWmFixture.Settle(g);
                }
                Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gw.PendingRequestAt(0)?.RequestKind);
                Assert.IsTrue(g.TurnManager.IsAtomicLocked);
                g.ResetMatch();
                g.TurnManager.BeginAtomicSection();
                g.TurnManager.BeginDecisionHold();
                try
                {
                    int atomicDepth = g.TurnManager.AtomicSectionDepth;
                    int holdDepth = g.TurnManager.DecisionHoldDepth;
                    int firstDeck = g.TurnManager.GetDeckOf(1).Count;
                    int secondDeck = g.TurnManager.GetDeckOf(2).Count;
                    var phase = g.TurnManager.CurrentPhase;
                    if (drawStep) gw.CancelAt(0);
                    else gw.AnswerAt(0, seal.UID);

                    Assert.AreEqual(firstDeck, g.TurnManager.GetDeckOf(1).Count);
                    Assert.AreEqual(secondDeck, g.TurnManager.GetDeckOf(2).Count);
                    Assert.AreEqual(phase, g.TurnManager.CurrentPhase);
                    Assert.AreEqual(atomicDepth, g.TurnManager.AtomicSectionDepth);
                    Assert.AreEqual(holdDepth, g.TurnManager.DecisionHoldDepth);
                    Assert.AreEqual(0, gw.PendingCount);
                }
                finally
                {
                    g.TurnManager.EndDecisionHold();
                    g.TurnManager.EndAtomicSection();
                }
            }
        }

        [Scenario("SCN-BH049-REVEAL-DECK-TOP-DISTRIBUTION")]
        public void TestBH049_死亡展示三张按选择分配_牌库不足按手牌封印墓地顺序()
        {
            foreach (int count in new[] { 0, 1, 2, 3 })
            {
                var g = NewGame();
                ClearDeck(g, 1);
                var revealed = new List<CardInstance>();
                for (int i = count; i > 0; i--)
                    revealed.Insert(0, PutOnDeckTop(g, 1, CharacterProbe($"bh049-reveal-{i}")));

                var oldMan = BtFixture.Hand(g, "BH049_mitulaozhe");
                Assert.IsFalse(g.TurnManager.EstablishAsset(1, oldMan.UID));
                Assert.IsTrue(g.TurnManager.PlayCard(1, oldMan.UID, targetUid: JzWmFixture.Area(g)),
                    g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                var host = JzWmFixture.Field(g, CharacterProbe("bh049-host"), 2, 0);
                var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendInspect = true });
                int draws = 0;
                g.TurnManager.OnCardDrawn += (_, _) => draws++;

                g.CardManager.DestroyInstance(oldMan, 2);
                var target = gw.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target?.RequestKind);
                Assert.IsTrue(target.OptionUids.Contains(host.UID));
                gw.AnswerAt(0, host.UID);
                JzWmFixture.Settle(g);

                if (count > 0)
                {
                    for (int seat = 1; seat <= 2; seat++)
                    {
                        var publicDisplay = gw.PendingRequestAt(0);
                        Assert.AreEqual(ChoiceRequest.Kind.InspectCards, publicDisplay?.RequestKind);
                        Assert.AreEqual(seat, publicDisplay.PlayerId);
                        Assert.AreEqual(count, publicDisplay.OptionCardRefs.Count);
                        foreach (var card in revealed)
                        {
                            Assert.AreEqual(CardZone.Deck, card.CurrentZone);
                            Assert.IsTrue(publicDisplay.OptionUids.Contains(card.UID));
                        }
                        gw.AnswerManyAt(0);
                    }
                }

                if (count >= 2)
                {
                    var chooseHand = gw.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, chooseHand?.RequestKind);
                    Assert.AreEqual(count, chooseHand.OptionUids.Count);
                    gw.AnswerAt(0, revealed[count - 1].UID);
                }
                if (count == 3)
                {
                    var chooseSeal = gw.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, chooseSeal?.RequestKind);
                    Assert.AreEqual(2, chooseSeal.OptionUids.Count);
                    Assert.IsFalse(chooseSeal.OptionUids.Contains(revealed[2].UID));
                    gw.AnswerAt(0, revealed[1].UID);
                }
                JzWmFixture.Settle(g);

                if (count > 0) Assert.AreEqual(CardZone.Hand, revealed[count - 1].CurrentZone);
                if (count >= 2) Assert.AreEqual(host, revealed[count - 2].SealedBy);
                if (count == 3) Assert.AreEqual(CardZone.Graveyard, revealed[0].CurrentZone);
                Assert.AreEqual(0, draws, "置入手牌不会广播抓牌");
                Assert.AreEqual(0, g.TurnManager.GetDeckOf(1).Count);
                Assert.AreEqual(0, gw.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BH049-LOST-TARGET-CANCELS-DISTRIBUTION")]
        public void TestBH049_结算前目标离场整段取消_不展示也不移牌()
        {
            var g = NewGame();
            var oldMan = BtFixture.Hand(g, "BH049_mitulaozhe");
            Assert.IsTrue(g.TurnManager.PlayCard(1, oldMan.UID, targetUid: JzWmFixture.Area(g)),
                g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            var host = JzWmFixture.Field(g, CharacterProbe("bh049-lost-host"), 2, 0);
            var top = new List<CardInstance>(g.TurnManager.PeekDeckOf(1, 3));
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendInspect = true });
            g.CardManager.DestroyInstance(oldMan, 2);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, host.UID);
            Assert.IsFalse(g.StackManager.IsEmpty);
            g.ZoneManager.MoveToGraveyard(host, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, gw.PendingCount);
            for (int i = 0; i < top.Count; i++)
            {
                Assert.AreEqual(top[i], g.TurnManager.GetDeckOf(1)[i]);
                Assert.AreEqual(CardZone.Deck, top[i].CurrentZone);
            }
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        // ==================== 6. BH033 物种管控中心 ====================

        [Scenario("SCN-BH033-PAID-ATTACH-TO-OWN-COUNCIL")]
        public void TestBH033_角色费用大于资产数强制牺牲并消灭_小于等于或响应离场不消灭()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadCard("BH", "BH033_wuzhongguankongzhongxin");
            var councilP1 = CouncilOf(g, 1);

            // 清空 P2 资产仅留 2 张，P1 留 8 张
            ClearAssets(g, 2);
            for (int i = 0; i < 2; i++)
            {
                var a = g.CardManager.CreateCardInstance(JzWmFixture.Probe($"bh033-p2-asset-{i}"), 2);
                g.ZoneManager.MoveToAsset(a, 2);
            }

            var center = BtFixture.Hand(g, "BH033_wuzhongguankongzhongxin");
            Assert.IsFalse(g.TurnManager.PlayCard(1, center.UID, targetCardUid: CouncilOf(g, 2).UID));
            Assert.IsTrue(g.TurnManager.PlayCard(1, center.UID, targetCardUid: councilP1.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(councilP1, center.AttachedTo);

            // ① 进场角色费用 2 ≤ 资产数 2 → 不触发
            var cheap = g.CardManager.CreateCardInstance(CharacterProbe("bh033-cheap", cost: 2), 2);
            g.ZoneManager.MoveToArea(cheap, a0, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, center.CurrentZone, "费用 <= 资产数时物种管控中心不应触发牺牲");
            Assert.AreEqual(CardZone.AreaZone, cheap.CurrentZone, "费用 <= 资产数时角色不应被消灭");

            // ② 进场暗藏者（即使印刷费用 5 > 2）→ 非正面角色，不触发
            var covertBig = g.CardManager.CreateCardInstance(CharacterProbe("bh033-covert", cost: 5), 2);
            covertBig.SetCovert(true);
            g.ZoneManager.MoveToArea(covertBig, a0, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, center.CurrentZone, "暗藏者进场不应触发物种管控中心");

            // ③ 进场正面角色费用 3 > 资产数 2（即便带屏障）→ 强制牺牲中心，然后消灭该角色
            var big = g.CardManager.CreateCardInstance(CharacterProbe("bh033-big", cost: 3), 2);
            big.Grant("Keyword", "屏障", 1);
            g.ZoneManager.MoveToArea(big, a0, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, center.CurrentZone, "强制触发应牺牲物种管控中心进墓地");
            Assert.AreEqual(CardZone.Graveyard, big.CurrentZone, "牺牲后应消灭该超费角色（不取目标绕过屏障）");

            // ④ 响应中物种管控中心先离场 → 牺牲失败，ThenDependent 消灭不执行
            var center2 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(center2, councilP1);
            var big2 = g.CardManager.CreateCardInstance(CharacterProbe("bh033-big2", cost: 4), 2);
            g.ZoneManager.MoveToArea(big2, a0, 2);
            // 触发已入堆叠但未结算前，先令 center2 离场回手
            g.ZoneManager.MoveToHand(center2, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, big2.CurrentZone, "若物种管控中心在结算前已离场无法牺牲，ThenDependent 消灭必须跳过");
        }

        // ==================== 7. BH034 思维同步仪 ====================

        [Scenario("SCN-BH034-REAL-ATTACH-LOCK-OR-CONTROL")]
        public void TestBH034_结附敌方角色进场模式选放锁抓1或有锁夺控至离场不脱落()
        {
            var g = NewGame();
            var tmpl = LoadCard("BH", "BH034_siweitongbuyi");
            var ally = JzWmFixture.Field(g, CharacterProbe("bh034-ally"), 1, 0);
            var enemy1 = JzWmFixture.Field(g, CharacterProbe("bh034-enemy1"), 2, 0);
            var enemy2 = JzWmFixture.Field(g, CharacterProbe("bh034-enemy2"), 2, 0);

            var probeAtt = g.CardManager.CreateCardInstance(tmpl, 1);
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(probeAtt, ally), "思维同步仪只能结附敌方角色，不得结附本方角色");
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(probeAtt, enemy1), "思维同步仪可结附敌方角色");

            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendEffectMode = true });

            // ① 模式 0：在所结附角色放 1 个锁定标志，抓 1 张牌
            ClearDeck(g, 1);
            PutOnDeckTop(g, 1, CharacterProbe("bh034-draw-1"));
            int handBefore = g.CardManager.GetHandCardsByOwner(1).Count;
            var sync1 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.PlayerManager.GrantTemporaryMana(1, 12);
            g.ZoneManager.MoveToHand(sync1, 1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, sync1.UID, targetCardUid: ally.UID));
            Assert.IsTrue(g.TurnManager.PlayCard(1, sync1.UID, targetCardUid: enemy1.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount, "进场触发应弹出 SelectEffectMode 选择窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, gw.PendingRequestAt(0).RequestKind);
            gw.AnswerModeAt(0, 0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, enemy1.Counters.TryGetValue("锁定标志", out int lk) ? lk : 0,
                "模式 0 应在结附宿主上放置 1 个锁定标志");
            Assert.AreEqual(handBefore + 1, g.CardManager.GetHandCardsByOwner(1).Count, "模式 0 应抓 1 张牌");
            Assert.AreEqual(2, enemy1.ControllerId, "模式 0 不改变宿主操控权");

            // ② 模式 1（宿主无锁定标志）：不夺控
            var sync2 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(sync2, 1);
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.PlayCard(1, sync2.UID, targetCardUid: enemy2.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount);
            gw.AnswerModeAt(0, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, enemy2.ControllerId, "宿主无锁定标志时，模式 1 不得夺控");

            // ③ 模式 1（宿主已有锁定标志）：夺控直至思维同步仪离场，夺控后宿主变本方角色但附属不脱落
            g.CardManager.AddCounter(enemy2, "锁定标志", 1);
            int hostVersion = enemy2.VersionId;
            var sync3 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(sync3, 1);
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.PlayCard(1, sync3.UID, targetCardUid: enemy2.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount);
            gw.AnswerModeAt(0, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, enemy2.ControllerId, "宿主带锁定标志时，模式 1 应获得其操控权");
            Assert.AreEqual(CardZone.AttachedZone, sync3.CurrentZone, "夺控后宿主变为本方角色，思维同步仪不得脱落（C-BH034）");
            Assert.IsTrue(object.ReferenceEquals(enemy2, sync3.AttachedTo), "思维同步仪应保持结附于宿主");
            Assert.AreEqual(hostVersion, enemy2.VersionId, "附属原地夺控其宿主不结束宿主身份");

            // 思维同步仪离场 → 操控权归还原操控者 P2
            g.CardManager.DestroyInstance(sync3, 2);
            Assert.AreEqual(2, enemy2.ControllerId, "思维同步仪离场后宿主操控权必须归还原操控者 P2");
            Assert.AreEqual(hostVersion, enemy2.VersionId, "原地归还操控权也不结束宿主身份");
        }

        // ==================== 8. BH037 赛伊拉的运势风暴 ====================

        [Scenario("SCN-BH037-PLAY-DISCARD-ALL-AND-EXTRA-SECRET-DRAW")]
        public void TestBH037_条件隐秘值_弃全部手牌抓等量与零手牌独立额外抓一()
        {
            var g = NewGame();
            var tmpl = LoadCard("BH", "BH037_saiyiladeyunshifengbao");
            // ① 隐秘：手牌 ≥ 4 时 +3，手牌 < 4 时 +0
            ClearHand(g, 1);
            var storm = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(storm, 1);
            for (int i = 0; i < 2; i++)
                g.ZoneManager.MoveToHand(g.CardManager.CreateCardInstance(CharacterProbe($"bh037-h-{i}"), 1), 1);
            Assert.AreEqual(0, ConditionalSecretBonusOf(g, storm), "手牌 3 张时条件隐秘加值应为 0");
            g.ZoneManager.MoveToHand(g.CardManager.CreateCardInstance(CharacterProbe("bh037-h-3"), 1), 1);
            Assert.AreEqual(3, ConditionalSecretBonusOf(g, storm), "手牌 4 张时条件隐秘加值应为 +3");

            // ② 弃 3 张手牌 → 抓 3 张（无【隐秘】时不额外抓）
            ClearHand(g, 1);
            ClearDeck(g, 1);
            for (int i = 0; i < 6; i++) PutOnDeckTop(g, 1, CharacterProbe($"bh037-d-{i}"));
            var h1 = g.CardManager.CreateCardInstance(CharacterProbe("bh037-discard-1"), 1);
            var h2 = g.CardManager.CreateCardInstance(CharacterProbe("bh037-discard-2"), 1);
            var h3 = g.CardManager.CreateCardInstance(CharacterProbe("bh037-discard-3"), 1);
            g.ZoneManager.MoveToHand(h1, 1);
            g.ZoneManager.MoveToHand(h2, 1);
            g.ZoneManager.MoveToHand(h3, 1);

            g.ZoneManager.MoveToHand(storm, 1);
            g.PlayerManager.GrantTemporaryMana(1, 12);
            Assert.IsTrue(g.TurnManager.PlayCard(1, storm.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, h1.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, h2.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, h3.CurrentZone);
            Assert.AreEqual(3, g.CardManager.GetHandCardsByOwner(1).Count, "无【隐秘】时弃 3 应抓 3");

            // ③ 0 手牌 + 秘社有【隐秘】→ 弃 0 抓 0，且独立第二句额外抓 1 张（C-BH037 / R06）
            ClearHand(g, 1);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var secondStorm = BtFixture.Hand(g, tmpl.UID);
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.PlayCard(1, secondStorm.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, gw.PendingCount, "弃全部手牌不得弹选牌窗");
            Assert.AreEqual(1, g.CardManager.GetHandCardsByOwner(1).Count,
                "0 手牌时不得阻断独立第二句：有【隐秘】仍应额外抓 1 张牌");
        }

        // ==================== 9. BH039 运河畔的流浪儿 ====================

        [Scenario("SCN-BH039-SECRET-SCALED-EYE-AND-SCARAB-GRAVEYARD")]
        public void TestBH039_秘社隐秘缩放白眼_任意区入墓且控圣甲虫产业附属放势力标志()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            string a1 = JzWmFixture.Area(g, 1);
            var tmpl = LoadCard("BH", "BH039_yunhepandeliulanger");

            // ① 持续：每有 1 个本方【隐秘】获得 1 个［白眼］（先手调查）
            var urchin = JzWmFixture.Field(g, tmpl, 1, 0);
            Assert.AreEqual(0, urchin.CurrentFirstStrikeInvestigation, "0 隐秘时白眼应为 0");
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 2);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(2, urchin.CurrentFirstStrikeInvestigation, "2 个本方隐秘时应获得 2 个［白眼］");

            // ② 无圣甲虫产业附属时入墓 → 不触发
            int marks0Before = g.AreaManager.GetPowerMark(a0, 1);
            int marks1Before = g.AreaManager.GetPowerMark(a1, 1);
            g.CardManager.DestroyInstance(urchin, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(marks0Before, g.AreaManager.GetPowerMark(a0, 1), "无圣甲虫产业附属时入墓不得放置势力标志");
            Assert.AreEqual(marks1Before, g.AreaManager.GetPowerMark(a1, 1));

            // 仅对手操控圣甲虫产业附属 → 也不触发
            var enemyScarab = g.CardManager.CreateCardInstance(
                AttachmentProbe("bh039-enemy-scarab", "敌方产业", 1, "圣甲虫产业", "设施"), 2);
            g.ZoneManager.AttachAndRegister(enemyScarab, null, a0);
            var urchinFromHandNoAlly = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(urchinFromHandNoAlly, 1);
            g.TurnManager.DiscardCards(1, new List<CardInstance> { urchinFromHandNoAlly }, 1, 1, byEffect: true);
            JzWmFixture.Settle(g);
            Assert.AreEqual(marks0Before, g.AreaManager.GetPowerMark(a0, 1), "仅对手操控圣甲虫产业时不得触发");

            // ③ 本方操控副名「圣甲虫产业」附属 → 手牌弃置入墓触发，并经网关选择目标地区 a1 放 1 枚本方势力标志
            var allyScarab = g.CardManager.CreateCardInstance(
                AttachmentProbe("bh039-ally-scarab", "本方产业", 1, "圣甲虫产业", "设施"), 1);
            g.ZoneManager.AttachAndRegister(allyScarab, null, a0);

            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var urchinDiscard = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(urchinDiscard, 1);
            g.TurnManager.DiscardCards(1, new List<CardInstance> { urchinDiscard }, 1, 1, byEffect: true);
            Assert.AreEqual(1, gw.PendingCount, "从手牌弃置入墓应弹出目标地区选择窗");
            var reqArea = gw.PendingRequestAt(0);
            Assert.IsTrue(reqArea.OptionUids.Contains(a0) && reqArea.OptionUids.Contains(a1), "全部地区均应可选");
            gw.AnswerAt(0, a1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(marks1Before + 1, g.AreaManager.GetPowerMark(a1, 1), "应在所选目标地区 a1 放置 1 枚本方势力标志");

            // ④ 从牌库置墓同样触发（覆盖任意区域入墓）
            var urchinMill = PutOnDeckTop(g, 1, tmpl);
            g.TurnManager.RemoveCardFromDeckOf(1, urchinMill);
            g.ZoneManager.MoveToGraveyard(urchinMill, 1);
            Assert.AreEqual(1, gw.PendingCount, "从牌库置墓同样应触发选目标地区");
            gw.AnswerAt(0, a0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(marks0Before + 1, g.AreaManager.GetPowerMark(a0, 1), "应在所选目标地区 a0 放置 1 枚本方势力标志");
        }

        // ==================== 10. BH050 摩登女郎 ====================

        [Scenario("SCN-BH050-LIVE-BLACK-EYE-PER-SEAL")]
        public void TestBH050_目标范围校验_展示库顶确认并可选封印自身加黑眼_空牌库跳过()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadCard("BH", "BH050_modengnvlang");
            var enterEff = FindEffect(tmpl, "BH050_1_EnterRevealTopOptionalSeal");
            Assert.IsNotNull(enterEff);

            var councilP1 = CouncilOf(g, 1);
            var councilP2 = CouncilOf(g, 2);
            var allyAtt = g.CardManager.CreateCardInstance(AttachmentProbe("bh050-att", subs: new[] { "设施" }), 1);
            g.ZoneManager.AttachAndRegister(allyAtt, null, a0);
            var enemyChar = JzWmFixture.Field(g, CharacterProbe("bh050-enemy"), 2, 0);

            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendInspect = true });

            // ① 进场选自身为目标 → 展示牌库顶确认（双方）→ 可选确认「执行」→ 封印到摩登女郎上并 +1［黑眼］
            ClearDeck(g, 1);
            var topCard = PutOnDeckTop(g, 1, CharacterProbe("bh050-top1"));
            var lady = BtFixture.Hand(g, "BH050_modengnvlang");
            Assert.IsTrue(g.TurnManager.PlayCard(1, lady.UID, targetUid: a0), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);

            Assert.AreEqual(1, gw.PendingCount, "进场触发应弹出目标选择窗");
            var targetReq = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, targetReq.RequestKind);
            Assert.IsTrue(targetReq.OptionUids.Contains(lady.UID), "应允许选择摩登女郎自身");
            Assert.IsTrue(targetReq.OptionUids.Contains(enemyChar.UID), "应允许选择任意角色");
            Assert.IsTrue(targetReq.OptionUids.Contains(allyAtt.UID), "应允许选择附属");
            Assert.IsTrue(targetReq.OptionUids.Contains(councilP1.UID), "应允许选择本方秘社");
            Assert.IsFalse(targetReq.OptionUids.Contains(councilP2.UID), "不得选择敌方秘社");
            gw.AnswerAt(0, lady.UID);
            JzWmFixture.Settle(g);

            // 双方公开展示确认窗
            Assert.AreEqual(1, gw.PendingCount, "应先向控制者 P1 弹出公开展示确认窗");
            Assert.AreEqual(ChoiceRequest.Kind.InspectCards, gw.PendingRequestAt(0).RequestKind);
            Assert.AreEqual(1, gw.PendingRequestAt(0).PlayerId);
            gw.AnswerAt(0, topCard.UID);

            Assert.AreEqual(1, gw.PendingCount, "应再向对手 P2 弹出公开展示确认窗");
            Assert.AreEqual(ChoiceRequest.Kind.InspectCards, gw.PendingRequestAt(0).RequestKind);
            Assert.AreEqual(2, gw.PendingRequestAt(0).PlayerId);
            gw.AnswerAt(0, topCard.UID);

            // 可选动作询问：是否封印
            Assert.AreEqual(1, gw.PendingCount, "展示确认后应询问是否执行可选封印");
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gw.PendingRequestAt(0).RequestKind);
            gw.AnswerAt(0, gw.PendingRequestAt(0).OptionUids[0]); // 选「执行」

            Assert.AreEqual(CardZone.SealedZone, topCard.CurrentZone, "牌库顶牌应被封印进封印区");
            Assert.IsTrue(object.ReferenceEquals(lady, topCard.SealedBy), "牌库顶牌应封印在摩登女郎上");
            Assert.AreEqual(1, lady.CurrentInvestigation, "身上封印 1 张牌时应获得 1 个［黑眼］（+1 调查）");
            var nextSeal = PutOnDeckTop(g, 1, CharacterProbe("bh050-second-seal"));
            g.TurnManager.SealCard(nextSeal, lady);
            Assert.AreEqual(2, lady.SealedCards.Count);
            Assert.AreEqual(2, lady.CurrentInvestigation);
            g.ZoneManager.MoveToHand(topCard, 1);
            Assert.AreEqual(1, lady.CurrentInvestigation);
            g.ZoneManager.MoveToHand(nextSeal, 1);
            Assert.AreEqual(0, lady.CurrentInvestigation);

            // ② 展示后选择「不执行」→ 牌留在牌库顶，不封印
            var topCard2 = PutOnDeckTop(g, 1, CharacterProbe("bh050-top2"));
            var lady2 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToArea(lady2, a0, 1);
            gw.AnswerAt(0, councilP1.UID);
            JzWmFixture.Settle(g);
            gw.AnswerAt(0, topCard2.UID); // P1 confirm reveal
            gw.AnswerAt(0, topCard2.UID); // P2 confirm reveal
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gw.PendingRequestAt(0).RequestKind);
            gw.AnswerAt(0, gw.PendingRequestAt(0).OptionUids[1]); // 选「不执行」
            Assert.AreEqual(CardZone.Deck, topCard2.CurrentZone, "放弃封印时牌库顶牌应留在牌库顶");
            Assert.AreEqual(0, councilP1.SealedCards.Count);

            // ③ 空牌库：不弹展示确认，也不问可选封印（ThenDependent 跳过）
            ClearDeck(g, 1);
            var lady3 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToArea(lady3, a0, 1);
            gw.AnswerAt(0, lady3.UID);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, gw.PendingCount, "空牌库时展示无效且不应弹出展示确认或可选封印窗");
            Assert.AreEqual(0, lady3.CurrentInvestigation);
        }

        // ==================== 11. BH053 晨光熹微 ====================

        [Scenario("SCN-BH053-REAL-UNRESPONDABLE-PLAY-AND-REVEAL-BLOCK")]
        public void TestBH053_不能被响应_横置全部暗藏者且本回合禁现身不禁潜伏_回合末恢复()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            string a1 = JzWmFixture.Area(g, 1);
            var tmpl = LoadCard("BH", "BH053_chenguangxiwei");
            var eff = FindEffect(tmpl, "BH053_1_UnrespondableTapAndBlockReveal");
            Assert.IsTrue(eff.CannotBeRespondedTo, "BH053 必须声明不能被响应");

            // ② 摆出双方跨区暗藏者 + 正面角色
            var cP1A0 = g.CardManager.CreateCardInstance(CharacterProbe("bh053-c1", cost: 1), 1);
            cP1A0.SetCovert(true);
            g.ZoneManager.MoveToArea(cP1A0, a0, 1);

            var cP2A1 = g.CardManager.CreateCardInstance(CharacterProbe("bh053-c2", cost: 1), 2);
            cP2A1.SetCovert(true);
            g.ZoneManager.MoveToArea(cP2A1, a1, 2);

            var faceUp = JzWmFixture.Field(g, CharacterProbe("bh053-faceup"), 1, 0);

            var dawn = BtFixture.Hand(g, "BH053_chenguangxiwei");
            var response = BtFixture.Hand(g, "XQ004_mochuxianshi", 2);
            Assert.IsTrue(g.TurnManager.PlayCard(1, dawn.UID), g.TurnManager.LastPlayDenyReason);
            Assert.AreEqual(CardZone.Stack, dawn.CurrentZone);
            Assert.IsTrue(g.TurnManager.IsStackLockedByNonResponsivePlay(), "晨光熹微在堆叠顶时双方均不得响应");
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(g.TurnManager.PlayCard(2, response.UID, targetCardUid: dawn.UID));
            Assert.IsTrue(g.TurnManager.LastPlayDenyReason.Contains("不能被响应"));
            Assert.AreEqual(CardZone.Hand, response.CurrentZone);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, dawn.CurrentZone);
            g.TurnManager.PriorityPlayerId = 1;

            // 全部暗藏者被横置，正面角色未横置
            Assert.IsTrue(cP1A0.IsTapped, "本方地区0 暗藏者应被横置");
            Assert.IsTrue(cP2A1.IsTapped, "敌方地区1 暗藏者应被横置");
            Assert.IsFalse(faceUp.IsTapped, "正面角色不应被横置");

            // 本回合全局禁现身（付费现身与效果现身均拦截）
            Assert.IsTrue(g.EffectEngine.IsRevealBlocked(cP1A0), "本方暗藏者本回合应被禁止现身");
            Assert.IsTrue(g.EffectEngine.IsRevealBlocked(cP2A1), "敌方暗藏者本回合应被禁止现身");
            Assert.IsTrue(g.EffectEngine.IsPaidRevealBlocked(cP1A0, 1), "本回合应拦截付费现身");
            Assert.IsFalse(g.TurnManager.RevealCovert(1, cP1A0.UID), "TurnManager.RevealCovert 本回合必须失败");
            Assert.IsTrue(cP1A0.IsCovert, "拦截后暗藏者仍保持暗藏状态");

            var uncoverEff = new EffectData
            {
                EffectId = "BH053_TestUncover",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.Covert, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Uncover } },
            };
            g.EffectEngine.ResolveEffect(uncoverEff, dawn, cP2A1);
            Assert.IsTrue(cP2A1.IsCovert, "效果驱动的现身（ActionVerb.Uncover）本回合也必须被拦");

            // 但不阻止正面角色潜伏（与 JC122 双向禁翻面区分）
            Assert.IsFalse(g.EffectEngine.IsFlipBlocked(faceUp), "BH053 仅禁现身，不阻止正面角色潜伏");
            var latentEff = new EffectData
            {
                EffectId = "BH053_TestLatent",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Latent } },
            };
            g.EffectEngine.ResolveEffect(latentEff, dawn, faceUp);
            Assert.IsTrue(faceUp.IsCovert, "正面角色仍可正常潜伏");

            // 回合末清理后恢复现身
            g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
            Assert.IsFalse(g.EffectEngine.IsAllCovertRevealBlockedThisTurn(), "回合末清理后全局禁现身应解除");
            Assert.IsFalse(g.EffectEngine.IsRevealBlocked(cP1A0), "回合结束后暗藏者应可重新现身");
            Assert.IsTrue(g.CardManager.RevealCard(cP1A0), "回合结束后现身应恢复成功");
            Assert.IsFalse(cP1A0.IsCovert);
        }
    }
}
