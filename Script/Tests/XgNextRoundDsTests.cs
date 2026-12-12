using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XG 下一轮·DS4.1F】D1／D2／D3 的实卡验收（新套件，按分工文档单独成组）。
    ///
    /// 口径来源：[XG下一轮十问分工-2026-12-03](../../文档/进度与核查/规则契约/XG下一轮十问分工-2026-12-03.md)；
    /// 断言依据《卡文落地十问》《测试规范》《新增工作接入门禁》，不取自现有实现。
    ///
    /// 编排：真实 `.tres` 资源 ＋ 真实生产入口（`PlayCard`／`ActivateAbilityWithChoicesAsync`／
    /// `MoveToArea`／`EnterPhase`）＋ 网关按 `Kind` 精确回答；每个场景的 `[Scenario]` 与
    /// `规则/卡片验收承诺.json` 的 `requiredScenarios` 一一对应。
    /// </summary>
    public class XgNextRoundDsTests : TestRunner
    {
        private static CardInstance ToHand(GameInitializer game, string pack, string uid, int player = 1)
        {
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load(pack, uid), player);
            game.ZoneManager.MoveToHand(card, player);
            return card;
        }

        /// <summary>把牌库里的牌重新排到顶（`MoveToDeckTop` 逐张压顶 ⇒ 后写的在最上）。</summary>
        private static void DeckTop(GameInitializer game, int player, params CardInstance[] cards)
        {
            foreach (var c in cards) game.ZoneManager.MoveToDeckTop(c, player);
        }

        private static void Pump(GameInitializer game)
        {
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");
        }

        private static Script.Net.ChoiceRequest LastOf(PendingGateway gw, Script.Net.ChoiceRequest.Kind kind)
            => gw.Requests.LastOrDefault(r => r != null && r.RequestKind == kind);

        private static List<string> OptionsOf(Script.Net.ChoiceRequest req)
            => req?.OptionUids == null ? new List<string>() : req.OptionUids.ToList();

        /// <summary>经真实打出入口把卡结附到**本方秘社**上（`TargetRules{Council, Friendly}`）。</summary>
        private static CardInstance AttachToOwnCouncil(GameInitializer game, string pack, string uid)
        {
            var card = ToHand(game, pack, uid, 1);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsNotNull(council, "前置：本方秘社已就位");
            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetCardUid: council.UID, freePlay: true),
                $"{uid} 应能结附于本方秘社");
            JzWmFixture.Settle(game);
            Assert.AreEqual(council, card.AttachedTo, $"{uid} 必须结附在本方秘社上");
            return card;
        }

        /// <summary>把一张探针牌压到某方牌库顶（用于「先吃一张」的对抗步骤①与抓牌预算）。</summary>
        private static void DealDeck(GameInitializer game, int player, int count, string prefix)
        {
            for (int i = 0; i < count; i++)
                DeckTop(game, player, game.CardManager.CreateCardInstance(JzWmFixture.Probe($"{prefix}_{player}_{i}"), player));
        }

        /// <summary>洗牌计数：`DeckManager.Initialize` 只写字段、不清牌 ⇒ 可就地替换随机源统计真实洗牌次数。</summary>
        private sealed class CountingRandomSource : Script.Game.IRandomSource
        {
            private readonly Script.Game.IRandomSource _inner;
            public int Shuffles;

            public CountingRandomSource(Script.Game.IRandomSource inner) => _inner = inner;

            public int Next(int maxExclusive) => _inner.Next(maxExclusive);
            public int Next(int minInclusive, int maxExclusive) => _inner.Next(minInclusive, maxExclusive);

            public void Shuffle<T>(IList<T> list)
            {
                Shuffles++;
                _inner.Shuffle(list);
            }
        }

        // ============================================================
        // D1 · XG009 第四千三百二十次尝试
        // ============================================================

        /// <summary>
        /// 卡文两段：
        ///  ①「隐秘：在本次隐秘对抗后，自你的牌库中寻找一张名为余弦切的牌，将你的牌库洗牌，
        ///    然后将其展示并将其置于你的牌库顶。」
        ///  ②「快速行动：消灭目标法师或非人类角色。」
        ///
        /// 本条验①的完整链与②的**独立性**：
        ///  · 真实隐秘对抗（WM093 的真实发动入口）中由本方展示本卡 ⇒ 对抗结束才收集「隐秘：」段；
        ///  · 检索窗只列真正名为「余弦切」的那张（同牌库的无关角色不入候选）；
        ///  · 洗牌**恰好一次**、展示登记到快照、落点是牌库顶（`PeekDeckOf` 第一张）；
        ///  · 另起一局用②的快速行动打死目标：**不弹检索窗、不洗牌**——两段互不依赖。
        /// </summary>
        [Scenario("SCN-XG009-SECRET-SEARCH-AND-QUICK-ACTION")]
        public void TestXG009_隐秘段检索余弦切洗牌展示置顶且快速行动独立()
        {
            // ---- ① 隐秘段 ----
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var rng = new CountingRandomSource(game.RandomSource);
                game.DeckManager.Initialize(game.CardManager, rng);

                var spell = ToHand(game, "XG", "XG009_disiqiansanbaiershicichangshi", 1);
                var cosine = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG007_yuxianqie"), 1);
                var decoy = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg009_decoy", "人类"), 1);
                // ⚠ 隐秘对抗的步骤①会**把双方牌库顶各一张置入手牌**（不是抓牌）。
                // 余弦切若压在顶，对抗一开始就被搬进手牌 ⇒ 检索必然零命中，本场景会假红。
                // 所以顶部放一张无关牌给步骤①吃掉，余弦切留在牌库里当真正的检索目标。
                var pulledByDuel = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg009_pulled"), 1);
                DeckTop(game, 1, decoy, cosine, pulledByDuel);
                var ownShown = spell;
                var enemyShown = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg009_enemy_shown"), 2);
                game.ZoneManager.MoveToHand(enemyShown, 2);

                // 真实对抗入口：WM093 的发动能力（与卡文触发走同一套 `SecretDuel` 流程）
                var duelSource = BtFixture.Hand(game, "WM093_weimuzhihou");
                game.ZoneManager.AttachAndRegister(duelSource, CouncilMarks.GetCouncil(game.ZoneManager, 1));
                game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
                game.TurnManager.PriorityPlayerId = 1;
                var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, duelSource.UID,
                    "WM093_1_DuelBothSides", null, -1);
                Assert.IsTrue(activation.IsCompleted && activation.Result, "真实隐秘对抗应发动并入栈");

                Pump(game);
                var seat1 = gateway.PendingRequestAt(0);
                Assert.IsNotNull(seat1, "对抗必须让双方各秘密展示一张手牌");
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, seat1.RequestKind);
                gateway.AnswerAt(0, ownShown.UID);
                gateway.AnswerAt(0, enemyShown.UID);
                var reward = gateway.PendingRequestAt(0);
                Assert.IsNotNull(reward, "对抗结束应有奖励/结算窗口");
                gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);

                Pump(game);
                var search = LastOf(gateway, Script.Net.ChoiceRequest.Kind.SelectDeckCard);
                Assert.IsNotNull(search, "★本卡作为展示牌参与对抗结束 ⇒ 必须弹检索窗");
                Assert.AreEqual(1, search.PlayerId, "检索者＝本卡控制者");
                var options = OptionsOf(search);
                Assert.IsTrue(options.Contains(cosine.UID), "★候选必须包含真正名为「余弦切」的牌");
                Assert.IsFalse(options.Contains(decoy.UID), "★候选不得包含牌库里无关的角色牌");

                gateway.AnswerAt(0, cosine.UID);
                Pump(game);
                Assert.AreEqual(0, gateway.PendingCount, "检索完成后不应再挂请求");
                Assert.AreEqual(1, rng.Shuffles, "★卡文「将你的牌库洗牌」⇒ 取牌后恰好洗一次");
                Assert.AreEqual(CardZone.Deck, cosine.CurrentZone, "检索到的牌回到牌库");
                Assert.AreEqual(cosine, game.TurnManager.PeekDeckOf(1, 1).Single(),
                    "★「将其置于你的牌库顶」⇒ 必须是牌库第一张（不是随机归位）");
                var snap = game.TurnManager.ToSnapshot();
                Assert.IsTrue(snap.RevealLog.Any(r => r.Card?.Uid == cosine.UID),
                    "★「将其展示」必须登记公开揭示（另一席也看得到）");
            }

            // ---- ② 快速行动独立：不弹检索窗、不洗牌 ----
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var rng = new CountingRandomSource(game.RandomSource);
                game.DeckManager.Initialize(game.CardManager, rng);
                var mage = JzWmFixture.Field(game, JzWmFixture.Probe("xg009_mage", "法师"), 2);
                var spell = ToHand(game, "XG", "XG009_disiqiansanbaiershicichangshi", 1);
                foreach (var requirement in spell.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int count = 0; count < requirement.Amount; count++)
                        JzWmFixture.Asset(game, 1, requirement.Color);
                foreach (var requirement in spell.PlayerTemplate.DomainLoyaltyRequirements)
                    for (int count = 0; count < requirement.Amount; count++)
                        JzWmFixture.Asset(game, 1, CardColor.Gray, requirement.Domain);
                game.PlayerManager.GrantTemporaryMana(1, 10);

                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: mage.UID),
                    "快速行动应能作为响应打出");
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Graveyard, mage.CurrentZone, "②：目标法师被消灭");
                Assert.IsNull(LastOf(gateway, Script.Net.ChoiceRequest.Kind.SelectDeckCard),
                    "★②不得借用①的检索动作（两段独立）");
                Assert.AreEqual(0, rng.Shuffles, "★②不含洗牌");
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务牌结算完成入墓");
            }
        }

        // ============================================================
        // D1 · XG010 领地巡查使
        // ============================================================

        /// <summary>
        /// 卡文两条激活能力：
        ///  ·「行动1，横置：自你的牌库中寻找一张名为鲜血的附属牌，将其结附在目标吸血鬼角色上，然后洗牌。」（费用 1）
        ///  ·「行动5，横置：自你的牌库中寻找一张名为初拥的附属牌，将其结附在目标人类角色上，然后洗牌。」（费用 5）
        ///
        /// 断言面：宿主候选按子类别分开（吸血鬼能力指人类 ⇒ 拒绝且不扣费不横置）、
        /// 实付（1 与 5）、按名命中（鲜血窗不含初拥，反之亦然）、附属真的结附在所选宿主上、取牌后各洗一次。
        /// </summary>
        [Scenario("SCN-XG010-TWO-ACTIVATIONS-HOSTS-AND-NAMES")]
        public void TestXG010_两条能力各验宿主候选实付按名命中与附属落位()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var rng = new CountingRandomSource(game.RandomSource);
            game.DeckManager.Initialize(game.CardManager, rng);
            BtFixture.Action(game);

            var vampire = JzWmFixture.Field(game, JzWmFixture.Probe("xg010_vampire", "吸血鬼"));
            var human = JzWmFixture.Field(game, JzWmFixture.Probe("xg010_human", "人类"));
            var source = ToHand(game, "XG", "XG010_lingdixunchashi", 1);
            game.ZoneManager.MoveToArea(source, JzWmFixture.Area(game), 1);

            var blood = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ040_xianxue"), 1);
            var embrace = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC036_chuyong"), 1);
            var otherAttachment = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ013_zhaoxianleiting"), 1);
            DeckTop(game, 1, otherAttachment, embrace, blood);

            game.PlayerManager.GrantTemporaryMana(1, 12);

            // ① 宿主候选：第一条能力指向人类 ⇒ 拒绝，且不扣费、不横置
            //    注意：这里**不能** `.GetAwaiter().GetResult()` 等它跑完——真正的发动会开到检索窗，
            //    抢在用例作答之前就永久阻塞（本轮首跑就是这么卡住的）。
            int mana0 = game.PlayerManager.GetAvailableMana(1);
            var rejected = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                "XG010_1_SearchBlood", human.UID, -1);
            Pump(game);
            Assert.IsFalse(rejected.IsCompleted && rejected.Result, "★「目标吸血鬼角色」⇒ 人类宿主必须被拒");
            Assert.AreEqual(mana0, game.PlayerManager.GetAvailableMana(1), "被拒不得扣费");
            Assert.IsFalse(source.IsTapped, "被拒不得横置");
            Assert.AreEqual(0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard), "被拒不得开检索窗");

            // ② 费用 1 的能力：结附到吸血鬼，按名只命中「鲜血」
            _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                "XG010_1_SearchBlood", vampire.UID, -1);
            Pump(game);
            Assert.IsTrue(game.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == "XG010_1_SearchBlood")
                    || gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard) > 0,
                "行动（费用 1）应经生产入口入栈并走到检索");
            var bloodWindow = gateway.PendingRequestAt(0);
            Assert.IsNotNull(bloodWindow, "「自你的牌库中寻找」必须开检索窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectDeckCard, bloodWindow.RequestKind);
            Assert.IsTrue(OptionsOf(bloodWindow).Contains(blood.UID), "★候选必须含名为「鲜血」的附属");
            Assert.IsFalse(OptionsOf(bloodWindow).Contains(embrace.UID), "★不得混入「初拥」");
            Assert.IsFalse(OptionsOf(bloodWindow).Contains(otherAttachment.UID), "★不得混入其它附属");
            gateway.AnswerAt(0, blood.UID);
            Pump(game);
            Assert.AreEqual(vampire, blood.AttachedTo, "★「结附在目标吸血鬼角色上」⇒ 宿主＝所选角色");
            Assert.AreEqual(mana0 - 1, game.PlayerManager.GetAvailableMana(1), "第一条能力实付 1");
            Assert.IsTrue(source.IsTapped, "横置是发动条件");
            Assert.AreEqual(1, rng.Shuffles, "取牌后洗一次");

            // ③ 费用 5 的能力：人类宿主，按名只命中「初拥」
            source.SetTapped(false);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                "XG010_2_SearchEmbrace", human.UID, -1);
            Pump(game);
            Assert.AreEqual(manaBefore - 5, game.PlayerManager.GetAvailableMana(1), "★实付 5 点费用");
            var embraceWindow = gateway.PendingRequestAt(0);
            Assert.IsNotNull(embraceWindow, "第二条能力必须开检索窗");
            Assert.IsTrue(OptionsOf(embraceWindow).Contains(embrace.UID), "★候选必须含名为「初拥」的附属");
            Assert.IsFalse(OptionsOf(embraceWindow).Contains(blood.UID), "★不得混入「鲜血」");
            gateway.AnswerAt(0, embrace.UID);
            Pump(game);
            Assert.AreEqual(human, embrace.AttachedTo, "★「结附在目标人类角色上」⇒ 宿主＝所选角色");
            Assert.AreEqual(2, rng.Shuffles, "两条能力各洗一次");
            Assert.AreEqual(0, gateway.PendingCount);
        }

        // ============================================================
        // D1 · XG012 兽形变化
        // ============================================================

        /// <summary>
        /// 卡文：「结附于目标吸血鬼角色 持续：受此结附的角色获得［白刀］［黑刀］和【隐秘】机动，
        /// 且额外具有蝙蝠类别。 行动2：将兽形变化结附到另一个吸血鬼角色上。」
        ///
        /// 断言面：宿主获得两种刀图标与蝙蝠子类别；【隐秘】机动**只在**本方秘社有隐秘时成立（正反两态）；
        /// 重新结附到另一个吸血鬼后，旧宿主的整组授予全部撤销、新宿主全部获得，且费用 2 照付。
        /// </summary>
        [Scenario("SCN-XG012-HOST-GRANTS-AND-REATTACH")]
        public void TestXG012_结附授予隐秘机动与重新结附撤销旧宿主()
        {
            var game = BtFixture.Game();
            TestGateway.Install(game);
            BtFixture.Action(game);
            var oldHost = JzWmFixture.Field(game, JzWmFixture.Probe("xg012_old", "吸血鬼"));
            var newHost = JzWmFixture.Field(game, JzWmFixture.Probe("xg012_new", "吸血鬼"));
            var attachment = ToHand(game, "XG", "XG012_shouxingbianhua", 1);

            Assert.IsTrue(game.TurnManager.PlayCard(1, attachment.UID, targetCardUid: oldHost.UID, freePlay: true),
                "结附于目标吸血鬼角色");
            JzWmFixture.Settle(game);
            Assert.AreEqual(oldHost, attachment.AttachedTo, "宿主关系已建立");
            Assert.IsTrue(oldHost.HasIcon("白刀"), "宿主获得［白刀］");
            Assert.IsTrue(oldHost.HasIcon("黑刀"), "宿主获得［黑刀］");
            Assert.IsTrue(oldHost.HasSubCategory("蝙蝠"), "宿主额外具有蝙蝠类别");
            Assert.IsFalse(oldHost.HasActiveKeyword("机动"), "★没有隐秘 ⇒ 【隐秘】机动不成立");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(oldHost.HasActiveKeyword("机动"), "★本方秘社有隐秘 ⇒ 宿主动态获得机动");

            // 行动2：重新结附到另一个吸血鬼
            game.PlayerManager.GrantTemporaryMana(1, 6);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, attachment.UID,
                "XG012_3_Reattach", newHost.UID, -1);
            Pump(game);
            Assert.IsTrue(game.StackManager.Entries.Count == 0,
                "「行动2：将兽形变化结附到另一个吸血鬼角色上」应入栈并结算完成");
            Assert.AreEqual(manaBefore - 2, game.PlayerManager.GetAvailableMana(1), "★实付 2 点");
            Assert.AreEqual(newHost, attachment.AttachedTo, "★结附关系转到新宿主");

            Assert.IsTrue(newHost.HasIcon("白刀") && newHost.HasIcon("黑刀"), "新宿主获得两种刀图标");
            Assert.IsTrue(newHost.HasSubCategory("蝙蝠"), "新宿主获得蝙蝠类别");
            Assert.IsTrue(newHost.HasActiveKeyword("机动"), "新宿主同样按隐秘获得机动");
            Assert.IsFalse(oldHost.HasIcon("白刀"), "★旧宿主的［白刀］必须撤销");
            Assert.IsFalse(oldHost.HasIcon("黑刀"), "★旧宿主的［黑刀］必须撤销");
            Assert.IsFalse(oldHost.HasSubCategory("蝙蝠"), "★旧宿主的蝙蝠类别必须撤销");
            Assert.IsFalse(oldHost.HasActiveKeyword("机动"), "★旧宿主的机动必须撤销");
        }

        // ============================================================
        // D2 · XG014 朽灭者
        // ============================================================

        /// <summary>
        /// 卡文：「混乱 【隐秘】灵体 时间标志1 额外费用：每有一个已毁灭的地区，正面打出朽灭者的
        /// 所需费用减少2。 触发：当你打出一张灾难牌时，在目标已毁灭地区上放置一个势力标志。」
        ///
        /// 断言面：
        ///  · **实付**：0／1／2 个已毁灭地区 ⇒ 4／2／0 费（读真实扣费，不看报价字段）；
        ///  · 「混乱」让落点由随机决定，但仍在争夺区；
        ///  · 「【隐秘】灵体」只在**本方秘社有隐秘**时生效（正反两局）；
        ///  · 「时间标志1」真的落在本卡上；
        ///  · 「灾难牌」触发只在真打出**灾难子类别**的牌时收集，且只把**已毁灭地区**列为候选。
        /// </summary>
        [Scenario("SCN-XG014-DISCOUNT-CONFUSION-SPIRIT-AND-DISASTER")]
        public void TestXG014_减费混乱隐秘灵体时间标志与灾难触发()
        {
            // ---- ① 正面打出的实付：已毁灭地区数 × 2 减费 ----
            foreach (var (destroyed, expected) in new[] { (0, 4), (1, 2), (2, 0) })
            {
                var game = BtFixture.Game();
                TestGateway.Install(game);
                BtFixture.Action(game);
                for (int i = 0; i < destroyed; i++) game.AreaManager.AddDestroyMark(JzWmFixture.Area(game, i));
                var card = ToHand(game, "XG", "XG014_xiumiezhe", 1);
                int manaBefore = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, JzWmFixture.Area(game, 1)),
                    $"已毁灭地区 {destroyed} 个时应能正面打出");
                JzWmFixture.Settle(game);
                Assert.AreEqual(manaBefore - expected, game.PlayerManager.GetAvailableMana(1),
                    $"★{destroyed} 个已毁灭地区 ⇒ 实付 {expected} 费（印刷 4，每个减 2）");
                Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "混乱仍在争夺区落地");
                Assert.IsTrue(card.HasActiveKeyword("混乱"), "「混乱」是固有词条");
                Assert.IsTrue(card.Counters.TryGetValue("时间标志", out int tm) && tm == 1,
                    "★「时间标志1」必须真落在本卡上");
            }

            // ---- ② 【隐秘】灵体：正反两局 ----
            foreach (bool secret in new[] { false, true })
            {
                var game = BtFixture.Game();
                if (secret) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
                var card = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG014_xiumiezhe"), 1);
                Assert.AreEqual(secret, card.HasActiveKeyword("灵体"),
                    secret ? "★本方有隐秘 ⇒ 获得灵体" : "★本方无隐秘 ⇒ 不得有灵体");
            }

            // ---- ③ 灾难牌触发：只认灾难子类别、只列已毁灭地区 ----
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);
                var xg014 = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG014_xiumiezhe"), 1);
                JzWmFixture.Settle(game);
                string destroyedArea = JzWmFixture.Area(game, 1);
                game.AreaManager.AddDestroyMark(destroyedArea);   // 只毁灭一个：另一个用来验「未毁灭不入候选」

                // 反例：先打一张**非灾难**的牌（角色）⇒ 不得收集
                var plain = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC076_wudaosengren"), 1);
                game.ZoneManager.MoveToHand(plain, 1);
                game.PlayerManager.GrantTemporaryMana(1, 12);
                BtFixture.Action(game);   // 结清前面的结算会改动优先权，打出前重新拿回行动权
                Assert.IsTrue(game.TurnManager.PlayCard(1, plain.UID, JzWmFixture.Area(game, 0), freePlay: true),
                    "非灾难的牌应能正常打出");
                JzWmFixture.Settle(game);
                Assert.IsNull(gateway.PendingRequestAt(0), "★非灾难牌不触发本卡（不得白送势力标志）");
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(destroyedArea, 1), "反例：已毁灭地区没有新标志");

                // 正例：真打出灾难牌 BQ108 山火（子类别：灾难）
                var disaster = ToHand(game, "BQ", "BQ108_shanhuo", 1);
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, disaster.UID, freePlay: true), "灾难牌应能打出");
                Pump(game);
                var pick = gateway.PendingRequestAt(0);
                Assert.IsNotNull(pick, "★打出灾难牌必须让本卡开「已毁灭地区」选择窗");
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, pick.RequestKind);
                var options = OptionsOf(pick);
                Assert.IsTrue(options.Contains(destroyedArea), "候选含已毁灭地区");
                Assert.IsFalse(options.Contains(JzWmFixture.Area(game, 0)), "★未毁灭地区不得入候选");
                gateway.AnswerAt(0, destroyedArea);
                Pump(game);
                Assert.AreEqual(1, game.AreaManager.GetPowerMark(destroyedArea, 1),
                    "★「在目标已毁灭地区上放置一个势力标志」必须真的落到该地区");
            }
        }

        // ============================================================
        // D2 · XG017 专家研讨会
        // ============================================================

        /// <summary>
        /// 卡文：「公开 【暴露】声望 持续：所有其他本方声望角色获得+1防御力。
        /// 触发：每当一个本方声望角色进场时，目标本方计划推进1。」
        ///
        /// 断言面：公开是固有词条；【暴露】制下才有声望；光环**排除自身**且只作用于本方声望角色
        /// （敌方声望角色不受影响）；本方声望角色真实进场 ⇒ 弹「本方计划」选择并推进 1；
        /// 非声望角色进场不触发。
        /// </summary>
        [Scenario("SCN-XG017-PUBLIC-RENOWN-AURA-AND-PLAN-ADVANCE")]
        public void TestXG017_公开暴露声望排除自身光环与进场推进()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);

            var seminar = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG017_zhuanjiayantaohui"), 1);
            JzWmFixture.Settle(game);
            Assert.IsTrue(seminar.HasActiveKeyword("公开"), "「公开」是固有词条");
            Assert.IsFalse(seminar.HasActiveKeyword("声望"), "★没有【暴露】⇒ 声望不成立");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsTrue(seminar.HasActiveKeyword("声望"), "★本方有【暴露】⇒ 声望成立");

            int seminarBase = seminar.CurrentDefense;
            int selfWithAura = seminar.CurrentDefense;

            // 光环：同地区本方声望角色 +1，敌方声望角色不受影响
            var ally = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC076_wudaosengren"), 1);
            var enemy = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC076_wudaosengren"), 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(ally.PlayerTemplate.Defense + 1, ally.CurrentDefense,
                "★本方其他声望角色获得 +1 防御力");
            Assert.AreEqual(enemy.PlayerTemplate.Defense, enemy.CurrentDefense,
                "★敌方声望角色不受本方光环影响");
            Assert.AreEqual(selfWithAura, seminar.CurrentDefense,
                "★「所有**其他**本方声望角色」⇒ 光环不含自身");

            // 触发：本方声望角色进场 ⇒ 目标本方计划推进 1
            var plan = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM010_jihuasaergongzhidi"), 1);
            game.ZoneManager.AttachAndRegister(plan, CouncilMarks.GetCouncil(game.ZoneManager, 1));
            Assert.IsTrue(plan.PlayerTemplate.CanAdvance, "前置：所选计划「可推进」");
            int before = plan.Counters.TryGetValue("推进标志", out int n) ? n : 0;
            var newcomer = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC076_wudaosengren"), 1, 1);
            JzWmFixture.Settle(game);
            var pick = gateway.PendingRequestAt(0);
            Assert.IsNotNull(pick, "★本方声望角色进场必须弹「本方计划」选择");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, pick.RequestKind);
            var options = OptionsOf(pick);
            Assert.IsTrue(options.Contains(plan.UID), "候选含本方计划");
            Assert.IsFalse(options.Contains(plan.UID) && options.Count == 0);
            gateway.AnswerAt(0, plan.UID);
            Pump(game);
            int after = plan.Counters.TryGetValue("推进标志", out int m) ? m : 0;
            Assert.AreEqual(before + 1, after, "★「目标本方计划推进1」必须真的写入推进标志");

            // 反例：非声望角色进场不触发
            while (gateway.PendingCount > 0) gateway.AnswerOldest();
            var plain = JzWmFixture.Field(game, JzWmFixture.Probe("xg017_plain"), 1, 1);
            JzWmFixture.Settle(game);
            Assert.IsNull(gateway.PendingRequestAt(0), "★非声望角色进场不触发");
            Assert.AreEqual(after, plan.Counters.TryGetValue("推进标志", out int k) ? k : 0, "反例不推进");
        }

        [Scenario("SCN-XG017-EXPOSED-RENOWN-POWER-CONTEST")]
        public void TestXG017_只有本方秘社暴露才产生一次声望触发()
        {
            foreach (int exposedPlayer in new[] { 0, 2, 1 })
            {
                var game = JzWmFixture.Game();
                var area = PlainAreaFor(game);
                var combatType = CombatManager.CombatType.Power;
                int areaNo = game.AreaManager.GetOrderedAreaUids().IndexOf(area) + 1;
                for (int player = 1; player <= 2; player++)
                    CouncilMarks.Remove(game.ZoneManager, game.CardManager, player, CouncilMarks.Exposed);
                if (exposedPlayer != 0)
                    CouncilMarks.Add(game.ZoneManager, game.CardManager, exposedPlayer, CouncilMarks.Exposed);

                bool ownExposed = exposedPlayer == 1;
                if (!ownExposed)
                {
                    // 即使另一名友方声望角色已取得多数，研讨会自身也须满足暴露前提。
                    var ally = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC076_wudaosengren"), 1);
                    game.ZoneManager.MoveToArea(ally, area, 1);
                }
                var seminar = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG017_zhuanjiayantaohui"), 1);
                game.ZoneManager.MoveToArea(seminar, area, 1);
                JzWmFixture.Settle(game);

                int before = game.AreaManager.GetPowerMark(area, 1);
                int opponentBefore = game.AreaManager.GetPowerMark(area, 2);
                game.CombatManager.ResolveAreaCombat(combatType, area, areaNo,
                    () => game.TurnManager.EmitPowerCombatEndedIfPower(combatType, area));
                int afterCombat = game.AreaManager.GetPowerMark(area, 1);
                Assert.IsTrue(afterCombat > before, "本方赢得势力对抗并先放置胜方标志");

                var renownEntries = game.StackManager.Entries.Where(entry =>
                    entry.EffectDataEffect?.Condition?.Predicate == "RenownMajorityInSameArea").ToList();
                Assert.AreEqual(ownExposed ? 1 : 0, renownEntries.Count(entry => entry.SourceCardUid == seminar.UID),
                    $"【暴露】的秘社玩家为 {exposedPlayer}（0 为无），仅本方暴露时由研讨会触发一次");
                Assert.AreEqual(1, renownEntries.Count, "只有一名符合条件的声望角色，应产生一条触发");

                JzWmFixture.Settle(game);
                Assert.AreEqual(afterCombat + 1, game.AreaManager.GetPowerMark(area, 1), "声望结算后本地区额外放置一个本方标志");
                Assert.AreEqual(opponentBefore, game.AreaManager.GetPowerMark(area, 2), "对手没有获得额外势力标志");
            }
        }

        // ============================================================
        // D2 · XG022 晨曦之女
        // ============================================================

        /// <summary>
        /// 卡文：「迟缓 声望 【隐秘】传闻 持续：若本方秘社上有【隐秘】，马图塔·帕度柯妮失去迟缓。
        /// 快速行动，横置：自你的牌库中寻找一张名为光能盾的牌，展示后置于你的手中，然后洗牌。」
        ///
        /// 断言面：无隐秘 ⇒ 进场横置且迟缓有效（反例）；有隐秘 ⇒ 失去迟缓；
        /// 声望是固有词条；【隐秘】传闻只在有隐秘时把本卡（从手牌入墓）封印到目标角色；
        /// 快速行动实付横置 ⇒ 具名检索、展示登记、入手、洗一次。
        /// </summary>
        [Scenario("SCN-XG022-SLOW-SECRET-FAMOUS-AND-NAMED-SEARCH")]
        public void TestXG022_迟缓声望传闻与实付横置具名检索()
        {
            // ① 无隐秘：迟缓生效（横置入场）
            {
                var game = BtFixture.Game();
                var card = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG022_matutapadukeni"), 1);
                Assert.IsTrue(card.HasActiveKeyword("迟缓"), "无隐秘 ⇒ 迟缓仍在");
                Assert.IsTrue(card.IsTapped, "迟缓使进场横置");
                Assert.IsTrue(card.HasActiveKeyword("声望"), "声望是固有词条");

                // 独有身份：同控制者场上同身份只留一张（规则 2.6；headless 按"牺牲最新进场"兜底）
                JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG022_matutapadukeni"), 1);
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                        .Count(c => c.PlayerTemplate?.UID == "XG022_matutapadukeni"),
                    "★独有身份 ⇒ 同一控制者场上只留一张（另一张按独有规则牺牲）");
            }

            // ② 有隐秘：失去迟缓，且【隐秘】传闻成立
            var game2 = BtFixture.Game();
            var gateway2 = TestGateway.InstallAny(game2, new PendingGateway());
            BtFixture.Action(game2);
            CouncilMarks.Add(game2.ZoneManager, game2.CardManager, 1, CouncilMarks.Secret, 1);
            var maiden = JzWmFixture.Field(game2, JzWmFixture.Load("XG", "XG022_matutapadukeni"), 1);
            Assert.IsFalse(maiden.HasActiveKeyword("迟缓"), "★本方有隐秘 ⇒ 失去迟缓");
            Assert.IsFalse(maiden.IsTapped, "失去迟缓 ⇒ 不横置入场");

            // ③ 传闻（【隐秘】限定）：效果弃牌 ⇒ 封印到目标角色
            var victim = JzWmFixture.Field(game2, JzWmFixture.Probe("xg022_victim"), 2);
            var discarded = ToHand(game2, "XG", "XG022_matutapadukeni", 1);
            game2.TurnManager.DiscardCards(1, new List<CardInstance> { discarded }, byEffect: true);
            Pump(game2);
            var sealPick = gateway2.PendingRequestAt(0);
            Assert.IsNotNull(sealPick, "★有隐秘时，本卡从手牌入墓必须触发【隐秘】传闻");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, sealPick.RequestKind);
            gateway2.AnswerAt(0, victim.UID);
            Pump(game2);
            Assert.AreEqual(CardZone.SealedZone, discarded.CurrentZone, "★传闻把本卡封印在目标角色上");
            Assert.AreEqual(victim, discarded.SealedBy, "封印宿主＝所选角色");

            var ruleDiscarded = ToHand(game2, "XG", "XG022_matutapadukeni", 1);
            game2.TurnManager.DiscardCards(1, new List<CardInstance> { ruleDiscarded });
            Pump(game2);
            Assert.IsNull(gateway2.PendingRequestAt(0), "有隐秘也不能因规则弃牌而发动传闻");
            Assert.AreEqual(CardZone.Graveyard, ruleDiscarded.CurrentZone);

            // ④ 无隐秘反例：效果弃牌也不触发传闻
            {
                var game = BtFixture.Game();
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                var plainMaiden = ToHand(game, "XG", "XG022_matutapadukeni", 1);
                game.TurnManager.DiscardCards(1, new List<CardInstance> { plainMaiden }, byEffect: true);
                Pump(game);
                Assert.IsNull(gw.PendingRequestAt(0), "★无隐秘 ⇒ 【隐秘】传闻不成立，不得弹封印窗");
                Assert.AreEqual(CardZone.Graveyard, plainMaiden.CurrentZone, "本卡照常进墓地");
            }

            // ⑤ 快速行动：实付横置 + 具名检索 + 展示 + 洗一次
            {
                var game = BtFixture.Game();
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                var rng = new CountingRandomSource(game.RandomSource);
                game.DeckManager.Initialize(game.CardManager, rng);
                BtFixture.Action(game);
                var shield = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC078_guangnengdun"), 1);
                var decoy = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg022_decoy_spell"), 1);
                DeckTop(game, 1, decoy, shield);
                var source = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG022_matutapadukeni"), 1);
                source.SetTapped(false);
                Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                    "XG022_5_TapFindShield", null, -1) != null);
                Pump(game);
                Assert.IsTrue(source.IsTapped, "★「横置」是发动代价，必须真的横置");
                var search = gw.PendingRequestAt(0);
                Assert.IsNotNull(search, "「自你的牌库中寻找」必须开检索窗");
                Assert.IsTrue(OptionsOf(search).Contains(shield.UID), "★候选含名为「光能盾」的牌");
                Assert.IsFalse(OptionsOf(search).Contains(decoy.UID), "★候选不含其它牌");
                gw.AnswerAt(0, shield.UID);
                Pump(game);
                Assert.AreEqual(CardZone.Hand, shield.CurrentZone, "★「展示后置于你的手中」");
                Assert.IsTrue(game.TurnManager.ToSnapshot().RevealLog.Any(r => r.Card?.Uid == shield.UID),
                    "★展示必须登记到快照（公开信息）");
                Assert.AreEqual(1, rng.Shuffles, "★「然后洗牌」恰好一次");
            }
        }

        // ============================================================
        // D3 · XG026 看场打手
        // ============================================================

        /// <summary>
        /// 卡文三段：「【隐秘】护卫1」「持续：若位于有本方势力标志的地区，看场打手获得［白星］。」
        /// 「快速行动1，牺牲看场打手，目标本方附属获得屏障直到回合结束。」
        ///
        /// 断言面：
        ///  · 护卫只在**本方秘社有隐秘**时成立（正反两态，读 `HasGuard` 与「护卫」属性值）；
        ///  · ［白星］只认**本方**势力标志（无标志 / 只有敌方标志都不给）；
        ///  · 快速行动：实付 1、牺牲在入堆叠前付清（本卡进墓地），**目标本方附属**获得屏障；
        ///    敌方附属不满足 `Friendly` ⇒ 整次激活被拒且**不牺牲、不扣费**（不存在"先付代价后判非法"）。
        /// </summary>
        [Scenario("SCN-XG026-GUARD-WHITE-STAR-AND-SACRIFICE-BARRIER")]
        public void TestXG026_隐秘护卫白星与牺牲自身授予附属屏障()
        {
            // ---- ① 【隐秘】护卫1：正反两态 ----
            {
                var game = BtFixture.Game();
                var thug = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG026_kanchangdashou"), 1);
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, thug.GetAttribute("护卫"), "★没有【隐秘】⇒ 护卫1 不成立");
                Assert.IsFalse(thug.HasGuard, "护卫不是屏障（`HasGuard` 是屏障字段，不受「护卫」影响）");
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
                Assert.AreEqual(1, thug.GetAttribute("护卫"),
                    "★本方秘社有隐秘 ⇒ 获得护卫1（属性通道；不是「有关键字却恒为 0」）");
            }

            // ---- ② ［白星］只认本方势力标志 ----
            {
                var game = BtFixture.Game();
                string area0 = JzWmFixture.Area(game, 0);
                string area1 = JzWmFixture.Area(game, 1);
                var noMark = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG026_kanchangdashou"), 1, 0);
                JzWmFixture.Settle(game);
                Assert.IsFalse(noMark.HasIcon("白星"), "★地区上没有本方势力标志 ⇒ 不得有［白星］");

                game.AreaManager.AddPowerMark(area0, 1, 1);
                var withOwn = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG026_kanchangdashou"), 1, 0);
                JzWmFixture.Settle(game);
                Assert.IsTrue(withOwn.HasIcon("白星"), "★「若位于有本方势力标志的地区」⇒ 获得［白星］");

                game.AreaManager.AddPowerMark(area1, 2, 1);   // 另一个地区只有**敌方**标志
                var withEnemy = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG026_kanchangdashou"), 1, 1);
                JzWmFixture.Settle(game);
                Assert.IsFalse(withEnemy.HasIcon("白星"), "★只有敌方势力标志 ⇒ 不算「本方势力标志」");
            }

            // ---- ③ 快速行动：牺牲自身 ⇒ 目标本方附属获得屏障；敌方附属被拒且零副作用 ----
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);

                var thug = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG026_kanchangdashou"), 1);
                var ownHost = JzWmFixture.Field(game, JzWmFixture.Probe("xg026_own_host", "吸血鬼"), 1);
                var ownAtt = ToHand(game, "JC", "JC089_duxuezuzhou", 1);   // 「结附于目标角色」的诅咒（非装备）
                Assert.IsTrue(game.TurnManager.PlayCard(1, ownAtt.UID, targetCardUid: ownHost.UID, freePlay: true),
                    "前置：本方附属结附到本方角色");
                JzWmFixture.Settle(game);
                Assert.AreEqual(ownHost, ownAtt.AttachedTo, "前置：结附关系已建立");
                Assert.IsFalse(ownAtt.HasGuard, "前置：该附属本来没有屏障");

                var enemyHost = JzWmFixture.Field(game, JzWmFixture.Probe("xg026_enemy_host", "吸血鬼"), 2);
                var enemyAtt = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC089_duxuezuzhou"), 2);
                game.ZoneManager.AttachAndRegister(enemyAtt, enemyHost);

                game.PlayerManager.GrantTemporaryMana(1, 6);
                BtFixture.Action(game);

                // 反例：敌方附属不满足「本方」
                int manaBeforeReject = game.PlayerManager.GetAvailableMana(1);
                var rejected = game.TurnManager.ActivateAbilityWithChoicesAsync(1, thug.UID,
                    "XG026_3_SacrificeForBarrier", enemyAtt.UID, -1);
                Pump(game);
                Assert.IsFalse(rejected.IsCompleted && rejected.Result, "★「目标本方附属」⇒ 敌方附属必须被拒");
                Assert.AreEqual(CardZone.AreaZone, thug.CurrentZone, "★被拒时**不得**先牺牲自己（代价在目标合法性之后）");
                Assert.AreEqual(manaBeforeReject, game.PlayerManager.GetAvailableMana(1), "被拒不得扣费");
                Assert.IsFalse(enemyAtt.HasGuard, "被拒不得给敌方附属屏障");

                // 正例：本方附属
                int manaBefore = game.PlayerManager.GetAvailableMana(1);
                _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, thug.UID,
                    "XG026_3_SacrificeForBarrier", ownAtt.UID, -1);
                Pump(game);
                Assert.AreEqual(CardZone.Graveyard, thug.CurrentZone, "★「牺牲看场打手」在入堆叠前付清");
                Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "★实付 1 点费用");
                Assert.IsTrue(ownAtt.HasGuard, "★「目标本方附属获得屏障直到回合结束」");
                Assert.AreEqual(0, gateway.PendingCount, "全额结算后不应残留请求");
            }
        }

        // ============================================================
        // D3 · XG028 违禁品临时收容所
        // ============================================================

        /// <summary>
        /// 卡文：「结附于目标地区 准备阶段触发：将你的牌库顶牌置于墓地。
        /// 行动2，横置：将你墓地中的目标角色牌置于你的手中。若本方秘社上有【隐秘】，重置违禁品临时收容所。」
        ///
        /// 断言面：
        ///  · 真实准备步骤入口（`DoPrepare` → `OnTurnStarted` → 触发入堆叠）只磨**一张**、磨的是**你**的牌库顶；
        ///  · 取目标窗只列**本方墓地**的**角色**牌（事务牌与敌方墓地都不入候选），实付 2 且横置自身；
        ///  · 【隐秘】成立才重置自身（无隐秘 ⇒ 保持横置）；
        ///  · 目标在入堆叠后丢失 ⇒ 只有"置入手牌"那一段不执行，「重置」这一段**照常**（`ContinueWithoutLostTarget`）。
        /// </summary>
        [Scenario("SCN-XG028-PREP-MILL-GRAVE-PICK-AND-UNTAP")]
        public void TestXG028_准备磨牌墓地角色入手与隐秘重置独立段()
        {
            // ---- ① 准备阶段磨自己的牌库顶（且只磨一张） ----
            {
                var game = BtFixture.Game();
                TestGateway.InstallAny(game, new PendingGateway());
                string area = JzWmFixture.Area(game, 0);
                var vault = ToHand(game, "XG", "XG028_weijinpinlinshishourongsuo", 1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, vault.UID, area, freePlay: true), "结附于目标地区");
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.AttachedZone, vault.CurrentZone, "附属实际落在附属区");
                Assert.AreEqual(area, vault.ZoneDetailId, "★结附关系指向目标地区");

                // `MoveToDeckTop` 逐张压顶 ⇒ 后写的在最上
                var second = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg028_second"), 1);
                var top = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg028_top"), 1);
                DeckTop(game, 1, second, top);

                JzWmFixture.Invoke(game, "DoPrepare");
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Graveyard, top.CurrentZone, "★「将你的牌库顶牌置于墓地」");
                Assert.AreEqual(CardZone.Deck, second.CurrentZone, "★只磨一张（第二张仍在牌库）");
                Assert.AreEqual(0, top.Trauma, "磨牌不是伤害（不留创伤）");
            }

            // ---- ② 墓地角色入手 + 实付横置 + 【隐秘】重置 ----
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
                string area = JzWmFixture.Area(game, 0);
                var vault = ToHand(game, "XG", "XG028_weijinpinlinshishourongsuo", 1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, vault.UID, area, freePlay: true));
                JzWmFixture.Settle(game);

                var hero = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC070_qianxinxiushi"), 1);
                game.ZoneManager.MoveToGraveyard(hero, 1);
                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ108_shanhuo"), 1);
                game.ZoneManager.MoveToGraveyard(spell, 1);
                var enemyHero = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC070_qianxinxiushi"), 2);
                game.ZoneManager.MoveToGraveyard(enemyHero, 2);

                game.PlayerManager.GrantTemporaryMana(1, 8);
                BtFixture.Action(game);
                int manaBefore = game.PlayerManager.GetAvailableMana(1);

                _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, vault.UID,
                    "XG028_2_ReturnCharacterAndUntap", null, -1);
                Pump(game);
                var pick = gateway.PendingRequestAt(0);
                Assert.IsNotNull(pick, "「将你墓地中的目标角色牌置于你的手中」必须开选择窗");
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, pick.RequestKind);
                var options = OptionsOf(pick);
                Assert.IsTrue(options.Contains(hero.UID), "候选含本方墓地的角色牌");
                Assert.IsFalse(options.Contains(spell.UID), "★非角色的墓地表不入候选（卡文「目标**角色**牌」）");
                Assert.IsFalse(options.Contains(enemyHero.UID), "★只列「**你**墓地」（敌方墓地不入候选）");

                gateway.AnswerAt(0, hero.UID);
                Pump(game);
                Assert.AreEqual(CardZone.Hand, hero.CurrentZone, "★「置于你的手中」");
                Assert.AreEqual(manaBefore - 2, game.PlayerManager.GetAvailableMana(1), "★实付 2 点费用");
                Assert.IsFalse(vault.IsTapped, "★本方有【隐秘】⇒ 结算后重置自身");
                Assert.AreEqual(0, gateway.PendingCount);
            }

            // ---- ③ 无隐秘：不重置（保持横置） ----
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);
                string area = JzWmFixture.Area(game, 0);
                var vault = ToHand(game, "XG", "XG028_weijinpinlinshishourongsuo", 1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, vault.UID, area, freePlay: true));
                JzWmFixture.Settle(game);
                var hero = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC070_qianxinxiushi"), 1);
                game.ZoneManager.MoveToGraveyard(hero, 1);
                game.PlayerManager.GrantTemporaryMana(1, 8);
                BtFixture.Action(game);

                _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, vault.UID,
                    "XG028_2_ReturnCharacterAndUntap", hero.UID, -1);
                Pump(game);
                Assert.AreEqual(CardZone.Hand, hero.CurrentZone, "无隐秘同样能取回角色牌");
                Assert.IsTrue(vault.IsTapped, "★没有【隐秘】⇒ 不重置，横置照旧");
                Assert.AreEqual(0, gateway.PendingCount);
            }

            // ---- ④ 目标丢失：只跳过"置入手牌"，"重置"独立执行 ----
            {
                var game = BtFixture.Game();
                TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
                string area = JzWmFixture.Area(game, 0);
                var vault = ToHand(game, "XG", "XG028_weijinpinlinshishourongsuo", 1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, vault.UID, area, freePlay: true));
                JzWmFixture.Settle(game);
                var hero = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC070_qianxinxiushi"), 1);
                game.ZoneManager.MoveToGraveyard(hero, 1);
                game.PlayerManager.GrantTemporaryMana(1, 8);
                BtFixture.Action(game);

                _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, vault.UID,
                    "XG028_2_ReturnCharacterAndUntap", hero.UID, -1);
                Assert.IsTrue(vault.IsTapped, "前置：横置在入堆叠前已付");
                Assert.IsFalse(game.StackManager.IsEmpty, "前置：效果已入堆叠");

                // 入堆叠之后把目标移出墓地（跨区 ⇒ 版本号变化 ⇒ 结算判「目标丢失」）
                game.ZoneManager.MoveToDeckTop(hero, 1);
                Pump(game);
                Assert.AreEqual(CardZone.Deck, hero.CurrentZone, "★目标丢失 ⇒ 不得被「置于你的手中」");
                Assert.IsFalse(vault.IsTapped, "★「重置」是独立一段：目标丢失也照常执行");
            }
        }

        // ============================================================
        // D3 · XG038 缅因猫「高兴」
        // ============================================================

        /// <summary>
        /// 卡文：「隐秘：+2 【隐秘】撤回 不能被装备结附 进场触发：进行一次隐秘对抗。
        /// 然后若你的隐秘等级高于敌方玩家，抓一张牌。持续：不能被事务牌指定为目标。」
        ///
        /// 断言面：
        ///  · 【隐秘】撤回只在**本方秘社有隐秘**时成立（正反两态）；
        ///  · 「不能被装备结附」按真实打出入口拒**装备**类附属，而**非装备**附属照常可结附；
        ///  · 真实进场 ⇒ 双方各秘密展示一张手牌（步骤①各置顶入手一张），随后**隐秘等级高于对手**才抓一张。
        /// </summary>
        [Scenario("SCN-XG038-SECRET-WITHDRAW-NO-EQUIP-AND-ENTER-DUEL")]
        public void TestXG038_隐秘撤回禁装备与真实进场隐秘对抗()
        {
            // ---- ① 【隐秘】撤回 + 装备禁令 ----
            {
                var game = BtFixture.Game();
                var cat = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG038_mianyinmaogaoxing"), 1);
                JzWmFixture.Settle(game);
                Assert.IsFalse(cat.HasActiveKeyword("撤回"), "★没有【隐秘】⇒ 撤回不成立");
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
                Assert.IsTrue(cat.HasActiveKeyword("撤回"), "★本方有隐秘 ⇒ 获得【隐秘】撤回");

                // 独有身份「高兴」：同控制者场上只留一张（规则 2.6）
                JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG038_mianyinmaogaoxing"), 1);
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                        .Count(c => c.PlayerTemplate?.UID == "XG038_mianyinmaogaoxing"),
                    "★独有身份 ⇒ 同一控制者场上只留一张");

                BtFixture.Action(game);
                var equipment = ToHand(game, "JC", "JC020_yinbidefeidao", 1);      // 装备/武器
                Assert.IsFalse(game.TurnManager.PlayCard(1, equipment.UID, targetCardUid: cat.UID, freePlay: true),
                    "★「不能被装备结附」⇒ 装备类附属必须打不上");
                Assert.AreEqual(CardZone.Hand, equipment.CurrentZone, "被拒后留在手牌（没有白结附）");

                // 反例对照：**同一张**装备结附到普通角色上必须成立 ⇒ 上面的拒绝不是"别的原因"
                var plainHost = JzWmFixture.Field(game, JzWmFixture.Probe("xg038_plain_host"), 1);
                BtFixture.Action(game);
                var equipment2 = ToHand(game, "JC", "JC020_yinbidefeidao", 1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, equipment2.UID, targetCardUid: plainHost.UID, freePlay: true),
                    "同一时刻同一张装备结附普通角色**能**成立");
                JzWmFixture.Settle(game);
                Assert.AreEqual(plainHost, equipment2.AttachedTo, "对照：装备结附关系成立");
                Assert.AreNotEqual(cat, equipment.AttachedTo, "装备始终没有结附到本卡上");

                // 持续：不能被**事务牌**指定为目标（真实打出：同一张妖火打普通角色成立、打本卡被拒）
                BtFixture.Action(game);
                var fireOnCat = ToHand(game, "JC", "JC102_yaohuo", 1);
                Assert.IsFalse(game.TurnManager.PlayCard(1, fireOnCat.UID, targetCardUid: cat.UID, freePlay: true),
                    "★「不能被事务牌指定为目标」⇒ 事务牌打不上本卡");
                Assert.AreEqual(CardZone.Hand, fireOnCat.CurrentZone, "被拒后留在手牌");
                BtFixture.Action(game);
                var fireOnPlain = ToHand(game, "JC", "JC102_yaohuo", 1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, fireOnPlain.UID, targetCardUid: plainHost.UID, freePlay: true),
                    "同一时刻同一张事务牌打普通角色**能**成立");
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Graveyard, fireOnPlain.CurrentZone, "对照：事务牌结算完成入墓");
            }

            // ---- ② 真实进场的隐秘对抗 + 「隐秘等级高于对手」才抓牌 ----
            foreach (bool higher in new[] { true, false })
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);
                if (higher) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);

                // 起手 7 张会混进展示窗（也可能改变对抗点数 ⇒ 多出一个"选择奖励"窗），
                // 故先把双方手牌清回牌库；随后各放两张 **0 费探针**当展示候选
                // （手牌只剩 1 张时 `SecretDuelPickShownAsync` 会直接钦定、不开窗，测不到"秘密展示"）。
                for (int pid = 1; pid <= 2; pid++)
                    foreach (var c in game.TurnManager.GetHandOf(pid).ToList())
                        game.ZoneManager.MoveToDeckTop(c, pid);
                DealDeck(game, 1, 3, "xg038_d");
                DealDeck(game, 2, 3, "xg038_d");

                var cat = ToHand(game, "XG", "XG038_mianyinmaogaoxing", 1);
                var p1Reveal = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg038_p1_reveal"), 1);
                var p1Spare = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg038_p1_spare"), 1);
                var p2Reveal = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg038_p2_reveal"), 2);
                var p2Spare = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg038_p2_spare"), 2);
                game.ZoneManager.MoveToHand(p1Reveal, 1);
                game.ZoneManager.MoveToHand(p1Spare, 1);
                game.ZoneManager.MoveToHand(p2Reveal, 2);
                game.ZoneManager.MoveToHand(p2Spare, 2);
                game.PlayerManager.GrantTemporaryMana(1, 10);
                Assert.AreEqual(3, game.TurnManager.GetHandOf(1).Count, "前置：本方手牌＝本卡＋两张探针");

                Assert.IsTrue(game.TurnManager.PlayCard(1, cat.UID, JzWmFixture.Area(game, 0)), "真实进场");
                int baseHand1 = game.TurnManager.GetHandOf(1).Count;   // 两张探针
                int baseHand2 = game.TurnManager.GetHandOf(2).Count;   // 两张探针
                Pump(game);

                var seat1 = gateway.PendingRequestAt(0);
                Assert.IsNotNull(seat1, "★「进场触发：进行一次隐秘对抗」⇒ 必须让双方各秘密展示一张手牌");
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, seat1.RequestKind);
                Assert.AreEqual(1, seat1.PlayerId, "第一个窗归本方座位");
                Assert.IsTrue(OptionsOf(seat1).Contains(p1Reveal.UID), "候选＝本方手牌");
                gateway.AnswerAt(0, p1Reveal.UID);      // 0 费探针 ⇒ 点数与对方相同

                var seat2 = gateway.PendingRequestAt(0);
                Assert.IsNotNull(seat2, "对方同样要秘密展示一张");
                Assert.AreEqual(2, seat2.PlayerId, "第二个窗归对方座位");
                Assert.IsTrue(OptionsOf(seat2).Contains(p2Reveal.UID), "候选＝对方手牌");
                gateway.AnswerAt(0, p2Reveal.UID);
                Pump(game);

                Assert.AreEqual(0, gateway.PendingCount,
                    "双方点数相同 ⇒ 无人获胜，不得再挂「选择奖励」窗");
                // 手牌账：步骤①各 +1；展示牌对抗结束后回**牌库底**（不是回手牌）⇒ −1；
                // 「抓一张牌」只在隐秘等级更高时发生 ⇒ +1。
                Assert.AreEqual(baseHand1 + (higher ? 1 : 0), game.TurnManager.GetHandOf(1).Count,
                    higher ? "★隐秘等级高于对手 ⇒ 对抗结束后抓一张牌"
                           : "★隐秘等级不高于对手 ⇒ 不抓牌");
                Assert.AreEqual(baseHand2, game.TurnManager.GetHandOf(2).Count,
                    "对方：步骤① +1、展示牌回牌库底 −1 ⇒ 净零");
            }
        }

        // ============================================================
        // D3 · XG045 头版头条
        // ============================================================

        [Scenario("SCN-XG045-ATTACHED-RENOWN-COST")]
        public void TestXG045_附属区角色获授声望后可横置支付且失去声望者排除()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
            var paper = AttachToOwnCouncil(game, "XG", "XG045_toubantoutiao");
            var child = game.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ072_daoheshenshetongzi"), 1);
            game.ZoneManager.AttachAndRegister(child, null, JzWmFixture.Area(game));
            var first = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC070_qianxinxiushi"), 1);
            var second = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC080_kailagediyajiaoshou"), 1);
            var denied = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC011_demositinidamofashi"), 1);
            JzWmFixture.Settle(game);
            game.PlayerManager.GrantTemporaryMana(1, 2);
            Assert.IsTrue(denied.HasActiveKeyword("声望"));

            void ChangeRenown(CardInstance target, int mode)
            {
                BtFixture.Action(game);
                _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, paper.UID,
                    "XG045_2_ChangeRenown", target.UID, -1);
                var request = gateway.PendingRequestAt(0);
                Assert.IsNotNull(request);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectEffectMode, request.RequestKind);
                gateway.AnswerModeAt(0, mode);
                Pump(game);
            }

            ChangeRenown(child, 0);
            Assert.IsTrue(child.HasActiveKeyword("声望"));
            paper.SetTapped(false);
            ChangeRenown(denied, 1);
            Assert.IsFalse(denied.HasActiveKeyword("声望"));
            BtFixture.Action(game);
            _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, paper.UID,
                "XG045_3_TapRenownForExposure", null, -1);
            var choice = gateway.PendingRequestAt(0);
            Assert.IsNotNull(choice, "两名争夺区角色和一名地区附属角色满足三张代价");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.FieldMultiPick, choice.RequestKind);
            Assert.IsTrue(OptionsOf(choice).Contains(child.UID));
            Assert.IsFalse(OptionsOf(choice).Contains(denied.UID), "已失去声望者不可用印刷词条支付");
            gateway.AnswerManyAt(0, first.UID, second.UID, child.UID);
            Pump(game);
            Assert.IsTrue(first.IsTapped && second.IsTapped && child.IsTapped);
            Assert.IsFalse(denied.IsTapped);
            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed));
            Assert.AreEqual(0, gateway.PendingCount);
        }

        /// <summary>
        /// 卡文：「结附于本方秘社 行动1，横置：目标角色获得或失去声望直到本回合结束。
        /// 行动，横置三个本方声望角色：在敌方秘社上放置一个【暴露】标志。」
        ///
        /// 断言面：
        ///  · 结附目标＝**本方**秘社（对手秘社必须被拒、卡留手牌；同一时刻本方秘社能结附）；
        ///  · 两种模式：模式一给目标**获得**声望，模式二让**印刷**有声望的角色**失去**声望（压制层）；
        ///  · 「横置三个本方声望角色」＝**入堆叠前**一个多选窗（恰好 3 张、只列未横置的本方声望角色），
        ///    选不满 3 张 ⇒ 整次不发动（零横置、零标志）；选满 ⇒ 三张真横置且敌方秘社 +1【暴露】。
        /// </summary>
        [Scenario("SCN-XG045-RENOWN-MODES-ATTACH-SIDE-AND-TAP-COST")]
        public void TestXG045_两种声望模式附属正反例与三张横置代价()
        {
            // ---- ① 附属正反例：只能结附本方秘社 ----
            {
                var game = BtFixture.Game();
                TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);
                var paper = ToHand(game, "XG", "XG045_toubantoutiao", 1);
                var ownCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                Assert.IsNotNull(ownCouncil, "前置：本方秘社已就位");
                Assert.IsNotNull(enemyCouncil, "前置：敌方秘社已就位");

                Assert.IsFalse(game.TurnManager.PlayCard(1, paper.UID, targetCardUid: enemyCouncil.UID, freePlay: true),
                    "★「结附于**本方**秘社」⇒ 对手秘社不能选");
                Assert.AreEqual(CardZone.Hand, paper.CurrentZone, "被拒后留在手牌");

                Assert.IsTrue(game.TurnManager.PlayCard(1, paper.UID, targetCardUid: ownCouncil.UID, freePlay: true),
                    "本方秘社可以结附（同一时刻同一座位）");
                JzWmFixture.Settle(game);
                Assert.AreEqual(ownCouncil, paper.AttachedTo, "★结附在本方秘社上");
            }

            // ---- ② 两种模式：获得 / 失去声望 ----
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
                BtFixture.Action(game);
                var paper = AttachToOwnCouncil(game, "XG", "XG045_toubantoutiao");
                var blank = JzWmFixture.Field(game, JzWmFixture.Probe("xg045_blank"), 1);
                var renown = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC070_qianxinxiushi"), 1);
                JzWmFixture.Settle(game);
                Assert.IsFalse(blank.HasActiveKeyword("声望"), "前置：目标角色本来没有声望");
                Assert.IsTrue(renown.HasActiveKeyword("声望"), "前置：该角色印刷就有声望");
                game.PlayerManager.GrantTemporaryMana(1, 8);
                BtFixture.Action(game);

                // 模式一：获得声望
                int mana0 = game.PlayerManager.GetAvailableMana(1);
                _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, paper.UID,
                    "XG045_2_ChangeRenown", blank.UID, -1);
                var modeReq = gateway.PendingRequestAt(0);
                Assert.IsNotNull(modeReq, "★「获得**或**失去」⇒ 必须先问选哪一项");
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectEffectMode, modeReq.RequestKind);
                Assert.AreEqual(2, modeReq.Amount, "恰好两项");
                gateway.AnswerModeAt(0, 0);
                Pump(game);
                Assert.IsTrue(blank.HasActiveKeyword("声望"), "★模式一：目标角色获得声望");
                Assert.AreEqual(mana0 - 1, game.PlayerManager.GetAvailableMana(1), "★实付 1 点费用");
                Assert.IsTrue(paper.IsTapped, "★「横置」是发动代价");

                // 模式二：失去声望（目标＝印刷有声望的角色）
                paper.SetTapped(false);
                BtFixture.Action(game);
                int mana1 = game.PlayerManager.GetAvailableMana(1);
                _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, paper.UID,
                    "XG045_2_ChangeRenown", renown.UID, -1);
                var modeReq2 = gateway.PendingRequestAt(0);
                Assert.IsNotNull(modeReq2, "第二次发动同样要问模式");
                gateway.AnswerModeAt(0, 1);
                Pump(game);
                Assert.IsFalse(renown.HasActiveKeyword("声望"), "★模式二：印刷的声望也被压掉（不是只清运行期授予）");
                Assert.AreEqual(mana1 - 1, game.PlayerManager.GetAvailableMana(1), "每次发动各付 1 点");
                Assert.IsTrue(paper.IsTapped, "横置代价同样成立");
                Assert.AreEqual(0, gateway.PendingCount);
            }

            // ---- ③ 三张不同合格角色在入堆叠前横置 ----
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);
                var paper = AttachToOwnCouncil(game, "XG", "XG045_toubantoutiao");

                var a = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC070_qianxinxiushi"), 1);
                var b = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC080_kailagediyajiaoshou"), 1);
                var c = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC011_demositinidamofashi"), 1);
                var tappedRenown = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC076_wudaosengren"), 1);
                tappedRenown.SetTapped(true);
                var plain = JzWmFixture.Field(game, JzWmFixture.Probe("xg045_plain"), 1);
                JzWmFixture.Settle(game);
                foreach (var card in new[] { a, b, c, tappedRenown })
                    Assert.IsTrue(card.HasActiveKeyword("声望"), $"前置：{card.UID} 是声望角色");
                BtFixture.Action(game);

                // 反例：选不满 3 张 ⇒ fail-closed（横置是代价，不能"有几个横几个"）
                _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, paper.UID,
                    "XG045_3_TapRenownForExposure", null, -1);
                var shortPick = gateway.PendingRequestAt(0);
                Assert.IsNotNull(shortPick, "「横置三个本方声望角色」必须在入堆叠前问清是哪三张");
                gateway.AnswerManyAt(0, a.UID, b.UID);
                Pump(game);
                Assert.IsTrue(game.StackManager.IsEmpty, "★选不满 3 张 ⇒ 整次不发动");
                Assert.IsFalse(a.IsTapped || b.IsTapped || c.IsTapped, "不发动 ⇒ 一张都不横置");
                Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed),
                    "不发动 ⇒ 敌方秘社不得拿到【暴露】");

                // 正例：恰好三张
                BtFixture.Action(game);
                _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, paper.UID,
                    "XG045_3_TapRenownForExposure", null, -1);
                var pick = gateway.PendingRequestAt(0);
                Assert.IsNotNull(pick, "★三张代价候选必须开一个多选窗");
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.FieldMultiPick, pick.RequestKind);
                Assert.AreEqual(3, pick.MultiMinCards, "必须选满 3 张");
                Assert.AreEqual(3, pick.MultiMaxCards, "也不能多选");
                var options = OptionsOf(pick);
                Assert.IsTrue(options.Contains(a.UID) && options.Contains(b.UID) && options.Contains(c.UID),
                    "★三张不同的本方声望角色都在候选里");
                Assert.IsFalse(options.Contains(tappedRenown.UID), "★已横置的角色不入候选（「横置三个」）");
                Assert.IsFalse(options.Contains(plain.UID), "★非声望角色不入候选");
                Assert.IsFalse(options.Contains(paper.UID), "★附属自己不是争夺区角色，不入候选");

                gateway.AnswerManyAt(0, a.UID, b.UID, c.UID);
                Pump(game);
                Assert.IsTrue(a.IsTapped && b.IsTapped && c.IsTapped, "★三张在**入堆叠前**横置（代价已付）");
                Assert.IsTrue(paper.IsTapped == false, "本能力没有「横置本卡」代价 ⇒ 附属不横置");
                Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed),
                    "★「在敌方秘社上放置一个【暴露】标志」");
                Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed),
                    "本方秘社不放");
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }
    }
}
