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
    /// 【后续卡包首批·2026-11-15】TK 首组 7 张 ＋ CQ 首组 5 张 与它们所需的四个原语：
    ///  · **NP37-A** 持续授予的落点可以是「结附的地区」（`EffectEngine.ResolveGrantTarget` ＋ 撤销收口）；
    ///  · **NP02-C** 光环子类别**并集**（`AuraFilterSubCategory="机械,魔像"`，且不双授）；
    ///  · **NP02-D** 光环按**颜色**筛选（`AuraFilterColor`，颜色是独立维度）；
    ///  · **NP37-B** 前提「操控某子类别角色（任意地区）」（`PrereqKind.ControlsSubCategoryCharacter`）；
    ///  · **NP06-B** 卡自身条件减费（`ExtraCostSpec.ConditionKind`，方案 A）。
    ///
    /// 覆盖纪律：每个原语都给「正例＋反例」，并对"摘掉修复即红"的位置在用例注释里写明。
    /// </summary>
    public class TkCqFirstBatchTests : TestRunner
    {
        // 多个用例反复加载 TK002 模板，先排空旧资源的终结器，避免与下一次加载交错。
        protected override bool CollectBetweenCases => true;

        private const string TkDir = "res://Cards/Data/PlayerCards/TK/";
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 67 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData LoadTk(string name) => Load(TkDir + name);
        private static PlayerCardData LoadCq(string name) => Load(CqDir + name);

        private static PlayerCardData Load(string resPath)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(resPath + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        /// <summary>造一个**受控子类别**的地区（用例要精确控制"有没有黄昏/异界"）。</summary>
        private static string RegisterArea(GameInitializer game, string uid, int slot, params string[] subs)
        {
            var data = new AreaCardData { UID = uid, CardName = "地区_" + uid };
            foreach (var s in subs ?? System.Array.Empty<string>()) data.SubCategories.Add(s);
            var inst = game.CardManager.CreateCardInstance(data, 0);
            game.AreaManager.RegisterArea(uid, slot, inst);
            return uid;
        }

        /// <summary>探针卡：只在用例里造，用来表达"某子类别 / 某颜色 / 某卡名"的角色。</summary>
        private static PlayerCardData Probe(string uid, string[] subs = null, CardColor[] colors = null,
            string cardName = null, CardCategory category = CardCategory.Character, int defense = 2)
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
            if (subs != null) foreach (var s in subs) tmpl.SubCategories.Add(s);
            if (colors != null) foreach (var c in colors) tmpl.Colors.Add(c);
            else tmpl.Colors.Add(CardColor.Brown);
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

        // ==================== ① 结构：TK 类别数据（用户 2026-11-15 裁定） ====================

        /// <summary>
        /// 指示物类别是**既有规定**：指示物角色 `Token|Character`＝33、指示物附属 `Token|Attachment`＝36。
        /// 这 10 张模板原先都填 `0`，属**模板填入错误**（结附类因此根本不进结附结算）。
        /// 反例：把任一值改回 0 ⇒ 本用例直接红；且 TK002/TK012 的结附行为用例也会跟着红。
        /// </summary>
        public void TestTk_指示物类别数据()
        {
            Assert.AreEqual(33, (int)LoadTk("TK001_xingshi").CategoryFlag, "TK001 指示物角色＝33");
            Assert.AreEqual(36, (int)LoadTk("TK002_huanghunjieyu").CategoryFlag, "TK002 指示物附属＝36");
            Assert.AreEqual(33, (int)LoadTk("TK003_jingcha").CategoryFlag, "TK003 指示物角色＝33");
            Assert.AreEqual(33, (int)LoadTk("TK005_mengyan").CategoryFlag, "TK005 指示物角色＝33");
            Assert.AreEqual(33, (int)LoadTk("TK006_xianlingdoushi").CategoryFlag, "TK006 指示物角色＝33");
            Assert.AreEqual(36, (int)LoadTk("TK012_wangzhan").CategoryFlag, "TK012 指示物附属＝36");
            Assert.AreEqual(33, (int)LoadTk("TK013_yelang").CategoryFlag, "TK013 指示物角色＝33");
            // 暂缓卡不得被顺手改动
            Assert.AreEqual(0, (int)LoadTk("TK007_xianshoubiaozhi").CategoryFlag, "TK007 暂缓：数据未动");
            Assert.AreEqual(0, (int)LoadTk("TK011_xiugesidehexinqu").CategoryFlag, "TK011 暂缓：数据未动");
        }

        // ==================== ② 结构：结附地区 / 授予落点 ====================

        public void TestTk002_结构与落点声明()
        {
            var tmpl = LoadTk("TK002_huanghunjieyu");
            Assert.IsTrue(tmpl.TargetRules != null && tmpl.TargetRules.Count == 1, "结附于地区：必须有且只有一条目标规则");
            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules[0].Kind, "目标大类＝地区");

            var e = FindEffect(tmpl, "TK002_1_GrantAreaSubCategories");
            Assert.IsNotNull(e, "TK002 必须有授予地区子类别的持续效果");
            Assert.IsTrue(e.GrantToHost, "落点＝结附的宿主（地区实例）");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续效果");
            Assert.IsTrue(e.ContinuousGrants.Count == 2, "黄昏与异界＝两条授予（同一条效果）");
            Assert.AreEqual("SubCategory", e.ContinuousGrants[0].Kind, "授予种类＝子类别");
            Assert.AreEqual("黄昏", e.ContinuousGrants[0].Value, "第一项＝黄昏");
            Assert.AreEqual("异界", e.ContinuousGrants[1].Value, "第二项＝异界");

            var site = LoadTk("TK012_wangzhan");
            Assert.IsTrue(site.TargetRules != null && site.TargetRules.Count == 1
                          && site.TargetRules[0].Kind == TargetKind.Area, "TK012 结附于目标地区");
        }

        // ==================== ③ 行为：NP37-A 授予落在结附的地区，且撤销干净 ====================

        /// <summary>
        /// 反例定位：把 `ResolveGrantTarget` 的地区分支摘掉 ⇒ "授予后命中"必红；
        /// 把撤销侧改回"只查 CardManager" ⇒ "注销后回落 false"必红（地区实例不在 CardManager，会回落到来源卡）。
        /// </summary>
        public void TestNp37A_授予落在结附的地区()
        {
            var game = NewGame(2);
            string areaUid = RegisterArea(game, "t_area_plain", 40, "城市");   // 只印『城市』

            Assert.IsFalse(game.AreaManager.AreaHasSubCategory(areaUid, "黄昏"), "前置：结附前地区没有『黄昏』");
            Assert.IsFalse(game.AreaManager.AreaHasSubCategory(areaUid, "异界"), "前置：结附前地区没有『异界』");

            var attach = game.CardManager.CreateCardInstance(LoadTk("TK002_huanghunjieyu"), 1);
            game.ZoneManager.AttachAndRegister(attach, null, areaUid);   // 结附即注册持续效果

            Assert.AreEqual(CardZone.AttachedZone, attach.CurrentZone, "前置：附属在附属区");
            Assert.IsTrue(attach.AttachedTo == null, "前置：结附地区时 AttachedTo 为空（宿主是地区不是卡）");
            // ★反例：`ResolveGrantTarget` 没有地区分支时，这两条会红（授予被判"无宿主"丢弃）
            Assert.IsTrue(game.AreaManager.AreaHasSubCategory(areaUid, "黄昏"), "【NP37-A】授予落到地区实例：黄昏");
            Assert.IsTrue(game.AreaManager.AreaHasSubCategory(areaUid, "异界"), "【NP37-A】授予落到地区实例：异界");
            Assert.IsTrue(game.AreaManager.GetAreaInstance(areaUid).HasSubCategory("黄昏"),
                "授予写在**地区实例**上（不是模板）");

            EffectEngine.Instance.UnregisterPersistent(attach);
            Assert.IsFalse(game.AreaManager.AreaHasSubCategory(areaUid, "黄昏"), "注销后『黄昏』撤销干净");
            Assert.IsFalse(game.AreaManager.AreaHasSubCategory(areaUid, "异界"), "注销后『异界』撤销干净");
        }

        // ==================== ④ 行为：TK 首组关键词卡 ====================

        public void TestTk_关键词卡行为()
        {
            var game = NewGame(2);
            var areas = Areas(game);

            // TK001 迟缓：进场即横置（`ZoneManager.MoveToArea` 的 SlowKeywordRule 收口）
            var zombie = game.CardManager.CreateCardInstance(LoadTk("TK001_xingshi"), 1);
            game.ZoneManager.MoveToArea(zombie, areas[0], 1);
            Assert.IsTrue(zombie.IsTapped, "TK001 迟缓：进场即横置");

            // TK013 不能被装备结附：争夺区内注册静止标记
            var wolf = game.CardManager.CreateCardInstance(LoadTk("TK013_yelang"), 1);
            game.ZoneManager.MoveToArea(wolf, areas[0], 1);
            EffectEngine.Instance.RegisterPersistent(wolf);
            Assert.IsTrue(wolf.HasStaticFlag(StaticKind.CannotBeAttached), "TK013 注册 CannotBeAttached 静止标记");

            // TK006 护卫1：属性通道（不是关键词）
            var sprite = game.CardManager.CreateCardInstance(LoadTk("TK006_xianlingdoushi"), 1);
            game.ZoneManager.MoveToArea(sprite, areas[1], 1);
            EffectEngine.Instance.RegisterPersistent(sprite);
            Assert.AreEqual(1, sprite.GetAttribute("护卫"), "TK006 护卫1 走属性通道");

            // TK005 灵体：运行期关键词（灵体判定读 HasActiveKeyword）
            var nightmare = game.CardManager.CreateCardInstance(LoadTk("TK005_mengyan"), 1);
            game.ZoneManager.MoveToArea(nightmare, areas[1], 1);
            EffectEngine.Instance.RegisterPersistent(nightmare);
            Assert.IsTrue(nightmare.HasActiveKeyword("灵体"), "TK005 灵体");

            // TK003「公开」：这是**手牌期**词条（`KeywordEffects.Public()` 出厂 `Scope=HandZone`），
            // 而本卡是**指示物角色**——永远不会进手 ⇒ 该词条在本卡上**没有消费点**。
            // 能验的只有"按卡面如实声明"这一条（写错作用域会让它恒不生效，将来若从墓地/牌库召回就露馅）。
            var police = LoadTk("TK003_jingcha");
            var pubEffect = FindEffect(police, "TK003_1_Public");
            Assert.IsNotNull(pubEffect, "TK003 公开：即使指示物进不了手，也要按卡面声明");
            Assert.AreEqual(ZoneScope.HandZone, pubEffect.Scope,
                "「公开」是手牌期词条 ⇒ 作用域＝手牌（写成 AreaZone 等于恒不生效）");
        }

        // ==================== ⑤ 行为：NP02-C 光环子类别并集（不得双授） ====================

        /// <summary>反例定位：把 `AuraSubCategoryMatches` 退回"单值精确比较" ⇒ 魔像探针那条必红。</summary>
        public void TestNp02C_光环子类别并集()
        {
            var game = NewGame(2);
            var areas = Areas(game);

            var src = game.CardManager.CreateCardInstance(LoadCq("CQ001_daolingyuanpeienxi"), 1);
            game.ZoneManager.MoveToArea(src, areas[0], 1);

            var mech = game.CardManager.CreateCardInstance(Probe("t_mech", subs: new[] { "机械" }), 1);
            game.ZoneManager.MoveToArea(mech, areas[0], 1);
            var golem = game.CardManager.CreateCardInstance(Probe("t_golem", subs: new[] { "魔像" }), 1);
            game.ZoneManager.MoveToArea(golem, areas[1], 1);                 // 另一地区：全场本方
            var both = game.CardManager.CreateCardInstance(Probe("t_both", subs: new[] { "机械", "魔像" }), 1);
            game.ZoneManager.MoveToArea(both, areas[0], 1);

            EffectEngine.Instance.RegisterPersistent(src);

            Assert.IsTrue(mech.HasIcon("黑刀"), "机械角色获得［黑刀］");
            Assert.IsTrue(golem.HasIcon("黑刀"), "魔像角色获得［黑刀］（并集的第二项）");
            Assert.IsTrue(both.HasIcon("黑刀"), "同时是机械与魔像的角色也获得［黑刀］");
            Assert.AreEqual(1, both.GetAttribute("战斗"),
                "【并集去重】同时是机械和魔像只 +1 战斗（拆两条光环会变成 +2）");
        }

        // ==================== ⑥ 行为：NP02-D 光环按颜色筛选 ====================

        /// <summary>反例定位：把 `AuraFilterColor` 判定恒返回 true ⇒ "蓝角色不吃"必红。</summary>
        [Scenario("SCN-CQ017-AURA-GRAY-LOCAL")]
        public void TestNp02D_光环按颜色筛选()
        {
            var game = NewGame(2);
            var areas = Areas(game);

            var src = game.CardManager.CreateCardInstance(LoadCq("CQ017_shaolangzhongwei"), 1);
            game.ZoneManager.MoveToArea(src, areas[0], 1);

            var grayAlly = game.CardManager.CreateCardInstance(Probe("t_gray", colors: new[] { CardColor.Gray }), 1);
            game.ZoneManager.MoveToArea(grayAlly, areas[0], 1);
            var blueAlly = game.CardManager.CreateCardInstance(Probe("t_blue", colors: new[] { CardColor.Blue }), 1);
            game.ZoneManager.MoveToArea(blueAlly, areas[0], 1);
            var grayFar = game.CardManager.CreateCardInstance(Probe("t_grayfar", colors: new[] { CardColor.Gray }), 1);
            game.ZoneManager.MoveToArea(grayFar, areas[1], 1);
            var grayEnemy = game.CardManager.CreateCardInstance(
                Probe("t_grayenemy", colors: new[] { CardColor.Gray }), 2);
            game.ZoneManager.MoveToArea(grayEnemy, areas[0], 2);

            EffectEngine.Instance.RegisterPersistent(src);

            Assert.IsTrue(grayAlly.HasIcon("黑刀"), "本地区本方【灰】角色获得［黑刀］");
            Assert.IsTrue(grayAlly.HasActiveKeyword("撤回"), "同一份授予里的『撤回』也在");
            Assert.IsFalse(blueAlly.HasIcon("黑刀"), "【蓝】角色不吃（颜色筛选生效）");
            Assert.IsFalse(grayFar.HasIcon("黑刀"), "【灰】但在别的地区 ⇒ 不吃（仅本地区）");
            Assert.IsFalse(grayEnemy.HasIcon("黑刀"), "敌方【灰】角色不吃");
            Assert.IsFalse(src.HasIcon("黑刀"), "源卡自身不授予（『其他』）");
        }

        // ==================== ⑦ 行为：NP37-B 前提「操控某子类别角色」 ====================

        /// <summary>
        /// 反例定位：把 `ControlsSubCategoryCharacter` 的判定改成"只看本地区" ⇒ "另一地区的机械也满足"必红；
        /// 把 `IsCovert` 过滤摘掉 ⇒ 暗藏者那条必红。
        /// </summary>
        public void TestNp37B_前提操控子类别角色()
        {
            var game = NewGame(2);
            var areas = Areas(game);

            var src = game.CardManager.CreateCardInstance(LoadCq("CQ001_daolingyuanpeienxi"), 1);
            game.ZoneManager.MoveToArea(src, areas[0], 1);
            var android = game.CardManager.CreateCardInstance(Probe("t_android", subs: new[] { "人工智能" }), 1);
            game.ZoneManager.MoveToArea(android, areas[1], 1);      // 另一地区
            var mech = game.CardManager.CreateCardInstance(Probe("t_mech2", subs: new[] { "机械" }), 1);
            game.ZoneManager.MoveToArea(mech, areas[1], 1);

            EffectEngine.Instance.RegisterPersistent(src);
            // 判定口径与本仓 LC011（同为"前提→授予关键词"）一致：看**运行期授予**（`HasKeyword`）。
            // ⚠ 不用 `HasActiveKeyword`：它对"卡面声明过的关键词"会回落到模板声明而**不看前提**
            //   （`PlayerTemplate.HasInherentKeyword` 无视 `PrereqSpec`），前提形同虚设——那是既有的
            //   全局缺陷（已记入执行记录，另立工单），不是本卡引入的。
            Assert.IsTrue(src.HasKeyword("屏障"), "操控人工智能角色（不限地区）⇒ 屏障");
            Assert.IsTrue(src.HasKeyword("机动"), "操控机械角色 ⇒ 机动（并集的第二项）");

            game.ZoneManager.MoveToGraveyard(android, 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsFalse(src.HasKeyword("屏障"), "人工智能角色离场 ⇒ 屏障立即消失");

            // 反例：暗藏者不算「角色」
            var covertMech = game.CardManager.CreateCardInstance(Probe("t_covertmech", subs: new[] { "魔像" }), 1);
            game.ZoneManager.MoveToArea(covertMech, areas[0], 1);
            covertMech.IsCovert = true;
            game.ZoneManager.MoveToGraveyard(mech, 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsFalse(src.HasKeyword("机动"), "暗藏的魔像角色不算「角色」⇒ 机动不成立");
        }

        // ==================== ⑧ NP06-B：卡自身条件减费（结构＋谓词） ====================

        public void TestNp06B_条件减费()
        {
            var tmpl = LoadCq("CQ020_huzhongfuren");
            Assert.IsNotNull(tmpl.ExtraCost, "CQ020 必须声明额外费用");
            Assert.AreEqual(ExtraCostKind.ConditionalDiscount, tmpl.ExtraCost.Kind, "种类＝条件减费");
            Assert.AreEqual(ExtraCostDiscountCondition.ControlsNamedCharacter, tmpl.ExtraCost.ConditionKind,
                "【方案 A】条件种类＝按卡名查场上角色");
            Assert.AreEqual("阿瓦隆隐士", tmpl.ExtraCost.ConditionParam, "条件参数＝阿瓦隆隐士");
            Assert.AreEqual(2, tmpl.ExtraCost.DiscountAmount, "减 2");
            Assert.IsFalse(tmpl.ExtraCost.Mandatory, "不满足＝全价打出，永不阻塞");

            var game = NewGame(2);
            var areas = Areas(game);
            var avalon = game.CardManager.CreateCardInstance(
                Probe("t_avalon", cardName: "阿瓦隆隐士"), 1);
            game.ZoneManager.MoveToArea(avalon, areas[0], 1);
            Assert.IsTrue(EffectEngine.Instance.ControlsNamedCharacter(1, "阿瓦隆隐士"), "本方场上有隐士 ⇒ 条件成立");
            Assert.IsFalse(EffectEngine.Instance.ControlsNamedCharacter(2, "阿瓦隆隐士"), "对手的隐士不算");

            avalon.IsCovert = true;
            Assert.IsFalse(EffectEngine.Instance.ControlsNamedCharacter(1, "阿瓦隆隐士"), "暗藏的隐士不算「角色」");
        }

        // ==================== ⑨ 结构：CQ019 秘社附属与标志代价 ====================

        public void TestCq019_秘社附属与标志代价()
        {
            var tmpl = LoadCq("CQ019_damokelisizhijian");
            Assert.IsTrue(tmpl.TargetRules != null && tmpl.TargetRules.Count == 1, "结附于本方秘社：一条目标规则");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "宿主大类＝秘社");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "限本方秘社");

            var onEnter = FindEffect(tmpl, "CQ019_2_ChargeIfCouncilSentinel");
            Assert.IsNotNull(onEnter, "进场触发：秘社为哨兵则放充能标志");
            Assert.AreEqual("秘社是", onEnter.Condition.Predicate, "秘社名谓词（不是组织）");
            Assert.AreEqual("哨兵", onEnter.Condition.Param, "参数＝哨兵");
            Assert.IsFalse(onEnter.Forced, "卡文无『强制触发』⇒ 可选（8.3.3）");

            var dmg = FindEffect(tmpl, "CQ019_4_RemoveChargesDealX");
            Assert.IsNotNull(dmg, "移除 X 个充能标志造成 X 伤害");
            Assert.IsNotNull(dmg.CounterCost, "X＝发动代价");
            Assert.IsTrue(dmg.CounterCost.AmountByPlayerChoice, "X 由发动者选");
            Assert.IsTrue(dmg.CounterCost.SelfOnly, "只从本卡移除（卡文点名本卡）");
            Assert.AreEqual("代价数量", dmg.ValueExpr, "X 取『已支付的代价数量』（不是剩余标志数）");
            Assert.AreEqual("$X", dmg.Actions[0].Args[0], "伤害量＝$X");
        }

        // ==================== ⑩ 结构：CQ020 非资产 / 传闻 / ④ 暂缓 ====================

        [Scenario("SCN-CQ020-NONASSET")]
        [Scenario("SCN-CQ020-FAMOUS-WITH-SECRET")]
        public void TestCq020_词条与暂缓项()
        {
            var tmpl = LoadCq("CQ020_huzhongfuren");

            var nonAsset = FindEffect(tmpl, "CQ020_1_NonAsset");
            Assert.IsNotNull(nonAsset, "非资产必须声明");
            Assert.AreEqual("非资产", nonAsset.ContinuousGrants[0].Value, "授予关键词『非资产』");

            var famous = FindEffect(tmpl, "CQ020_2_FamousIfSecret");
            Assert.IsNotNull(famous, "【隐秘】传闻");
            Assert.IsNotNull(famous.PrereqSpec, "带前提");
            Assert.AreEqual(PrereqKind.CouncilMark, famous.PrereqSpec.Kind, "前提＝秘社标志");
            Assert.AreEqual(CouncilMarks.Secret, famous.PrereqSpec.Param, "前提标志＝隐秘");

            // 【2026-11-19 复核纠错】原用例断言"激活能力没有模式选择通道 ⇒ 不得声明 Modes"——**该结论已被推翻**：
            // `EnsureTriggerModeThenPush` / `ActivateAbility` 的激活链路会把选定模式写进 `StackEntry.ModeIndex`，
            // 先例 XQ022（`CharacterActivated` ＋ 两个 Modes）。④ 因此按三个模式落地：
            // 每个模式**放标志**（卡文有「标志」二字）而不是 `Gain` 直接加图标。
            var marker = FindEffect(tmpl, "CQ020_4_PlaceIconMarker");
            Assert.IsNotNull(marker, "④「三选一图标标志」必须已落地（A14／激活模式窗均已具备）");
            Assert.AreEqual(EffectTiming.CharacterActivated, marker.Timing, "时机＝角色激活能力");
            Assert.AreEqual(3, marker.Modes?.Count ?? 0, "三个选项：黑眼／黑刀／黑星");
            Assert.IsTrue(marker.MaxUsesPerTurn == 1, "「该能力每回合只能发动一次」");
            Assert.IsFalse(marker.Target?.CanTargetSelf ?? true, "「**另一个**目标角色」");
            foreach (var mode in marker.Modes)
            {
                Assert.AreEqual(ActionVerb.PlaceCounter, mode.Actions[0].Verb, "★放**标志**（不是 Gain 直接加图标）");
                Assert.AreEqual("目标", mode.Actions[0].Args[2], "落在目标角色上");
            }
        }

        // ==================== ③b 行为：TK002 生产路径（真实生成 → 地区得类别 → 消费者即时） ====================

        /// <summary>
        /// 用户裁定（2026-11-28）：「**黄昏地区**」的唯一判据是**该地区具有黄昏子类别**，
        /// 不是"该地区上有 TK002"。本用例把这个语义钉在两处：
        ///  · ⑤ 模板自带「黄昏」、**完全没有 TK002** 的地区同样成立（若判据被改成"本地区有 TK002"⇒ 必红）；
        ///  · ② 结附后地区**实例**获得子类别，TK002 离场即撤销（离场后仍算黄昏 ⇒ 必红）。
        ///
        /// 生产路径判别力：把 `SpawnTokensInArea` 的结附分支改回直连 `MoveToAttachedZone`
        /// ⇒ ③④ 必红（类别到手了，但 LC011 的屏障要等下一次任意移动才出现——用户实测现象）；
        /// 把 `ResolveGrantTarget` 的地区分支摘掉 ⇒ ② 必红。
        /// </summary>
        [Scenario("SCN-TK002-DUSK-IS-AREA-SUBCATEGORY")]
        public void TestTK002_生产路径_地区获黄昏且消费者即时()
        {
            var game = NewGame(3);
            var areas = Areas(game);
            string target = areas[0], other = areas[1];

            // ⑤ 另造一个**模板自带「黄昏」**、永远不会出现 TK002 的地区
            string printedDusk = RegisterArea(game, "t_area_printed_dusk", 90, "黄昏");

            var lc011 = Load("res://Cards/Data/PlayerCards/LC/LC011_huangyezhanglao");
            Assert.IsNotNull(lc011, "前置：LC011 模板可加载");

            var elderHere = game.CardManager.CreateCardInstance(lc011, 1);
            game.ZoneManager.MoveToArea(elderHere, target, 1);
            var elderThere = game.CardManager.CreateCardInstance(lc011, 1);
            game.ZoneManager.MoveToArea(elderThere, other, 1);
            var elderPrinted = game.CardManager.CreateCardInstance(lc011, 1);
            game.ZoneManager.MoveToArea(elderPrinted, printedDusk, 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);

            Assert.IsFalse(game.AreaManager.AreaHasSubCategory(target, "黄昏"), "前置：目标地区原本不是黄昏");
            Assert.IsFalse(elderHere.HasActiveKeyword("屏障"), "前置：目标地区的荒野长老没有屏障");

            // ⑤ 语义对照：印刷「黄昏」、**没有 TK002** 的地区同样算黄昏地区
            Assert.IsTrue(game.AreaManager.AreaHasSubCategory(printedDusk, "黄昏"),
                "【语义】黄昏＝地区子类别，与「本地区有没有 TK002」无关");
            Assert.IsTrue(elderPrinted.HasActiveKeyword("屏障"),
                "【语义】印刷为黄昏的地区（无 TK002）同样让 LC011 获得屏障");

            // 生产路径：真实秘社效果 MSLC05 → GenerateToken{TK002, 1, "目标地区", "结附"}
            var councilTmpl = Godot.ResourceLoader.Load<CouncilCardData>(
                "res://Cards/Data/CouncilCards/LC/MSLC05_liedizhanglao.tres");
            game.ZoneManager.ClearCouncilZone(1);
            var council = game.CardManager.CreateCardInstance(councilTmpl, 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            var e = councilTmpl.ActivationOptions[0].EffectDataList[0];
            // ⚠ 此处**不做任何手工登记、不做额外重算**：只验生产链路自身的即时性
            EffectEngine.Instance.ResolveEffect(e, council, null, target);

            // ② 结附落地：地区**实例**获得两个子类别（不是模板、也不是附属自身）
            Assert.IsTrue(game.AreaManager.AreaHasSubCategory(target, "黄昏"), "★TK002 结附后地区获得「黄昏」");
            Assert.IsTrue(game.AreaManager.AreaHasSubCategory(target, "异界"), "★TK002 结附后地区获得「异界」");
            Assert.IsFalse(game.AreaManager.AreaHasSubCategory(other, "黄昏"), "别的地区不获得「黄昏」");
            Assert.IsTrue(game.AreaManager.GetAreaInstance(target).HasSubCategory("黄昏"),
                "授予写在**地区实例**上");

            // ③④ 消费者同帧生效（没有任何下一次移动/重算）
            Assert.IsTrue(elderHere.HasActiveKeyword("屏障"),
                "★同一帧：LC011 位于黄昏地区 ⇒ 屏障（修复前要等下一次任意移动）");
            Assert.IsFalse(elderThere.HasActiveKeyword("屏障"), "非黄昏地区的 LC011 不得获得屏障");

            // 联机投影：地区快照必须带**运行期授予**的子类别，否则客户端这块地区永远不是黄昏地区
            var areaRef = game.AreaManager.ToSnapshot().Find(r => r.Uid == target);
            Assert.IsNotNull(areaRef, "前置：地区快照存在");
            Assert.IsTrue(areaRef.SubCategories.Contains("黄昏"), "★地区快照带「黄昏」（客户端不跑 EffectEngine）");

            // 离场：授予随附属离开精确撤销
            CardInstance realm = null;
            foreach (var c in game.ZoneManager.GetAllCardsInAreaIncludingAttached(target))
                if ((c.PlayerTemplate as PlayerCardData)?.UID == "TK002_huanghunjieyu") realm = c;
            Assert.IsNotNull(realm, "前置：TK002 已结附在该地区");
            Assert.AreEqual(CardZone.AttachedZone, realm.CurrentZone, "前置：结附卡在附属区");
            Assert.IsTrue(realm.IsAttached, "★走统一落地单点 ⇒ `IsAttached` 置位（直连 MoveToAttachedZone 时不会）");

            game.ZoneManager.MoveToGraveyard(realm, 1);
            Assert.IsFalse(game.AreaManager.AreaHasSubCategory(target, "黄昏"), "★TK002 离场后地区失去「黄昏」");
            Assert.IsFalse(game.AreaManager.AreaHasSubCategory(target, "异界"), "★「异界」同样撤销");
            var areaRefAfter = game.AreaManager.ToSnapshot().Find(r => r.Uid == target);
            Assert.IsFalse(areaRefAfter.SubCategories.Contains("黄昏"), "★撤销也要同步到快照（客户端不能残留黄昏）");
            Assert.IsFalse(elderHere.HasActiveKeyword("屏障"), "★消费者随之失效");
            Assert.IsTrue(elderPrinted.HasActiveKeyword("屏障"), "印刷黄昏地区不受影响（对照组）");
        }
    }
}
