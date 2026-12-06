using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ 卡效果·批 H4】资产往返 / 自身变成资产（2026-11-02）。
    /// XQ023 谨慎的办事员：「快速行动2，横置：将目标本方资产移回其拥有者手上，**然后**将谨慎的办事员横置并置于你的资产区作为一个资产。」
    ///
    /// 本批**零新原语**，靠三个现成动作拼出来：
    ///  · `Bounce{"目标"}`（资产区的卡同样适用）+ `Tap{"自身"}` + `MoveToZone{"自身","资产区"}`；
    ///  · "快速行动2" 的 **2 是费用**（`Cost = 2`，与 JC024 S．P．T董事局同款），"横置"是 **`ActivateCondition`** 里的发动代价；
    ///  · "作为一个资产"**不需要**改 `CategoryFlag`：`CardManager.MapInstanceToTargetKind` 按 `CurrentZone` 判定，
    ///    进了资产区就是资产；`MoveToAsset` 又明确"保留状态"⇒ 到资产区仍是横置着的（卡文"横置并置于"字面成立）。
    /// </summary>
    public class XQCardBatchH4Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261111 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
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

        private static PlayerCardData Probe(string uid, int defense = 2)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = defense,
            };
            t.SubCategories.Add("人类");
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        /// <summary>把一张牌直接放进某人的资产区（资产区内容与 `CategoryFlag` 无关，按区域算）。</summary>
        private static CardInstance AssetFor(GameInitializer game, string uid, int pid)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid), pid);
            game.ZoneManager.MoveToAsset(c, pid);
            return c;
        }

        /// <summary>给发动行动能力备好费用（造若干张带颜色的资产充当资金）。</summary>
        private static void PlayableFor(GameInitializer game, int pid, CardColor color, int mana)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
            for (int i = 0; i < mana; i++)
            {
                var tpl = new PlayerCardData
                {
                    UID = $"T_xqh4_fund_{pid}_{i}",
                    CardName = $"探针资金_{pid}_{i}",
                    Cost = 0,
                    CategoryFlag = CardCategory.Attachment,
                    Defense = -1,
                };
                tpl.Colors.Add(color);
                tpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(tpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① 结构 ====================

        /// <summary>结构：公开/撤回前缀 + 角色激活 + 快速窗 + 费用 2 + 横置代价 + 目标本方资产 + 三条动作。</summary>
        public void TestXQ023_结构_快速行动2横置把本方资产换成自身()
        {
            var tmpl = Load("XQ023_jinshendebanshiyuan");

            Assert.IsTrue(tmpl.HasInherentKeyword("公开"), "卡文前缀『公开』必须由脚本显式装载");
            Assert.IsTrue(tmpl.HasInherentKeyword("撤回"), "卡文前缀『撤回』必须由脚本显式装载");

            var e = Find(tmpl, "XQ023_1_BounceFriendlyAssetThenBecomeAsset");
            Assert.IsNotNull(e, "应有『快速行动2，横置：…』的激活能力");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "角色激活能力");
            Assert.AreEqual("快速", e.ActivateWindow, "『快速行动』＝响应窗可发动");
            Assert.AreEqual(2, e.Cost, "『快速行动**2**』里的 2 是**费用**（同 JC024 口径），不是次数");
            Assert.IsTrue(e.ActivateCondition.Contains("横置本角色"),
                "冒号前的『横置』是**发动代价**，必须写进 ActivateCondition（否则发动后不横置）");

            Assert.AreEqual(TargetKind.Asset, e.Target.Kind, "目标＝资产（非争夺区目标，走 TargetZonePool）");
            Assert.IsTrue(e.Target.NeedsSelection, "『目标本方资产』需要选");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.Friendly),
                "『本方』⇒ Friendly（不设会把对手资产也列成候选）");

            Assert.AreEqual(3, e.Actions.Count, "三条动作：资产回手 → 横置自身 → 进资产区");
            Assert.AreEqual(ActionVerb.Bounce, e.Actions[0].Verb, "① 移回其拥有者手上");
            Assert.AreEqual("目标", e.Actions[0].Args[0], "对被选中的资产生效");
            Assert.AreEqual(ActionVerb.Tap, e.Actions[1].Verb, "② 横置自身");
            Assert.AreEqual("自身", e.Actions[1].Args[0], "⚠ 写『目标』会把被移走的资产再横置一次，是误伤");
            Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[2].Verb, "③ 置于资产区");
            Assert.AreEqual("自身", e.Actions[2].Args[0], "自身进资产区");
            Assert.AreEqual("资产区", e.Actions[2].Args[1], "目的区＝资产区");
            Assert.IsTrue(e.Actions[1].ThenDependent && e.Actions[2].ThenDependent,
                "卡文两处『然后』⇒ 前一段没做成就不硬做");
        }

        // ==================== ② 行为 ====================

        /// <summary>行为：本方资产回手、办事员横置着进资产区；资产区张数不变（−1 目标 ＋1 自身）。</summary>
        [Scenario("SCN-XQ023-ADMISSION-A0ABA7DC35")]
        public void TestXQ023_本方资产回手且自身进资产区()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Gray, 4);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var actor = OnField(game, Load("XQ023_jinshendebanshiyuan"), 1, a0);
            var myAsset = AssetFor(game, "T_xqh4_023_asset", 1);

            int myAssetsBefore = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count;
            int myHandBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            Assert.IsFalse(actor.IsTapped, "前置：办事员未横置");

            var e = Find(Load("XQ023_jinshendebanshiyuan"), "XQ023_1_BounceFriendlyAssetThenBecomeAsset");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(actor, e, myAsset), "『快速行动2，横置』应能发动");
            ResolveStack(game);

            Assert.AreEqual(CardZone.Hand, myAsset.CurrentZone, "被选中的**本方资产**回到拥有者手上");
            Assert.AreEqual(myHandBefore + 1, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "手牌 +1（回来的那张资产）");
            Assert.AreEqual(CardZone.AssetZone, actor.CurrentZone, "办事员自身最终进入**资产区**");
            Assert.IsTrue(actor.IsTapped, "『横置并置于资产区』⇒ 到资产区时是横置状态");
            Assert.AreEqual(myAssetsBefore, game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count,
                "资产区张数不变：−1（目标回手）＋1（自身进来）");
            Assert.AreEqual(TargetKind.Asset, CardManager.MapInstanceToTargetKind(actor),
                "『作为一个资产』不需要改 CategoryFlag —— 进资产区后按区域即视为资产");
        }

        /// <summary>行为：**对手**的资产不是合法候选（`Friendly`），选它发动会被拒。</summary>
        [Scenario("SCN-XQ023-ADMISSION-0EFDA202D1")]
        public void TestXQ023_对手资产不是合法候选()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Gray, 4);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var actor = OnField(game, Load("XQ023_jinshendebanshiyuan"), 1, a0);
            var enemyAsset = AssetFor(game, "T_xqh4_023_enemy", 2);
            int enemyAssetsBefore = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 2).Count;

            var e = Find(Load("XQ023_jinshendebanshiyuan"), "XQ023_1_BounceFriendlyAssetThenBecomeAsset");
            Assert.IsFalse(game.EffectEngine.ActivateAbility(actor, e, enemyAsset),
                "『目标**本方**资产』⇒ 指定对手资产必须被拒（fail-closed，不能悄悄换成别的目标）");
            Assert.AreEqual(CardZone.AssetZone, enemyAsset.CurrentZone, "对手资产原地不动");
            Assert.AreEqual(enemyAssetsBefore, game.ZoneManager.GetZoneCards(CardZone.AssetZone, 2).Count,
                "对手资产区张数不变");
            Assert.AreEqual(CardZone.AreaZone, actor.CurrentZone, "发动被拒 ⇒ 办事员不会自己跑进资产区");
        }

        /// <summary>行为：自己资产区里没有任何候选（只有对手有资产）⇒ 不能发动。</summary>
        [Scenario("SCN-XQ023-ADMISSION-3B51A7AE9F")]
        public void TestXQ023_资产区没有候选时不能发动()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Gray, 4);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            // 清空玩家1 的资产区（PlayableFor 造的资金也算候选，必须移走才能测"没候选"）
            foreach (var c in new List<CardInstance>(game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1)))
                game.ZoneManager.MoveToHand(c, 1);

            var actor = OnField(game, Load("XQ023_jinshendebanshiyuan"), 1, a0);
            AssetFor(game, "T_xqh4_023_enemy2", 2);

            var e = Find(Load("XQ023_jinshendebanshiyuan"), "XQ023_1_BounceFriendlyAssetThenBecomeAsset");
            Assert.IsFalse(game.EffectEngine.ActivateAbility(actor, e, null),
                "本方资产为空 ⇒ 没有合法目标，不能发动（不能白付 2 费 + 白横置）");
            Assert.AreEqual(CardZone.AreaZone, actor.CurrentZone, "办事员留在争夺区");
        }
    }
}
