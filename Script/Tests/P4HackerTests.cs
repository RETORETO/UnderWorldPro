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
    /// 【JC114 好奇的黑客】「行动1，横置：**目标玩家展示其手牌**。你可以从中选择一张，并**牺牲好奇的黑客**，
    /// **若你如此做**，该玩家弃掉你所选择的牌。」（用户口径 **A13** ＋ 交互答复）
    ///  · 激活：行动窗口 + 费用 1 + 横置自身（代价入堆叠前支付）；目标＝**玩家**（K24，入堆叠锁定）；
    ///  · 动作链：① `Inspect{"目标玩家手牌"}`（**私密**查看，只给施术者）→ ② `SacrificeSelfOptional`
    ///    （0/1 窗口；**牺牲 → 死亡触发照常 + 继续**；**不牺牲/取消/无 UI → 后续整段跳过**）→
    ///    ③ `Discard{"1","目标玩家","由施术者指定"}`（由施术者从其手牌中指定）。
    /// </summary>
    public class P4HackerTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 1)
        {
            var game = new GameInitializer { DebugSeed = 1140 };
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

        private static string FirstArea(GameInitializer game)
        {
            var uids = game.AreaManager?.GetOrderedAreaUids();
            return (uids != null && uids.Count > 0) ? uids[0] : "AreaSlot_1";
        }

        private static PlayerCardData Probe(string uid, CardCategory category, int cost = 0)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost,
                CategoryFlag = category, Defense = category == CardCategory.Character ? 5 : -1,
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

        /// <summary>给玩家放 n 张无色资产（供费用）。</summary>
        private static void GiveMana(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = game.CardManager.CreateCardInstance(
                    Probe($"TS_hk_asset_{playerId}_{i}", CardCategory.Attachment), playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static CardInstance Hacker(GameInitializer game, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(Load("JC114_haoqideheike"), playerId);
            game.ZoneManager.MoveToArea(card, FirstArea(game), playerId);
            return card;
        }

        /// <summary>UI 桩：回答"是否牺牲"（0/1）并记录检视/弃牌选择。</summary>


        /// <summary>双方连续让过一次 → 结算堆叠顶。</summary>
        private static void ResolveStackOnce(GameInitializer game)
        {
            for (int i = 0; i < 2 && !game.StackManager.IsEmpty; i++)
            {
                int p = game.TurnManager.PriorityPlayerId;
                game.TurnManager.Pass(p);
            }
        }

        // ==================== ① 结构 ====================

        public void TestHacker_结构()
        {
            var tmpl = Load("JC114_haoqideheike");
            var e = FindEffect(tmpl, "JC114_1_RevealHandOptionalSacrificeDiscard");
            Assert.IsNotNull(e, "JC114 应有『查看手牌 → 可选牺牲 → 指定弃牌』效果");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "角色激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "卡文『行动』");
            Assert.AreEqual(1, e.Cost, "行动 1");
            Assert.AreEqual("横置本角色", e.ActivateCondition, "横置自身作代价");
            Assert.AreEqual(TargetKind.Player, e.Target.Kind, "目标＝玩家（K24）");
            Assert.AreEqual(3, e.Actions.Count, "三个动作：检视手牌 → 可选牺牲 → 指定弃牌");
            Assert.AreEqual(ActionVerb.Inspect, e.Actions[0].Verb, "① 查看目标玩家手牌");
            Assert.AreEqual("目标玩家手牌", e.Actions[0].Args[0], "对象＝目标玩家手牌");
            Assert.AreEqual(ActionVerb.SacrificeSelfOptional, e.Actions[1].Verb, "② 可选的牺牲自身");
            Assert.AreEqual(ActionVerb.Discard, e.Actions[2].Verb, "③ 弃牌");
            Assert.AreEqual("目标玩家", e.Actions[2].Args[1], "弃牌者＝目标玩家");
            Assert.AreEqual("由施术者指定", e.Actions[2].Args[2], "由**施术者**指定弃哪张");
        }

        // ==================== ② 选择牺牲 → 由施术者指定其一张手牌弃掉 ====================

        public void TestHacker_牺牲后指定弃牌()
        {
            var game = NewGame();
            GiveMana(game, 1, 4);
            var hacker = Hacker(game, 1);
            // 对手手牌里放一张可识别的牌
            var victimCard = game.CardManager.CreateCardInstance(Probe("TS_hk_victim", CardCategory.Sorcery), 2);
            game.ZoneManager.MoveToHand(victimCard, 2);
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count;

            var ability = FindEffect(hacker.PlayerTemplate, "JC114_1_RevealHandOptionalSacrificeDiscard");
            // 【5-B】原 `HooksStub`（（已删除的）IGameUIHooks）改接网关："是否牺牲"＝`Kind.NumberInput`(0/1)，
            // 指定弃牌＝`Kind.SelectHandCard`（PlayerId＝选择者/施术者，候选＝被弃牌者手牌）。
            var gw = TestGateway.Install(game, new AutoAnswerGateway { NumberAnswer = 1, PreferUid = victimCard.UID });
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;

            game.EffectEngine.ActivateAbility(hacker, ability, null, 2);   // 目标玩家＝2
            Assert.IsFalse(game.StackManager.IsEmpty, "已入堆叠");
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.Graveyard, hacker.CurrentZone, "选择牺牲 → 好奇的黑客进墓地（牺牲＝死亡）");
            Assert.AreEqual(2, gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectHandCard)?.OptionUids?.Count > 0
                    ? game.CardManager.GetInstance(gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectHandCard).OptionUids[0])?.OwnerId ?? -1 : -1,
                "弃牌者＝目标玩家（候选全来自玩家2 的手牌）");
            Assert.AreEqual(1, gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectHandCard)?.PlayerId, "**选择者＝施术者**（request.PlayerId）");
            Assert.AreEqual(CardZone.Graveyard, victimCard.CurrentZone, "被指定的那张牌被弃掉");
            Assert.AreEqual(handBefore - 1, game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count, "对手手牌 -1");
            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.NumberInput), "询问了一次『是否牺牲』");
            // 【B-JC114-2】对手侧行为必须与修复前**一字不变**：先展示手牌 → 再问是否牺牲 → 才弃牌
            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.InspectCards),
                "『目标玩家展示其手牌』＝对手手牌必须**先展示一次**（修复不得顺手删掉对手侧）");
        }

        // ==================== ⑤ 【B-JC114-2】目标玩家＝自己：不得再"展示一次自己的手牌" ====================

        /// <summary>
        /// 用户实测（2026-10-30）："选择自己弃牌的时候，弃完牌又展示了 1 次自己的手牌，这里是不需要这次展示的"。
        /// 根因：`Inspect` 把"自己的手牌"也登记进 `_inspectBatch`，而该批次要等**本链收尾**才被
        /// `FlushInspectBatch` 冲出 ⇒ 观感变成"弃牌 → 又弹一次展示自己的手牌"（顺序还反了）。
        /// 修法：`Inspect` 入口判"目标玩家＝施术者本人"则直接跳过（不登记、不弹窗、不入批次）；
        /// 对手侧（`revealOthers`）路径一字不动（由上方 `TestHacker_牺牲后指定弃牌` 锚住）。
        /// 本用例同时锚住"弃**自己**手牌"这条链仍然完整：问是否牺牲 → 牺牲才弃 → 弃的正是被指定的那张。
        /// </summary>
        public void TestHacker_目标玩家是自己时不再重复展示手牌()
        {
            var game = NewGame();
            GiveMana(game, 1, 4);
            var hacker = Hacker(game, 1);
            // 施术者自己的手牌里放一张可识别的牌（被弃的就是它）
            var mine = game.CardManager.CreateCardInstance(Probe("TS_hk_mine", CardCategory.Sorcery), 1);
            game.ZoneManager.MoveToHand(mine, 1);
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;

            var ability = FindEffect(hacker.PlayerTemplate, "JC114_1_RevealHandOptionalSacrificeDiscard");
            var gw = TestGateway.Install(game, new AutoAnswerGateway { NumberAnswer = 1, PreferUid = mine.UID });
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;

            game.EffectEngine.ActivateAbility(hacker, ability, null, 1);   // 目标玩家＝1（自己）
            ResolveStackOnce(game);

            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.InspectCards),
                "目标玩家＝施术者本人 ⇒ **不得**弹『展示手牌』（自己的手牌本就正面可见；"
                + "这正是用户看到的『弃完牌又展示一次自己的手牌』）");
            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.NumberInput), "仍要问『是否牺牲好奇的黑客』");
            Assert.AreEqual(CardZone.Graveyard, hacker.CurrentZone, "选择牺牲 → 好奇的黑客进墓地");

            var pick = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectHandCard);
            Assert.IsNotNull(pick, "牺牲后仍要由施术者指定弃哪张（弃牌者＝自己）");
            Assert.AreEqual(1, pick.PlayerId, "选择者＝施术者");
            Assert.AreEqual(CardZone.Graveyard, mine.CurrentZone, "被指定的那张自己的手牌被弃掉");
            Assert.AreEqual(handBefore - 1, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "自己手牌 -1");
        }

        // ==================== ③ 不牺牲 → 什么都不发生（后续整段跳过） ====================

        public void TestHacker_不牺牲则什么都不发生()
        {
            var game = NewGame();
            GiveMana(game, 1, 4);
            var hacker = Hacker(game, 1);
            var victimCard = game.CardManager.CreateCardInstance(Probe("TS_hk_victim2", CardCategory.Sorcery), 2);
            game.ZoneManager.MoveToHand(victimCard, 2);
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count;

            var ability = FindEffect(hacker.PlayerTemplate, "JC114_1_RevealHandOptionalSacrificeDiscard");
            var gw = TestGateway.Install(game, new AutoAnswerGateway { NumberAnswer = 0 });   // 不牺牲/取消
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;

            game.EffectEngine.ActivateAbility(hacker, ability, null, 2);
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.AreaZone, hacker.CurrentZone, "不牺牲 → 好奇的黑客仍在场上");
            Assert.AreEqual(CardZone.Hand, victimCard.CurrentZone, "对手没有弃牌");
            Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count, "手牌数不变");
            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectHandCard), "**弃牌动作整段跳过**（没有下发指定弃牌请求）");
        }

        // ==================== ④ 无 UI → 不牺牲（fail-closed，绝不替玩家牺牲） ====================

        public void TestHacker_无UI则不牺牲()
        {
            var game = NewGame();
            GiveMana(game, 1, 4);
            var hacker = Hacker(game, 1);
            var victimCard = game.CardManager.CreateCardInstance(Probe("TS_hk_victim3", CardCategory.Sorcery), 2);
            game.ZoneManager.MoveToHand(victimCard, 2);

            var ability = FindEffect(hacker.PlayerTemplate, "JC114_1_RevealHandOptionalSacrificeDiscard");
            TestGateway.Clear(game);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;

            game.EffectEngine.ActivateAbility(hacker, ability, null, 2);
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.AreaZone, hacker.CurrentZone, "无 UI → 兜底不牺牲");
            Assert.AreEqual(CardZone.Hand, victimCard.CurrentZone, "对手手牌不变");
        }
    }
}
