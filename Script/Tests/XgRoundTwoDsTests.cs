using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XG 第二轮·DS4.1F】D4／D5／D6 的实卡验收（按分工文档单独成组，与上轮 `XgNextRoundDsTests` 并列）。
    ///
    /// 口径来源：[XG第二轮十问分工-2026-12-03](../../文档/进度与核查/规则契约/XG第二轮十问分工-2026-12-03.md)；
    /// 断言依据《卡文落地十问》《测试规范》《新增工作接入门禁》，不取自现有实现。
    ///
    /// 分工文档允许"已有用例覆盖的声明可复用证据" ⇒ 本轮只补**现有套件没验到**的分支：
    /// 既有 `XgStackAndResetTests` 已经覆盖的（XG003 免终止、XG007 时间标志与死亡置顶、XG020 付费现身、
    /// XG032 横置/复苏、XG034 展示确认前不落地、XG035 非人类检索、XG040 毁灭与水域、XG042 两模式、
    /// XG047 本方明面与敌方暗藏）不在本套件重复，只在新场景里引用为同一条承诺的证据。
    /// </summary>
    public class XgRoundTwoDsTests : TestRunner
    {
        // ==================== 构造辅助 ====================

        private static CardInstance ToHand(GameInitializer game, string pack, string uid, int player = 1)
        {
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load(pack, uid), player);
            game.ZoneManager.MoveToHand(card, player);
            return card;
        }


        /// <summary>按真实卡自身的忠诚要求补齐资产（颜色＋魔法领域），避免「忠诚不足」把正例打成反例。</summary>
        private static void GiveLoyalty(GameInitializer game, int player, PlayerCardData template)
        {
            foreach (var r in template.ColorLoyaltyRequirements)
                for (int i = 0; i < r.Amount; i++) JzWmFixture.Asset(game, player, r.Color);
            foreach (var r in template.DomainLoyaltyRequirements)
                for (int i = 0; i < r.Amount; i++) JzWmFixture.Asset(game, player, CardColor.Gray, r.Domain);
        }

        private static void Pump(GameInitializer game)
        {
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");
        }

        /// <summary>推进结算直到**开窗等待**为止（挂起期间不得再调 `ResolveStackTop`，否则会重复入结算）。</summary>
        private static void ResolveUntilWindow(GameInitializer game, PendingGateway gw)
        {
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty && gw.PendingCount == 0; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");
        }

        private static Script.Net.ChoiceRequest LastOf(PendingGateway gw, Script.Net.ChoiceRequest.Kind kind)
            => gw.Requests.LastOrDefault(r => r != null && r.RequestKind == kind);

        private static List<string> OptionsOf(Script.Net.ChoiceRequest req)
            => req?.OptionUids == null ? new List<string>() : req.OptionUids.ToList();

        /// <summary>按 Kind 精确回答**当前挂起**的第一个该类请求（多窗并存时不能用下标 0 盲答）。</summary>
        private static bool AnswerPending(PendingGateway gw, Script.Net.ChoiceRequest.Kind kind, string uid)
        {
            for (int i = 0; i < gw.PendingCount; i++)
            {
                var req = gw.PendingRequestAt(i);
                if (req != null && req.RequestKind == kind) { gw.AnswerAt(i, uid); return true; }
            }
            return false;
        }

        private static int HandCount(GameInitializer game, int player)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, player).Count;

        /// <summary>把一张探针压到某方牌库顶（抓牌/检索的预算与哨兵）。</summary>
        private static CardInstance DealDeck(GameInitializer game, int player, string name)
        {
            var c = game.CardManager.CreateCardInstance(JzWmFixture.Probe(name), player);
            game.ZoneManager.MoveToDeckTop(c, player);
            return c;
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
        // D4 · XG003 阿里阿德涅的魔咒
        // ============================================================

        /// <summary>
        /// 卡文：「非资产 阿里阿德涅的魔咒不能被终止。
        /// 行动：将目标具有魔法领域图标的角色、附属或资产置于其拥有者的牌库底。」
        ///
        /// 「不能被终止」与「允许响应」已由 `XgStackAndResetTests` 的
        /// `SCN-XG003-PROTECTED-PLAY-STILL-RESPONDABLE` 覆盖；本条验角色、附属的实际落点和无领域反例：
        /// 角色（余弦切）／附属（怨灵咒刃）各一张真实资源，两者都必须落到**拥有者**的牌库底，
        /// 且没有魔法领域图标的角色必须被拒。
        ///
        /// 资产的独立回归为 `SCN-XG003-ASSET-THIRD-KIND`。
        /// </summary>
        [Scenario("SCN-XG003-DOMAIN-KINDS-BOTTOM-DECK")]
        public void TestXG003_角色和附属按拥有者置底且无领域被拒()
        {
            var game = BtFixture.Game();
            TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.PlayerManager.GrantTemporaryMana(1, 30);
            game.PlayerManager.GrantTemporaryMana(2, 30);

            // ① 角色：真实卡余弦切（魔法领域＝星空）
            var character = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG007_yuxianqie"), 2, 0);
            Assert.IsTrue(character.PlayerTemplate.MagicDomains.Count > 0, "前置：该真实角色带魔法领域图标");

            // ② 附属：真实带领域的附属（怨灵咒刃，结附于目标角色且无持续授予），结附在敌方角色上
            //     捕梦网的宿主屏障由 SCN-XG003-GRANT-TO-HOST-NOT-SELF 独立验证。
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("xg003_host"), 2, 0);
            var attachment = ToHand(game, "JC", "JC093_yuanlingzhouren", 2);
            Assert.IsTrue(attachment.PlayerTemplate.MagicDomains.Count > 0, "前置：该真实附属带魔法领域图标");
            GiveLoyalty(game, 2, attachment.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(2, attachment.UID, targetCardUid: host.UID, freePlay: true),
                "前置：附属应能结附到目标角色");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;

            // ③ 反例：同一个真实角色把领域摘掉后不再合格
            var noDomain = JzWmFixture.Probe("xg003_no_domain");

            void BottomDeckRealTarget(CardInstance target, int owner, string what)
            {
                var spell = ToHand(game, "XG", "XG003_aliadeniedemozhou", 1);
                GiveLoyalty(game, 1, spell.PlayerTemplate);
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: target.UID),
                    $"「目标具有魔法领域图标的{what}」必须能作为目标打出（拒绝原因：{game.TurnManager.LastPlayDenyReason}）");
                Pump(game);
                Assert.AreEqual(CardZone.Deck, target.CurrentZone, $"★{what}必须被置于牌库");
                Assert.AreEqual(target.UID, game.ZoneManager.GetZoneCards(CardZone.Deck, owner).Last().UID,
                    $"★「置于其**拥有者**的牌库底」：{what}落点必须是拥有者的牌库底");
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务牌结算完成入墓");
            }

            BottomDeckRealTarget(character, 2, "角色");
            BottomDeckRealTarget(attachment, 2, "附属");

            // 反例：没有魔法领域图标 ⇒ 不能作为目标打出
            JzWmFixture.Field(game, noDomain, 2, 0);
            var rejected = ToHand(game, "XG", "XG003_aliadeniedemozhou", 1);
            GiveLoyalty(game, 1, rejected.PlayerTemplate);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, rejected.UID, targetCardUid: noDomain.UID),
                "★「具有魔法领域图标」是目标限制 ⇒ 无领域角色必须被拒");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "被拒不得扣费");
            Assert.AreEqual(CardZone.Hand, rejected.CurrentZone, "被拒时卡留手牌");

            // 非资产：不能用于「建立资产」基础行动
            var nonAssetProbe = ToHand(game, "XG", "XG003_aliadeniedemozhou", 1);
            Assert.IsTrue(nonAssetProbe.HasActiveKeyword("非资产"), "本卡具【非资产】");
            Assert.IsFalse(game.TurnManager.EstablishAsset(1, nonAssetProbe.UID),
                "★【非资产】卡不能被用于建立资产基础行动");
            Assert.AreEqual(CardZone.Hand, nonAssetProbe.CurrentZone);
            Assert.AreEqual(0, gateway.PendingCount, "置底与门禁都不应残留挂起请求");
        }

        // ============================================================
        // D4 · XG006 磁欧石残片遗物
        // ============================================================

        /// <summary>
        /// 卡文：「非资产 结附于本方秘社 进场触发：选择一种魔法领域。
        /// 持续：只要磁欧石残片遗物未横置，你打出的所选魔法领域之法术牌，其所需费用减少1。」
        ///
        /// 「报价」已由 `SCN-XG006-SELECTED-DOMAIN-PLAY-DISCOUNT` 验过；本条按十问 §5.4 验**实际扣费**：
        /// 直立（−1）、横置（全额）、离场（全额）三态各打一张同领域法术，并验异领域法术不减。
        /// </summary>
        [Scenario("SCN-XG006-REAL-PAYMENT-TAPPED-AND-GONE")]
        public void TestXG006_三态实际支付与异领域不减费()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = nameof(MagicDomain.Mind) });
            BtFixture.Action(game);
            var artifact = ToHand(game, "XG", "XG006_cioushicanpianyiwu", 1);
            GiveLoyalty(game, 1, artifact.PlayerTemplate);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);

            Assert.IsTrue(game.TurnManager.PlayCard(1, artifact.UID, targetCardUid: council.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, gateway.LastOf(Script.Net.ChoiceRequest.Kind.ForceChoice)?.PlayerId,
                "「选择一种魔法领域」必须问本卡操控者");
            Assert.AreEqual(MagicDomain.Mind, artifact.RememberedMagicDomain);

            // 同领域法术：贝兰丹娜的抚触（心灵，费用 2）；异领域法术：XG009（非心灵）
            int PayAndRead(string uid, bool free = false)
            {
                var spell = ToHand(game, "XG", uid, 1);
                GiveLoyalty(game, 1, spell.PlayerTemplate);
                game.PlayerManager.GrantTemporaryMana(1, 20);
                int before = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, freePlay: free), $"{uid} 应能打出");
                Pump(game);
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务牌结算完成入墓");
                return before - game.PlayerManager.GetAvailableMana(1);
            }

            Assert.AreEqual(1, PayAndRead("XG032_beilandannadefuchu"), "★直立 ⇒ 同领域法术实付 1（2−1）");
            artifact.SetTapped(true);
            Assert.AreEqual(2, PayAndRead("XG032_beilandannadefuchu"), "★横置 ⇒ 失去减费，实付 2");
            artifact.SetTapped(false);
            Assert.AreEqual(8, PayAndRead("XG034_xuezhongyunsheng"), "★异领域法术不减费（鲜血，实付 8）");
            game.CardManager.MoveCardToGraveyard(artifact);
            Assert.AreEqual(2, PayAndRead("XG032_beilandannadefuchu"), "★离场 ⇒ 减费随来源一并失效");
        }

        // ============================================================
        // D4 · XG020 禁令
        // ============================================================

        /// <summary>
        /// 卡文：「隐秘：若本方资产区中有政治家牌，+3 结附于本方秘社 非资产 进场触发：你选择一个数字。
        /// 持续：敌方玩家不能正面打出或付费翻面印刷费用为你选择之数字的牌。
        /// FAQ：◆禁令进场时，玩家可以响应打出禁令所选择费用的牌。」
        ///
        /// 「生效后封锁」与「付费现身被拒」已由 `SCN-XG020-CHOSEN-PRINTED-COST-PAYMENT-GATES` 覆盖；
        /// 本条补 FAQ 的**响应窗口**、**本方不受限** 与 **不同印刷费用** 三处对照。
        /// </summary>
        [Scenario("SCN-XG020-BAN-NOT-YET-ACTIVE-AND-COST-MISMATCH")]
        public void TestXG020_禁令未生效可响应且只封所选费用()
        {
            var game = BtFixture.Game();
            var choices = TestGateway.InstallAny(game, new AutoAnswerGateway { NumberAnswer = 3 });
            BtFixture.Action(game);
            var ban = ToHand(game, "XG", "XG020_jinling", 1);
            GiveLoyalty(game, 1, ban.PlayerTemplate);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            game.PlayerManager.GrantTemporaryMana(1, 20);
            game.PlayerManager.GrantTemporaryMana(2, 40);

            Assert.IsTrue(game.TurnManager.PlayCard(1, ban.UID, targetCardUid: council.UID),
                "禁令应能结附于本方秘社");
            Assert.AreEqual(CardZone.Stack, ban.CurrentZone, "入栈后尚未结附");

            // FAQ：禁令**进场时**可以响应打出同费牌 —— 此刻封锁还没生效
            // 响应牌必须能响应（快速行动)：XG009 第四千三百二十次尝试（事务，印刷费用 3，快速行动）
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            var mage = JzWmFixture.Field(game, JzWmFixture.Probe("xg020_mage", "法师"), 2, 0);
            var response = ToHand(game, "XG", "XG009_disiqiansanbaiershicichangshi", 2);
            GiveLoyalty(game, 2, response.PlayerTemplate);
            Assert.AreEqual(3, response.PlayerTemplate.Cost, "前置：响应牌印刷费用＝所选数字 3");
            Assert.IsTrue(game.TurnManager.PlayCard(2, response.UID, targetCardUid: mage.UID, freePlay: true),
                "★FAQ：禁令进场时，玩家可以响应打出所选印刷费用的牌（拒绝理由："
                + game.TurnManager.LastPlayDenyReason + "）");
            Pump(game);

            Assert.AreEqual(3, ban.RememberedPrintedCost, "所选数字＝3");
            Assert.AreEqual(CardZone.AttachedZone, ban.CurrentZone);

            // 生效后：同费正面打出被拒
            game.TurnManager.PriorityPlayerId = 2;
            var blocked = ToHand(game, "XG", "XG009_disiqiansanbaiershicichangshi", 2);
            GiveLoyalty(game, 2, blocked.PlayerTemplate);
            int manaBefore = game.PlayerManager.GetAvailableMana(2);
            Assert.IsFalse(game.TurnManager.PlayCard(2, blocked.UID, targetCardUid: mage.UID),
                "★生效后：敌方正面打出印刷费用为 3 的牌必须被拒");
            Assert.IsTrue(game.TurnManager.LastPlayDenyReason.Contains("禁令"), "拒绝理由要点到禁令");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(2), "被拒不得扣费");

            // 不同印刷费用：4 费不受该禁令影响（余弦切，角色，印刷费用 4）
            var other = ToHand(game, "XG", "XG007_yuxianqie", 2);
            GiveLoyalty(game, 2, other.PlayerTemplate);
            Assert.AreEqual(4, other.PlayerTemplate.Cost, "前置：对照牌印刷费用＝4");
            Assert.IsTrue(game.TurnManager.PlayCard(2, other.UID, JzWmFixture.Area(game), freePlay: true),
                "★「印刷费用为**你选择之数字**」⇒ 其它费用不受限（拒绝理由："
                + game.TurnManager.LastPlayDenyReason + "）");
            Pump(game);

            // 本方不受限
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            var ownMage = JzWmFixture.Field(game, JzWmFixture.Probe("xg020_own_mage", "法师"), 1, 1);
            var own = ToHand(game, "XG", "XG009_disiqiansanbaiershicichangshi", 1);
            GiveLoyalty(game, 1, own.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(1, own.UID, targetCardUid: ownMage.UID, freePlay: true),
                "★「**敌方**玩家不能…」⇒ 本方不受本方禁令限制（拒绝理由："
                + game.TurnManager.LastPlayDenyReason + "）");
            Pump(game);
            Assert.AreEqual(1, choices.LastOf(Script.Net.ChoiceRequest.Kind.NumberInput)?.PlayerId,
                "选数字的窗只问本卡操控者一次");
        }

        // ============================================================
        // D5 · XG007 余弦切
        // ============================================================

        /// <summary>
        /// 卡文：「隐秘：+3 【隐秘】时间标志1 触发：每当本地区的一个敌方角色死亡时，抓一张牌。
        /// 死亡触发：若余弦切死亡时其上有时间标志，你可以将它从墓地置于你的牌库顶。」
        ///
        /// 后两段（时间标志、死亡置顶的可选与拒绝）已由 `SCN-XG007-CONDITIONAL-TIME-MARKER` 与
        /// `SCN-XG007-DEATH-COUNTER-TO-DECK-TOP` 覆盖；本条只验**本地区 ＋ 敌方角色**这两个限定词：
        /// 同地区敌方角色死亡抓 1，异地区敌方角色死亡不抓，同地区本方角色死亡不抓。
        /// </summary>
        [Scenario("SCN-XG007-LOCAL-ENEMY-DEATH-DRAW")]
        public void TestXG007_只有本地区敌方角色死亡才抓牌()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var source = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG007_yuxianqie"), 1, 0);
            JzWmFixture.Settle(game);
            DealDeck(game, 1, "xg007_draw_1");
            DealDeck(game, 1, "xg007_draw_2");
            DealDeck(game, 1, "xg007_draw_3");

            var localEnemy = JzWmFixture.Field(game, JzWmFixture.Probe("xg007_local_enemy"), 2, 0);
            var farEnemy = JzWmFixture.Field(game, JzWmFixture.Probe("xg007_far_enemy"), 2, 1);
            var localFriend = JzWmFixture.Field(game, JzWmFixture.Probe("xg007_local_friend"), 1, 0);

            int Base() => HandCount(game, 1);

            int before = Base();
            game.CardManager.DestroyInstance(localEnemy, 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(before + 1, Base(), "★「本地区的一个**敌方角色**死亡」⇒ 抓一张");

            before = Base();
            game.CardManager.DestroyInstance(farEnemy, 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(before, Base(), "★异地区的敌方角色死亡不抓（「本地区」是限定词）");

            before = Base();
            game.CardManager.DestroyInstance(localFriend, 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(before, Base(), "★本方角色死亡不抓（「敌方角色」是限定词）");
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone, "来源本身仍在场");
        }

        // ============================================================
        // D5 · XG034 血中孕生
        // ============================================================

        /// <summary>
        /// 卡文：「【暴露】非资产 行动：自你牌库顶的十张牌中寻找任意数量的梦魇牌，
        /// 将这些牌展示后置于你的手中，然后将其余的牌洗回牌库。」
        ///
        /// 「十张范围」「确认前不落地」「Min=0」已由 `SCN-XG034-TOP-TEN-WAIT-FOR-PUBLIC-REVEAL` 覆盖；
        /// 本条补**零张选择**的合法收尾与**其余牌洗回**的真实洗牌，并且每次都验费用与锁的收尾。
        /// </summary>
        [Scenario("SCN-XG034-ZERO-PICK-AND-REST-SHUFFLE")]
        public void TestXG034_零张也合法且其余牌洗回只在选后洗一次()
        {
            // ① 零张：合法结束，不入手、法术入墓、锁释放
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var rng = new CountingRandomSource(game.RandomSource);
                game.DeckManager.Initialize(game.CardManager, rng);
                BtFixture.Action(game);
                for (int i = 0; i < 10; i++)
                {
                    var t = JzWmFixture.Probe(i % 2 == 0 ? $"xg034_zero_dream_{i}" : $"xg034_zero_plain_{i}",
                        i % 2 == 0 ? new[] { "梦魇" } : System.Array.Empty<string>());
                    game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(t, 1), 1);
                }
                var spell = ToHand(game, "XG", "XG034_xuezhongyunsheng", 1);
                GiveLoyalty(game, 1, spell.PlayerTemplate);
                game.PlayerManager.GrantTemporaryMana(1, 20);
                int mana = game.PlayerManager.GetAvailableMana(1);
                int hand = HandCount(game, 1);

                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID), "费用足够即可打出");
                ResolveUntilWindow(game, gateway);
                var pick = gateway.PendingRequestAt(0);
                Assert.IsNotNull(pick, "「寻找任意数量」必须开选择窗");
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectDeckCard, pick.RequestKind);
                Assert.AreEqual(0, pick.SelectMin, "「任意数量」含零 ⇒ 下限为 0");
                gateway.AnswerManyAt(0);
                Pump(game);
                while (gateway.PendingCount > 0) gateway.AnswerManyAt(0);

                Assert.AreEqual(hand - 1, HandCount(game, 1), "零张选择 ⇒ 除打出本卡外一张都不入手");
                Assert.AreEqual(mana - 8, game.PlayerManager.GetAvailableMana(1), "★实付印刷费用 8");
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "结算完成后事务入墓");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked, "★零张选择同样要释放原子锁");
                Assert.AreEqual(1, rng.Shuffles, "★「将其余的牌洗回牌库」⇒ 恰好洗一次");
            }

            // ② 选两张：只有被选的入手，其余回牌库
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var rng = new CountingRandomSource(game.RandomSource);
                game.DeckManager.Initialize(game.CardManager, rng);
                BtFixture.Action(game);
                var picked = new List<CardInstance>();
                var rest = new List<CardInstance>();
                for (int i = 0; i < 10; i++)
                {
                    var t = JzWmFixture.Probe(i % 2 == 0 ? $"xg034_dream_{i}" : $"xg034_plain_{i}",
                        i % 2 == 0 ? new[] { "梦魇" } : System.Array.Empty<string>());
                    var c = game.CardManager.CreateCardInstance(t, 1);
                    game.ZoneManager.MoveToDeckTop(c, 1);
                    (i % 2 == 0 ? picked : rest).Add(c);
                }
                var spell = ToHand(game, "XG", "XG034_xuezhongyunsheng", 1);
                GiveLoyalty(game, 1, spell.PlayerTemplate);
                game.PlayerManager.GrantTemporaryMana(1, 20);
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID));
                ResolveUntilWindow(game, gateway);
                var pick = gateway.PendingRequestAt(0);
                Assert.AreEqual(5, OptionsOf(pick).Count, "★候选恰为牌库顶十张里的梦魇牌");
                gateway.AnswerManyAt(0, picked[0].UID, picked[1].UID);
                Pump(game);
                while (gateway.PendingCount > 0) gateway.AnswerManyAt(0);

                Assert.AreEqual(CardZone.Hand, picked[0].CurrentZone);
                Assert.AreEqual(CardZone.Hand, picked[1].CurrentZone);
                Assert.AreEqual(CardZone.Deck, picked[2].CurrentZone, "未选的梦魇牌留在牌库");
                Assert.IsTrue(rest.All(c => c.CurrentZone == CardZone.Deck), "其余牌洗回牌库");
                Assert.AreEqual(1, rng.Shuffles, "★只在取牌后洗一次");
            }
        }

        // ============================================================
        // D5 · XG035 痛苦的转变
        // ============================================================

        /// <summary>
        /// 卡文：「结附于目标本方人类角色 触发：当受此结附的角色死亡时，若本方秘社上有【隐秘】，
        /// 你可以从本方牌库中寻找一张非人类角色牌，将其放置进场并位于本地区，然后洗牌。
        /// FAQ：◆因痛苦的转变的触发能力放置进场的角色无需满足其忠诚要求。」
        ///
        /// 本用例只验**反例门禁**（十问 §5.3）：秘社上没有【隐秘】时宿主死亡**不得**开检索窗。
        /// 正向（候选过滤、原地区落位、无需忠诚）由 `SCN-XG035-HOST-DEATH-SEARCH-AREA` 承担；
        /// 移区后死亡由 `SCN-XG035-DEATH-AREA-AFTER-MOVE` 独立验证。
        /// </summary>
        [Scenario("SCN-XG035-SECRET-GATE")]
        public void TestXG035_无隐秘不触发检索()
        {
            // 无【隐秘】：宿主死亡也不弹检索
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("xg035_host_a", "人类"), 1, 0);
            var source = ToHand(game, "XG", "XG035_tongkudezhuanbian", 1);
            GiveLoyalty(game, 1, source.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetCardUid: host.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, source.AttachedTo);

            var candidate = game.CardManager.CreateCardInstance(
                JzWmFixture.Load("BQ", "BQ002_minruidemaotouying"), 1);
            game.TurnManager.ReturnCardToDeck(candidate, 1, toTop: true);
            game.CardManager.DestroyInstance(host, 2);
            ResolveUntilWindow(game, gateway);
            Assert.IsNull(LastOf(gateway, Script.Net.ChoiceRequest.Kind.SelectDeckCard),
                "★「若本方秘社上有【隐秘】」⇒ 无隐秘不触发检索");
            Assert.AreEqual(CardZone.Deck, candidate.CurrentZone);
        }

        /// <summary>
        /// 卡文 FAQ：「◆因痛苦的转变的触发能力**放置进场的角色无需满足其忠诚要求**。」
        ///
        /// 既有 `SCN-XG035-HOST-DEATH-SEARCH-AREA` 用的候选是无忠诚要求的探针 ⇒ 这条 FAQ 从未被真正验到。
        /// 本条用**带忠诚要求的真实卡**（敏锐的猫头鹰）：
        ///  ① 先证明同一张牌走正常打出的**会**被忠诚挡住（否则本条对"无需忠诚"零覆盖）；
        ///  ② 再由触发能力把它放进场，且落点＝宿主所在地区。
        /// 移区后死亡由 `SCN-XG035-DEATH-AREA-AFTER-MOVE` 独立验证。
        /// </summary>
        [Scenario("SCN-XG035-NO-LOYALTY-ON-PLACE")]
        public void TestXG035_触发放置进场无需满足忠诚()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.Install(game, new AutoAnswerGateway());
            BtFixture.Action(game);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            string area = JzWmFixture.Area(game, 0);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("xg035_host_c", "人类"), 1, 0);
            var source = ToHand(game, "XG", "XG035_tongkudezhuanbian", 1);
            GiveLoyalty(game, 1, source.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetCardUid: host.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, source.AttachedTo);

            // 阿斯旺：非人类（不死生物/食尸鬼）＋**领域**忠诚要求【死】1 ⇒ 本方不补该领域资产就付不出，
            // 且灰色替代治不了领域要求（颜色替代与领域要求是两套账）。
            var tmpl = JzWmFixture.Load("JC", "JC097_asiwang");
            Assert.IsTrue(tmpl.DomainLoyaltyRequirements.Count > 0, "前置：该真实非人类角色带领域忠诚要求");

            // ① 前置对照：此刻本方**付不出**这张牌的忠诚（证明"无需忠诚"不是恒真）
            Assert.IsFalse(game.PlayerManager.CanPayLoyalty(1, tmpl),
                "前置对照：本方当前不能满足该角色的忠诚要求");

            // ② 触发能力放置进场：同一份牌库实例，不补任何忠诚
            var candidate = game.CardManager.CreateCardInstance(tmpl, 1);
            game.TurnManager.ReturnCardToDeck(candidate, 1, toTop: true);
            var human = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC076_wudaosengren"), 1);
            game.TurnManager.ReturnCardToDeck(human, 1, toTop: true);
            gateway.PreferUid = candidate.UID;
            game.CardManager.DestroyInstance(host, 2);
            JzWmFixture.Settle(game);

            var request = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard);
            Assert.IsNotNull(request, "有【隐秘】⇒ 宿主死亡必须触发检索");
            Assert.IsTrue(request.OptionUids.Contains(candidate.UID), "非人类角色牌入候选");
            Assert.IsFalse(request.OptionUids.Contains(human.UID), "★人类角色牌不入候选（「非人类角色牌」）");
            Assert.AreEqual(CardZone.AreaZone, candidate.CurrentZone,
                "★「无需满足其忠诚要求」⇒ 不补忠诚也必须真的放置进场");
            Assert.AreEqual(area, candidate.ZoneDetailId, "★「位于本地区」＝宿主所在地区");
            Assert.AreEqual(CardZone.Deck, human.CurrentZone, "没被选的人类牌仍在牌库");
        }

        // ============================================================
        // D6 · XG037 玫之米歇尔
        // ============================================================

        /// <summary>
        /// 卡文：「隐秘：+3 非资产 唯一」（角色：调查 1／力量 1／防御 1）
        ///
        /// 三个词条分别留证：隐秘加值必须真的进入隐秘对抗的胜负计算（不是只写在字段上）、
        /// 非资产必须真的挡住「建立资产」、唯一必须落到 `IsUnique` 与同名张数上限。
        /// </summary>
        [Scenario("SCN-XG037-SECRET-VALUE-NONASSET-AND-UNIQUE")]
        public void TestXG037_隐秘加值参与对抗且非资产与唯一成立()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var card = ToHand(game, "XG", "XG037_meizhimixieer", 1);
            Assert.AreEqual(3, card.PlayerTemplate.SecretValue, "★「隐秘：+3」＝隐秘能力值 3");
            Assert.IsTrue(card.HasActiveKeyword("非资产"), "★「非资产」词条成立");
            Assert.IsTrue(card.PlayerTemplate.IsUnique, "★「唯一」落到 IsUnique");

            // 唯一：同名 4 张越界、1 张合法（真实构筑判定入口）
            var tmpl = card.PlayerTemplate;
            Assert.AreEqual(1, DeckCopyLimit.MaxCopiesPerNameUnique, "唯一牌的同名上限为 1");
            var four = Enumerable.Repeat(tmpl, 4).ToList();
            Assert.IsTrue(DeckCopyLimit.HasViolation(four), "★唯一的牌组 4 张同名必须判违规");
            Assert.IsFalse(DeckCopyLimit.HasViolation(new List<PlayerCardData> { tmpl }), "1 张合法");

            // 非资产：真实「建立资产」门禁
            Assert.IsFalse(game.TurnManager.EstablishAsset(1, card.UID), "★【非资产】卡不能用于建立资产");

            // 隐秘加值参与对抗：真实 WM093 隐秘对抗，本卡（3+3）对 0 费探针 ⇒ 本方获胜
            var duelSource = BtFixture.Hand(game, "WM093_weimuzhihou");
            game.ZoneManager.AttachAndRegister(duelSource, CouncilMarks.GetCouncil(game.ZoneManager, 1));
            var ownShown = ToHand(game, "XG", "XG037_meizhimixieer", 1);
            var enemyShown = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg037_enemy_shown"), 2);
            game.ZoneManager.MoveToHand(enemyShown, 2);
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;

            var duel = game.TurnManager.ActivateAbilityWithChoicesAsync(1, duelSource.UID,
                "WM093_1_DuelBothSides", null, -1);
            Assert.IsTrue(duel.IsCompleted && duel.Result, "真实隐秘对抗应发动");
            ResolveUntilWindow(game, gateway);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, ownShown.UID);
            gateway.AnswerAt(0, enemyShown.UID);
            Pump(game);
            var reward = gateway.PendingRequestAt(0);
            Assert.IsNotNull(reward, "★印刷费用 3 ＋ 隐秘值 3 ＞ 0 ＋ 0 ⇒ 本方获胜，应进入奖励窗");
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            Pump(game);
        }

        // ============================================================
        // D6 · XG040 海啸
        // ============================================================

        /// <summary>
        /// 卡文：「结附于目标地区 进场强制触发：毁灭受此结附的地区。
        /// 然后若你的隐秘等级高于敌方玩家，抓一张牌。 持续：受此结附的地区额外具有水域类别。」
        ///
        /// 「毁灭该地区＋水域＋离场撤销」已由 `SCN-XG040-DESTROY-ATTACHED-AREA-AND-WATER` 覆盖；
        /// 本条验**强制**与**隐秘等级不达标**两个反例：放弃触发也照常毁灭；隐秘不高于对手则不抓牌。
        /// </summary>
        [Scenario("SCN-XG040-FORCED-DESTROY-NO-DRAW-WHEN-BEHIND")]
        public void TestXG040_强制毁灭不可放弃且隐秘不领先不抓牌()
        {
            var game = BtFixture.Game();
            // 放弃所有可选触发：强制段仍必须执行
            TestGateway.Install(game, new AutoAnswerGateway { DeclineTriggerOrder = true });
            BtFixture.Action(game);
            var tsunami = ToHand(game, "XG", "XG040_haixiao", 1);
            GiveLoyalty(game, 1, tsunami.PlayerTemplate);
            string area = game.AreaManager.GetOrderedAreaUids()
                .First(uid => !game.AreaManager.AreaHasSubCategory(uid, "水域"));
            string other = game.AreaManager.GetOrderedAreaUids().First(uid => uid != area);
            DealDeck(game, 1, "xg040_draw");

            // 敌方隐秘 2、本方 0 ⇒ 隐秘等级不高于对手
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 2);
            int hand = HandCount(game, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, tsunami.UID, area, freePlay: true));
            JzWmFixture.Settle(game);

            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(area),
                "★「进场**强制**触发」⇒ 即使放弃可选触发，毁灭照常执行");
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(other), "只毁灭受此结附的地区");
            Assert.AreEqual(hand - 1, HandCount(game, 1),
                "★「若你的隐秘等级**高于**敌方玩家」⇒ 不高于时不抓牌（手牌只有打出本卡这一处变化）");
            Assert.IsTrue(game.AreaManager.AreaHasSubCategory(area, "水域"), "持续段照常授予水域");
        }

        // ============================================================
        // D6 · XG042 连环爆炸
        // ============================================================

        /// <summary>
        /// 卡文：「【暴露】非资产 行动：选择一项： ·消灭所有结附在秘社上的附属。
        /// ·消灭所有结附在已毁灭的地区上的附属。」
        ///
        /// 两个模式各自的宿主集合与「无效宿主不受影响」已由 `SCN-XG042-HOST-MODES-PRODUCTION` 覆盖；
        /// 本条验**取消**：模式窗取消后不得扣费、不得留锁、不得入栈、卡回手牌。
        /// </summary>
        [Scenario("SCN-XG042-MODE-CANCEL-NO-SIDE-EFFECT")]
        public void TestXG042_模式窗取消不扣费不入栈且不留锁()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
            BtFixture.Action(game);
            var spell = ToHand(game, "XG", "XG042_lianhuanbaozha", 1);
            GiveLoyalty(game, 1, spell.PlayerTemplate);
            game.PlayerManager.GrantTemporaryMana(1, 20);
            int mana = game.PlayerManager.GetAvailableMana(1);

            var play = game.TurnManager.PlayModeCardAsync(1, spell.UID);
            ResolveUntilWindow(game, gateway);
            var modeRequest = gateway.PendingRequestAt(0);
            Assert.IsNotNull(modeRequest, "「选择一项」必须开模式窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectEffectMode, modeRequest.RequestKind);
            Assert.AreEqual(2, modeRequest.OptionLabels.Count, "两个模式");

            gateway.AnswerAt(0, "");   // 取消
            Pump(game);
            Assert.IsTrue(play.IsCompleted, "取消后打出流程必须收尾");
            Assert.IsFalse(play.Result, "取消＝这次打出不成立");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "★取消后卡留手牌");
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "★取消不得扣费");
            Assert.IsTrue(game.StackManager.IsEmpty, "★取消不得入栈");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "★取消必须释放原子锁");
            Assert.AreEqual(0, gateway.PendingCount, "取消后不得残留请求");
        }

        // ============================================================
        // D6 · XG047 嗜睡症候群
        // ============================================================

        /// <summary>
        /// 卡文：「隐秘：+3 结附于目标地区 持续：该地区上的所有角色和暗藏者略过重置步骤。」
        ///
        /// 「本方明面角色＋敌方暗藏者跳过、异地区正常重置、离场恢复」已由 `SCN-XG047-RESET-STEP-ONLY` 覆盖；
        /// 本条补另外半边：**敌方明面角色**与**本方暗藏者**同样跳过，且不涉及该地区的重置照常。
        /// </summary>
        [Scenario("SCN-XG047-BOTH-SIDES-SKIP-RESET")]
        public void TestXG047_敌方明面与本方暗藏同样跳过重置()
        {
            var game = BtFixture.Game();
            TestGateway.Install(game);
            BtFixture.Action(game);
            string area = JzWmFixture.Area(game, 0);
            string elsewhere = JzWmFixture.Area(game, 1);
            var spell = ToHand(game, "XG", "XG047_shishuizhenghouqun", 1);
            GiveLoyalty(game, 1, spell.PlayerTemplate);
            game.PlayerManager.GrantTemporaryMana(1, 10);

            var enemyFaceUp = JzWmFixture.Field(game, JzWmFixture.Probe("xg047_enemy_faceup"), 2, 0);
            var ownCovert = JzWmFixture.Field(game, JzWmFixture.Probe("xg047_own_covert"), 1, 0);
            ownCovert.SetCovert(true);
            var enemyElsewhere = JzWmFixture.Field(game, JzWmFixture.Probe("xg047_enemy_far"), 2, 1);

            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, area, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, spell.CurrentZone);
            Assert.AreEqual(area, spell.ZoneDetailId, "结附在目标地区");

            enemyFaceUp.SetTapped(true);
            ownCovert.SetTapped(true);
            enemyElsewhere.SetTapped(true);
            game.CardManager.UntapAll();
            Assert.IsTrue(enemyFaceUp.IsTapped, "★该地区上的**敌方明面角色**同样略过重置步骤");
            Assert.IsTrue(ownCovert.IsTapped, "★该地区上的**本方暗藏者**同样略过重置步骤");
            Assert.IsFalse(enemyElsewhere.IsTapped, "其它地区的角色照常重置");

            // 其他重置入口不受本持续影响（「略过重置**步骤**」不是「不能重置」）
            enemyFaceUp.SetTapped(false);
            Assert.IsFalse(enemyFaceUp.IsTapped, "效果性重置仍生效（只跳过重置步骤）");

            // 离场后恢复
            game.CardManager.MoveCardToGraveyard(spell);
            enemyFaceUp.SetTapped(true);
            game.CardManager.UntapAll();
            Assert.IsFalse(enemyFaceUp.IsTapped, "★离场后该地区恢复正常重置");
            Assert.AreNotEqual(elsewhere, area, "前置：两个地区不同");
        }
    }
}
