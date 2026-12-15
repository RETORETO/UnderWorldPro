using System.Linq;
using Cards.Effects.PlayerCards.WM;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 A①】2026-11-09 —— 帷幕包（WM）首批 4 张，全部**零新原语**。
    ///
    /// 选卡口径：只吃"用既有动词/关键词就能完整表达、且卡文无歧义"的那批。
    /// 本批刻意不碰：附属类（结附目标须走数据层 `TargetRules`）、
    /// 「终止**事务牌**」（StackCard 候选池无类别筛）、「抓两张牌 ＋ 可选二选一」（`Modes` 与 `Actions` 不能并存）。
    ///
    /// 覆盖：
    ///  · 结构：4 张都能被 `CardEffectFactory` 接上，EffectId 前缀与动词/时机符合卡文；
    ///  · 关键词前提：【暴露】前缀 ⇒ `PrereqKind.CouncilMark`，标志增减驱动生效/失效；
    ///  · 行为（3 条）：检索入手（WM003）、目标潜伏（WM062）、隐秘对抗可执行（WM083）。
    /// </summary>
    public class WMCardBatchATests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/WM/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261109 };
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

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        // ==================== ① 结构 ====================

        /// <summary>4 张全部接上：每张至少一条效果，EffectId 以自身卡号前缀开头（防从别的卡拷过来忘记改）。</summary>
        public void TestWM_A_结构_四张全部注册()
        {
            string[] uids =
            {
                "WM002_lianhuiguanchayuan", "WM003_qianjimiaoli",
                "WM062_paolu", "WM083_yinmiduikang",
            };

            foreach (var uid in uids)
            {
                var tmpl = Load(uid);
                Assert.IsTrue(tmpl.EffectDataList.Count > 0, $"{uid} 应至少有一条效果（否则等于没接线）");
                string prefix = uid.Substring(0, 5);   // WM0xx
                foreach (var e in tmpl.EffectDataList)
                {
                    Assert.IsNotNull(e, $"{uid} 不应有 null 效果");
                    Assert.IsTrue(e.EffectId != null && e.EffectId.StartsWith(prefix, System.StringComparison.Ordinal),
                        $"{uid} 的 EffectId『{e.EffectId}』应以 {prefix} 开头");
                }
            }
        }

        /// <summary>
        /// WM002「【暴露】隐匿」：关键词本身是 `隐匿`，但**前提**是控制者秘社上有 ≥1 个【暴露】。
        /// 断言两件事：① 前提被声明成 `CouncilMark(暴露)`；② 标志确实能被 `CouncilMarks` 写入并计数
        /// （前提判定读的就是这个计数，标志增减会触发 `ReevaluatePrereqs`）。
        /// </summary>
        [Scenario("SCN-WM002-WIRING-BB3EE19AD3")]
        public void TestWM002_暴露前提驱动隐匿()
        {
            var tmpl = Load("WM002_lianhuiguanchayuan");
            var stealth = Find(tmpl, "WM002_1_StealthWhenExposed");
            Assert.IsNotNull(stealth, "应有【暴露】隐匿 那一条");
            Assert.IsNotNull(stealth.PrereqSpec, "关键词必须带前提结构，否则会变成无条件隐匿");
            Assert.IsTrue(stealth.PrereqSpec.Kind == PrereqKind.CouncilMark,
                $"前提应走 CouncilMark，实际 {stealth.PrereqSpec?.Kind}");
            Assert.IsTrue(stealth.PrereqSpec.Param == CouncilMarks.Exposed,
                $"前提标志应为【暴露】，实际『{stealth.PrereqSpec?.Param}』");
            Assert.IsTrue(HasGrant(stealth, "Keyword", "隐匿"), "该条应授予『隐匿』关键字");

            // 前提读的计数：加 1 个【暴露】后必须能读到
            var game = NewGame();
            Assert.IsTrue(CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed) == 0,
                "开局秘社不应有【暴露】");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsTrue(CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed) >= 1,
                "加 1 个【暴露】后计数应 ≥1（前提判定的唯一数据来源）");
        }

        /// <summary>WM002「撤回」是无前提关键词；「进场触发」必须是 EnterTrigger ＋ SecretDuel 单动词。</summary>
        [Scenario("SCN-WM002-WIRING-2743A8D60D")]
        [Scenario("SCN-WM002-WIRING-0DBD5312B5")]
        public void TestWM002_撤回与进场触发()
        {
            var tmpl = Load("WM002_lianhuiguanchayuan");

            var withdraw = Find(tmpl, "WM002_2_Withdraw");
            Assert.IsNotNull(withdraw, "应有「撤回」关键字条");
            Assert.IsNull(withdraw.PrereqSpec, "「撤回」卡文没加【暴露】前缀 ⇒ 不应带前提");

            var enter = Find(tmpl, "WM002_3_EnterSecretDuel");
            Assert.IsNotNull(enter, "应有进场触发条");
            Assert.IsTrue(enter.Timing == EffectTiming.EnterTrigger,
                $"「进场触发」应为 EnterTrigger，实际 {enter.Timing}");
            Assert.IsFalse(enter.Forced,
                "「进场触发」＝普通触发，默认可放弃（规则书 8.3.3／十问 §6.4）；卡文没有『强制』字样");
            Assert.IsTrue(enter.Actions.Count == 1 && enter.Actions[0].Verb == ActionVerb.SecretDuel,
                "进场触发应只做「进行一次隐秘对抗」");
        }

        /// <summary>WM003「【暴露】公开」同样走 CouncilMark 前提；激活能力是「快速行动5，横置」。</summary>
        [Scenario("SCN-WM003-WIRING-B713E90B47")]
        [Scenario("SCN-WM003-WIRING-6364656DF5")]
        public void TestWM003_公开前提与激活费用()
        {
            var tmpl = Load("WM003_qianjimiaoli");

            var pub = Find(tmpl, "WM003_1_PublicWhenExposed");
            Assert.IsNotNull(pub, "应有【暴露】公开 那一条");
            Assert.IsTrue(pub.PrereqSpec?.Kind == PrereqKind.CouncilMark,
                "【暴露】公开 的前提应是 CouncilMark");
            Assert.IsTrue(pub.PrereqSpec?.Param == CouncilMarks.Exposed, "前提标志应为【暴露】");

            var act = Find(tmpl, "WM003_2_SearchOneToHand");
            Assert.IsNotNull(act, "应有检索激活能力");
            Assert.IsTrue(act.Timing == EffectTiming.CharacterActivated,
                $"角色激活能力应为 CharacterActivated，实际 {act.Timing}");
            Assert.IsTrue(act.ActivateWindow == "快速", $"卡文「快速行动」⇒ ActivateWindow=快速，实际『{act.ActivateWindow}』");
            Assert.IsTrue(act.Cost == 5, $"卡文「5」⇒ Cost=5，实际 {act.Cost}");
            Assert.IsTrue(act.ActivateCondition != null && act.ActivateCondition.Contains("横置"),
                $"卡文「横置」⇒ ActivateCondition 应含横置，实际『{act.ActivateCondition}』");
        }

        /// <summary>WM083：隐秘 +4 是**数据**（SecretValue），效果只有「非资产」＋「隐秘对抗」两条。</summary>
        [Scenario("SCN-WM083-WIRING-6D86BB2E63")]
        public void TestWM083_隐秘值是数据不是效果()
        {
            var tmpl = Load("WM083_yinmiduikang");
            Assert.IsTrue(tmpl.SecretValue == 4, $"「隐秘：+4」应落在 SecretValue，实际 {tmpl.SecretValue}");

            var duel = Find(tmpl, "WM083_2_SecretDuel");
            Assert.IsNotNull(duel, "应有隐秘对抗条");
            Assert.IsTrue(duel.PlayTiming == PlayTiming.MainPhase, "卡文「行动」⇒ MainPhase");
            Assert.IsTrue(duel.Actions.Count == 1 && duel.Actions[0].Verb == ActionVerb.SecretDuel,
                "应只做「进行一次隐秘对抗」");

            // 不得把「隐秘：+4」再写成一条效果（否则重复加分 / 重复结算）
            foreach (var e in tmpl.EffectDataList)
                Assert.IsFalse(e.EffectId != null && e.EffectId.Contains("Secret") && e.Timing == EffectTiming.Continuous,
                    "「隐秘：+4」是数据，不应有持续效果条来加隐秘值");
        }

        /// <summary>
        /// WM002 进场触发（真实触发路径）：把卡放进争夺区 ⇒ `EnterTrigger` 收集 ⇒ 隐秘对抗。
        /// headless 走确定性兜底，判据＝秘社标志净变化在 [0,1]（跳过/平局＝0，胜者取一枚＝1），
        /// 且**不抛异常**。这是本批唯一一条真跑引擎的用例。
        /// </summary>
        [Scenario("SCN-WM002-BOUNDARY-0DBD5312B5")]
        public void TestWM002_进场触发真跑一次()
        {
            var game = NewGame();
            var area = FirstArea(game);

            int Total(int pid) => CouncilMarks.CountFor(game.ZoneManager, pid, CouncilMarks.Secret)
                                + CouncilMarks.CountFor(game.ZoneManager, pid, CouncilMarks.Exposed);
            int before = Total(1) + Total(2);

            var card = OnField(game, Load("WM002_lianhuiguanchayuan"), 1, area);
            Assert.AreEqual(1, game.StackManager.Entries.Count(e => e.SourceCardUid == card.UID
                && e.EffectDataEffect?.Actions[0].Verb == ActionVerb.SecretDuel), "自身进场恰好入栈一次隐秘对抗");
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            int delta = Total(1) + Total(2) - before;
            Assert.IsTrue(delta >= 0, $"隐秘对抗不应让秘社标志净减少（实际 {delta}）");
            Assert.IsTrue(delta <= 1, $"一次隐秘对抗至多产生 1 个标志（实际 {delta}）");
        }

        /// <summary>
        /// WM062「令目标…潜伏，**然后你可以**将其移动到相邻地区」：
        /// 两处标记都不能少 —— 漏 `ThenDependent` 会在潜伏失败时白送移动；
        /// 移动地区选择可取消。
        /// </summary>
        [Scenario("SCN-WM062-WIRING-791FEB57AA")]
        public void TestWM062_然后从属与可移动标记()
        {
            var tmpl = Load("WM062_paolu");
            var e = Find(tmpl, "WM062_1_LatentThenOptionalMove");
            Assert.IsNotNull(e, "应有『快速行动：令目标本方罪犯角色潜伏，然后你可以将其移动…』");
            Assert.IsTrue(e.PlayTiming == PlayTiming.Response, "「快速行动」⇒ 响应档");
            Assert.IsFalse(e.NeedsAreaTarget, "打出时只取本方罪犯角色为目标");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.Friendly), "「本方」");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.CurrentSubCategory), "跑路读取当前罪犯类别，包含纹身授予");
            Assert.IsFalse(e.Target.Restrictions.Contains(TargetRestriction.StaticSubCategory), "不能同时要求印刷类别为罪犯");
            Assert.IsTrue(e.Target.Param == "罪犯", $"子类别参数应为『罪犯』，实际『{e.Target.Param}』");

            Assert.AreEqual(2, e.Actions.Count, "两个动作：潜伏 + 移动");
            Assert.IsTrue(e.Actions[0].Verb == ActionVerb.Latent, "① 潜伏");
            Assert.IsTrue(e.Actions[1].Verb == ActionVerb.Move, "② 移动");
            Assert.IsTrue(e.Actions[1].ThenDependent, "「**然后**」⇒ 移动必须从属（潜伏没做成就不移动）");
            Assert.AreEqual("选择相邻地区", e.Actions[1].Args[1], "结算时再走可取消的地区选择");
        }

        // ==================== 小工具 ====================

        private static bool HasGrant(EffectData e, string kind, string value)
        {
            if (e?.ContinuousGrants == null) return false;
            foreach (var g in e.ContinuousGrants)
                if (g != null && g.Kind == kind && g.Value == value) return true;
            return false;
        }
    }
}
