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
    /// 【后续卡包·CQ 第二批 2026-11-15】6 张 CQ 卡的可实现部分：
    ///  · CQ002 本杰明·富兰克林（② 打出法术→1 伤害；① 牌库顶 4/8 张受限检索 → NP41 已落地）
    ///  · CQ006 麦布女王（非资产／领袖／仙灵光环／两触发生成仙灵斗士）
    ///  · CQ011 暴乱煽动者（进场触发生成邪教徒指示物）
    ///  · CQ023 断钢剑（屏障／结附本方人类／授予宿主四件套；③ 缺"本次标志"通道，见 NP40）
    ///  · CQ026 暮天使莉芮尔（非资产／墓地≥7 自获两图标；③ 批次语义并入 NP09）
    ///  · CQ037 尼古拉斯·勒梅大师（进场隐秘对抗 +4／赢对抗生成炼金巨像）
    ///
    /// 全部只调用**既有原语** —— 本批没有新增任何引擎代码，故档位取「fast ＋ 本套件」，
    /// 不升到分片/全量（判据 `制作指南/测试规范.md` §10.3／§10.7.1：新卡＝①fast＋②相关套件＋该卡用例）。
    /// </summary>
    public class CqSecondBatchTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 71 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>探针卡：用例里临时造，用来表达"某子类别／某卡名"的场上对象。</summary>
        private static PlayerCardData Probe(string uid, string[] subs = null, string cardName = null,
            CardCategory category = CardCategory.Character, int defense = 2)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? ("探针_" + uid),
                Cost = 0,
                CategoryFlag = category,
                Defense = defense,
                SubCategories = new Array<string>(),
                Colors = new Array<CardColor>(),
            };
            tmpl.Colors.Add(CardColor.Brown);
            if (subs != null) foreach (var s in subs) tmpl.SubCategories.Add(s);
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        // ==================== ① CQ011：进场生成邪教徒指示物 ====================

        public void TestCq011_生成邪教徒指示物()
        {
            var tmpl = LoadCq("CQ011_baoluanshandongzhe");
            var e = FindEffect(tmpl, "CQ011_1_GenerateCultistLocal");
            Assert.IsNotNull(e, "CQ011 必须有「进场触发生成邪教徒」这条效果");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "时机＝进场触发");
            Assert.IsFalse(e.Forced, "卡文无「强制触发」⇒ 可选（8.3.3）");
            Assert.AreEqual(1, e.Actions.Count, "只有一个动作（生成指示物）");
            Assert.AreEqual(ActionVerb.GenerateToken, e.Actions[0].Verb, "动词＝生成指示物");
            Assert.AreEqual("TK008_xiejiaotu", e.Actions[0].Args[0], "模板＝邪教徒");
            Assert.AreEqual("本地区", e.Actions[0].Args[2], "落点＝本地区（不是玩家自选）");

            // 行为：跑一遍动作 → 本地区出现一个由本方操控的邪教徒角色
            var game = NewGame(2);
            var areas = Areas(game);
            var src = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(src, areas[0], 1);

            EffectEngine.Instance.ResolveEffect(e, src, null, areas[0]);

            var made = game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, areas[0])
                .Where(c => c != null && c.PlayerTemplate?.UID == "TK008_xiejiaotu").ToList();
            Assert.AreEqual(1, made.Count, "本地区必须多出一个邪教徒指示物");
            Assert.AreEqual(1, made[0].ControllerId, "指示物由本方操控");
            Assert.IsTrue((made[0].EffectiveCategoryFlag & CardCategory.Character) != 0,
                "邪教徒是指示物**角色**（CategoryFlag 33）⇒ 参与对抗");
            Assert.AreEqual(areas[0], made[0].ZoneDetailId, "落在本地区");
        }

        // ==================== ② CQ006：仙灵光环 + 领袖 ====================

        /// <summary>
        /// 反例定位：把 `AuraFilterSubCategory` 摘掉 ⇒ "非仙灵角色不吃"必红；
        /// 把 `AuraRelation` 改成"双方" ⇒ "敌方仙灵不吃"必红。
        /// </summary>
        public void TestCq006_仙灵光环与领袖()
        {
            var game = NewGame(2);
            var areas = Areas(game);

            var src = game.CardManager.CreateCardInstance(LoadCq("CQ006_maibunvwang"), 1);
            game.ZoneManager.MoveToArea(src, areas[0], 1);

            var spriteAlly = game.CardManager.CreateCardInstance(Probe("t_sprite", subs: new[] { "仙灵" }), 1);
            game.ZoneManager.MoveToArea(spriteAlly, areas[0], 1);
            var spriteFar = game.CardManager.CreateCardInstance(Probe("t_sprite_far", subs: new[] { "仙灵" }), 1);
            game.ZoneManager.MoveToArea(spriteFar, areas[1], 1);            // 另一地区：卡文没写"本地区"
            var mageAlly = game.CardManager.CreateCardInstance(Probe("t_mage", subs: new[] { "法师" }), 1);
            game.ZoneManager.MoveToArea(mageAlly, areas[0], 1);
            var spriteEnemy = game.CardManager.CreateCardInstance(Probe("t_sprite_enemy", subs: new[] { "仙灵" }), 2);
            game.ZoneManager.MoveToArea(spriteEnemy, areas[0], 2);

            EffectEngine.Instance.RegisterPersistent(src);

            Assert.IsTrue(spriteAlly.HasIcon("黑眼"), "本方仙灵角色获得［黑眼］");
            Assert.IsTrue(spriteFar.HasIcon("黑眼"), "不限地区（卡文没有「本地区」）");
            Assert.IsFalse(mageAlly.HasIcon("黑眼"), "非仙灵角色不吃");
            Assert.IsFalse(spriteEnemy.HasIcon("黑眼"), "敌方仙灵不吃");
            Assert.IsFalse(src.HasIcon("黑眼"), "「其他」⇒ 源卡自己不获得");

            Assert.IsTrue(src.HasActiveKeyword("领袖"), "领袖＝卡面固有词条");
            Assert.IsTrue(src.HasActiveKeyword("非资产"), "非资产＝卡面固有词条");
        }

        public void TestCq006_两个触发时机()
        {
            var tmpl = LoadCq("CQ006_maibunvwang");

            var onPlay = FindEffect(tmpl, "CQ006_4a_TokenOnSorceryPlayed");
            Assert.IsNotNull(onPlay, "「打出一张法术牌」必须是独立的一条");
            Assert.AreEqual(EffectTiming.OnCardPlayed, onPlay.Timing, "时机＝任意卡被打出（反应）");
            Assert.AreEqual("类别:事务;子类别:法术", onPlay.EventCardFilter, "事件卡门禁＝本方打出的法术牌");
            Assert.AreEqual("本方", onPlay.EventCardRelation, "只认本方打出的");
            Assert.AreEqual(TargetKind.Area, onPlay.Target.Kind, "目标＝地区（卡文「目标地区」）");
            Assert.AreEqual(ActionVerb.GenerateToken, onPlay.Actions[0].Verb, "动作＝生成指示物");
            Assert.AreEqual("TK006_xianlingdoushi", onPlay.Actions[0].Args[0], "模板＝仙灵斗士");

            var onDuel = FindEffect(tmpl, "CQ006_4b_TokenOnSecretDuelWon");
            Assert.IsNotNull(onDuel, "「赢得一次隐秘对抗」必须是独立的一条（引擎一条效果只能挂一个时机）");
            Assert.AreEqual(EffectTiming.OnSecretDuelWon, onDuel.Timing, "时机＝隐秘对抗分出胜者");
            Assert.AreEqual("WinnerIsSelf", onDuel.Condition?.Predicate, "只在本方获胜时触发");
            Assert.AreEqual("TK006_xianlingdoushi", onDuel.Actions[0].Args[0], "两个时机生成的是同一种指示物");
        }

        // ==================== ③ CQ023：结附本方人类 + 授予宿主四件套 ====================

        /// <summary>
        /// 反例定位：把 TargetRules 拆成"Friendly 一条 + 人类一条"⇒ 变成 OR（"人类条"断言必红）；
        /// 把 `GrantToHost` 去掉 ⇒ 授予落在附属自己身上，宿主那几条必红。
        /// </summary>
        public void TestCq023_结附人类与宿主授予()
        {
            var tmpl = LoadCq("CQ023_duangangjian");

            Assert.AreEqual(1, tmpl.TargetRules.Count,
                "「本方 ＋ 人类」必须是**同一条**规则的两个 Restrictions（多条 TargetRule 是 OR）");
            var rule = tmpl.TargetRules[0];
            Assert.AreEqual(TargetKind.Character, rule.Kind, "结附目标大类＝角色");
            Assert.IsTrue(rule.Restrictions.Contains(TargetRestriction.Friendly), "须是**本方**角色");
            Assert.IsTrue(rule.Restrictions.Contains(TargetRestriction.CurrentSubCategory), "须是**人类**角色");
            Assert.AreEqual("人类", rule.Param, "子类别参数＝人类");

            Assert.IsNotNull(FindEffect(tmpl, "CQ023_1_Barrier"), "屏障必须声明");
            var grant = FindEffect(tmpl, "CQ023_2_GrantToHost");
            Assert.IsNotNull(grant, "持续授予必须声明");
            Assert.IsTrue(grant.GrantToHost, "授予落点＝结附宿主（不是附属自身）");

            var game = NewGame(2);
            var areas = Areas(game);
            var host = game.CardManager.CreateCardInstance(Probe("t_host", subs: new[] { "人类" }), 1);
            game.ZoneManager.MoveToArea(host, areas[0], 1);
            int defBefore = host.GetAttribute("防御");

            var sword = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(sword, host);

            Assert.IsTrue(host.HasIcon("黑刀"), "宿主获得［黑刀］");
            Assert.IsTrue(host.HasIcon("黑星"), "宿主获得［黑星］");
            Assert.IsTrue(host.HasActiveKeyword("领袖"), "宿主获得领袖");
            Assert.AreEqual(defBefore + 1, host.GetAttribute("防御"), "宿主 +1 防御力");
            Assert.IsFalse(sword.HasIcon("黑刀"), "授予不落在附属自己身上");
        }

        // ==================== ④ CQ026：墓地 ≥ 7 的门槛 ====================

        /// <summary>反例定位：把前提 `GraveyardAtLeast` 改成恒 true ⇒ "墓地 6 张时没有图标"必红。</summary>
        public void TestCq026_墓地门槛()
        {
            var game = NewGame(2);
            var areas = Areas(game);

            var src = game.CardManager.CreateCardInstance(LoadCq("CQ026_mutianshiliruier"), 1);
            game.ZoneManager.MoveToArea(src, areas[0], 1);
            EffectEngine.Instance.RegisterPersistent(src);

            var fills = new List<CardInstance>();
            for (int i = 0; i < 6; i++)
            {
                var c = game.CardManager.CreateCardInstance(Probe("t_grave" + i), 1);
                game.ZoneManager.MoveToGraveyard(c, 1);
                fills.Add(c);
            }
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsFalse(src.HasIcon("黑眼"), "墓地 6 张 ⇒ 未达门槛，没有［黑眼］");
            Assert.IsFalse(src.HasIcon("黑刀"), "墓地 6 张 ⇒ 没有［黑刀］");

            var seventh = game.CardManager.CreateCardInstance(Probe("t_grave7"), 1);
            game.ZoneManager.MoveToGraveyard(seventh, 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsTrue(src.HasIcon("黑眼"), "墓地 7 张 ⇒ 获得［黑眼］");
            Assert.IsTrue(src.HasIcon("黑刀"), "墓地 7 张 ⇒ 获得［黑刀］");

            // 掉回 6 张 ⇒ 立刻失去（持续层重判）：把刚放进去的那张移出手牌
            game.ZoneManager.MoveToHand(seventh, 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsFalse(src.HasIcon("黑眼"), "掉回 6 张 ⇒ ［黑眼］立即消失");
        }

        // ==================== ⑤ CQ002：打法术牌→1 伤害（结构） ====================

        public void TestCq002_法术牌反应触发()
        {
            var tmpl = LoadCq("CQ002_benjiemingfulankelin");
            var e = FindEffect(tmpl, "CQ002_2_DamageOnSorceryPlayed");
            Assert.IsNotNull(e, "第二条必须声明");
            Assert.AreEqual(EffectTiming.OnCardPlayed, e.Timing, "时机＝任意卡被打出");
            Assert.AreEqual("类别:事务;子类别:法术", e.EventCardFilter, "事件卡门禁＝法术牌");
            Assert.AreEqual("本方", e.EventCardRelation, "只认本方打出的法术牌");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标＝角色");
            Assert.IsTrue(e.Target.AllAreas, "卡文没有「本地区」⇒ 不限地区");
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[0].Verb, "动作＝造成伤害");
            Assert.AreEqual("1", e.Actions[0].Args[0], "1 点伤害");

            // ① 现已落地（NP41 补了「牌库顶 N|M:条件」与「任意数量」两项原语）⇒ 这边只锁"确实声明了"，
            // 形态与牌库顶 4/8 的逐条断言在 `Np41Tests.TestNp41_Cq002进场检索形态`。
            Assert.IsNotNull(FindEffect(tmpl, "CQ002_1_EnterSearchTopDeckSorcery"),
                "① 已由 NP41 落地（曾经的 `CQ002_1_SearchTop4Or8` 是被拒的占位名，不得复活）");
            Assert.IsNull(FindEffect(tmpl, "CQ002_1_SearchTop4Or8"),
                "旧占位 EffectId 不得复活（那是以‘无原语可写’为前提命名的）");
        }

        // ==================== ⑥ CQ037：隐秘对抗 +4 与胜利指示物 ====================

        public void TestCq037_隐秘对抗加成与指示物()
        {
            var tmpl = LoadCq("CQ037_nigulasileimeidashi");

            var duel = FindEffect(tmpl, "CQ037_3_SecretDuelWithBonus4");
            Assert.IsNotNull(duel, "进场触发必须声明");
            Assert.AreEqual(EffectTiming.EnterTrigger, duel.Timing, "时机＝进场触发");
            Assert.AreEqual(2, duel.Actions.Count, "两个动作：挂加成 → 打对抗");
            Assert.AreEqual(ActionVerb.NextSecretDuelBonus, duel.Actions[0].Verb, "先挂「下一次对抗」的加成");
            Assert.AreEqual("4", duel.Actions[0].Args[0], "加成 +4");
            Assert.AreEqual(ActionVerb.SecretDuel, duel.Actions[1].Verb, "再打隐秘对抗");
            Assert.IsFalse(duel.Actions[0].ThenDependent, "挂加成是独立动作（前段无关）");

            var won = FindEffect(tmpl, "CQ037_4_GolemTokenOnDuelWon");
            Assert.IsNotNull(won, "胜利触发必须声明");
            Assert.AreEqual(EffectTiming.OnSecretDuelWon, won.Timing, "时机＝隐秘对抗分出胜者");
            Assert.AreEqual("WinnerIsSelf", won.Condition?.Predicate, "只在本方获胜时触发");
            Assert.AreEqual(ActionVerb.GenerateToken, won.Actions[0].Verb, "动作＝生成指示物");
            Assert.AreEqual("TK004_lianjinjuxiang", won.Actions[0].Args[0], "模板＝炼金巨像");
            Assert.AreEqual("目标地区", won.Actions[0].Args[2], "落点＝玩家选定的目标地区");

            // 【NP42·2026-11-16】前提词条**已放行**：允许声明「【隐秘】领袖/传闻」，但必须带门控——
            // 契约表达的是**语义**（"不得算作无条件印刷词条"），不再是"整条不许声明"（旧写法在 NP42 后必红）。
            // 行为侧由 `Np42PrereqKeywordTests` 守（无标志不成立 / 有标志成立 / 撤销即失效）。
            Assert.IsTrue(tmpl.HasInherentKeyword("领袖"), "【隐秘】领袖 已按前提词条声明（NP42 后允许）");
            Assert.IsFalse(tmpl.HasUnconditionalInherentKeyword("领袖"),
                "带 PrereqSpec 的授予**不得**被当成卡面印刷词条（否则没有【隐秘】也照常生效）");
            Assert.IsFalse(tmpl.HasUnconditionalInherentKeyword(Script.Manager.FamousKeywordRule.Keyword),
                "【隐秘】传闻 同理：不算无条件印刷词条");
        }
    }
}
