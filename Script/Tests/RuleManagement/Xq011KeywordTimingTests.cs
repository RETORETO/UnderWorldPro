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
    /// 【V01·2026-11-16 第四轮】XQ011 的两个关键词**按时机兑现**的消费者证据。
    ///
    /// <para>**为什么要有这个套件**：`RuleManagementScenarioGapTests.TestXQ011_撤回与杀伤在压制层生效`
    /// 只证明了「卡声明了〈撤回〉、属性里读得到〈杀伤1〉、压制能改当前状态」——
    /// 它**没有**让卡真的经历一次「地区被赢取」或「参与战斗对抗」。于是承诺里写的
    /// 「按关键词时机生效」「杀伤按关键词时机结算」这两句，此前没有任何断言碰到消费者：
    /// `AreaManager.HasWithdraw`（撤回→回手）与 `CombatManager.KillBonus`（杀伤→可分配伤害）。
    /// 若这两个消费者改坏了，那个用例照样全绿。</para>
    ///
    /// <para>**本套件补的就是消费者那一段**，且每条正例都配一条"不该兑现"的反例：
    /// ① 赢取地区 → 撤回回 OWNER 手牌（对照：区内无撤回的卡照常回牌库底）；
    /// ② 撤回被压制 → **不**回手（证明消费者读的是**当前**有效关键词，不是印刷词条）；
    /// ③ 参与战斗并获胜 → 可分配伤害 3+1（走真战斗窗口读 `diff`）；
    /// ④ 已横置／不在该地区 → **不加**（证明加的是"参与了战斗"的那一张，不是"地区里有这张卡"）。</para>
    ///
    /// <para>**不断言私有字段、不读日志**：撤回看 `CurrentZone`，杀伤看战斗窗口真正拿到的 `diff`。</para>
    /// </summary>
    public class Xq011KeywordTimingTests : TestRunner
    {
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";
        private const string Eliz = "XQ011_yilishabaizhigengniao";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261116 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(XqDir + file + ".tres");
            Assert.IsNotNull(tmpl, "应能加载模板：" + file);
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, int defense = 1)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = defense,
            };
            t._effectsInjected = true;
            return t;
        }

        /// <summary>
        /// 放到争夺区。**显式竖置**：XQ011 自己的 `OnMove` 触发「你可以将其横置」在无网关的 headless 下
        /// 可能已被结算（横置自己），那会让③④测到"没参与"，所以每条用例开头都复位并断言前置。
        /// </summary>
        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            c.SetTapped(false);
            return c;
        }

        /// <summary>
        /// 用调试入口跑一次**战斗对抗获胜**（基础获胜点数固定 3），返回战斗窗口实际拿到的 `diff`
        /// （＝基础点数 ＋ 杀伤加成）。窗口一开就关，模拟"玩家分完伤害"。
        /// </summary>
        private static int StrengthDiff(GameInitializer game, int areaNo)
        {
            int captured = -1;
            void Handler(CombatManager.CombatType type, int winner, int diff, int no, System.Action onResolved)
            {
                captured = diff;
                onResolved?.Invoke();
            }
            game.CombatManager.OnCombatWindowRequired += Handler;
            try
            {
                game.CombatManager.ResolveCombatFromDebug(CombatManager.CombatType.Strength, areaNo, 1, 3);
            }
            finally
            {
                game.CombatManager.OnCombatWindowRequired -= Handler;
            }
            return captured;
        }

        // ==================== ① 撤回：真的在"地区被赢取"时兑现 ====================

        /// <summary>
        /// 【SCN-XQ011-KW-WITHDRAW-TIMING】卡文〈撤回〉的兑现时机＝**一个地区被赢取时**：
        /// 拥有撤回的角色回到 OWNER 手牌，而不是随其余卡归牌库底。
        ///
        /// 反例成对：同地区放一张**无撤回**的探针，它必须照常进牌库底 ——
        /// 否则"所有卡都回手"也能让本用例绿。
        /// </summary>
        [Scenario("SCN-XQ011-KW-WITHDRAW-TIMING")]
        public void TestXQ011_赢取地区时撤回兑现回手()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var eliz = OnField(game, Load(Eliz), 1, area);
            var plain = OnField(game, Probe("T_xq011_wd_plain"), 1, area);

            Assert.IsTrue(eliz.HasActiveKeyword("撤回"), "前置：当前具有【撤回】（否则本用例测的是别的东西）");
            Assert.AreEqual(CardZone.AreaZone, eliz.CurrentZone, "前置：在争夺区");

            game.AreaManager.ResolveAreaWon(area, 2);   // 对手赢取该地区

            Assert.AreEqual(CardZone.Hand, eliz.CurrentZone,
                "★撤回按关键词时机兑现：地区被赢取 ⇒ 回 OWNER 手牌");
            Assert.AreEqual(1, eliz.OwnerId, "回到的是**拥有者**手牌");
            Assert.AreEqual(CardZone.Deck, plain.CurrentZone,
                "对照：同地区无【撤回】的卡照常归牌库底（差异只能来自撤回本身）");
        }

        /// <summary>
        /// 【SCN-XQ011-KW-WITHDRAW-SUPPRESSED】撤回被压制（当前无效）时**不得**兑现：
        /// 同一张卡、同一个时机，只因当前没有有效〈撤回〉，就必须走普通归位（牌库底）。
        ///
        /// 这条同时把消费者钉在 `HasActiveKeyword` 上：若 `AreaManager.HasWithdraw` 被改成读
        /// 印刷词条（`HasInherentKeyword`），压制后仍回手 ⇒ 本条立刻红。
        /// </summary>
        [Scenario("SCN-XQ011-KW-WITHDRAW-SUPPRESSED")]
        public void TestXQ011_撤回被压制时不兑现()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var eliz = OnField(game, Load(Eliz), 1, area);

            eliz.SuppressKeyword("撤回", true);
            Assert.IsFalse(eliz.HasActiveKeyword("撤回"), "前置：当前【撤回】已被压制");

            game.AreaManager.ResolveAreaWon(area, 2);

            Assert.AreEqual(CardZone.Deck, eliz.CurrentZone,
                "★当前没有有效【撤回】⇒ 不兑现，按普通归位进牌库底（读印刷词条会误判为回手）");
        }

        // ==================== ② 杀伤1：真的进"可分配伤害" ====================

        /// <summary>
        /// 【SCN-XQ011-KW-KILL1-COMBAT】卡文〈杀伤1〉的兑现时机＝**参与战斗对抗并获胜**：
        /// 该次战斗的**可分配伤害**在基础点数之上 +1。
        ///
        /// 判据取真战斗窗口收到的 `diff`（基础 3 → 4），不是读属性值：
        /// 属性读得到 1 ≠ 消费者把它加进去了。
        /// </summary>
        [Scenario("SCN-XQ011-KW-KILL1-COMBAT")]
        public void TestXQ011_杀伤1参与战斗时增加可分配伤害()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var eliz = OnField(game, Load(Eliz), 1, area);

            Assert.AreEqual(1, eliz.GetAttribute("杀伤"), "前置：当前具有【杀伤1】（属性通道，值＝1）");
            Assert.IsFalse(eliz.IsTapped, "前置：竖置（横置＝不提供能力值＝没参与）");

            Assert.AreEqual(4, StrengthDiff(game, 1),
                "★杀伤按关键词时机结算：本方参战并获胜 ⇒ 可分配伤害 3+1");
        }

        /// <summary>
        /// 【SCN-XQ011-KW-KILL1-NOT-PARTICIPATING】没参与这次战斗对抗就不加：
        /// ① 已横置（不提供能力值 ⇒ 没参与）；② 人在别的地区。
        ///
        /// 这两条反例合起来把"加的是**参与了战斗的那一张**"与"加的是**地区里有这张卡**"区分开：
        /// 旧实现（只看控制者＋是角色）在①下会读到 4。
        /// </summary>
        [Scenario("SCN-XQ011-KW-KILL1-NOT-PARTICIPATING")]
        public void TestXQ011_未参与战斗时不加伤害()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var eliz = OnField(game, Load(Eliz), 1, areas[0]);
            Assert.AreEqual(4, StrengthDiff(game, 1), "正对照：竖置在场 ⇒ 4（先证明加成确实来自本卡）");

            eliz.SetTapped(true);
            Assert.AreEqual(3, StrengthDiff(game, 1),
                "★已横置 ⇒ 不提供战力 ⇒ 未参与 ⇒ 杀伤不加（旧实现只看控制者+角色，这里会读到 4）");

            eliz.SetTapped(false);
            game.ZoneManager.MoveToArea(eliz, areas[1], 1);
            eliz.SetTapped(false);
            Assert.AreEqual(3, StrengthDiff(game, 1),
                "★人在别的地区 ⇒ 没参与这次的对抗 ⇒ 不加（加成按**对抗所在地区**算）");
        }
    }
}
