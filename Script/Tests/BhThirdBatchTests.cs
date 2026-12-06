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
        private static GameInitializer NewGame(int areas = 2)
        {
            var g = new GameInitializer { DebugSeed = 20261206 };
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

        private static int PersistentDuelBonusOf(GameInitializer g, CardInstance shown, int pid)
        {
            var mi = typeof(EffectEngine).GetMethod("PersistentDuelBonus",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(mi, "EffectEngine 应存在 PersistentDuelBonus");
            return (int)mi.Invoke(g.EffectEngine, new object[] { shown, pid });
        }

        private static int ConditionalSecretBonusOf(GameInitializer g, CardInstance shown)
        {
            var mi = typeof(EffectEngine).GetMethod("ConditionalSecretOf",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(mi, "EffectEngine 应存在 ConditionalSecretOf");
            return (int)mi.Invoke(g.EffectEngine, new object[] { shown });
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
                Timing = EffectTiming.EnterTrigger,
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
                Timing = EffectTiming.ManeuverTrigger,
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
                Timing = EffectTiming.EnterTrigger,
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

        public void TestBH020_秘密计划背面禁加成正面加二_推进3牺牲潜伏至多3个含0选与屏障()
        {
            var g = NewGame();
            var tmpl = LoadCard("BH", "BH020_jihuabishimiyue");
            Assert.IsTrue(tmpl.SecretPlan, "BH020 应为秘密计划");
            Assert.IsFalse(tmpl.SecretPlanNeedsCovertMark, "BH020 为普通秘密计划（非【隐秘】秘密计划）");
            Assert.IsTrue(tmpl.CanAdvance, "BH020 应可推进");

            var council = CouncilOf(g, 1);
            var plan = g.CardManager.CreateCardInstance(tmpl, 1);
            SecretPlanRule.SetFaceDown(plan, true, "测试秘密打出");
            g.ZoneManager.AttachAndRegister(plan, council);

            var shownVamp = g.CardManager.CreateCardInstance(CharacterProbe("bh020-vamp", subs: new[] { "吸血鬼" }), 1);
            var shownScheme = g.CardManager.CreateCardInstance(SorceryProbe("bh020-scheme", subs: new[] { "阴谋" }), 1);
            var shownOther = g.CardManager.CreateCardInstance(CharacterProbe("bh020-other", subs: new[] { "人类" }), 1);

            // ① 秘密计划背面状态：持续加成不生效
            Assert.AreEqual(0, PersistentDuelBonusOf(g, shownVamp, 1), "背面秘密计划状态下吸血鬼展示牌不得 +2");
            Assert.AreEqual(0, PersistentDuelBonusOf(g, shownScheme, 1), "背面秘密计划状态下阴谋展示牌不得 +2");

            // 翻正后：吸血鬼与阴谋 +2，其他类别 +0
            SecretPlanRule.SetFaceDown(plan, false, "测试翻正");
            Assert.AreEqual(2, PersistentDuelBonusOf(g, shownVamp, 1), "正面后吸血鬼展示牌应 +2");
            Assert.AreEqual(2, PersistentDuelBonusOf(g, shownScheme, 1), "正面后阴谋展示牌应 +2");
            Assert.AreEqual(0, PersistentDuelBonusOf(g, shownOther, 1), "正面后非吸血鬼/非阴谋展示牌应 +0");

            // ② 推进不足 3：不可发动牺牲潜伏
            var sacEff = FindEffect(tmpl, "BH020_3_QuickSacrificeLatentUpTo3");
            g.CardManager.AddCounter(plan, "推进标志", 2);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(plan, sacEff, null), "推进仅 2 时不得发动 BH020 快速牺牲能力");

            // 推进达到 3 + 联机选 2 个（其中 1 个带屏障，且允许选 0 个）
            g.CardManager.AddCounter(plan, "推进标志", 1);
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
        }

        // ==================== 5. BH030 引咎辞职 ====================

        public void TestBH030_敌方玩家自选角色潜伏并独立获名誉点_无角色仍获名誉点()
        {
            var g = NewGame();
            var tmpl = LoadCard("BH", "BH030_yinjiucizhi");
            var eff = FindEffect(tmpl, "BH030_2_QuickEnemyLatentAndGainRenown");
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var e1 = JzWmFixture.Field(g, CharacterProbe("bh030-e1"), 2, 0);
            var e2 = JzWmFixture.Field(g, CharacterProbe("bh030-e2"), 2, 0);
            var ally = JzWmFixture.Field(g, CharacterProbe("bh030-a1"), 1, 0);
            var councilP1 = CouncilOf(g, 1);

            var card = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(card, 1);
            int renownBefore = councilP1.Counters.TryGetValue(EffectEngine.RenownMarker, out int r0) ? r0 : 0;

            // ① 目标玩家为敌方 P2：由 P2 选择 e2 潜伏，P1 获得 1 名誉点
            var task = g.EffectEngine.ResolveEffectAsync(eff, card, null, "", -1, -1, targetPlayerId: 2);
            Assert.AreEqual(1, gw.PendingCount, "应向目标敌方玩家 P2 弹出选角色窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(2, req.PlayerId, "选择者必须是目标敌方玩家 P2");
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, req.RequestKind);
            Assert.IsTrue(req.OptionUids.Contains(e1.UID) && req.OptionUids.Contains(e2.UID));
            Assert.IsFalse(req.OptionUids.Contains(ally.UID), "本方角色不得出现在敌方候选中");
            gw.AnswerAt(0, e2.UID);
            task.GetAwaiter().GetResult();

            Assert.IsTrue(e2.IsCovert, "敌方选择的 e2 应潜伏");
            Assert.IsFalse(e1.IsCovert, "未选中的 e1 应保持正面");
            Assert.AreEqual(renownBefore + 1,
                councilP1.Counters.TryGetValue(EffectEngine.RenownMarker, out int r1) ? r1 : 0,
                "施放者 P1 应获得 1 点名誉点");

            // ② 敌方无正面角色时：潜伏段跳过，独立第二句仍授予 1 点名誉点
            g.ZoneManager.MoveToGraveyard(e1, 2);
            var task2 = g.EffectEngine.ResolveEffectAsync(eff, card, null, "", -1, -1, targetPlayerId: 2);
            Assert.AreEqual(0, gw.PendingCount, "敌方无正面角色时不应弹选角色窗");
            task2.GetAwaiter().GetResult();
            Assert.AreEqual(renownBefore + 2,
                councilP1.Counters.TryGetValue(EffectEngine.RenownMarker, out int r2) ? r2 : 0,
                "敌方无角色可潜伏时，你仍应独立获得 1 点名誉点");
        }

        // ==================== 6. BH033 物种管控中心 ====================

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

            var center = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(center, councilP1);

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
            g.ZoneManager.AttachAndRegister(sync1, enemy1);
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
            g.ZoneManager.AttachAndRegister(sync2, enemy2);
            Assert.AreEqual(1, gw.PendingCount);
            gw.AnswerModeAt(0, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, enemy2.ControllerId, "宿主无锁定标志时，模式 1 不得夺控");

            // ③ 模式 1（宿主已有锁定标志）：夺控直至思维同步仪离场，夺控后宿主变本方角色但附属不脱落
            g.CardManager.AddCounter(enemy2, "锁定标志", 1);
            var sync3 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(sync3, enemy2);
            Assert.AreEqual(1, gw.PendingCount);
            gw.AnswerModeAt(0, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, enemy2.ControllerId, "宿主带锁定标志时，模式 1 应获得其操控权");
            Assert.AreEqual(CardZone.AttachedZone, sync3.CurrentZone, "夺控后宿主变为本方角色，思维同步仪不得脱落（C-BH034）");
            Assert.AreSame(enemy2, sync3.AttachedTo, "思维同步仪应保持结附于宿主");

            // 思维同步仪离场 → 操控权归还原操控者 P2
            g.CardManager.DestroyInstance(sync3, 2);
            Assert.AreEqual(2, enemy2.ControllerId, "思维同步仪离场后宿主操控权必须归还原操控者 P2");
        }

        // ==================== 8. BH037 赛伊拉的运势风暴 ====================

        public void TestBH037_条件隐秘值_弃全部手牌抓等量与零手牌独立额外抓一()
        {
            var g = NewGame();
            var tmpl = LoadCard("BH", "BH037_saiyiladeyunshifengbao");
            var eff = FindEffect(tmpl, "BH037_1_DiscardHandDrawEqualBonus");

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

            g.EffectEngine.ResolveEffect(eff, storm, null);
            Assert.AreEqual(CardZone.Graveyard, h1.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, h2.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, h3.CurrentZone);
            Assert.AreEqual(3, g.CardManager.GetHandCardsByOwner(1).Count, "无【隐秘】时弃 3 应抓 3");

            // ③ 0 手牌 + 秘社有【隐秘】→ 弃 0 抓 0，且独立第二句额外抓 1 张（C-BH037 / R06）
            ClearHand(g, 1);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            g.EffectEngine.ResolveEffect(eff, storm, null);
            Assert.AreEqual(0, gw.PendingCount, "弃全部手牌不得弹选牌窗");
            Assert.AreEqual(1, g.CardManager.GetHandCardsByOwner(1).Count,
                "0 手牌时不得阻断独立第二句：有【隐秘】仍应额外抓 1 张牌");
        }

        // ==================== 9. BH039 运河畔的流浪儿 ====================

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
            var lady = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToArea(lady, a0, 1);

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
            Assert.AreSame(lady, topCard.SealedBy, "牌库顶牌应封印在摩登女郎上");
            Assert.AreEqual(1, lady.CurrentInvestigation, "身上封印 1 张牌时应获得 1 个［黑眼］（+1 调查）");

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

        public void TestBH053_不能被响应_横置全部暗藏者且本回合禁现身不禁潜伏_回合末恢复()
        {
            var g = NewGame(areas: 2);
            string a0 = JzWmFixture.Area(g, 0);
            string a1 = JzWmFixture.Area(g, 1);
            var tmpl = LoadCard("BH", "BH053_chenguangxiwei");
            var eff = FindEffect(tmpl, "BH053_1_UnrespondableTapAndBlockReveal");
            Assert.IsTrue(eff.CannotBeRespondedTo, "BH053 必须声明不能被响应");

            // ① 堆叠锁定验证：压入堆叠后 IsStackLockedByNonResponsivePlay 为 true
            var dawn = g.CardManager.CreateCardInstance(tmpl, 1);
            Assert.IsTrue(g.StackManager.Push(new StackEntry(1, dawn) { Kind = ResolveKind.EventToGraveyard }));
            Assert.IsTrue(g.TurnManager.IsStackLockedByNonResponsivePlay(), "晨光熹微在堆叠顶时双方均不得响应");
            g.StackManager.Clear();

            // ② 摆出双方跨区暗藏者 + 正面角色
            var cP1A0 = g.CardManager.CreateCardInstance(CharacterProbe("bh053-c1", cost: 1), 1);
            cP1A0.SetCovert(true);
            g.ZoneManager.MoveToArea(cP1A0, a0, 1);

            var cP2A1 = g.CardManager.CreateCardInstance(CharacterProbe("bh053-c2", cost: 1), 2);
            cP2A1.SetCovert(true);
            g.ZoneManager.MoveToArea(cP2A1, a1, 2);

            var faceUp = JzWmFixture.Field(g, CharacterProbe("bh053-faceup"), 1, 0);

            // 结算 BH053
            g.EffectEngine.ResolveEffect(eff, dawn, null);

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
