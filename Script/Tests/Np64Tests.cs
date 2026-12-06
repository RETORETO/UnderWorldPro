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
    /// 【NP64·2026-11-18】**视作操控的虚拟附属**（CQ039 超元域③）＋ 「你操控的 X 数量」计数 ＋ CQ007①。
    ///
    /// 用户裁定（本批立案依据）：CQ039「视作你操控一个具有互联网/媒体子类别的附属」**不在场**——
    /// 它没有卡实例、不占地区、不能被指定/消灭/移动，只让"你操控的某类对象数量"多 1，
    /// 用途是与 WM006「X 等于你所操控的其他互联网、媒体、工程师数量之和」互动。
    ///
    /// 因此本批新增的是**只读计数**，不是"生成附属"：
    ///  · `EffectData.VirtualAttachmentSubCategories` ＋ `VirtualAttachmentZone` 声明；
    ///  · `Script.Manager.VirtualAttachments`（判定唯一收口，现算，不登记持久授予）；
    ///  · 取值表达式 `计数:操控:阵营:子类别列表[:排除自身]`（`ControlledPermanentCountRule`）——
    ///    跨区域数"争夺区正面角色 ＋ 附属区附属 ＋ 计分区虚拟附属"；
    ///    `计数:区域:…` 服务不了这个卡文（它问的是"某区域内"，且虚拟附属不是卡）。
    ///
    /// 反向验证（逐条实测转红后恢复，见工单 NP64 回执）：
    ///  ① 虚拟附属不看区域（在手里也生效）⇒ 反例红；
    ///  ② 每个子类别各计 1（互联网＋媒体＝2）⇒ 反例红；
    ///  ③ 把虚拟附属也塞进 `计数:区域:争夺区:角色` ⇒ "不进实体计数"那条红；
    ///  ④ 阵营段当装饰（不看 pid）⇒ 敌方计数那条红。
    /// </summary>
    public class Np64Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        private const string ExprControl = "计数:操控:自己:互联网,媒体,工程师:排除自身";
        private const string ExprZoneChars = "计数:区域:争夺区:角色:自己:互联网,媒体,工程师:全部:排除自身";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261125 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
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

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, int cost = 2, int defense = 5,
            string[] subs = null, CardCategory cat = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Strength = 0, Defense = defense,
                Colors = new Array<CardColor> { CardColor.Brown },
                SubCategories = new Array<string>(),
            };
            if (subs != null) foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        /// <summary>把一张 CQ039 实例放进该玩家的计分区（虚拟附属的生效区域）。</summary>
        private static CardInstance InScore(GameInitializer game, PlayerCardData tmpl, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToScore(card, playerId);
            return card;
        }

        private static void PutCouncils(GameInitializer game)
        {
            var data = Godot.ResourceLoader.Load<CouncilCardData>(CouncilDir + "MSJC015_yinshi.tres");
            for (int pid = 1; pid <= 2; pid++)
            {
                game.ZoneManager.ClearCouncilZone(pid);
                game.ZoneManager.MoveToCouncil(game.CardManager.CreateCardInstance(data, pid), pid);
            }
        }

        private static int Count(GameInitializer game, CardInstance src, string expr)
        {
            var ctx = new EffectValueResolver.ValueContext
            {
                Source = src,
                ZoneManager = game.ZoneManager,
                CardManager = game.CardManager,
                PlayerManager = game.PlayerManager,
                AreaManager = game.AreaManager,
            };
            var r = EffectValueResolver.Evaluate(expr, in ctx, out int v, out string why);
            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Ok, r, $"表达式应可求值：「{expr}」（{why}）");
            return v;
        }

        // ==================== 形态 ====================

        /// <summary>
        /// 形态锁：CQ039 两条持续各就各位——② 是**双方**光环＋本地区＋工程师筛选；
        /// ③ 是虚拟附属声明（子类别串＋区域），且**不是** IsAura、不生成任何东西。
        /// </summary>
        public void TestNp61_CQ039两条持续形态()
        {
            var tmpl = LoadCq("CQ039_chaoyuanyu");

            var aura = Find(tmpl, "CQ039_2_AuraEngineersLocal");
            Assert.IsNotNull(aura, "CQ039② 必须已落地");
            Assert.AreEqual(EffectTiming.Continuous, aura.Timing, "时机＝持续");
            Assert.IsTrue(aura.IsAura, "② 是光环");
            Assert.AreEqual("双方", aura.AuraRelation, "★卡文只写「所有本地区的工程师」，不限阵营");
            Assert.IsTrue(aura.AuraLocalZoneOnly, "★只作用于本地区");
            Assert.AreEqual("工程师", aura.AuraFilterSubCategory, "筛选＝工程师子类别");
            Assert.AreEqual(2, aura.ContinuousGrants.Count, "授予两项图标");
            Assert.AreEqual("白眼", aura.ContinuousGrants[0].Value, "第一项＝白眼");
            Assert.AreEqual("黑星", aura.ContinuousGrants[1].Value, "第二项＝黑星");
            Assert.AreEqual("Icon", aura.ContinuousGrants[0].Kind, "授予种类＝图标（不是属性）");

            var virt = Find(tmpl, "CQ039_3_VirtualAttachmentInScoreZone");
            Assert.IsNotNull(virt, "CQ039③ 必须已落地");
            Assert.AreEqual(EffectTiming.Continuous, virt.Timing, "时机＝持续");
            Assert.AreEqual("互联网,媒体", virt.VirtualAttachmentSubCategories,
                "★一个虚拟附属同时具有互联网与媒体两个子类别（不是两个虚拟附属）");
            Assert.AreEqual("计分区", virt.VirtualAttachmentZone, "★生效区域＝计分区");
            Assert.IsFalse(virt.IsAura, "★虚拟附属不是光环——它不改任何在場卡的任何属性");
            Assert.AreEqual(0, virt.ContinuousGrants?.Count ?? 0, "★不授予任何东西（没有卡可授予）");
        }

        // ==================== 虚拟附属 → 计数 ====================

        /// <summary>
        /// 正例：CQ039 在计分区 ⇒ 「你操控的互联网/媒体/工程师」+1（排除自身后仍 +1，因为它是**另一张**卡）。
        /// 这是用户那句「WM006 在场时持续效果会因 CQ039 数值增加」的可执行形式。
        /// </summary>
        [Scenario("SCN-CQ039-AURA-ENGINEER")]
        public void TestNp61_计分区生效时操控计数加一()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var src = OnField(game, Probe("T_np61_src"), 1, area);

            Assert.AreEqual(0, Count(game, src, ExprControl), "前置：场上没有互联网/媒体/工程师对象");

            var cq = LoadCq("CQ039_chaoyuanyu");
            InScore(game, cq, 1);

            Assert.AreEqual(1, Count(game, src, ExprControl),
                "★CQ039 在**本方计分区** ⇒ 视作操控一个互联网/媒体附属 ⇒ 计数 +1");
        }

        /// <summary>
        /// 负例面：同一张 CQ039 在**手牌**里（或敌方计分区）⇒ 不贡献。
        /// "在计分区内"是这条效果的**全部**前提，不能写成"有这张卡就算"。
        /// </summary>
        public void TestNp61_不在计分区不计数()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var src = OnField(game, Probe("T_np61_src"), 1, area);
            var cq = LoadCq("CQ039_chaoyuanyu");

            var inHand = game.CardManager.CreateCardInstance(cq, 1);
            game.ZoneManager.MoveToHand(inHand, 1);
            Assert.AreEqual(0, Count(game, src, ExprControl), "★在手里 ⇒ 不生效");

            game.ZoneManager.MoveToArea(inHand, area, 1);
            Assert.AreEqual(0, Count(game, src, ExprControl), "★在争夺区（作为地区卡在场）⇒ 也不是附属，不贡献");

            game.ZoneManager.MoveToScore(inHand, 2);
            Assert.AreEqual(0, Count(game, src, ExprControl), "★在**敌方**计分区 ⇒ 不是「你操控的」，不贡献");
        }

        /// <summary>
        /// 一张超元域**只算一个**：它同时具有互联网与媒体两个子类别，但声明的是"一个附属"。
        /// 若按子类别逐项计数，WM006 的 X 会直接翻倍——这是最容易写错的一处。
        /// </summary>
        public void TestNp61_同一张卡只算一个虚拟附属()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var src = OnField(game, Probe("T_np61_src"), 1, area);
            var cq = LoadCq("CQ039_chaoyuanyu");

            InScore(game, cq, 1);
            InScore(game, cq, 1);
            Assert.AreEqual(2, Count(game, src, ExprControl), "两张超元域 ⇒ 2（各算一个）");

            var onlyInternet = Count(game, src, "计数:操控:自己:互联网:排除自身");
            var onlyEngineer = Count(game, src, "计数:操控:自己:工程师:排除自身");
            Assert.AreEqual(2, onlyInternet, "★按单个子类别命中时仍是 2，不是 4");
            Assert.AreEqual(0, onlyEngineer, "超元域没有工程师子类别 ⇒ 单独筛工程师命中 0");
        }

        /// <summary>
        /// 🔴 用户裁定的核心：「不在场」。它**不能**被"按区域的实体计数"看见——
        /// `计数:区域:争夺区:角色:…` 与 `计数:区域:争夺区:附属:…` 都不因它变化。
        /// 若哪天有人图省事把它做成真实卡实例，这条会立刻红。
        /// </summary>
        public void TestNp61_虚拟附属不进区域实体计数()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var src = OnField(game, Probe("T_np61_src"), 1, area);
            var cq = LoadCq("CQ039_chaoyuanyu");

            int charsBefore = Count(game, src, ExprZoneChars);
            int attachBefore = Count(game, src, "计数:区域:争夺区:附属:自己:互联网:全部");
            InScore(game, cq, 1);

            Assert.AreEqual(charsBefore, Count(game, src, ExprZoneChars),
                "★只按区域的角色计数不变（虚拟附属不是争夺区角色）");
            Assert.AreEqual(attachBefore, Count(game, src, "计数:区域:争夺区:附属:自己:互联网:全部"),
                "★只按区域的附属计数不变（虚拟附属不是附属卡）");
            Assert.AreEqual(1, Count(game, src, ExprControl),
                "对照：同一次布局下「操控」计数确实 +1 —— 两个口径的差别就在这里");
        }

        /// <summary>
        /// 敌方阵营段不是装饰：`计数:操控:对手:…` 数的是对手的虚拟附属。
        /// </summary>
        public void TestNp61_阵营段区分敌我()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var src = OnField(game, Probe("T_np61_src"), 1, area);
            var cq = LoadCq("CQ039_chaoyuanyu");
            InScore(game, cq, 2);

            Assert.AreEqual(0, Count(game, src, "计数:操控:自己:互联网,媒体,工程师:排除自身"),
                "★敌方计分区的超元域不算「你操控的」");
            Assert.AreEqual(1, Count(game, src, "计数:操控:对手:互联网,媒体,工程师:排除自身"),
                "★按对手口径数才命中 1");
        }

        // ==================== CQ039② 光环 ====================

        /// <summary>
        /// 本地区所有工程师（**双方**）获得［白眼］［黑星］；非工程师、别地区的工程师不受影响。
        /// </summary>
        // 光环节点的卡级证据（B4-2）：本地区＋**双方**工程师＋非工程师/别地区不吃。
        [Scenario("SCN-CQ039-LOCAL-ENGINEER-AURA")]
        public void TestNp61_CQ039光环给本地区工程师白眼黑星()
        {
            var game = NewGame();
            var areas = Areas(game);
            string area0 = areas[0], area1 = areas[1];

            var mine = OnField(game, Probe("T_np61_eng_mine", subs: new[] { "工程师" }), 1, area0);
            var theirs = OnField(game, Probe("T_np61_eng_theirs", subs: new[] { "工程师" }), 2, area0);
            var notEngineer = OnField(game, Probe("T_np61_soldier", subs: new[] { "士兵" }), 1, area0);
            var farEngineer = OnField(game, Probe("T_np61_eng_far", subs: new[] { "工程师" }), 1, area1);

            Assert.IsFalse(mine.HasIconRaw("白眼"), "前置：光环生效前没有白眼");

            var cq = LoadCq("CQ039_chaoyuanyu");
            OnField(game, cq, 1, area0);            // 作为地区卡进本地区

            Assert.IsTrue(mine.HasIconRaw("白眼"), "★本方工程师获得白眼");
            Assert.IsTrue(mine.HasIconRaw("黑星"), "★本方工程师获得黑星");
            Assert.IsTrue(theirs.HasIconRaw("白眼"), "★卡文没写「本方」⇒ 敌方工程师同样获得");
            Assert.IsFalse(notEngineer.HasIconRaw("白眼"), "★不是工程师 ⇒ 不获得");
            Assert.IsFalse(farEngineer.HasIconRaw("白眼"), "★不同地区 ⇒ 不获得（本地区限定）");
        }

        // ==================== CQ007① ====================

        /// <summary>
        /// CQ007①：秘社没有【隐秘】⇒ 进场触发放一个。
        /// 条件走 `CouncilMarkEquals`（已有谓词，参数 `<标志名>,<数量>`）——
        /// ⚠ 上一轮曾把这条记成"缺秘社标志谓词"，是误判，本批如实纠正。
        /// </summary>
        public void TestNp61_CQ007没有隐秘时放一个()
        {
            var game = NewGame();
            PutCouncils(game);
            var tmpl = LoadCq("CQ007_feibi");
            var e = Find(tmpl, "CQ007_1_PlaceSecretIfNone");
            Assert.IsNotNull(e, "CQ007① 必须已落地");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "时机＝进场触发");
            Assert.AreEqual("CouncilMarkEquals|隐秘,0", e.Condition.Predicate, "条件＝秘社上没有【隐秘】");
            Assert.IsFalse(e.Forced, "卡文起头是「进场触发：」不是「强制触发：」⇒ 可选（§8.3.3 起头四字判据）");

            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "前置：没有隐秘");

            var src = OnField(game, tmpl, 1, Areas(game)[0]);
            game.EffectEngine.ResolveEffect(e, src, null);

            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "★放了一个【隐秘】");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret),
                "只放本方的秘社，不碰对手");
        }

        /// <summary>
        /// 已有【隐秘】⇒ 条件不成立，不做事（"若……则"是有前提的，不是"每张菲碧都送一个"）。
        /// </summary>
        public void TestNp61_CQ007已有隐秘不放()
        {
            var game = NewGame();
            PutCouncils(game);
            var tmpl = LoadCq("CQ007_feibi");
            var e = Find(tmpl, "CQ007_1_PlaceSecretIfNone");

            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 1);
            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "前置：已有 1 个");

            var src = OnField(game, tmpl, 1, Areas(game)[0]);
            Assert.IsFalse(game.EffectEngine.EvaluateCondition("CouncilMarkEquals", src, null, param: "隐秘,0"),
                "★条件应为假（已有隐秘）");
            game.EffectEngine.ResolveEffect(e, src, null);

            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "★没有多放（仍是 1 个）");
        }
    }
}
