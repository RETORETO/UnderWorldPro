using System.Collections.Generic;
using System.Linq;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XG 第三轮·DS4.1F】D7／D8／D9 的实卡验收（按分工文档单独成组）。
    ///
    /// 口径来源：[XG第三轮十问分工-2026-12-03](../../文档/进度与核查/规则契约/XG第三轮十问分工-2026-12-03.md)；
    /// 断言依据《卡文落地十问》《测试规范》《新增工作接入门禁》，不取自现有实现。
    ///
    /// 编排：真实 `.tres` 资源 ＋ 真实生产入口（`PlayCard`／`RevealCovert`／
    /// `ActivateAbilityWithChoicesAsync`／`MoveToArea`）＋ 网关按 `Kind` 精确回答。
    /// </summary>
    public class XgRoundThreeDsTests : TestRunner
    {
        private const string Xg015 = "XG015_wuyonghaiguai";
        private const string Xg025 = "XG025_changgui";

        private static CardInstance ToHand(GameInitializer game, string uid, int player = 1)
        {
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load(uid.Substring(0, 2), uid), player);
            game.ZoneManager.MoveToHand(card, player);
            return card;
        }

        private static CardInstance Field(GameInitializer game, string uid, int player = 1, int area = 0)
            => JzWmFixture.Field(game, JzWmFixture.Load(uid.Substring(0, 2), uid), player, area);

        /// <summary>补齐颜色忠诚资产（本批两张卡的领域忠诚要求都为空）。</summary>
        private static void PayLoyalty(GameInitializer game, CardInstance card, int player = 1)
        {
            foreach (var requirement in card.PlayerTemplate.ColorLoyaltyRequirements)
                for (int n = 0; n < requirement.Amount; n++) JzWmFixture.Asset(game, player, requirement.Color);
            foreach (var requirement in card.PlayerTemplate.DomainLoyaltyRequirements)
                for (int n = 0; n < requirement.Amount; n++) JzWmFixture.Asset(game, player, CardColor.Gray, requirement.Domain);
        }

        /// <summary>推进堆叠直到出现待回应请求（弃牌窗在**结算链**里下发，不在 `PlayCard` 返回前）。</summary>
        private static void PumpUntilRequest(GameInitializer game, PendingGateway gateway)
        {
            for (int i = 0; i < 40 && gateway.PendingCount == 0 && !game.StackManager.IsEmpty; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");
        }

        /// <summary>给某方补手牌（弃牌窗只有在"手牌多于要弃的张数"时才是真选择窗）。</summary>
        private static void FillHand(GameInitializer game, int player, int count, string prefix)
        {
            for (int i = 0; i < count; i++)
                game.ZoneManager.MoveToHand(
                    game.CardManager.CreateCardInstance(JzWmFixture.Probe($"{prefix}_{player}_{i}"), player), player);
        }

        /// <summary>确定性随机源：固定返回 `pick`（用于「混乱」落点）。</summary>
        private sealed class FixedIndexRandomSource : Script.Game.IRandomSource
        {
            private readonly int _pick;
            public FixedIndexRandomSource(int pick) => _pick = pick;

            public int Next(int maxExclusive) => maxExclusive <= 0 ? 0 : ((_pick % maxExclusive) + maxExclusive) % maxExclusive;
            public int Next(int minInclusive, int maxExclusive)
                => minInclusive + Next(System.Math.Max(1, maxExclusive - minInclusive));
            public void Shuffle<T>(IList<T> list) { }
        }

        private static Script.Game.IRandomSource UseFixedLanding(GameInitializer game, int index)
        {
            var original = game.TurnManager.RandomSource;
            game.TurnManager.SetRandomSource(new FixedIndexRandomSource(index));
            return original;
        }

        // ============================================================
        // D7a · XG015 雾涌海怪
        // ============================================================

        /// <summary>
        /// 卡文：「额外费用：**每有一个已毁灭的地区**，**正面打出**雾涌海怪的所需费用减少2。」
        ///
        /// 断言面＝**真实扣费差**（不读报价字段）：0／1／2 个已毁灭地区 ⇒ 实付 6／4／2。
        /// 同时钉住「正面打出」这条限定：同一批状态下**付费现身**仍是全额 6（`ExtraCost.AppliesOnCovert`
        /// 缺省 false，与 JZ033 同款；只有卡文写「打出或翻面」的 XG031 才打开现身通道）。
        /// </summary>
        [Scenario("SCN-XG015-FEE-BY-DESTROYED-AREAS")]
        public void TestXG015_正面打出按已毁灭地区数减费且付费现身不减()
        {
            for (int destroyed = 0; destroyed <= 2; destroyed++)
            {
                var game = BtFixture.Game();
                var areas = game.AreaManager.GetOrderedAreaUids();
                for (int i = 0; i < destroyed; i++) game.AreaManager.AddDestroyMark(areas[i]);
                Assert.AreEqual(destroyed, game.AreaManager.GetDestroyedAreaUids().Count,
                    $"前置：应当有 {destroyed} 个已毁灭地区");

                var card = ToHand(game, Xg015);
                PayLoyalty(game, card);
                game.PlayerManager.GrantTemporaryMana(1, 12);
                BtFixture.Action(game);

                int before = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetUid: areas[^1]), "正面打出应成功");
                int expected = 6 - 2 * destroyed;
                Assert.AreEqual(expected, before - game.PlayerManager.GetAvailableMana(1),
                    $"★{destroyed} 个已毁灭地区 ⇒ 实付 {expected}（每有一个减 2）");
                JzWmFixture.Settle(game);

                // 付费现身：同一条 `ExtraCost` 但**只有正面打出**才减 ⇒ 恒 6
                var covertGame = BtFixture.Game();
                var covertAreas = covertGame.AreaManager.GetOrderedAreaUids();
                for (int i = 0; i < destroyed; i++) covertGame.AreaManager.AddDestroyMark(covertAreas[i]);
                var covert = covertGame.CardManager.CreateCardInstance(JzWmFixture.Load("XG", Xg015), 1);
                covertGame.ZoneManager.MoveToArea(covert, covertAreas[^1], 1);
                covert.SetCovert(true);
                covertGame.PlayerManager.GrantTemporaryMana(1, 12);
                BtFixture.Action(covertGame);
                int covertBefore = covertGame.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(covertGame.TurnManager.RevealCovert(1, covert.UID), "付费现身应成功");
                Assert.AreEqual(6, covertBefore - covertGame.PlayerManager.GetAvailableMana(1),
                    $"★{destroyed} 个已毁灭地区时**付费现身**仍实付 6（卡文只写「正面打出」）");
                JzWmFixture.Settle(covertGame);
            }
        }

        /// <summary>
        /// 卡文：「混乱（该角色进入地区时，随机决定其进入哪个地区；有概率仍是原本的地区）。」
        ///
        /// 真实入场（`PlayCard` 选地区）⇒ 落点由随机源决定而不是玩家声明；原定地区不得留下这张卡。
        /// 同时验「不能被装备结附」：装备类附属以本卡为目标被拒（卡面 `Param` 为空 ⇒ 只拦装备），
        /// 而非装备类附属仍可结附（不是"全放行"/"全拦"）。
        /// </summary>
        [Scenario("SCN-XG015-CONFUSION-LANDING-AND-EQUIP-REFUSED")]
        public void TestXG015_混乱改判落点且装备结附被拒()
        {
            var game = BtFixture.Game();
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, "前置：至少两个地区才能验「改判」");
            string declared = areas[0], landed = areas[1];

            var card = ToHand(game, Xg015);
            PayLoyalty(game, card);
            game.PlayerManager.GrantTemporaryMana(1, 12);
            BtFixture.Action(game);

            var original = UseFixedLanding(game, areas.IndexOf(landed));
            try
            {
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetUid: declared), "正面打出应成功");
            }
            finally
            {
                game.TurnManager.SetRandomSource(original);
            }
            JzWmFixture.Settle(game);

            Assert.AreEqual(landed, card.ZoneDetailId,
                "★混乱：落点＝随机结果，玩家声明的地区不作数");
            Assert.IsFalse(game.ZoneManager.GetAllCardsInAreaIncludingAttached(declared).Contains(card),
                "★原定地区不得留下这张卡");

            // 装备类附属：被「不能被装备结附」拒绝
            var equipment = ToHand(game, "JC020_yinbidefeidao");
            PayLoyalty(game, equipment);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, equipment.UID, targetCardUid: card.UID),
                "★装备类附属不得结附到雾涌海怪上");
            Assert.AreEqual(CardZone.Hand, equipment.CurrentZone, "被拒后装备仍在手牌");
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "被拒后不扣费");

            // 非装备类附属：不在禁令范围内 ⇒ 仍可结附（`Param` 为空 ⇒ 只拦装备）
            var curse = ToHand(game, "JC089_duxuezuzhou");
            PayLoyalty(game, curse);
            Assert.IsTrue(game.TurnManager.PlayCard(1, curse.UID, targetCardUid: card.UID),
                "非装备附属不受「不能被装备结附」限制");
            JzWmFixture.Settle(game);
            Assert.AreEqual(card, curse.AttachedTo, "非装备附属真的结附上了");
        }

        /// <summary>
        /// 卡文：「现身触发：毁灭本地区。」
        ///
        /// 两条现身通道各验一次，且**落点由混乱改判**：
        ///  · 付费现身（`RevealCovert`）；
        ///  · 效果现身（`ActionVerb.Uncover` 的真实执行器）。
        /// 判据：「本地区」取**最终**所在地区（现身后），原地区不得被毁灭。
        /// </summary>
        [Scenario("SCN-XG015-REVEAL-DESTROYS-FINAL-AREA")]
        [Scenario("SCN-XG015-REVEAL-DESTROYS-FINAL-AREA-EFFECT")]
        public void TestXG015_两条现身通道都只毁灭最终所在地区()
        {
            foreach (bool byEffect in new[] { false, true })
            {
                var game = BtFixture.Game();
                var areas = game.AreaManager.GetOrderedAreaUids();
                string start = areas[0], final = areas[1];

                var card = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", Xg015), 1);
                game.ZoneManager.MoveToArea(card, start, 1);
                card.SetCovert(true);
                game.PlayerManager.GrantTemporaryMana(1, 12);
                BtFixture.Action(game);

                var original = UseFixedLanding(game, areas.IndexOf(final));
                try
                {
                    if (byEffect)
                    {
                        // 效果现身：同一 `ActionVerb.Uncover` 执行器（走真实 `ResolveEffect` 结算链）；
                        // 参数写「自身」＝本卡自己（与 JC041／LC002 同款写法）。
                        game.EffectEngine.ResolveEffect(new EffectData
                        {
                            EffectId = "xg015_effect_uncover",
                            Timing = EffectTiming.UncoverTrigger,
                            Actions = new Array<EffectAction>
                            {
                                new EffectAction { Verb = ActionVerb.Uncover, Args = new Array<string> { "自身" } },
                            },
                            Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        }, card, null, start);
                    }
                    else
                    {
                        Assert.IsTrue(game.TurnManager.RevealCovert(1, card.UID), "付费现身应成功");
                    }
                }
                finally
                {
                    game.TurnManager.SetRandomSource(original);
                }
                Assert.IsFalse(card.IsCovert, byEffect ? "效果现身：已翻正" : "付费现身：已翻正");
                JzWmFixture.Settle(game);

                Assert.AreEqual(final, card.ZoneDetailId, "前置：混乱把最终落点改到第二个地区");
                Assert.IsTrue(game.AreaManager.IsAreaDestroyed(final),
                    "★「毁灭本地区」＝最终所在地区（现身后），该地区必须被毁灭");
                Assert.IsFalse(game.AreaManager.IsAreaDestroyed(start),
                    "★原地区不得被毁灭（「本地区」取的是最终落点，不是翻面前的地区）");
            }
        }

        // ============================================================
        // D7b · XG025 伥鬼
        // ============================================================

        /// <summary>
        /// 卡文：「灵体」——被分配伤害时，比较**本地区**双方魔法领域图标数：
        /// 对手 &lt; 本方（含自身）⇒ **防止伤害**；相等或对手更多 ⇒ 照常受伤。
        /// 创伤不是伤害 ⇒ 灵体不防。
        ///
        /// 正例：伥鬼独自在本地区（本方 1 个领域图标，对手 0）⇒ 2 点伤害被防止、不进墓地。
        /// 反例：同地区放一个敌方带领域图标的角色（对手 1）⇒ 不防止，照常落伤害。
        /// </summary>
        [Scenario("SCN-XG025-SPIRIT-PREVENTS-DAMAGE")]
        public void TestXG025_真实灵体角色按地区领域图标防止伤害()
        {
            // ① 正例：对手 0 个领域图标 ⇒ 防止
            {
                var game = BtFixture.Game();
                var ghost = Field(game, Xg025, 1, 0);
                Assert.AreEqual(1, ghost.MagicDomains.Count, "前置：伥鬼自身带 1 个魔法领域图标");
                var enemy = Field(game, Xg025, 2, 1);   // 敌方另在别的地区，不计入本地区

                int defense = ghost.CurrentDefense;
                game.CardManager.DealDamageToInstance(ghost, defense, isTrauma: false);
                Assert.AreEqual(0, ghost.Damage,
                    "★灵体：本地区对手 0 个领域图标 < 本方 1 ⇒ 伤害被防止");
                Assert.AreEqual(CardZone.AreaZone, ghost.CurrentZone, "伤害被防止 ⇒ 不判死、不进墓地");
                Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
            }

            // ② 反例：同地区敌方有 1 个领域图标 ⇒ 不防止（相等不防）
            {
                var game = BtFixture.Game();
                var ghost = Field(game, Xg025, 1, 0);
                var enemyProbe = JzWmFixture.Probe("xg025_enemy_domain");
                enemyProbe.MagicDomains = new Array<MagicDomain> { MagicDomain.Death };
                JzWmFixture.Field(game, enemyProbe, 2, 0);

                // 抬防御力：让这次伤害**不致死**，才能读到 `Damage`（进墓地会重置实例状态）
                ghost.Grant("Attribute", "防御", 5);
                int defense = ghost.CurrentDefense;
                Assert.IsTrue(defense > 2, "前置：防御力足以承受 2 点而不死");
                game.CardManager.DealDamageToInstance(ghost, 2, isTrauma: false);
                Assert.AreEqual(2, ghost.Damage,
                    "★对手图标数 1 不小于本方 1 ⇒ 不防止，伤害照常落");
                Assert.AreEqual(CardZone.AreaZone, ghost.CurrentZone, "伤害未致命 ⇒ 仍在场");
            }

            // ③ 创伤不是伤害 ⇒ 灵体不防（先抬防御，避免创伤打满致死把计数器带走）
            {
                var game = BtFixture.Game();
                var ghost = Field(game, Xg025, 1, 0);
                ghost.Grant("Attribute", "防御", 3);
                game.CardManager.DealDamageToInstance(ghost, 1, isTrauma: true);
                Assert.AreEqual(1, ghost.Trauma, "★创伤不走灵体防止（不是伤害）");
                Assert.AreEqual(CardZone.AreaZone, ghost.CurrentZone, "创伤未致命 ⇒ 仍在场");
            }
        }

        /// <summary>
        /// 卡文：「行动1：将**相邻地区**的目标**敌方**角色移动到本地区。该能力每回合只能发动一次。
        ///        若伥鬼被**封印在角色上**，该能力也可发动。」
        ///
        /// 断言面：候选只含相邻地区的敌方角色（同地区／非相邻／本方都不入候选）；
        /// 发动后真的移动到**发动时**所在地区；同一回合第二次发动被拒（`MaxUsesPerTurn=1`）；
        /// 换版后（`VersionId` 变化）与下一回合各自恢复。
        /// </summary>
        [Scenario("SCN-XG025-ADJACENT-ENEMY-ONLY-AND-ONCE-PER-TURN")]
        public void TestXG025_只移动相邻地区敌方角色且每回合同版本一次()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var areas = game.AreaManager.GetOrderedAreaUids();

            var ghost = Field(game, Xg025, 1, 0);
            string home = ghost.ZoneDetailId;
            var adjacent = areas.First(u => u != home);
            var same = JzWmFixture.Field(game, JzWmFixture.Probe("xg025_same"), 2, 0);
            var nearby = JzWmFixture.Field(game, JzWmFixture.Probe("xg025_nearby"), 2,
                areas.IndexOf(adjacent));
            var friendlyNearby = JzWmFixture.Field(game, JzWmFixture.Probe("xg025_friendly"), 1,
                areas.IndexOf(adjacent));
            // 「次数已用尽」必须由**次数**拦住：另备两个仍然合法的相邻敌方目标，
            // 否则第一次结算把目标搬走后，"目标不再相邻"会冒充次数门禁（假红/假绿）。
            var secondTarget = JzWmFixture.Field(game, JzWmFixture.Probe("xg025_nearby2"), 2,
                areas.IndexOf(adjacent));
            var thirdTarget = JzWmFixture.Field(game, JzWmFixture.Probe("xg025_nearby3"), 2,
                areas.IndexOf(adjacent));
            game.PlayerManager.GrantTemporaryMana(1, 6);
            BtFixture.Action(game);

            OnAction(game, ghost, "XG025_2_MoveAdjacentEnemy");
            var select = gateway.PendingRequestAt(0);
            Assert.IsNotNull(select, "行动能力应下表目标窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, select.RequestKind);
            var options = select.OptionUids.ToList();
            Assert.IsTrue(options.Contains(nearby.UID), "★相邻地区的敌方角色是合法候选");
            Assert.IsFalse(options.Contains(same.UID), "★同地区角色不是「相邻地区」");
            Assert.IsFalse(options.Contains(friendlyNearby.UID), "★本方角色不是「敌方角色」");
            Assert.IsFalse(options.Contains(ghost.UID), "来源自身不在候选里");

            gateway.AnswerAt(0, nearby.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(home, nearby.ZoneDetailId, "★真的移动到发动时所在地区");

            // 同一回合第二次：被「每回合只能发动一次」拒绝
            var second = game.TurnManager.ActivateAbilityWithChoicesAsync(1, ghost.UID,
                "XG025_2_MoveAdjacentEnemy", secondTarget.UID, -1);
            Assert.IsTrue(second.IsCompleted, "门禁应在开窗前拒绝（不挂起）");
            Assert.IsFalse(second.Result, "★同一回合同一版本只能发动一次");
            Assert.IsNull(gateway.PendingRequestAt(0), "被拒时不弹窗");

            // 下一回合：恢复（真实回合推进 ⇒ 计数在重置步骤清空）
            game.TurnManager.NextTurn();
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 6);
            _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, ghost.UID,
                "XG025_2_MoveAdjacentEnemy", thirdTarget.UID, -1);
            Assert.IsTrue(game.StackManager.Entries.Any(e =>
                    e.EffectDataEffect?.EffectId == "XG025_2_MoveAdjacentEnemy"),
                "★下一回合恢复可发动（目标已给定 ⇒ 直接入栈，不再弹取目标窗）");
            JzWmFixture.Settle(game);
        }

        /// <summary>走真实激活入口；底层 Task 会挂起，故不能 `GetResult()`，只丢弃并 pump。</summary>
        private static void OnAction(GameInitializer game, CardInstance source, string effectId)
            => _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, effectId, null, -1);

        // ============================================================
        // D8 · XG018 欧米伽小姐 / XG043 暗夜密谋
        // ============================================================

        /// <summary>
        /// 卡文：「持续：你可以从**本方资产区**中打出**声望角色**牌，就如同其在你手中一样。」
        ///
        /// 断言面（全部真实卡）：
        ///  · 服务端投影把这张资产区里的真实声望角色列进 `AssetPlayUids`（**可见入口**；
        ///    对手那一份投影不得列出，因为许可只给控制者）；
        ///  · 实付＝印刷费用（「就如同其在你手中一样」），落点＝玩家声明的地区；
        ///  · 合法打出时「强制触发：当你打出一张声望角色牌时，在**双方秘社**上各放置一个【暴露】」。
        /// </summary>
        [Scenario("SCN-XG018-ASSET-REAL-RENOWN-PLAY")]
        public void TestXG018_资产区真实声望角色按印刷费用打出且双方各加暴露()
        {
            var game = BtFixture.Game();
            Field(game, "XG018_oumigaxiaojie", 1, 0);

            var monk = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC076_wudaosengren"), 1);
            game.ZoneManager.MoveToAsset(monk, 1);
            PayLoyalty(game, monk);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            BtFixture.Action(game);
            Assert.AreEqual(3, monk.PlayerTemplate.Cost, "前置：印刷费用 3");

            // 可见入口：本方投影列出、对手投影不列
            var mine = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, 1);
            var theirs = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, 2);
            Assert.IsTrue(mine.AssetPlayUids.Contains(monk.UID),
                "★本方投影必须把资产区里的声望角色列为可打出（客户端才看得到入口）");
            Assert.IsFalse(theirs.AssetPlayUids.Contains(monk.UID),
                "对手投影不得列出（许可只给该能力控制者）");

            // 用**临时费用**读实付：这张牌此刻正躺在资产区，本身就算一份"可用费用"来源
            // ⇒ 打出后它离开资产区，`GetAvailableMana` 会额外少 1（那是它自己的贡献，不是卡的费用）。
            int before = game.PlayerManager.GetTemporaryMana(1);
            int exp1 = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
            int exp2 = CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed);
            string area = JzWmFixture.Area(game, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, monk.UID, targetUid: area), "★从资产区真实打出");
            JzWmFixture.Settle(game);

            Assert.AreEqual(3, before - game.PlayerManager.GetTemporaryMana(1),
                "★「就如同其在你手中一样」⇒ 实付印刷费用 3");
            Assert.AreEqual(CardZone.AreaZone, monk.CurrentZone, "真的落地");
            Assert.AreEqual(area, monk.ZoneDetailId, "落点＝玩家声明的地区");
            Assert.AreEqual(exp1 + 1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed),
                "★本方秘社 +1【暴露】");
            Assert.AreEqual(exp2 + 1, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed),
                "★对手秘社也 +1【暴露】（卡文是「双方秘社**各**一个」）");
        }

        /// <summary>
        /// 同一条许可的两条反例，缺一不可：
        ///  · 资产区里的**非声望**角色 ⇒ 无许可（许可不是「资产区全放行」）；
        ///  · 来源离场 ⇒ 许可立即撤销。
        /// </summary>
        [Scenario("SCN-XG018-ASSET-PERMISSION-SCOPE")]
        public void TestXG018_许可只覆盖声望角色且来源离场即撤权()
        {
            var game = BtFixture.Game();
            var omega = Field(game, "XG018_oumigaxiaojie", 1, 0);

            var plain = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC125_wuzhiluren"), 1);
            game.ZoneManager.MoveToAsset(plain, 1);
            PayLoyalty(game, plain);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            BtFixture.Action(game);
            Assert.IsFalse(plain.HasActiveKeyword("声望"), "前置：这张确实不是声望角色");
            Assert.IsFalse(game.EffectEngine.HasPlaySourcePermission(plain, 1),
                "★非声望角色不获许可");
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, plain.UID, targetUid: JzWmFixture.Area(game, 0)),
                "被拒：非声望角色不能从资产区打出");
            Assert.AreEqual(CardZone.AssetZone, plain.CurrentZone);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "被拒不扣费");

            // 来源离场 ⇒ 撤权
            var monk = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC076_wudaosengren"), 1);
            game.ZoneManager.MoveToAsset(monk, 1);
            PayLoyalty(game, monk);
            Assert.IsTrue(game.EffectEngine.HasPlaySourcePermission(monk, 1), "前置：有来源时获许可");
            game.ZoneManager.MoveToGraveyard(omega, 1);
            Assert.IsFalse(game.EffectEngine.HasPlaySourcePermission(monk, 1),
                "★来源离场 ⇒ 资产区许可立即撤销");
            mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, monk.UID, targetUid: JzWmFixture.Area(game, 0)));
            Assert.AreEqual(CardZone.AssetZone, monk.CurrentZone);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "被拒不扣费");
        }

        /// <summary>
        /// 卡文：「行动：目标玩家弃两张手牌。」
        ///
        /// 分席：弃牌窗必须发给**目标玩家本人**（他自己选两张），不是打出的那一方。
        /// 自己与对手各作正例（卡文只写「目标玩家」⇒ 含自己）。
        /// </summary>
        [Scenario("SCN-XG043-TARGET-PLAYER-SEATS")]
        public void TestXG043_弃牌窗按目标玩家分席且自己可为目标()
        {
            foreach (int target in new[] { 2, 1 })
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var spell = ToHand(game, "XG043_anyemimou");
                PayLoyalty(game, spell);
                game.PlayerManager.GrantTemporaryMana(1, 10);
                BtFixture.Action(game);

                // 「手里正好只有要弃的张数」时引擎直接钦定、不开窗 ⇒ 必须多给一张才是真选择窗
                FillHand(game, target, 3, "xg043_fill");
                Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.Hand, target).Count > 2,
                    "前置：弃牌方手里多于两张");

                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetPlayerId: target),
                    $"目标玩家 {target}：事务牌应能打出");
                // 基线取在**打出之后**：目标是自己时，本卡离开手牌那 1 张不是「弃牌」
                int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, target).Count;
                // 弃牌是**逐张**询问（`SelectHandCard` × 2）：先推进到第一个窗
                PumpUntilRequest(game, gateway);
                var discard = gateway.PendingRequestAt(0);
                Assert.IsNotNull(discard, "★必须弹弃牌窗");
                Assert.AreEqual(target, discard.PlayerId,
                    $"★分席：弃牌窗发给目标玩家 {target}（不是打出的玩家 1）");
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, discard.RequestKind,
                    "逐张自选（卡文「弃两张」＝两张各选一次）");
                gateway.AnswerAt(0, discard.OptionUids[0]);
                var second = gateway.PendingRequestAt(0);
                Assert.IsNotNull(second, "★第二张同样要问");
                Assert.AreEqual(target, second.PlayerId, "两张都由目标玩家自己选");
                gateway.AnswerAt(0, second.OptionUids[0]);
                JzWmFixture.Settle(game);

                Assert.AreEqual(handBefore - 2,
                    game.ZoneManager.GetZoneCards(CardZone.Hand, target).Count,
                    "目标玩家恰好弃两张");
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务牌结算后入墓");
            }
        }

        /// <summary>
        /// 同一张卡的两条边界：
        ///  · 有【暴露】时「非资产」成立 ⇒ **不能建立资产**，但**仍可依法打出**（A11 裁定：只修饰紧邻词条）；
        ///  · 弃牌窗被**合法取消** ⇒ 不崩、不乱弃，事务牌照常结算完。
        /// </summary>
        [Scenario("SCN-XG043-EXPOSED-BLOCKS-ASSET-AND-CANCEL")]
        public void TestXG043_有暴露挡建立资产但仍可打出且取消不乱弃()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            var spell = ToHand(game, "XG043_anyemimou");
            PayLoyalty(game, spell);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            BtFixture.Action(game);

            Assert.IsTrue(spell.HasActiveKeyword("非资产") || game.EffectEngine.EvaluatePrereq(spell,
                    spell.PlayerTemplate.EffectDataList.First(e => e.EffectId == "XG043_1_NonAssetIfExposed")),
                "前置：有【暴露】⇒ 本卡是非资产");
            Assert.IsFalse(game.TurnManager.EstablishAsset(1, spell.UID),
                "★【暴露】非资产 ⇒ 不能建立资产");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone);

            FillHand(game, 2, 3, "xg043_cancel");
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count;
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetPlayerId: 2),
                "★「【暴露】」只修饰紧邻的「非资产」⇒ 仍可依法打出");
            PumpUntilRequest(game, gateway);
            Assert.IsNotNull(gateway.PendingRequestAt(0), "应有弃牌窗");
            gateway.CancelAt(0);
            JzWmFixture.Settle(game);

            Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count,
                "★取消弃牌窗 ⇒ 一张都不弃（不代玩家选）");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务牌照常结算完入墓");
            Assert.IsTrue(game.StackManager.IsEmpty, "取消后堆叠清空");
        }

        [Scenario("SCN-XG021-ATTACHMENT-ACTIVATION-BY-CONTROLLER")]
        public void TestXG021_附属换操控者后由新操控者发动()
        {
            var game = BtFixture.Game();
            var plan = BtFixture.Hand(game, "XG021_jihuahuanyingyingxiong", 2);
            var originalHost = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            game.ZoneManager.AttachAndRegister(plan, originalHost);
            var monk = BtFixture.Hand(game, "JC076_wudaosengren");
            game.ZoneManager.MoveToDeckTop(monk, 1);
            game.ZoneManager.ChangeController(plan, 1);
            game.CardManager.AddCounter(plan, "推进标志", 4);
            Assert.AreEqual(2, plan.OwnerId);
            Assert.AreEqual(1, plan.ControllerId);
            Assert.AreEqual(originalHost, plan.AttachedTo);
            const string effectId = "XG021_4_SacrificeSearchRenown";
            var ability = BtFixture.Effect(plan, effectId);

            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(ActivateEligibility.CanActivateEffect(plan, ability, game.TurnManager,
                game.PlayerManager, game.CardManager, 2), "拥有者没有操控权，自己的行动步骤也不能发动");
            Assert.IsFalse(game.TurnManager.ActivateAbilityWithChoicesAsync(2, plan.UID, effectId, null, -1)
                .GetAwaiter().GetResult());
            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone);

            BtFixture.Action(game);
            Assert.IsTrue(ActivateEligibility.CheckActivateEffect(plan, ability, game.TurnManager,
                game.PlayerManager, game.CardManager, out var reason, 1), $"新操控者可以发动附属的普通能力：{reason}");
            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, plan.UID, effectId, null, -1)
                .GetAwaiter().GetResult());
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Contains(plan));
            Assert.AreEqual(1, game.StackManager.Top.ControllerId);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, monk.CurrentZone, "新操控者从自己的牌库检索并置入场上");
        }

        // ============================================================
        // D9 · XG039 驻唱歌手
        // ============================================================

        /// <summary>
        /// 卡文：「每个回合中你所**打出或付费翻面**的第一张**印刷费用大于或等于6**的牌，其所需费用减少2。」
        ///
        /// 两条支付通道共用**同一份**首次资格（`CostScope="打出,现身"` ＋ 同一个 `ConsumedTurn`）：
        ///  · 顺序 A：先打出（实付 4）⇒ 再付费现身（实付 6，无减免）；
        ///  · 顺序 B：先付费现身（实付 4）⇒ 再打出（实付 6）；
        ///  · 印刷费用 &lt; 6 的牌**不消费**资格（之后 6 费牌仍享减免）。
        /// </summary>
        [Scenario("SCN-XG039-TWO-CHANNELS-SHARE-FIRST-QUALIFICATION")]
        public void TestXG039_打出与付费现身共用首次资格且两种顺序()
        {
            foreach (bool playFirst in new[] { true, false })
            {
                var game = BtFixture.Game();
                Field(game, "XG039_zhuchanggeshou", 1, 0);
                game.PlayerManager.GrantTemporaryMana(1, 20);
                BtFixture.Action(game);

                var playable = ToHand(game, "WM006_alansituomanv30");
                PayLoyalty(game, playable);
                var covert = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM006_alansituomanv30"), 1);
                game.ZoneManager.MoveToArea(covert, JzWmFixture.Area(game, 1), 1);
                covert.SetCovert(true);
                Assert.AreEqual(6, covert.PlayerTemplate.Cost, "前置：印刷费用 6");

                if (playFirst)
                {
                    int before = game.PlayerManager.GetAvailableMana(1);
                    Assert.IsTrue(game.TurnManager.PlayCard(1, playable.UID, JzWmFixture.Area(game, 0)));
                    Assert.AreEqual(4, before - game.PlayerManager.GetAvailableMana(1),
                        "★顺序 A①：打出 6 费牌实付 4（减 2）");
                    JzWmFixture.Settle(game);

                    before = game.PlayerManager.GetAvailableMana(1);
                    Assert.IsTrue(game.TurnManager.RevealCovert(1, covert.UID));
                    Assert.AreEqual(6, before - game.PlayerManager.GetAvailableMana(1),
                        "★顺序 A②：同一回合的付费现身不再减（首次资格已被打出用掉）");
                    JzWmFixture.Settle(game);
                }
                else
                {
                    int before = game.PlayerManager.GetAvailableMana(1);
                    Assert.IsTrue(game.TurnManager.RevealCovert(1, covert.UID));
                    Assert.AreEqual(4, before - game.PlayerManager.GetAvailableMana(1),
                        "★顺序 B①：付费现身 6 费实付 4（减 2）");
                    JzWmFixture.Settle(game);

                    before = game.PlayerManager.GetAvailableMana(1);
                    Assert.IsTrue(game.TurnManager.PlayCard(1, playable.UID, JzWmFixture.Area(game, 0)));
                    Assert.AreEqual(6, before - game.PlayerManager.GetAvailableMana(1),
                        "★顺序 B②：同一回合的打出不再减（首次资格已被现身用掉）");
                    JzWmFixture.Settle(game);
                }
            }
        }

        /// <summary>
        /// 低费牌打出后，首张合格牌仍享优惠，并消耗打出与现身共享的资格。
        /// </summary>
        [Scenario("SCN-XG039-FILTER-AND-RECOVERY")]
        public void TestXG039_低费不消费且合格打出后现身实付全额()
        {
            var game = BtFixture.Game();
            Field(game, "XG039_zhuchanggeshou", 1, 0);
            game.PlayerManager.GrantTemporaryMana(1, 20);
            var small = ToHand(game, "XG043_anyemimou");
            PayLoyalty(game, small);
            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, small.UID, targetPlayerId: 2));
            Assert.AreEqual(3, before - game.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(game);

            var large = ToHand(game, "WM006_alansituomanv30");
            PayLoyalty(game, large);
            before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, large.UID, JzWmFixture.Area(game)));
            Assert.AreEqual(4, before - game.PlayerManager.GetAvailableMana(1), "低费打出后，首张合格牌仍减2");
            JzWmFixture.Settle(game);

            var hidden = ToHand(game, "WM006_alansituomanv30");
            game.ZoneManager.MoveToArea(hidden, JzWmFixture.Area(game, 1), 1);
            hidden.SetCovert(true);
            before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, hidden.UID));
            Assert.AreEqual(6, before - game.PlayerManager.GetAvailableMana(1), "打出消费后，付费现身恢复全额");
            JzWmFixture.Settle(game);
        }

        [Scenario("SCN-XG039-FREE-PLAY-CONSUMES-AND-RECOVERS")]
        public void TestXG039_免费打出消费资格且下回合恢复()
        {
            var game = BtFixture.Game();
            var singer = Field(game, "XG039_zhuchanggeshou", 1, 0);
            game.PlayerManager.GrantTemporaryMana(1, 30);
            BtFixture.Action(game);

            // ② 免费打出 6 费牌：仍然消费资格
            var free = ToHand(game, "WM006_alansituomanv30");
            PayLoyalty(game, free);
            Assert.IsTrue(game.TurnManager.PlayCard(1, free.UID, JzWmFixture.Area(game, 0), freePlay: true));
            JzWmFixture.Settle(game);

            var after = ToHand(game, "WM006_alansituomanv30");
            PayLoyalty(game, after);
            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, after.UID, JzWmFixture.Area(game, 0)));
            Assert.AreEqual(6, before - game.PlayerManager.GetAvailableMana(1),
                "★免费打出也消费了首次资格 ⇒ 本回合后续 6 费牌全额");
            JzWmFixture.Settle(game);

            // ③ 下一回合恢复（真实回合推进）
            game.TurnManager.NextTurn();
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            var next = ToHand(game, "WM006_alansituomanv30");
            PayLoyalty(game, next);
            before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, next.UID, JzWmFixture.Area(game, 0)));
            Assert.AreEqual(4, before - game.PlayerManager.GetAvailableMana(1),
                "★下一回合恢复：又是第一张 ⇒ 实付 4");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, singer.CurrentZone, "来源仍在场（减免不是一次性的）");
        }
    }
}
