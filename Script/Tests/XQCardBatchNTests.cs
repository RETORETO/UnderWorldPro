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
    /// 【XQ 卡效果·批 N】2026-11-08。**XQ 包收尾三卡**（批N 之后 XQ 台账 `⬜ 未开始 = 0`）：
    ///
    ///  · **XQ029 阿塔科拉安魂师**「快速行动1：获得［黑眼］和声望直到回合结束，然后**你可以**将任一玩家
    ///    墓地中的目标角色置于其拥有者的牌库底。每回合一次」——零新原语（`Gain` ＋ `MoveToZone`）。
    ///  · **XQ035 白骨仆人**「不能正面打出或付费现身。墓地行动1，将你墓地中的**另一张**角色牌封印在
    ///    本方秘社上：…移回场上并横置，且置于地区一。每回合一次」——新字段 **`CardCostSpec.ExcludeSource`**
    ///    （「另一张」；来源卡自己就在那片墓地里，不排除会"封印自己 → 自己回场"）。
    ///  · **XQ046 无名尸体**「公开」——既有 `KeywordEffects.Public()`。
    /// </summary>
    public class XQCardBatchNTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261121 };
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

        private static CouncilCardData LoadCouncil(string file)
            => Godot.ResourceLoader.Load<CouncilCardData>(CouncilDir + file + ".tres");

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            int cost = 1, int defense = 2, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = cat,
                Strength = 0,
                Defense = defense,
            };
            foreach (var s in subs ?? System.Array.Empty<string>()) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static CardInstance InGraveyard(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToGraveyard(c, pid);
            return c;
        }

        private static CardInstance Council(GameInitializer game, int pid = 1)
        {
            // ⚠ `MoveToCouncil` 只"加入"不移除，而 `StartMatch` 已按卡组实例化过一份秘社
            // ⇒ 不清空的话本方秘社区会有**两张**，`GetOwnCouncilInstance` 取第一张（不是这张），
            // "封印在本方秘社上"的断言就会指向另一张实例。
            game.ZoneManager.ClearCouncilZone(pid);
            var council = game.CardManager.CreateCardInstance(LoadCouncil("MSJC006_shengxian"), pid);
            game.ZoneManager.MoveToCouncil(council, pid);
            return council;
        }

        /// <summary>给某玩家若干资产（可用费用＝资产区卡数）。</summary>
        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var a = game.CardManager.CreateCardInstance(
                    Probe($"T_xqn_asset_{playerId}_{i}", CardCategory.Attachment), playerId);
                game.ZoneManager.MoveToAsset(a, playerId);
            }
        }

        /// <summary>把玩家摆到"自己的行动步骤 + 持有优先权 + 堆叠为空"。</summary>
        private static void EnterActionStep(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = playerId;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.EnterPhase(playerId == 1
                ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
        }

        private static void ResolveAll(GameInitializer game)
        {
            for (int i = 0; i < 60 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        // ==================== ① XQ029 结构 ====================

        /// <summary>XQ029：快速行动1 ＋ 黑眼/声望限时 ＋ 墓地角色目标 ＋ 牌库底（拥有者）＋ 每回合一次。</summary>
        public void TestXQ029_结构_快速行动与黑眼声望限时()
        {
            var e = Find(Load("XQ029_atakelaanhunshi"), "XQ029_1_GainDarkEyeRenownThenDeckBottom");
            Assert.IsNotNull(e, "应有『快速行动1：…』这条激活能力");

            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "角色激活能力");
            Assert.AreEqual("快速", e.ActivateWindow, "卡文『**快速行动**1』");
            Assert.AreEqual(1, e.Cost, "卡文数字费用 1");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "卡文『该能力**每回合只能发动一次**』");
            Assert.AreEqual("直到回合结束", e.Duration, "『…直到回合结束』⇒ 时效项");

            Assert.IsNotNull(e.Target, "需要选墓地目标");
            Assert.AreEqual(TargetKind.Graveyard, e.Target.Kind, "『**任一玩家墓地**中的目标』");
            Assert.IsTrue(e.Target.NeedsSelection, "需要玩家选择");
            Assert.AreEqual("类别:角色", e.Target.Filter, "『目标**角色**』——墓地里的非角色牌不能选");
            Assert.IsTrue(e.Target.Restrictions == null
                       || (!e.Target.Restrictions.Contains(TargetRestriction.Friendly)
                           && !e.Target.Restrictions.Contains(TargetRestriction.Enemy)),
                "『**任一玩家**墓地』⇒ 不加阵营限制（双方墓地并集）");

            Assert.AreEqual(3, e.Actions.Count, "三个动作：黑眼 / 声望 / 置于牌库底");
            Assert.AreEqual(ActionVerb.Gain, e.Actions[0].Verb);
            Assert.AreEqual("黑眼", e.Actions[0].Args[0], "第一段：获得**黑眼**");
            Assert.AreEqual("自身", e.Actions[0].Args[2], "主语是**本卡自己**（不是墓地目标）");
            Assert.AreEqual(ActionVerb.Gain, e.Actions[1].Verb);
            Assert.AreEqual("声望", e.Actions[1].Args[0], "第二段：获得**声望**");
            Assert.AreEqual("自身", e.Actions[1].Args[2], "主语仍是本卡自己");
            Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[2].Verb);
            Assert.AreEqual("牌库底", e.Actions[2].Args[1], "置于**牌库底**");
            Assert.AreEqual("拥有者", e.Actions[2].Args[3], "『**其拥有者**的牌库底』——不是你的牌库");
            Assert.IsTrue(e.Actions[2].Optional, "『然后**你可以**』⇒ 这一段可选");
        }

        // ==================== ② XQ029 行为 ====================

        /// <summary>
        /// XQ029 结算：本卡获得黑眼（调查 +1）与声望，且**对手墓地**里的角色被放到**对手**牌库底。
        /// ★负例：把两条 `Gain` 的 `Args[2]` 从 `"自身"` 改成 `"目标"` ⇒ 调查/声望会加到墓地那张牌上，本卡恒 0。
        /// </summary>
        [Scenario("SCN-XQ029-ADMISSION-C51BF4E863")]
        public void TestXQ029_行为_获得黑眼声望并把墓地角色置牌库底()
        {
            var game = NewGame();
            // ⚠ 卡文"然后**你可以**"是**动作级可选**：无网关时引擎按"不执行"（fail-closed）
            // ⇒ 不装网关这条用例永远看不到"置于牌库底"，且会被误当成实现坏了。
            TestGateway.Install(game);
            string area = FirstArea(game);
            var src = OnField(game, Load("XQ029_atakelaanhunshi"), 1, area);
            GiveAssets(game, 1, 4);

            // 「**任一玩家**墓地」：故意用**对手墓地**的角色（用自己墓地测不出方向错位）
            var deadFoe = InGraveyard(game, Probe("T_xqn_029_foe", CardCategory.Character, 2, 3), 2);
            int foeDeckBefore = game.TurnManager.GetDeckOf(2)?.Count ?? 0;

            EnterActionStep(game, 1);
            var e = Find(Load("XQ029_atakelaanhunshi"), "XQ029_1_GainDarkEyeRenownThenDeckBottom");
            bool ok = game.EffectEngine.ActivateAbility(src, e, deadFoe);
            Assert.IsTrue(ok, "费用/时机/目标都满足时激活应成功（★门禁写错会在这里红）");
            ResolveAll(game);

            Assert.AreEqual(1, src.GetAttribute("调查"), "［黑眼］＝调查 +1");
            Assert.AreEqual(1, src.CurrentInvestigation, "黑眼应折进基础调查");
            Assert.IsTrue(src.HasKeyword("声望"), "同时获得【声望】直到回合结束");

            Assert.AreEqual(CardZone.Deck, deadFoe.CurrentZone, "墓地那张角色牌应回牌库");
            Assert.AreEqual(foeDeckBefore + 1, game.TurnManager.GetDeckOf(2)?.Count ?? 0,
                "★进的是**拥有者（对手）**的牌库，不是发动者的");
            var foeDeck = game.TurnManager.GetDeckOf(2);
            Assert.IsTrue(ReferenceEquals(deadFoe, foeDeck[foeDeck.Count - 1]),
                "『置于其拥有者的**牌库底**』⇒ 最后一张");
        }

        /// <summary>XQ029 目标筛选：墓地里的**非角色**牌不是合法目标（`Filter` 写错会放行）。</summary>
        [Scenario("SCN-XQ029-ADMISSION-116495643F")]
        public void TestXQ029_目标筛选只认墓地角色牌()
        {
            var game = NewGame();
            var spell = InGraveyard(game, Probe("T_xqn_029_spell", CardCategory.Sorcery, 1, -1), 1);
            var body = InGraveyard(game, Probe("T_xqn_029_body", CardCategory.Character, 2, 3), 1);

            var spec = Find(Load("XQ029_atakelaanhunshi"), "XQ029_1_GainDarkEyeRenownThenDeckBottom").Target;
            Assert.IsTrue(TargetZonePool.Matches(spec, body, 1, game.PlayerManager),
                "墓地里的**角色牌**是合法目标");
            Assert.IsFalse(TargetZonePool.Matches(spec, spell, 1, game.PlayerManager),
                "墓地里的**事务牌**不是合法目标（卡文写的是『目标**角色**』）");
        }

        // ==================== ③ XQ035 结构 ====================

        /// <summary>XQ035：禁正面打出（卡数据级）＋ 墓地行动1 ＋ 封印另一张角色牌作代价 ＋ 回场横置到地区一。</summary>
        public void TestXQ035_结构_墓地行动与封印代价()
        {
            var tmpl = Load("XQ035_baigupuren");
            Assert.IsTrue(tmpl.CannotBePlayedNormally,
                "『不能正面打出或付费现身』＝卡数据级 `CannotBePlayedNormally`（写在 .tres）");

            var e = Find(tmpl, "XQ035_2_GraveyardActionSealThenReturn");
            Assert.IsNotNull(e, "应有『墓地行动1，…』这条激活能力");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "角色激活能力");
            Assert.AreEqual(ZoneScope.Graveyard, e.Scope, "『**墓地**行动』⇒ 来源生效区＝墓地");
            Assert.AreEqual("行动", e.ActivateWindow, "行动窗口（不是快速）");
            Assert.AreEqual(1, e.Cost, "卡文数字费用 1");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "『该能力每回合只能发动一次』");

            var cost = e.CardCost;
            Assert.IsNotNull(cost, "『将你墓地中的另一张角色牌封印在本方秘社上』＝牌作代价");
            Assert.AreEqual("墓地", cost.FromZone, "代价取自**墓地**");
            Assert.IsTrue(cost.HostSelf == false, "来源卡在墓地 ⇒ 候选按控制者的区域桶收（不是宿主自身）");
            Assert.AreEqual("类别:角色", cost.Filter, "代价必须是**角色牌**");
            Assert.IsTrue(cost.ExcludeSource, "『**另一张**』⇒ 必须排除来源卡自己（★漏了会封印它自己）");
            Assert.IsNotNull(cost.CostAction, "代价要有动作");
            Assert.AreEqual(ActionVerb.Seal, cost.CostAction.Verb, "代价动作＝**封印**");
            Assert.AreEqual("目标", cost.CostAction.Args[0],
                "对象写 `目标`＝选中的那张牌（写 `自身` 会把来源卡自己封印掉）");
            Assert.AreEqual("本方秘社", cost.CostAction.Args[1], "封印在**本方秘社**上");

            Assert.AreEqual(2, e.Actions.Count, "两个动作：回场 / 横置");
            Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[0].Verb);
            Assert.AreEqual("自身", e.Actions[0].Args[0], "移回场的是**白骨仆人自己**");
            Assert.AreEqual("争夺区", e.Actions[0].Args[1], "移回场上");
            Assert.AreEqual("地区一", e.Actions[0].Args[4],
                "『且置于**地区一**』——第 5 参是地区落点（来源在墓地时 ZoneDetailId 为空，缺省会静默跳过）");
            Assert.AreEqual(ActionVerb.Tap, e.Actions[1].Verb, "『并**横置**』");
            Assert.IsTrue(e.Actions[1].ThenDependent, "没回到场就无从横置 ⇒ 从属段");
        }

        // ==================== ④ XQ035 行为 ====================

        /// <summary>
        /// XQ035 端到端：付掉"墓地另一张角色牌"（封印到本方秘社）⇒ 白骨仆人回场、横置、位于地区一。
        /// ★负例：`ExcludeSource` 关掉时，代价候选会包含白骨仆人自己。
        /// </summary>
        [Scenario("SCN-XQ035-ADMISSION-F0721C00F0")]
        public void TestXQ035_行为_封印另一张角色牌后回场横置()
        {
            var game = NewGame();
            var council = Council(game, 1);
            string area1 = FirstArea(game);

            var src = InGraveyard(game, Load("XQ035_baigupuren"), 1);
            var fodder = InGraveyard(game, Probe("T_xqn_035_fodder", CardCategory.Character, 2, 3), 1);
            GiveAssets(game, 1, 4);

            EnterActionStep(game, 1);
            var e = Find(Load("XQ035_baigupuren"), "XQ035_2_GraveyardActionSealThenReturn");
            bool ok = game.EffectEngine.ActivateAbility(src, e, null, -1, null, null, null, null,
                new List<string> { fodder.UID });
            Assert.IsTrue(ok, "代价付得出、时机满足 ⇒ 激活应成功（★生效区/代价任一写错都红在这里）");
            ResolveAll(game);

            Assert.AreEqual(CardZone.SealedZone, fodder.CurrentZone, "代价那张被**封印**（不是进墓地/被消灭）");
            Assert.IsTrue(ReferenceEquals(council, fodder.SealedBy), "封印在**本方秘社**上");
            Assert.IsTrue(council.SealedCards != null && council.SealedCards.Contains(fodder),
                "秘社的封印列表里应有它（`SealedCards`）");

            Assert.AreEqual(CardZone.AreaZone, src.CurrentZone, "白骨仆人回到场上");
            Assert.IsTrue(src.IsTapped, "回场时是**横置**状态");
            Assert.AreEqual(area1, src.ZoneDetailId, "落在**地区一**（不是随便一个地区）");
            Assert.AreEqual(1, src.ControllerId, "仍由自己操控");
        }

        /// <summary>
        /// XQ035 代价候选：墓地只有白骨仆人自己时**无候选**（"另一张"）；再加一张角色牌才成为候选。
        /// 这一条是 `ExcludeSource` 的**唯一有效负例**——只看"有没有候选"分不出"排没排自己"。
        /// </summary>
        [Scenario("SCN-XQ035-ADMISSION-76B09BC451")]
        public void TestXQ035_代价候选排除自身()
        {
            var game = NewGame();
            var src = InGraveyard(game, Load("XQ035_baigupuren"), 1);
            var e = Find(Load("XQ035_baigupuren"), "XQ035_2_GraveyardActionSealThenReturn");

            var alone = game.EffectEngine.GetCardCostCandidates(src, e.CardCost);
            Assert.AreEqual(0, alone.Count, "★墓地里只有白骨仆人自己 ⇒ 没有合法代价（『**另一张**』）");

            var fodder = InGraveyard(game, Probe("T_xqn_035_cand", CardCategory.Character, 2, 3), 1);
            var withFodder = game.EffectEngine.GetCardCostCandidates(src, e.CardCost);
            Assert.AreEqual(1, withFodder.Count, "再加一张角色牌 ⇒ 恰好 1 个候选");
            Assert.IsTrue(ReferenceEquals(fodder, withFodder[0]), "候选就是那张**别的**角色牌");

            // 非角色牌不能当代价
            InGraveyard(game, Probe("T_xqn_035_spell", CardCategory.Sorcery, 1, -1), 1);
            Assert.AreEqual(1, game.EffectEngine.GetCardCostCandidates(src, e.CardCost).Count,
                "墓地里的**事务牌**不算『角色牌』⇒ 候选数不变");
        }

        // ==================== ⑤ XQ046 公开 ====================

        /// <summary>XQ046：卡面只有『公开』——必须显式装载关键字（`HasInherentKeyword` 不会按卡面文本自动推断）。</summary>
        public void TestXQ046_结构_公开关键字()
        {
            var tmpl = Load("XQ046_wumingshiti");
            // 固有文本关键字读**模板**：`CardInstance.HasKeyword` 只读"运行期授予"的集合，
            // 印刷关键字要走 `HasInherentKeyword`（否则本用例永远红，且与实现无关）。
            Assert.IsTrue(tmpl.HasPublicKeyword(),
                "『公开』⇒ `KeywordEffects.Public()`（未装载时这张卡能被秘密派遣，属规则错误）");
            Assert.AreEqual(0, tmpl.Cost, "费用 0（卡数据）");
            Assert.AreEqual(0, tmpl.Defense, "防御力 0 ⇒ 进场即死，除非有加防御力的持续能力（FAQ，规则侧已覆盖）");
        }
    }
}
