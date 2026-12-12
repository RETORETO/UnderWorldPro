using System.Collections.Generic;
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
    /// 【XQ 卡效果·批 F】洗入牌库族（2026-11-03）。
    /// 这一批的**同一组原语**＝`ShuffleIntoDeck`（批1 已实现），本批的价值在于把它接到真实卡上、
    /// 并修掉两处挡路的引擎口径：
    ///  · `"目标玩家墓地/手牌"` 的归属原只认 `target?.OwnerId`（**卡**目标）⇒ 玩家目标锁的是玩家号，
    ///    永远落到"对手"，玩家选了自己也照样洗对手的墓地；
    ///  · 事务卡收尾落位原为"不在墓地就收进墓地"⇒ 会把刚洗进牌库的**本卡**拽回墓地（XQ002 洗完等于没洗）。
    ///
    /// 覆盖：XQ002 轮回秘仪、XQ033 慈悲。
    /// </summary>
    public class XQCardBatchFTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261107 };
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

        /// <summary>探针卡：可指定战力（黑刀）／先手战力（白刀）。</summary>
        private static PlayerCardData Probe(string uid, int strength = 0, int fsStrength = 0)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = 2,
                Strength = strength, FirstStrikeStrength = fsStrength,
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

        private static void PlayableFor(GameInitializer game, int pid, CardColor color, int mana)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
            for (int i = 0; i < mana; i++)
            {
                var assetTpl = new PlayerCardData
                {
                    UID = $"T_xqf_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                assetTpl.Colors.Add(color);
                assetTpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(assetTpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static CardInstance CardInHand(GameInitializer game, string uid, int pid)
        {
            var c = game.CardManager.CreateCardInstance(Load(uid), pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static int DeckCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Deck, pid).Count;

        private static int GraveCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Graveyard, pid).Count;

        /// <summary>
        /// 【桩】玩家目标选**自己**：`PlayerTargetPool.Collect` 的顺序是"他人优先、自己排最后"，
        /// 而 `AutoAnswerGateway` 恒取 `OptionPlayerIds[0]`（＝对手）⇒ 测不到"选自己"这条路径。
        /// 本桩只改 `SelectPlayer`（取最后一个候选），其余照自动应答。
        /// </summary>
        private sealed class SelfTargetGateway : Script.Net.IInputGateway
        {
            public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(
                int playerId, Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                switch (req?.RequestKind)
                {
                    case Script.Net.ChoiceRequest.Kind.SelectPlayer:
                        r.SelectedPlayerId = (req.OptionPlayerIds != null && req.OptionPlayerIds.Count > 0)
                            ? req.OptionPlayerIds[req.OptionPlayerIds.Count - 1]   // 自己
                            : playerId;
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectTriggerOrder:
                        for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                        break;
                    case Script.Net.ChoiceRequest.Kind.ConfirmTargets:
                        r.Confirmed = true;
                        break;
                    default:
                        if (req?.OptionUids != null && req.OptionUids.Count > 0)
                            r.SelectedUid = req.OptionUids[0];
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        // ==================== ① XQ002 轮回秘仪（自身 + 目标玩家墓地 → 各自拥有者牌库；遏制1） ====================

        /// <summary>结构：事务即结算 + 行动档 + 玩家目标 + 三条动作（自身 / 目标玩家墓地 / 遏制1）。</summary>
        [Scenario("SCN-XQ002-ADMISSION-8D21D9A979")]
        public void TestXQ002_结构_自身与目标玩家墓地洗回牌库再遏制()
        {
            var tmpl = Load("XQ002_lunhuimiyi");
            var e = Find(tmpl, "XQ002_1_ShuffleSelfAndGraveyardThenCurb");
            Assert.IsNotNull(e, "应有『行动：将轮回秘仪和目标玩家墓地中的所有牌洗入其拥有者的牌库。遏制1。』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出即结算");
            Assert.AreEqual(PlayTiming.MainPhase, e.PlayTiming, "『行动』档");
            Assert.AreEqual(TargetKind.Player, e.Target.Kind, "目标＝玩家");
            Assert.IsTrue(e.Target.Restrictions == null || e.Target.Restrictions.Count == 0,
                "卡文只写『目标玩家』⇒ 任意玩家（含自己）");

            Assert.AreEqual(3, e.Actions.Count, "三条动作：自身 → 目标玩家墓地 → 遏制1");
            Assert.AreEqual(ActionVerb.ShuffleIntoDeck, e.Actions[0].Verb, "①洗入牌库");
            Assert.AreEqual("自身", e.Actions[0].Args[0], "**轮回秘仪自己**也要洗回去（不是进墓地）");
            Assert.AreEqual(ActionVerb.ShuffleIntoDeck, e.Actions[1].Verb, "②洗入牌库");
            Assert.AreEqual("目标玩家墓地", e.Actions[1].Args[0], "洗**目标玩家**的墓地");
            Assert.AreEqual(ActionVerb.Curb, e.Actions[2].Verb, "③遏制");
            Assert.AreEqual("1", e.Actions[2].Args[0], "遏制 1");
        }

        /// <summary>行为：目标玩家墓地 2 张回其牌库、本卡自身也回**自己**牌库（不进墓地）、遏制扣 1 个标志。</summary>
        [Scenario("SCN-XQ002-ADMISSION-7482574909")]
        public void TestXQ002_洗回牌库且自身不进墓地()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Yellow, 5);   // XQ002 Colors=[1]＝Yellow
            TestGateway.Install(game, new AutoAnswerGateway());   // 玩家目标首个候选＝对手(2)
            var a0 = Area(game, 0);

            // 对手墓地塞两张（**归属＝对手**，洗回对手牌库）
            var g1 = game.CardManager.CreateCardInstance(Probe("T_xqf_002_g1"), 2);
            game.ZoneManager.MoveToGraveyard(g1, 2);
            var g2 = game.CardManager.CreateCardInstance(Probe("T_xqf_002_g2"), 2);
            game.ZoneManager.MoveToGraveyard(g2, 2);

            // 对手场上放 2 个势力标志（遏制的扣减对象）
            game.AreaManager.AddPowerMark(a0, 2, 2);

            var card = CardInHand(game, "XQ002_lunhuimiyi", 1);
            int deck1Before = DeckCount(game, 1);
            int deck2Before = DeckCount(game, 2);
            int grave2Before = GraveCount(game, 2);
            int marksBefore = game.AreaManager.GetPowerMark(a0, 2);

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, null),
                "前置：打出轮回秘仪（费用 3 / 黄已备齐；玩家目标由窗口选）");
            ResolveStack(game);

            Assert.AreEqual(grave2Before - 2, GraveCount(game, 2), "目标玩家墓地的两张牌离开了墓地");
            Assert.AreEqual(deck2Before + 2, DeckCount(game, 2), "**洗入其拥有者（对手）的牌库**");
            Assert.AreEqual(deck1Before + 1, DeckCount(game, 1),
                "**轮回秘仪自己洗回了发动者的牌库**（事务卡收尾不再把它拽进墓地）");
            Assert.AreEqual(CardZone.Deck, card.CurrentZone, "本卡最终在牌库");
            Assert.AreEqual(marksBefore - 1, game.AreaManager.GetPowerMark(a0, 2), "遏制1：对手移除 1 个势力标志");
        }

        /// <summary>行为：目标玩家选**自己** ⇒ 洗的是**自己**的墓地（归属按锁定的玩家号，不是恒落"对手"）。
        /// ⚠ 走 `ResolveSorcery(... targetPlayerIds)` 直入结算：同步 `PlayCard` 对**玩家目标**走的是
        /// "确定性顺序取 P2"兜底（日志可见），传不进"选自己"，而这条正是要验的分支。</summary>
        [Scenario("SCN-XQ002-ADMISSION-5356C0E3A6")]
        public void TestXQ002_目标玩家选自己时洗自己的墓地()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Yellow, 5);
            TestGateway.Install(game, new AutoAnswerGateway());

            var mine = game.CardManager.CreateCardInstance(Probe("T_xqf_002_mine"), 1);
            game.ZoneManager.MoveToGraveyard(mine, 1);
            var theirs = game.CardManager.CreateCardInstance(Probe("T_xqf_002_theirs"), 2);
            game.ZoneManager.MoveToGraveyard(theirs, 2);

            var card = CardInHand(game, "XQ002_lunhuimiyi", 1);
            int deck1Before = DeckCount(game, 1);
            int deck2Before = DeckCount(game, 2);
            int grave1Before = GraveCount(game, 1);
            int grave2Before = GraveCount(game, 2);

            var area = Area(game, 0);
            var otherArea = Area(game, 1);
            game.AreaManager.AddPowerMark(area, 1, 1);
            game.AreaManager.AddPowerMark(otherArea, 2, 1);
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 1), "前置：本方势力在地区一");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(otherArea, 2), "前置：对方势力在地区二，避免同区抵销");
            // 锁定"目标玩家＝自己（P1）"后结算
            game.EffectEngine.ResolveSorcery(card, null, -1, "", null, -1, new List<int> { 1 });

            Assert.AreEqual(grave1Before - 1, GraveCount(game, 1), "**自己的墓地**被洗了");
            Assert.AreEqual(deck1Before + 2, DeckCount(game, 1),
                "自己的牌库 +2：墓地那张 + 轮回秘仪自身（事务卡不再被拽进墓地）");
            Assert.AreEqual(grave2Before, GraveCount(game, 2), "对手墓地不动");
            Assert.AreEqual(deck2Before, DeckCount(game, 2), "对手牌库不动");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 1), "选自己的墓地也不移除本方势力");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(otherArea, 2), "遏制仍由对手移除自己的势力");
        }

        // ==================== ② XQ033 慈悲（目标地区上具［黑刀］**或**［白刀］的角色洗回牌库） ====================

        /// <summary>结构：事务即结算 + 行动档 + 目标地区 + 双图标 **OR** 筛选。</summary>
        public void TestXQ033_结构_目标地区双刀刃角色洗入牌库()
        {
            var tmpl = Load("XQ033_cibei");
            var e = Find(tmpl, "XQ033_1_ShuffleBladeCharactersInTargetArea");
            Assert.IsNotNull(e, "应有『行动：选择目标地区，将该地区上的所有具有［黑刀］和［白刀］能力图标的角色洗入其拥有者的牌库』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出即结算");
            Assert.AreEqual(PlayTiming.MainPhase, e.PlayTiming, "『行动』档");
            Assert.AreEqual(TargetKind.Area, e.Target.Kind, "『选择**目标地区**』");

            Assert.AreEqual(1, e.Actions.Count, "一条动作（群体由 `目标地区角色` 来源自带集合）");
            var a = e.Actions[0];
            Assert.AreEqual(ActionVerb.ShuffleIntoDeck, a.Verb, "洗入牌库");
            Assert.AreEqual("目标地区角色", a.Args[0], "来源＝目标地区的角色集合");
            // 【2026-11-19·裁定 R13】"具有"＝当前最终结果（印刷＋授予＋标志−失去＋转换）⇒ 必须用 `实际图标:`。
            // 旧的 `图标:` 只在"账本 ∪ 印刷"里找，看不见"失去"与"转换"，被 XQ030 抹掉黑白刀的角色仍会被洗回。
            Assert.AreEqual("实际图标:黑刀,白刀", a.Args[1],
                "**段内 `,` 是 OR ⇒ 任一图标即命中**（用户 2026-11-09 裁定 R10：卡文『具有黑刀和白刀』按并集实现；"
                + "写成 `实际图标:黑刀;实际图标:白刀` 是 AND，会把只有一个图标的角色漏掉）；"
                + "字段必须是 `实际图标`（当前最终值），不是旧 `图标`（印刷 ∪ 授予账本）");
        }

        /// <summary>
        /// 行为：任一图标（黑刀或白刀）的角色都洗回牌库；两个都没有的不动。
        /// 【2026-11-19】补「异地区」反例：筛选只作用于**目标地区**的集合，
        /// 别的地区上同样有刀的角色不得被顺带洗走（原用例只测单地区，挡不住"扫全场"的回归）。
        /// </summary>
        [Scenario("SCN-XQ033-ADMISSION-9A6FB44C3E")]
        public void TestXQ033_只洗双刀刃角色()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.White, 6);   // XQ033 Colors=[2]＝White
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var both = OnField(game, Probe("T_xqf_033_both", strength: 2, fsStrength: 2), 1, a0);
            var onlyBlack = OnField(game, Probe("T_xqf_033_black", strength: 2, fsStrength: 0), 1, a0);
            var onlyWhite = OnField(game, Probe("T_xqf_033_white", strength: 0, fsStrength: 2), 1, a0);
            var neither = OnField(game, Probe("T_xqf_033_none", strength: 0, fsStrength: 0), 1, a0);
            var otherArea = OnField(game, Probe("T_xqf_033_other_area", strength: 2, fsStrength: 2), 1, Area(game, 1));

            var card = CardInHand(game, "XQ033_cibei", 1);
            int deck1Before = DeckCount(game, 1);

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, a0, null),
                "前置：打出慈悲（费用 4 / 白已备齐；目标地区放**第 3 参**）");
            ResolveStack(game);

            Assert.AreEqual(CardZone.Deck, both.CurrentZone, "［黑刀］［白刀］齐备的角色被洗回牌库");
            Assert.AreEqual(CardZone.Deck, onlyBlack.CurrentZone, "只有［黑刀］也洗回（OR 不是 AND）");
            Assert.AreEqual(CardZone.Deck, onlyWhite.CurrentZone, "只有［白刀］也洗回（OR 不是 AND）");
            Assert.AreEqual(deck1Before + 3, DeckCount(game, 1), "牌库 +3（三张命中的都回去）");
            Assert.AreEqual(CardZone.AreaZone, neither.CurrentZone, "两个图标都没有的不动");
            Assert.AreEqual(CardZone.AreaZone, otherArea.CurrentZone,
                "**异地区**上有刀的角色不动（『目标地区』≠ 全场；防止筛选退化成扫全场）");
        }
    }
}
