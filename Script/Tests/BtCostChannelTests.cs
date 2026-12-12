using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【P06／原 B03、G03·2026-11-13】翻面减费五卡的**付费通道**声明。
    ///
    /// 卡文（JC012 / JC025 / JC039 / JC053 / JC103 同款措辞）：
    /// 「快速行动，横置：本回合中你下一张**正面打出或翻面**的【某组织】牌的所需费用减少1。」
    ///
    /// 缺陷：五卡只写了 `Gain{"费用减少","1",filter,"一次性"}`——`Args[4]`（付费通道）缺省＝`"打出"`
    /// ⇒ 暗藏者**付费翻面**（`TurnManager.RevealCovert` 走 `"现身"` 通道查询）拿不到这 1 点减免，
    /// 卡文明写的"或翻面"在实现上落空。
    ///
    /// 修法：`Args[4] = "打出,现身"`（`EffectEngine.ScopeMatchesChannel` 已支持逗号组合）。
    /// 关键不变量：**两个通道共用同一条目**——无论先用哪个通道，都只消费一次（不拆成两笔优惠）。
    /// </summary>
    public class BtCostChannelTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 611 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new SilentTriggerView());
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

        /// <summary>探针：可选类别/费用/组织（默认事务卡、1 费、无目标）。</summary>
        private static PlayerCardData Probe(string uid, string organization, int cost = 1,
            CardCategory category = CardCategory.Sorcery)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost,
                CategoryFlag = category, Defense = -1, Organization = organization,
            };
            t._effectsInjected = true;
            return t;
        }

        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var t = Probe($"TS_p06_asset_{playerId}_{i}", "", 0, CardCategory.Attachment);
                var a = game.CardManager.CreateCardInstance(t, playerId);
                game.ZoneManager.MoveToAsset(a, playerId);
            }
        }

        private static string FirstArea(GameInitializer game) => game.AreaManager.GetOrderedAreaUids()[0];

        /// <summary>把附属结附到本方秘社并登记（与生产路径 `AttachAndRegister` 同源）。</summary>
        private static CardInstance AttachToCouncil(GameInitializer game, string uid, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(Load(uid), playerId);
            var councils = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, playerId);
            Assert.IsTrue(councils.Count > 0, $"玩家{playerId} 应有秘社");
            game.ZoneManager.AttachAndRegister(card, councils[0]);
            return card;
        }

        /// <summary>把角色卡放进争夺区（JC103 是角色，不是附属）。</summary>
        private static CardInstance PutCharacter(GameInitializer game, string uid, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(Load(uid), playerId);
            game.ZoneManager.MoveToArea(card, FirstArea(game), playerId);
            return card;
        }

        private static void Settle(GameInitializer game)
        {
            for (int i = 0; i < 8 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>发动减费能力（真实脚本 → `Gain{"费用减少"}` → 玩家费用修正栈）。</summary>
        private static void ActivateReduce(GameInitializer game, CardInstance emblem, string effectId)
        {
            game.TurnManager.PriorityPlayerId = emblem.ControllerId;
            var e = Find(emblem.PlayerTemplate, effectId);
            Assert.IsNotNull(e, "应有减费能力：" + effectId);
            Assert.IsTrue(ActivateEligibility.CanActivate(emblem, game.TurnManager, game.PlayerManager, game.CardManager),
                "结附本方秘社的徽记应可发动");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(emblem, e, null), "减费能力应能发动");
            Settle(game);
        }

        private static int ModFor(GameInitializer game, CardInstance card, string channel)
            => game.EffectEngine.GetCostModification(card.ControllerId, card,
                card.PlayerTemplate?.CardName ?? "", card.PlayerTemplate?.Organization ?? "", channel);

        // ==================== ① 结构：五卡都声明了两个通道 ====================

        /// <summary>
        /// 五卡减费动作必须带 `Args[4] = "打出,现身"`（缺省＝只有"打出" ⇒ 卡文的"或翻面"落空）。
        /// </summary>
        public void TestP06_结构_五卡减费都覆盖打出与现身()
        {
            var cards = new[]
            {
                ("JC012_weimushouwanghuiji", "JC012_1_CostReduce", "帷幕守望"),
                ("JC025_lieshouluntanhuiji", "JC025_1_CostReduce", "组织:猎魔人"),
                ("JC039_wangzuohuihuiji", "JC039_1_CostReduce", "组织:王座会"),
                ("JC053_mingzhongjiaopaihuiji", "JC053_1_CostReduce", "组织:鸣钟教派"),
                ("JC103_sangshilizhidehuajia", "JC103_1_CostReduce", "组织:梦境行者"),
            };
            foreach (var (uid, effectId, filter) in cards)
            {
                var tmpl = Load(uid);
                var e = Find(tmpl, effectId);
                Assert.IsNotNull(e, $"{uid} 应有减费能力 {effectId}");
                var gain = e.Actions[0];
                Assert.AreEqual(ActionVerb.Gain, gain.Verb, $"{uid}：动作＝Gain");
                Assert.AreEqual("费用减少", gain.Args[0], $"{uid}：授予类型＝费用减少");
                Assert.AreEqual(filter, gain.Args[2], $"{uid}：过滤串");
                Assert.AreEqual("一次性", gain.Args[3], $"{uid}：『下一张』＝一次性");
                Assert.IsTrue(gain.Args.Count >= 5, $"{uid}：必须显式声明付费通道（缺省只覆盖『打出』）");
                Assert.AreEqual("打出,现身", gain.Args[4],
                    $"{uid}：卡文『正面打出**或翻面**』⇒ 两个通道共用同一条减免");
                Assert.IsTrue(e.Duration != null && e.Duration.Contains("回合结束"),
                    $"{uid}：时效＝直到回合结束（`Gain` 登记需要它）");
            }
        }

        // ==================== ② 先打出 → 现身通道不再享受（同一条目） ====================

        /// <summary>
        /// JC012①：发动后**两个通道都看得到**这 1 点减免；先用「打出」通道消费掉，
        /// 「现身」通道随即归零（证明是**同一条目**，没有拆成两笔优惠）。
        /// </summary>
        [Scenario("SCN-JC-ADMIT-012-REBATE")]
        public void TestP06_先打出后现身只消费一次()
        {
            var game = NewGame();
            GiveAssets(game, 1, 4);
            var emblem = AttachToCouncil(game, "JC012_weimushouwanghuiji", 1);
            ActivateReduce(game, emblem, "JC012_1_CostReduce");
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;

            var probe = game.CardManager.CreateCardInstance(Probe("TS_p06_play", "帷幕守望"), 1);
            game.ZoneManager.MoveToHand(probe, 1);

            Assert.AreEqual(1, ModFor(game, probe, "打出"), "前置：**打出**通道减 1");
            Assert.AreEqual(1, ModFor(game, probe, "现身"), "前置：**现身**通道同样减 1（同一条目）");

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, probe.UID, null, null), "前置：1 费事务卡应能打出");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "减 1 后实付 0");

            Assert.AreEqual(0, ModFor(game, probe, "打出"), "打出后该一次性条目已被消费");
            Assert.AreEqual(0, ModFor(game, probe, "现身"),
                "**同一条目只消费一次** ⇒ 现身通道不得再享受（拆成两笔就会在这里露馅）");
        }

        // ==================== ③ 先现身 → 打出通道不再享受（同一条目） ====================

        /// <summary>
        /// JC012①：改用**暗藏者付费翻面**（`RevealCovert`，走"现身"通道）先消费，
        /// 之后「打出」通道同样归零；并验证现身时真的少付 1。
        /// </summary>
        [Scenario("SCN-JC-ADMIT-012-REBATE")]
        public void TestP06_先现身后打出只消费一次()
        {
            var game = NewGame();
            GiveAssets(game, 1, 6);
            var emblem = AttachToCouncil(game, "JC012_weimushouwanghuiji", 1);
            ActivateReduce(game, emblem, "JC012_1_CostReduce");

            var covert = game.CardManager.CreateCardInstance(
                Probe("TS_p06_covert", "帷幕守望", cost: 3, category: CardCategory.Character), 1);
            game.ZoneManager.MoveToArea(covert, FirstArea(game), 1);
            covert.SetCovert(true);
            game.TurnManager.PriorityPlayerId = 1;

            Assert.AreEqual(1, ModFor(game, covert, "现身"), "前置：**现身**通道减 1（卡文『或翻面』）");

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, covert.UID), "付费翻面应成功");
            Assert.AreEqual(manaBefore - 2, game.PlayerManager.GetAvailableMana(1),
                "印刷 3 费 → 实付 2（翻面也吃这 1 点减免）");

            var probe = game.CardManager.CreateCardInstance(Probe("TS_p06_play2", "帷幕守望"), 1);
            Assert.AreEqual(0, ModFor(game, covert, "现身"), "现身消费后条目已移除");
            Assert.AreEqual(0, ModFor(game, probe, "打出"),
                "**同一条目只消费一次** ⇒ 打出通道不得再享受");
        }

        // ==================== ④ 未使用 → 保留至回合结束（到期清理） ====================

        /// <summary>没用到就不该凭空消失（"本回合中"的时效语义），回合结束时由时效项清理。</summary>
        public void TestP06_未使用时保留到回合结束()
        {
            var game = NewGame();
            var emblem = PutCharacter(game, "JC103_sangshilizhidehuajia", 1);
            ActivateReduce(game, emblem, "JC103_1_CostReduce");

            var probe = game.CardManager.CreateCardInstance(Probe("TS_p06_dream", "梦境行者"), 1);
            Assert.AreEqual(1, ModFor(game, probe, "打出"), "未使用时减免保留（不是发动即失效）");
            Assert.AreEqual(1, ModFor(game, probe, "现身"), "两个通道都还在");

            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.AreEqual(0, ModFor(game, probe, "打出"), "回合结束 → 时效项到期，减免消失");
            Assert.AreEqual(0, ModFor(game, probe, "现身"), "两个通道一并消失");
        }

        // ==================== ⑤ 其他组织 / 对手不误用 ====================

        /// <summary>减免只按声明里的组织过滤，且只作用于发动者：别家组织、对手都不该少付。</summary>
        public void TestP06_其他组织与对手不受影响()
        {
            var game = NewGame();
            var emblem = PutCharacter(game, "JC103_sangshilizhidehuajia", 1);
            ActivateReduce(game, emblem, "JC103_1_CostReduce");

            var other = game.CardManager.CreateCardInstance(Probe("TS_p06_other", "猎魔人"), 1);
            Assert.AreEqual(0, ModFor(game, other, "打出"), "别家组织不享受");
            Assert.AreEqual(0, ModFor(game, other, "现身"), "别家组织在现身通道也不享受");

            var enemy = game.CardManager.CreateCardInstance(Probe("TS_p06_enemy", "梦境行者"), 2);
            Assert.AreEqual(0, ModFor(game, enemy, "打出"), "对手不享受本方减免");
            Assert.AreEqual(0, ModFor(game, enemy, "现身"), "对手在现身通道也不享受");
        }

        private sealed class SilentTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
                => onEnterStack?.Invoke(triggers);

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger,
                List<string> validTargetUids, System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }
    }
}
