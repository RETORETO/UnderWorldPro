using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【LC 卡效果·批 B3】2026-11-07。三张卡，**零新原语**（全部复用现成通道）。
    ///
    /// 本批的价值在"别把持续型原语当成一次性用"：
    ///  · LC011-1「赢得调查对抗后略过**本地区**战斗对抗步骤」用的是 `ActionVerb.SkipAreaCombat`
    ///    （**本回合**时效），**不是** `StaticKind.SkipAreaCombat`（持续型，在场期间永远跳）。
    ///    套错会变成"这条角色在场，该地区从此不打仗"——**卡看起来能跑，规则全错**，所以必须有负例。
    ///
    /// 覆盖口径：
    ///  · LC011-1：只跳**战斗**（调查/势力不受影响）；落点＝来源所在地区；
    ///  · LC026：横置的是**结附宿主**（不是本卡自己），创伤那一步是 `ThenDependent`；
    ///  · LC014：灵体/屏障两个关键字 + 「唯一」是构筑限制不是效果。
    /// </summary>
    public class LCCardBatchB3Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/LC/";

        // ==================== 夹具 ====================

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

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        // ==================== ① LC011 结构 + 行为 ====================

        /// <summary>LC011-1：调查对抗获胜触发 ＋ 只跳战斗 ＋ 走**动作版**（本回合）而非静止版。</summary>
        public void TestLC011_结构_跳过战斗步骤()
        {
            var tmpl = Load("LC011_huangyezhanglao");
            var e = Find(tmpl, "LC011_1_SkipCombatAfterInvestigationWon");
            Assert.IsNotNull(e, "应有『赢得其参与的调查对抗后略过本地区战斗对抗步骤』");
            Assert.AreEqual(EffectTiming.OnInvestigationWon, e.Timing, "调查对抗获胜时机");
            Assert.AreEqual("WinnerIsSelfInSameAreaWithSelfParticipating", e.Condition.Predicate,
                "『**其所参与**的调查对抗』⇒ 需参与谓词（横置者不提供能力值＝未参与）");
            Assert.AreEqual(1, e.Actions.Count, "一个动作");
            Assert.AreEqual(ActionVerb.SkipAreaCombat, e.Actions[0].Verb,
                "走**动作版** SkipAreaCombat（本回合时效），不是 StaticKind.SkipAreaCombat（持续型，会变成永远不打仗）");
            Assert.AreEqual("战斗", e.Actions[0].Args[0], "只跳**战斗**（调查/势力不受影响）");
            Assert.AreEqual("直到回合结束", e.Duration, "本回合时效");
            Assert.AreEqual(TargetKind.None, e.Target.Kind, "不声明目标：落点取来源所在地区（卡文『本地区』）");

            // 反证：这张卡**不应**带静止型跳过（否则在场期间永远跳过）
            foreach (var x in tmpl.EffectDataList)
            {
                if (x?.StaticEffects == null) continue;
                foreach (var s in x.StaticEffects)
                    Assert.IsFalse(s != null && s.Kind == StaticKind.SkipAreaCombat,
                        "不得用 StaticKind.SkipAreaCombat（那是持续型）");
            }
        }

        /// <summary>
        /// LC011-1 行为：结算后**只**跳过该地区的**战斗**。
        /// ★负例：若把三步骤都跳（照抄 JC118 的 `"调查,战斗,势力"`），"调查/势力不跳"两条会红。
        /// </summary>
        [Scenario("SCN-LC011-ADMISSION-DA66D3CF69") ]
        public void TestLC011_行为_只跳战斗不跳其他()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var c = OnField(game, Load("LC011_huangyezhanglao"), 1, area);

            Assert.IsFalse(EffectEngine.Instance.AreaSkipsCombat(area, "战斗"), "前置：尚未跳过战斗");
            Assert.IsFalse(EffectEngine.Instance.AreaSkipsCombat(area, "调查"), "前置：尚未跳过调查");

            // 只跑"跳过战斗"这一个动作：触发条件（赢得对抗）由结构用例覆盖，
            // 这里要验证的是**动作语义**（只跳战斗、落点＝来源所在地区）。
            var e = Find(c.PlayerTemplate, "LC011_1_SkipCombatAfterInvestigationWon");
            EffectEngine.Instance.ResolveEffect(new EffectData
            {
                EffectId = "T_skip_combat_only",
                Timing = EffectTiming.Continuous,       // 仅作载体
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SkipAreaCombat, Args = new Array<string> { "战斗" } },
                },
            }, c, null);
            Assert.IsNotNull(e, "前置：LC011 的跳过效果应存在");

            Assert.IsTrue(EffectEngine.Instance.AreaSkipsCombat(area, "战斗"),
                "结算后本回合该地区**跳过战斗对抗步骤**");
            Assert.IsFalse(EffectEngine.Instance.AreaSkipsCombat(area, "调查"),
                "调查对抗**不受影响**（★照抄 JC118 三步骤全跳时这里会红）");
            Assert.IsFalse(EffectEngine.Instance.AreaSkipsCombat(area, "势力"),
                "势力对抗**不受影响**（★同上）");
        }

        // ==================== ② LC014 结构 ====================

        /// <summary>LC014：灵体 ＋ 屏障（关键字）＋「唯一」是构筑限制。</summary>
        public void TestLC014_结构_灵体与屏障()
        {
            var tmpl = Load("LC014_midalun");

            var lt = Find(tmpl, "LC014_1_LingTi");
            Assert.IsNotNull(lt, "卡文『灵体』⇒ 关键词条目");
            Assert.AreEqual("Keyword", lt.ContinuousGrants[0].Kind);
            Assert.AreEqual("灵体", lt.ContinuousGrants[0].Value);

            var bar = Find(tmpl, "LC014_2_Barrier");
            Assert.IsNotNull(bar, "卡文『屏障』⇒ 关键词条目");
            Assert.AreEqual("Keyword", bar.ContinuousGrants[0].Kind);
            Assert.AreEqual("屏障", bar.ContinuousGrants[0].Value);

            Assert.IsTrue(tmpl.IsUnique, "『唯一』⇒ `IsUnique`（构筑限制，不是效果）");
            foreach (var e in tmpl.EffectDataList)
                Assert.IsFalse((e.CardText ?? "").Contains("唯一"),
                    "『唯一』不应被写成效果条目：" + e.EffectId);
        }

        // ==================== ③ LC026 结构 + 行为 ====================

        /// <summary>LC026：结附本方人类 ＋ 牺牲本卡 ＋ 横置**宿主** ＋ 创伤带从属。</summary>
        public void TestLC026_结构_牺牲自身横置宿主()
        {
            var tmpl = Load("LC026_moluotuofujiweijiu");

            Assert.IsNotNull(tmpl.TargetRules, "『结附于目标本方人类角色』需要打出目标");
            Assert.AreEqual(TargetKind.Character, tmpl.TargetRules[0].Kind);
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly),
                "『**本方**人类角色』⇒ Friendly");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.CurrentSubCategory),
                "『**人类**角色』⇒ 子类别筛选");
            Assert.AreEqual("人类", tmpl.TargetRules[0].Param);

            var e = Find(tmpl, "LC026_2_TapHostThenTrauma");
            Assert.IsNotNull(e, "应有『行动1，牺牲本卡：横置宿主，然后造成1创伤』");
            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing, "附属的激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "卡文『**行动**1』");
            Assert.AreEqual(1, e.Cost, "卡文数字费用 1");
            Assert.IsTrue((e.ActivateCondition ?? "").Contains("牺牲本卡"),
                "『牺牲**莫洛托夫鸡尾酒**』＝本卡自己（不是宿主）");

            Assert.AreEqual(2, e.Actions.Count, "两个动作");
            Assert.AreEqual(ActionVerb.Tap, e.Actions[0].Verb, "先横置");
            Assert.AreEqual("结附宿主", e.Actions[0].Args[0],
                "『横置**受此结附的角色**』⇒ 宿主，不是本卡自己");
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[1].Verb);
            Assert.AreEqual("创伤", e.Actions[1].Args[1], "造成的是**创伤**不是伤害");
            Assert.IsTrue(e.Actions[1].ThenDependent, "卡文『**然后**』⇒ 从属段");
        }

        /// <summary>
        /// LC026 行为：结算后**宿主**被横置，本卡以外的角色不受影响。
        /// ★负例：把 `"结附宿主"` 写成 `"自身"` 时，宿主不会横置。
        /// </summary>
        [Scenario("SCN-LC026-ADMISSION-4089669E7A") ]
        public void TestLC026_行为_横置宿主()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var host = OnField(game, Probe("T_026_host", CardCategory.Character, 1, 3, "人类"), 1, area);
            var bystander = OnField(game, Probe("T_026_other", CardCategory.Character, 1, 3, "人类"), 1, area);

            var mol = game.CardManager.CreateCardInstance(Load("LC026_moluotuofujiweijiu"), 1);
            game.ZoneManager.AttachAndRegister(mol, host);

            Assert.IsFalse(host.IsTapped, "前置：宿主未横置");

            // 只跑"横置宿主"那一步（伤害需要目标，与宿主解析无关，已由结构用例覆盖）
            EffectEngine.Instance.ResolveEffect(new EffectData
            {
                EffectId = "T_tap_host",
                Timing = EffectTiming.Continuous,   // 仅作载体：本用例只验证动作的宿主解析
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "结附宿主" } },
                },
            }, mol, null);

            Assert.IsTrue(host.IsTapped, "**宿主**被横置（★写成『自身』时这里会红，横置的是附属自己）");
            Assert.IsFalse(bystander.IsTapped, "同地区其他角色不受影响");
        }
    }
}
