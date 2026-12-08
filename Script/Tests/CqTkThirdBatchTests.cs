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
    /// 【后续卡包·2026-11-16 第三批】CQ 三张（037 补前缀词条 / 030 / 034 / 025）＋ TK 两张（004 / 009）。
    ///
    /// 本批的口径来源：
    ///  · **NP42**（带前提关键词的读取侧）落地后才允许的「【隐秘】领袖/传闻/灵体/屏障」→ CQ037/CQ030/CQ034/CQ025；
    ///  · **TK004-1**（不能被**附属**结附）需要给 `StaticKind.CannotBeAttached` 加上"按 Param 分档"的通道
    ///    （空/`装备`＝只拦装备＝旧行为；`任意`＝拦所有附属）；
    ///  · **TK009** 与 JC045 是同一段卡文 ⇒ 逐条照抄已收口实现（含"非强制"与"不含自身死亡"两条裁定）。
    ///
    /// 覆盖纪律：结构断言（声明形态）＋ 行为断言（前提成立/不成立两态）＋ 至少一条反例；
    /// 反向验证位置写在各自注释里（摘掉对应修复后哪条会红）。
    /// </summary>
    public class CqTkThirdBatchTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string TkDir = "res://Cards/Data/PlayerCards/TK/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261116 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static PlayerCardData Load(string dir, string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(dir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId = 1, string area = null)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area ?? Areas(game)[0], playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static EffectGrant Grant(EffectData e, string kind, string value)
        {
            if (e?.ContinuousGrants == null) return null;
            foreach (var g in e.ContinuousGrants)
                if (g != null && g.Kind == kind && g.Value == value) return g;
            return null;
        }

        /// <summary>探针附属：`CategoryFlag=Attachment`，子类别由参数给出（"装备" / "祝福" …）。
        /// 带一条 `TargetRule{Character}`，让它"结附到角色上"本身是合法打法 ——
        /// 否则 `IsLegalPlayTarget` 会因"没有合法目标规则"而先返回 false，把结附限制的判定全遮住。</summary>
        private static PlayerCardData AttachmentProbe(string uid, params string[] subs)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针附属_" + uid,
                Cost = 1,
                CategoryFlag = CardCategory.Attachment,
                Defense = -1,
                SubCategories = new Array<string>(subs),
                Colors = new Array<CardColor> { CardColor.Brown },
            };
            tmpl.TargetRules.Add(TargetRule.Make(TargetKind.Character));
            tmpl._effectsInjected = true;
            return tmpl;
        }

        // ==================== ① CQ037【隐秘】领袖 ====================

        /// <summary>
        /// 「【隐秘】领袖」：秘社无标志 ⇒ 不是领袖（`HasActiveKeyword` 与 `LeaderRule.IsLeader` 都给 false）；
        /// 放 1 个【隐秘】⇒ 两者都真；移除 ⇒ 又都不成立。
        ///
        /// 反向验证：把 `LeaderRule.IsLeader` 的模板回退改回 `HasInherentKeyword` ⇒ 第二条断言在"无标志"时就红；
        /// 把 `HasActiveKeyword` 的回退改回旧方法 ⇒ 第一条断言红（两层各自守一段）。
        /// </summary>
        public void TestCq037_隐秘领袖随标志成立()
        {
            var game = NewGame();
            var src = OnField(game, Load(CqDir, "CQ037_nigulasileimeidashi"));

            Assert.IsFalse(src.HasActiveKeyword("领袖"), "无【隐秘】⇒ 不是领袖（词条层）");
            Assert.IsFalse(LeaderRule.IsLeader(src), "无【隐秘】⇒ 不是领袖（规则层，占名额/规则性牺牲都不该发生）");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(src.HasActiveKeyword("领袖"), "有【隐秘】⇒ 领袖成立（词条层）");
            Assert.IsTrue(LeaderRule.IsLeader(src), "有【隐秘】⇒ 领袖成立（规则层）");

            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsFalse(LeaderRule.IsLeader(src), "标志移除 ⇒ 立刻失去领袖");
        }

        /// <summary>CQ037「【隐秘】传闻」同前提；传闻的触发门禁由 `FamousKeywordRule` 读前提（不在卡侧另写触发）。</summary>
        public void TestCq037_隐秘传闻随标志成立()
        {
            var game = NewGame();
            var src = OnField(game, Load(CqDir, "CQ037_nigulasileimeidashi"));

            Assert.IsFalse(src.HasActiveKeyword(FamousKeywordRule.Keyword), "无【隐秘】⇒ 传闻不成立");
            Assert.IsFalse(FamousKeywordRule.HasInherentFamous(src, EffectEngine.Instance),
                "传闻的触发门禁同样要读前提（两条入口结论必须一致）");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(src.HasActiveKeyword(FamousKeywordRule.Keyword), "有【隐秘】⇒ 传闻成立");
            Assert.IsTrue(FamousKeywordRule.HasInherentFamous(src, EffectEngine.Instance), "触发门禁同步成立");
        }

        // ==================== ② CQ030 非资产 / 灵体 / 屏障 ====================

        /// <summary>
        /// 【CQ-F03 修正】CQ030「非资产　灵体　【隐秘】屏障」：
        /// 按 A11 口径，【隐秘】只修饰紧邻的「屏障」⇒ 非资产与灵体均无条件成立，屏障随【隐秘】两态切换。
        /// </summary>
        [Scenario("SCN-CQ030-SPIRIT-AND-SECRET-BARRIER")]
        public void TestCq030_灵体与屏障随隐秘成立()
        {
            var game = NewGame();
            var src = OnField(game, Load(CqDir, "CQ030_fengkuangzhiyingshaqila"));

            Assert.IsTrue(src.HasActiveKeyword("非资产"), "非资产是无条件词条 ⇒ 恒成立");
            Assert.IsTrue(src.HasActiveKeyword("灵体"), "灵体无【隐秘】前缀 ⇒ 无条件成立");
            Assert.IsFalse(src.HasActiveKeyword("屏障"), "无【隐秘】⇒ 没有屏障");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(src.HasActiveKeyword("灵体"), "有【隐秘】⇒ 灵体仍成立");
            Assert.IsTrue(src.HasActiveKeyword("屏障"), "有【隐秘】⇒ 屏障成立");

            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(src.HasActiveKeyword("灵体"), "移除【隐秘】⇒ 灵体保持成立");
            Assert.IsFalse(src.HasActiveKeyword("屏障"), "移除【隐秘】⇒ 屏障撤销");
        }

        /// <summary>CQ030 的数据面：隐秘 +2 走卡数据 `SecretValue`（不是效果代码，台账记 ➖）。</summary>
        public void TestCq030_隐秘值来自卡数据()
        {
            var tmpl = Load(CqDir, "CQ030_fengkuangzhiyingshaqila");
            Assert.AreEqual(2, tmpl.SecretValue, "「隐秘：+2」＝卡数据 SecretValue");
            Assert.AreEqual(0, tmpl.SecretValueConditional, "本卡是无条件 +2");
        }

        // ==================== ③ CQ034 四条 ====================

        /// <summary>
        /// CQ034 结构：非资产／【隐秘】传闻／现身触发（先挂 +2 再打对抗）／准备步骤检视两条。
        /// 顺序断言是刻意的：`NextSecretDuelBonus` 必须在 `SecretDuel` **之前**（反了就是"对抗打完了才加上成"）。
        /// </summary>
        public void TestCq034_结构与动作顺序()
        {
            var tmpl = Load(CqDir, "CQ034_lingnenghaitunjisen");

            Assert.IsNotNull(Grant(Find(tmpl, "CQ034_1_NonAsset"), "Keyword", "非资产"), "① 非资产走关键词通道");
            var famous = Find(tmpl, "CQ034_2_FamousIfSecret");
            Assert.IsNotNull(famous, "② 应有【隐秘】传闻");
            Assert.AreEqual(PrereqKind.CouncilMark, famous.PrereqSpec?.Kind, "② 传闻带秘社标志前提");

            var duel = Find(tmpl, "CQ034_3_SecretDuelWithBonus2");
            Assert.IsNotNull(duel, "③ 现身触发");
            Assert.AreEqual(EffectTiming.UncoverTrigger, duel.Timing, "③ 时机＝现身触发");
            Assert.AreEqual(ActionVerb.NextSecretDuelBonus, duel.Actions[0].Verb, "③ 先挂加成");
            Assert.AreEqual("2", duel.Actions[0].Args[0], "③ 加成 +2");
            Assert.AreEqual(ActionVerb.SecretDuel, duel.Actions[1].Verb, "③ 再打对抗（顺序不可颠倒）");

            var inspect = Find(tmpl, "CQ034_4_PrepareInspectEnemyHandAndTop");
            Assert.IsNotNull(inspect, "④ 准备步骤触发");
            Assert.AreEqual(EffectTiming.OnTurnStarted, inspect.Timing, "④ 准备步骤＝回合开始（先例 JC055）");
            Assert.AreEqual("CouncilMarkAtLeast", inspect.Condition?.Predicate, "④ 条件＝秘社标志数");
            Assert.AreEqual(TargetKind.Player, inspect.Target?.Kind, "④ 目标＝玩家");
            Assert.IsTrue(inspect.Target.Restrictions.Contains(TargetRestriction.Enemy), "④ 卡文点名「敌方玩家」");
            Assert.AreEqual(2, inspect.Actions.Count, "④ 手牌与牌库顶各检视一次");
            Assert.AreEqual("目标玩家手牌", inspect.Actions[0].Args[0], "④ 第一段＝手牌");
            Assert.AreEqual("目标玩家牌库顶", inspect.Actions[1].Args[0], "④ 第二段＝牌库顶");
        }

        /// <summary>CQ034 行为面：【隐秘】传闻随标志两态（证明前提链路真的接上了，不只是结构声明）。</summary>
        [Scenario("SCN-CQ034-FAMOUS-SECRET")]
        public void TestCq034_传闻随隐秘成立()
        {
            var game = NewGame();
            var src = OnField(game, Load(CqDir, "CQ034_lingnenghaitunjisen"));
            Assert.IsFalse(src.HasActiveKeyword(FamousKeywordRule.Keyword), "无【隐秘】⇒ 传闻不成立");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(src.HasActiveKeyword(FamousKeywordRule.Keyword), "有【隐秘】⇒ 传闻成立");
        }

        // ==================== ④ CQ025【隐秘】灵体 ====================

        /// <summary>CQ025 落地①②③（③ 随 NP44 补齐）：【隐秘】灵体随标志两态。</summary>
        public void TestCq025_隐秘灵体随标志成立()
        {
            var tmpl = Load(CqDir, "CQ025_changhu");
            Assert.AreEqual(3, tmpl.EffectDataList.Count, "①词条 + ②进场对抗 + ③死亡触发（三条齐）");

            var game = NewGame();
            var src = OnField(game, tmpl);
            Assert.IsFalse(src.HasActiveKeyword("灵体"), "无【隐秘】⇒ 不是灵体");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(src.HasActiveKeyword("灵体"), "有【隐秘】⇒ 灵体成立");
        }

        /// <summary>
        /// CQ025② 的**顺序**：先挂一次性加成、再发起对抗（反了＝对抗结算完才加上，白加）。
        /// </summary>
        public void TestCq025_进场对抗顺序()
        {
            var e = Find(Load(CqDir, "CQ025_changhu"), "CQ025_2_SecretDuelWithBonus2ForCurse");
            Assert.IsNotNull(e, "应有②进场触发");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "进场触发");
            Assert.AreEqual(2, e.Actions.Count, "两条动作：挂加成 + 发起对抗");
            Assert.AreEqual(ActionVerb.NextSecretDuelBonus, e.Actions[0].Verb, "先挂加成");
            Assert.AreEqual(ActionVerb.SecretDuel, e.Actions[1].Verb, "再发起对抗");
            Assert.AreEqual("2", e.Actions[0].Args[0], "数值 +2");
            Assert.AreEqual("子类别:诅咒", e.Actions[0].Args[1], "只加展示的**诅咒**牌（NP45 筛选位）");
        }

        /// <summary>
        /// NP45 筛选语义：一次性展示加成**只有本次展示牌命中筛选才计入**，且**命中与否都要消费掉**。
        /// 旧写法（不带筛选）必须**逐字保持**恒计入 —— 这条一并守住，别为了新特性把老卡改坏。
        ///
        /// 反向验证：把 `ConsumeNextSecretDuelBonus` 里的筛选分支整段删掉（退回"恒 `sum += m.Amount`"）
        /// ⇒ 第 2、3 条断言（非诅咒因而不加 / 窗口已消费）同时变红。
        /// </summary>
        public void TestNp45_一次性展示加成按筛选只加命中牌()
        {
            var game = NewGame();
            var src = OnField(game, Load(CqDir, "CQ025_changhu"));

            var curse = game.CardManager.CreateCardInstance(ProbeWithSub("probe_curse", "诅咒"), 1);
            var plain = game.CardManager.CreateCardInstance(ProbeWithSub("probe_plain", "人类"), 1);

            // ① 带筛选 + 命中 ⇒ 计入
            JzWmGroupPrimitiveTests.Run(game, src, ActionVerb.NextSecretDuelBonus, new[] { "2", "子类别:诅咒" });
            Assert.AreEqual(2, game.EffectEngine.ConsumeNextSecretDuelBonusForTest(1, curse),
                "展示的是诅咒 ⇒ +2 生效");

            // ② 带筛选 + 不命中 ⇒ 不加，且**窗口已消费**
            JzWmGroupPrimitiveTests.Run(game, src, ActionVerb.NextSecretDuelBonus, new[] { "2", "子类别:诅咒" });
            Assert.AreEqual(0, game.EffectEngine.ConsumeNextSecretDuelBonusForTest(1, plain),
                "展示的不是诅咒 ⇒ 不加");
            Assert.AreEqual(0, game.EffectEngine.ConsumeNextSecretDuelBonusForTest(1, curse),
                "不命中也要消费：留到下一场对抗就是改规则");

            // ③ 旧写法（无筛选）⇒ 恒计入，且 `shown == null` 也照样加
            JzWmGroupPrimitiveTests.Run(game, src, ActionVerb.NextSecretDuelBonus, new[] { "5" });
            Assert.AreEqual(5, game.EffectEngine.ConsumeNextSecretDuelBonusForTest(1, null),
                "不带筛选的旧写法逐字不变（无展示牌也计入）");

            // ④ 别的玩家的一次性加成不被顺手清掉
            JzWmGroupPrimitiveTests.Run(game, src, ActionVerb.NextSecretDuelBonus, new[] { "3" });
            Assert.AreEqual(0, game.EffectEngine.ConsumeNextSecretDuelBonusForTest(2, curse), "P2 没有加成");
            Assert.AreEqual(3, game.EffectEngine.ConsumeNextSecretDuelBonusForTest(1, curse), "P1 的加成还在");
        }

        private static PlayerCardData ProbeWithSub(string uid, params string[] subs)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 1,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
                SubCategories = new Array<string>(subs),
                Colors = new Array<CardColor> { CardColor.Brown },
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        // ==================== ⑤ TK004 不能被附属结附 + 隐秘展示加成 ====================

        /// <summary>
        /// TK004「不能被**附属**结附」：**所有**附属都被拒（装备与祝福都拒），
        /// 而 TK013「不能被**装备**结附」只拒装备、祝福照常——两张卡的差别就是这条用例的判别点。
        ///
        /// 反向验证：把 `CardManager.IsLegalPlayTarget` 里"任意"那一档删掉（只留旧的装备分支）
        /// ⇒ 本用例第二条断言（祝福附属被拒）变红。
        /// </summary>
        [Scenario("SCN-TK004-TK013-ATTACH-RESTRICT")]
        public void TestTk004_拦所有附属而TK013只拦装备()
        {
            var game = NewGame();
            var golem = OnField(game, Load(TkDir, "TK004_lianjinjuxiang"));
            var wolf = OnField(game, Load(TkDir, "TK013_yelang"), 1, Areas(game)[1]);

            var equip = game.CardManager.CreateCardInstance(AttachmentProbe("probe_equip", "装备"), 1);
            var bless = game.CardManager.CreateCardInstance(AttachmentProbe("probe_bless", "祝福"), 1);

            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(equip, golem), "TK004：装备不能结附");
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(bless, golem), "TK004：**非装备附属也不能结附**（卡文写的是「附属」）");

            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(equip, wolf), "TK013：装备被拒");
            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(bless, wolf), "TK013：祝福照常可结附（只拦装备，别扩大）");
        }

        /// <summary>TK004 持续面：隐秘对抗展示的【炼金师学会】牌 +1（持续型，带组织筛选）。</summary>
        [Scenario("SCN-TK004-SECRET-DUEL-BONUS")]
        public void TestTk004_隐秘展示加成()
        {
            var tmpl = Load(TkDir, "TK004_lianjinjuxiang");
            var e = Find(tmpl, "TK004_2_SecretDuelAlchemistShownBonus1");
            Assert.IsNotNull(e, "应有展示加成效果");
            Assert.AreEqual(1, e.SecretDuelShownBonus, "加成 +1");
            Assert.AreEqual("组织:炼金师学会", e.SecretDuelShownBonusFilter, "筛选＝【炼金师学会】组织");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续型（每次对抗都加），不是一次性");
        }

        // ==================== ⑥ TK009 钟摆祭司（照 JC045） ====================

        /// <summary>
        /// TK009 结构：死亡触发 `DiedAnyCharacter` ＋ 非强制 ＋ 自身身份锁；持续按标志数缩放，
        /// 且**图标与数值两条通道都要有**（只写 Icon ⇒ 势力值恒 0，JC045 实测踩过）。
        /// </summary>
        public void TestTk009_结构与缩放口径()
        {
            var tmpl = Load(TkDir, "TK009_zhongbaijisi");

            var death = Find(tmpl, "TK009_1_DeathPlaceTimeMarker");
            Assert.IsNotNull(death, "① 死亡触发放时间标志");
            Assert.AreEqual(EffectTiming.OnCardDied, death.Timing, "① 时机＝死亡");
            Assert.AreEqual("DiedAnyCharacter", death.Condition?.Predicate, "① 含敌方角色");
            Assert.IsFalse(death.Forced, "① 非强制（JC045 已裁定：卡文只写『触发』）");
            Assert.IsTrue(death.Actions[0].RequireSourceVersionUnchanged, "① 身份锁：换身份后旧条目不生效");
            Assert.AreEqual("自身", death.Actions[0].Args[2], "① 标志放在本卡上");

            var star = Find(tmpl, "TK009_2_BlackStarPerTimeMarker");
            Assert.IsNotNull(star, "② 每标志一个黑星");
            Assert.AreEqual("计数:卡上标志:时间标志:自身", star.PrereqSpec?.ScaleExpr, "② 按标志数缩放");
            Assert.IsNotNull(Grant(star, "Icon", "黑星"), "② 图标通道");
            Assert.IsNotNull(Grant(star, "Attribute", "势力"), "② 数值通道（缺了势力值恒 0）");
        }

        /// <summary>
        /// 【SCN-SYS01B-TK009-DEATH-TIME-MARKER】TK009 的真实死亡监听：
        /// 「每当一个**角色**死亡时，在钟摆祭司上放置一个时间标志」。
        ///
        /// 断言三件事：
        ///  · 敌方角色死亡也计数（`DiedAnyCharacter` 不限敌我）；
        ///  · **非死亡离场**（回手）不计数——监听资格只来自真实死亡事件；
        ///  · 死亡事实读 `EVENT.HISTORICAL_FACT` 的离场前快照，与死者此刻在哪个区无关。
        /// 「不含自身死亡」由结构断言 `DiedAnyCharacter` 守（金标谓词本身在 `DeathBatchListenerTests` 里有对照）。
        /// </summary>
        [Scenario("SCN-SYS01B-TK009-DEATH-TIME-MARKER")]
        public void TestTk009_角色死亡在其上放时间标志()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var priest = OnField(game, Load(TkDir, "TK009_zhongbaijisi"));
            Assert.AreEqual(0, MarkerCount(priest), "前置：没有时间标志");

            var enemy = OnField(game, ProbeWithSub("T_tk009_enemy", "人类"), 2, area);
            game.CardManager.DestroyInstance(enemy);
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.AreEqual(1, MarkerCount(priest), "敌方角色死亡 ⇒ 钟摆祭司上放 1 个时间标志");

            var ally = OnField(game, ProbeWithSub("T_tk009_ally", "人类"), 1, area);
            game.ZoneManager.MoveToHand(ally, 1);
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.AreEqual(1, MarkerCount(priest), "同一个角色**回手**不是死亡 ⇒ 不再加标志");
        }

        private static int MarkerCount(CardInstance card, string name = "时间标志")
            => card?.Counters != null && card.Counters.TryGetValue(name, out int n) ? n : 0;

        /// <summary>
        /// TK009 行为面：放两个时间标志 ⇒ 势力 +2；移除一个 ⇒ 回到 +1（实时重算）。
        /// 反例：把 `Attribute:势力` 那条授予删掉 ⇒ 两个断言都红（图标在、数值不动）。
        /// </summary>
        [Scenario("SCN-SYS01B-TK009-MARKER-SCALE")]
        public void TestTk009_标志数驱动势力值()
        {
            var game = NewGame();
            var priest = OnField(game, Load(TkDir, "TK009_zhongbaijisi"));

            Assert.AreEqual(0, priest.GetAttribute("势力"), "前置：没有时间标志 ⇒ 势力 0");

            var addTwo = new EffectData
            {
                EffectId = "T_TK009_add2",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "时间标志", "2", "自身" } },
                },
            };
            game.EffectEngine.ResolveEffect(addTwo, priest, null, priest.ZoneDetailId);

            Assert.IsTrue(priest.HasIcon("黑星"), "两个时间标志 ⇒ 获得［黑星］图标");
            Assert.AreEqual(2, priest.GetAttribute("势力"), "两个时间标志 ⇒ 势力 +2");

            game.CardManager.RemoveCounter(priest, "时间标志", 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.AreEqual(1, priest.GetAttribute("势力"), "移除一个 ⇒ 势力回落到 +1（实时重算）");
        }

        // ==================== ④ TK008 邪教徒（补做·2026-11-26） ====================

        /// <summary>探针角色：子类别由参数给出，`Cost = -1`（不进牌库、只用于场地摆放）。</summary>
        private static PlayerCardData CharacterProbe(string uid, params string[] subs)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针角色_" + uid,
                Cost = -1,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
                SubCategories = new Array<string>(subs),
                Colors = new Array<CardColor> { CardColor.Brown },
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static void Settle(GameInitializer game)
        {
            for (int i = 0; i < 8 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>
        /// TK008「行动：牺牲三个邪教徒角色：毁灭目标地区。」
        ///
        /// 三段判别点（每段写错都不报错）：
        ///  · 「行动」⇒ `CharacterActivated` ＋ `ActivateWindow="行动"`；卡文**无**「行动N」⇒ `Cost` 必须为 0；
        ///  · 「牺牲三个邪教徒角色」在**冒号前** ⇒ 是**发动代价**（`SacrificeManyCost`，`Count=3`，
        ///    子类别白名单=邪教徒）。写成 `SacrificeCost` 只会牺牲 1 个；写成 `ExtraCost` 只在"打出"收，
        ///    激活时一个都不牺牲（静默免费）。候选不足三个必须**拒绝发动且零副作用**。
        ///  · 「毁灭目标地区」⇒ 目标大类 `Area` ＋ `DestroyArea{"目标"}`（不是 `NeedsAreaTarget`：
        ///    地区就是效果目标本身，不是"目标卡之外另选地区"）。
        ///
        /// 反向验证：把 `Detail.SubCategories` 摘掉 ⇒ 「非邪教徒不被牺牲」那条红（数量仍够，会误牺牲）；
        /// 把 `Count` 改成 1 ⇒ 「候选不足三个即拒绝」那条红（两个候选也会发动成功）。
        /// </summary>
        [Scenario("SCN-TK008-SACRIFICE-THREE")]
        public void TestTk008_牺牲三个邪教徒毁灭目标地区()
        {
            // ---- ① 结构：三段都必须按卡文落在对应字段上 ----
            var tmpl = Load(TkDir, "TK008_xiejiaotu");
            var e = Find(tmpl, "TK008_1_SacrificeThreeDestroyArea");
            Assert.IsNotNull(e, "TK008「行动：牺牲三个邪教徒：毁灭目标地区」必须已落地");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "「行动」⇒ 角色激活");
            Assert.AreEqual("行动", e.ActivateWindow, "窗口＝行动（不是快速行动）");
            Assert.AreEqual(0, e.Cost, "卡文无「行动N」⇒ 不收费用（收的是牺牲代价）");
            Assert.IsNotNull(e.SacrificeManyCost, "「牺牲三个」必须走 `SacrificeManyCost`（单牺牲字段只能牺牲 1 个）");
            Assert.AreEqual(3, e.SacrificeManyCost.Count, "★要牺牲**三个**");
            Assert.IsNull(e.SacrificeCost, "不许用「牺牲一个」的字段冒充");
            Assert.IsNotNull(e.SacrificeManyCost.Detail, "候选细则必须声明（否则任意角色都能当邪教徒烧）");
            Assert.IsTrue(e.SacrificeManyCost.Detail.SubCategories.Contains("邪教徒"),
                "★候选白名单＝邪教徒");
            Assert.AreEqual(TargetKind.None, e.Target?.Kind,
                "「目标地区」不是 `TargetKind.Area`（那是地区**槽位**，地区卡实例不在 AreaZone ⇒ 激活会被判目标非法）");
            Assert.IsTrue(e.NeedsAreaTarget, "★地区由发动者在入堆叠前选定（`NeedsAreaTarget`）");
            Assert.AreEqual(ActionVerb.DestroyArea, e.Actions[0].Verb, "动作＝毁灭该地区");
            Assert.AreEqual("目标地区", e.Actions[0].Args[0], "毁灭落点＝本次选定的目标地区");

            // ---- ② 反例：只有两个邪教徒 ⇒ 拒绝发动且零副作用 ----
            var game = NewGame();
            var source = OnField(game, tmpl, 1, Areas(game)[0]);
            OnField(game, CharacterProbe("T_tk008_cultist_a", "邪教徒"), 1, Areas(game)[0]);
            OnField(game, CharacterProbe("T_tk008_human", "人类"), 1, Areas(game)[0]);

            Assert.IsFalse(game.EffectEngine.ActivateAbility(
                    source, e, null, -1, null, Areas(game)[1]),
                "★场上只有两个邪教徒（含自身）⇒ 候选不足三个，必须拒绝发动");
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone, "拒绝时零副作用（本卡还在场）");

            // ---- ③ 正例：三个邪教徒 ＋ 一个非邪教徒 ＋ 一个敌方邪教徒 ----
            OnField(game, CharacterProbe("T_tk008_cultist_b", "邪教徒"), 1, Areas(game)[0]);
            var human = OnField(game, CharacterProbe("T_tk008_human2", "人类"), 1, Areas(game)[0]);
            var enemyCultist = OnField(game, CharacterProbe("T_tk008_enemy", "邪教徒"), 2, Areas(game)[0]);
            Assert.AreEqual(3, CountCultistsOnField(game, 1), "前置：本方场上恰好三个可用邪教徒（含本卡）");

            var targetArea = Areas(game)[1];
            Assert.IsTrue(game.EffectEngine.ActivateAbility(
                    source, e, null, -1, null, targetArea),
                "★三个邪教徒齐备 ⇒ 应当发动成功");

            Assert.AreEqual(0, CountCultistsOnField(game, 1), "★恰好牺牲三个本方邪教徒");
            Assert.AreEqual(CardZone.Exiled, source.CurrentZone,
                "本卡自身也可以被当作代价（卡文无「另一个」）；指示物离开争夺区即移出游戏，不进墓地");
            Assert.AreEqual(CardZone.AreaZone, human.CurrentZone, "★非邪教徒不得被牺牲（白名单没生效就会误烧）");
            Assert.AreEqual(CardZone.AreaZone, enemyCultist.CurrentZone, "★敌方邪教徒不得被牺牲（候选按控制者筛）");
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(targetArea), "毁灭在结算时发生，不是入栈时");

            Settle(game);
            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(targetArea), "★结算后目标地区已毁灭");
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(Areas(game)[0]), "只毁灭所选地区（不得误伤来源地区）");
        }

        private static int CountCultistsOnField(GameInitializer game, int playerId)
        {
            int n = 0;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.AreaZone, playerId))
                if (c != null && !c.IsDying && !c.IsCovert && c.ControllerId == playerId
                    && (c.PlayerTemplate?.CategoryFlag & CardCategory.Character) != 0
                    && c.HasSubCategory("邪教徒")) n++;
            return n;
        }
    }
}
