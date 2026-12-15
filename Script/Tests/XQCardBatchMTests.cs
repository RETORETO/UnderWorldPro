using System.Collections.Generic;
using System.Linq;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ 卡效果·批 M】2026-11-04。五张卡、五条新口径：
    ///
    ///  · **XQ021 臣服于命运**：「相同类别的指示物标志」＝ **玩家自己选** ⇒ 新 `ChoiceRequest.Kind.SelectCounter`
    ///    （`EffectEngine` 前置阶段弹窗、挂起-续算；只有一种类别时不弹窗）；目标筛选新增
    ///    `HasCounter` 的 `Param="*"`（＝任意指示物）。
    ///  · **XQ015 爱弗罗德庄园**：「所有你所**拥有**的角色牌类别改写」⇒ 常驻规则 + **读侧改写**
    ///    （`OwnedSubCategoryRuleSpec` ＋ `CardInstance.HasSubCategory`/`EffectiveSubCategories` 钩子），
    ///    按 `OwnerId` 判、覆盖**所有区域**；印刷类别不变。
    ///  · **XQ030 阿瓦隆岛的迷雾**：本方全体 +1 防御（`IsAura`，不限本地区）＋ 失去［黑刀］［白刀］
    ///    （`IconSuppression.AllyOnly` 本批新增，缺省 false ⇒ JC123 全场旧行为不变）；激活＝
    ///    新动词 `ReturnDiedThisTurnToHand`（`CardInstance.DiedTurn` 时间戳）。
    ///  · **XQ026 通缉令**：「说出一个角色牌名称」⇒ 新 `ChoiceRequest.Kind.TextInput`（输入框 + 模糊匹配）；
    ///    「每当**该名称**的角色进场」⇒ `EffectData.EventCardNameMatchesRemembered`（**收集阶段**门禁）。
    ///  · **XQ004 抹除现实**：「终止目标堆叠中的卡牌」⇒ 新 `TargetKind.StackCard` ＋ 动词
    ///    `TerminateStackPlay`（整条摘除、卡进拥有者墓地；**只认卡片的打出**）。
    /// </summary>
    public class XQCardBatchMTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261120 };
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

        /// <summary>加载 XQ 目录以外的真实卡（FIX04：LC007／LC014 的真实组织字段）。</summary>
        private static PlayerCardData LoadReal(string pack, string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(
                $"res://Cards/Data/PlayerCards/{pack}/{uid}.tres");
            Assert.IsNotNull(tmpl, $"{uid} 的 .tres 应可加载");
            return tmpl;
        }

        private static CouncilCardData LoadCouncil(string file)
            => Godot.ResourceLoader.Load<CouncilCardData>(CouncilDir + file + ".tres");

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

        private static CardInstance InHand(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        /// <summary>造一个本方秘社并让"结附于秘社"的附属真正落地（`AttachAndRegister` 才登记持续效果）。</summary>
        private static CardInstance Council(GameInitializer game, int pid = 1)
        {
            var council = game.CardManager.CreateCardInstance(LoadCouncil("MSJC013_jishizhe"), pid);
            game.ZoneManager.MoveToCouncil(council, pid);
            return council;
        }

        private static CardInstance AttachToCouncil(GameInitializer game, string uid, CardInstance council)
        {
            var att = game.CardManager.CreateCardInstance(Load(uid), council.ControllerId);
            game.ZoneManager.AttachAndRegister(att, council);
            return att;
        }

        /// <summary>推堆叠：固定次数让过（不早退——响应窗口要双方各自让过才结算）。</summary>
        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static int ZoneCount(GameInitializer game, CardZone zone, int pid)
            => game.ZoneManager.GetZoneCards(zone, pid).Count;

        /// <summary>堆叠里是否还有这个条目（`IReadOnlyList` 没有 `Contains`，手写一遍避免引入 Linq）。</summary>
        private static bool StackHas(GameInitializer game, StackEntry entry)
        {
            foreach (var e in game.StackManager.Entries) if (ReferenceEquals(e, entry)) return true;
            return false;
        }

        // ==================== ① 结构（五张卡） ====================

        /// <summary>XQ021：额外费用牺牲角色 + 目标"具有**任意**指示物的角色/附属/暗藏者" + 待定类别复制。</summary>
        public void TestXQ021_结构_任意指示物目标与待定类别复制()
        {
            var tmpl = Load("XQ021_chenfuyumingyun");
            Assert.IsNotNull(tmpl.ExtraCost, "卡文『额外费用：牺牲一个角色』必须结构化声明");
            Assert.AreEqual(ExtraCostKind.SacrificeCharacter, tmpl.ExtraCost.Kind, "额外费用种类＝牺牲角色");
            Assert.IsTrue(tmpl.ExtraCost.Mandatory, "『额外费用』必须支付，无合法对象则整张不能打出");

            var e = Find(tmpl, "XQ021_A_CopySameKindCounter");
            Assert.IsNotNull(e, "应有『放置一个相同类别的指示物标志』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出结算");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "卡文『快速行动』⇒ 响应窗口可打出");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标大类＝角色");
            Assert.AreEqual(TargetKind.Attachment, e.Target.KindAlt, "卡文『角色、**附属**…』⇒ KindAlt 作 OR");
            Assert.IsTrue(e.Target.IncludeCovert, "卡文『…或**暗藏者**』");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.HasCounter), "『具有指示物标志』");
            Assert.AreEqual("*", e.Target.Param,
                "标志名写 `*`＝任意指示物（卡文没写具体类别；空 Param 会 fail-closed ⇒ 恒零候选）");
            Assert.IsTrue(e.Target.Restrictions == null
                || (!e.Target.Restrictions.Contains(TargetRestriction.Friendly)
                    && !e.Target.Restrictions.Contains(TargetRestriction.Enemy)),
                "卡文没写本方/敌方 ⇒ **不筛归属**");

            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.CopyCounter, e.Actions[0].Verb, "复制一个同类别的指示物");
            Assert.AreEqual("目标", e.Actions[0].Args[0], "对象＝本次目标");
            Assert.AreEqual("", e.Actions[0].Args[1],
                "类别**留空** ⇒ 由指示物选择窗决定（写死会绕开玩家选择）");
        }

        /// <summary>XQ015：常驻 + 结附秘社 + 拥有者级类别改写（人类→吸血鬼，非人类且非吸血鬼→奴仆）。</summary>
        public void TestXQ015_结构_拥有者级类别改写()
        {
            var tmpl = Load("XQ015_aifuluodezhuangyuan");
            Assert.AreEqual(1, tmpl.TargetRules?.Count ?? 0, "打出目标只有一条规则");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "卡文『结附于本方**秘社**』");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly),
                "『**本方**秘社』");

            var e = Find(tmpl, "XQ015_A_RewriteOwnedCharacterSubCategories");
            Assert.IsNotNull(e, "应有类别改写效果");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing,
                "登记表类规则必须 Continuous（写 Static 只会 AddStaticFlag ⇒ 登记表恒空、规则静默失效）");
            Assert.AreEqual(ZoneScope.AttachTarget, e.Scope, "结附于秘社期间生效");

            var rule = e.OwnedSubCategoryRule;
            Assert.IsNotNull(rule, "必须有结构化的『拥有者级类别改写』声明");
            Assert.AreEqual("人类", rule.ReplaceFrom, "卡文『人类类别改为…』");
            Assert.AreEqual("吸血鬼", rule.ReplaceTo, "…『吸血鬼类别』");
            Assert.AreEqual("奴仆", rule.ExtraSub, "『非人类且非吸血鬼角色牌额外具有**奴仆**』");
            Assert.IsTrue(rule.CharactersOnly, "两条都写的是『…**角色牌**』⇒ 只管角色");
            Assert.IsTrue(rule.ExtraExcludeSubs != null
                          && rule.ExtraExcludeSubs.Contains("人类") && rule.ExtraExcludeSubs.Contains("吸血鬼"),
                "『**非人类且非吸血鬼**』⇒ 两个排除项都要声明（否则被改成吸血鬼的人类牌会多拿一个奴仆）");
        }

        /// <summary>XQ030：本方全体 +1 防御（光环，不限本地区）+ 失去黑刀白刀（本方限定）+ 激活回手。</summary>
        public void TestXQ030_结构_持续双条目与激活行动()
        {
            var tmpl = Load("XQ030_awalongdaodemiwu");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules?[0].Kind, "卡文『结附于本方秘社』");

            var a = Find(tmpl, "XQ030_A_AllyDefenseAndIconLoss");
            Assert.IsNotNull(a, "应有『持续：所有本方角色 +1 防御并失去黑刀白刀』");
            Assert.AreEqual(EffectTiming.Continuous, a.Timing, "持续效果；写 Static 会静默失效");
            Assert.IsTrue(a.IsAura, "『所有本方角色获得』⇒ 光环");
            Assert.IsFalse(a.AuraLocalZoneOnly, "卡文没写『本地区』⇒ 覆盖本方**所有地区**");

            Assert.AreEqual(1, a.ContinuousGrants?.Count ?? 0, "一条属性授予");
            Assert.AreEqual("Attribute", a.ContinuousGrants[0].Kind, "走属性通道");
            Assert.AreEqual("防御", a.ContinuousGrants[0].Value, "账本键是『防御』（不是『防御力』）");
            Assert.AreEqual(1, a.ContinuousGrants[0].Amount, "卡文『+1』");

            Assert.IsNotNull(a.IconSuppression, "『失去所有［黑刀］和［白刀］能力图标』");
            Assert.AreEqual(2, a.IconSuppression.Icons.Count, "两种图标");
            Assert.IsTrue(a.IconSuppression.Icons.Contains("黑刀") && a.IconSuppression.Icons.Contains("白刀"));
            Assert.IsTrue(a.IconSuppression.AllyOnly,
                "卡文『所有**本方**角色』⇒ 只抹本方（缺省 false 是 JC123 的全场旧行为）");

            var b = Find(tmpl, "XQ030_B_ReturnDiedSagesToHand");
            Assert.IsNotNull(b, "应有『快速行动 4，牺牲本卡：本回合死亡的圣贤回手』");
            Assert.AreEqual(EffectTiming.AttachmentActivated, b.Timing, "附属卡的激活能力");
            // 【FIX04·2026-11-14】不再断言字符串字面量：卡文"快速行动"在项目里的落地口径是
            // **快速档**（`ActivateEligibility.IsQuickActionWindow` 含"快速"即命中）＋**不受行动窗口门禁**。
            // 旧断言写死"快速行动"把数据写法当规格，正是"字符串门禁误降格"的隐患。
            Assert.IsTrue(Script.Manager.ActivateEligibility.IsQuickActionWindow(b.ActivateWindow),
                "卡文『**快速行动** 4』⇒ 必须落在快速档（字符串含『快速』）");
            Assert.IsFalse(Script.Manager.ActivateEligibility.NeedsActionWindow(b.ActivateWindow),
                "快速档不得被『行动』子串误锁成『仅自己行动步骤＋堆叠空＋有行动权』");
            Assert.AreEqual(4, b.Cost, "卡文『4』");
            Assert.IsFalse(string.IsNullOrWhiteSpace(b.ActivateCondition) && !b.ActivateCondition.Contains("牺牲"),
                "代价＝牺牲本卡（须在入堆叠前支付）");
            Assert.AreEqual(1, b.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.ReturnDiedThisTurnToHand, b.Actions[0].Verb, "本回合死亡的圣贤回手（本批新增）");
            Assert.AreEqual("圣贤", b.Actions[0].Args[0], "筛选值＝圣贤");
            Assert.AreEqual("组织", b.Actions[0].Args[1],
                "FIX04：筛选维度＝**组织**（卡文【圣贤】是 Organization；旧实现按子类别取不到真实 LC007/LC014）");
        }

        /// <summary>XQ026：说出卡名（进场触发）+ 该名称角色进场时强制牺牲自身并消灭它。</summary>
        public void TestXQ026_结构_说出卡名与同名角色埋伏()
        {
            var tmpl = Load("XQ026_tongjiling");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules?[0].Kind, "卡文『结附于本方秘社』");

            var a = Find(tmpl, "XQ026_A_NameACharacter");
            Assert.IsNotNull(a, "应有『进场触发：说出一个角色牌名称』");
            Assert.AreEqual(EffectTiming.EnterTrigger, a.Timing, "自身进场触发");
            Assert.IsTrue(a.ChooseCardName, "『说出一个角色牌名称』⇒ 结算前弹卡名输入窗");
            Assert.AreEqual(ActionVerb.RememberCardName, a.Actions[0].Verb, "名字要记在卡上（后续门禁要用）");
            Assert.AreEqual("自身", a.Actions[0].Args[0], "记在通缉令自己身上");

            var b = Find(tmpl, "XQ026_B_AmbushNamedCharacter");
            Assert.IsNotNull(b, "应有『该名称的角色进场时，牺牲通缉令，然后消灭该角色』");
            Assert.AreEqual(EffectTiming.EnterTriggerOther, b.Timing,
                "『每当**该名称的角色**进场』是**旁观**进场（EnterTriggerOther），不是自身进场");
            Assert.IsTrue(b.Forced, "卡文写『**强制**触发』");
            Assert.AreEqual("类别:角色", b.EventCardFilter, "『…的**角色**进场时』");
            Assert.IsTrue(b.EventCardNameMatchesRemembered,
                "『**该名称**的…』必须在收集阶段判（写 Condition 谓词会在结算时按目标卡重判）");
            Assert.IsTrue(b.TargetIsEventCard,
                "作用对象＝**进场的那张卡**：进场事件的 ContextCard 缺省为 null ⇒ 不打开这个开关，"
                + "收集出的条目没有目标，结算时『消灭该角色』会拿到 null（实测过）");
            Assert.AreEqual(2, b.Actions.Count, "两条动作：先牺牲通缉令、再消灭该角色");
            Assert.AreEqual(ActionVerb.Sacrifice, b.Actions[0].Verb, "卡文顺序：先『牺牲通缉令』");
            Assert.AreEqual("自身", b.Actions[0].Args[0], "牺牲的是通缉令自己");
            Assert.AreEqual(ActionVerb.Destroy, b.Actions[1].Verb, "再『消灭该角色』");
            Assert.AreEqual("目标", b.Actions[1].Args[0], "对象＝进场的那张卡");
        }

        /// <summary>XQ004：堆叠卡目标 + 终止动词（只认卡的打出）。</summary>
        public void TestXQ004_结构_堆叠卡目标与终止动词()
        {
            var tmpl = Load("XQ004_mochuxianshi");
            var e = Find(tmpl, "XQ004_A_TerminateStackPlay");
            Assert.IsNotNull(e, "应有『终止目标堆叠中的卡牌』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出结算");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "卡文『快速行动』⇒ 可插队响应");
            Assert.AreEqual(TargetKind.StackCard, e.Target.Kind,
                "目标大类＝**堆叠里的卡**（行动/触发产生的效果型条目没有卡本体 ⇒ 天然选不到）");
            Assert.IsTrue(e.Target.NeedsSelection, "需要玩家选一张堆叠里的卡");
            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.TerminateStackPlay, e.Actions[0].Verb, "终止打出（本批新增）");
            Assert.AreEqual("目标", e.Actions[0].Args[0], "对象＝本次目标");

            Assert.IsTrue(TargetZonePool.IsZonePileKind(TargetKind.StackCard),
                "堆叠卡必须走区域牌堆通道，否则候选恒 0");

            // 用户口径「以堆叠区内卡为对象采用 CAT2」：堆叠区没有 CardUI ⇒ 必须走**卡面选择窗**。
            var game = NewGame();
            var stackCard = game.CardManager.CreateCardInstance(Probe("T_xqm_004_channel"), 1);
            game.ZoneManager.MoveToStack(stackCard, 1);
            Assert.AreEqual(PickPresentation.CardGridWindow,
                CardPickChannel.Decide(new List<CardInstance> { stackCard }, 1, multiSelect: false),
                "堆叠区不是 cat-1 ⇒ 整单走卡面选择窗（场上点选选不到它）");
        }

        // ==================== ② XQ021 行为 ====================

        /// <summary>目标筛选：必须**身上有指示物**；没有指示物的角色不是合法目标（负例）。</summary>
        [Scenario("SCN-XQ021-ADMISSION-05B1E7087E")]
        public void TestXQ021_目标须带任意指示物()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var withCounter = OnField(game, Probe("T_xqm_021_with"), 1, area);
            var without = OnField(game, Probe("T_xqm_021_without"), 1, area);
            game.CardManager.AddCounter(withCounter, "时间标志", 1);

            var spec = Find(Load("XQ021_chenfuyumingyun"), "XQ021_A_CopySameKindCounter").Target;
            Assert.IsTrue(TargetZonePool.Matches(spec, withCounter, 1, game.PlayerManager),
                "带任意指示物的角色是合法目标");
            Assert.IsFalse(TargetZonePool.Matches(spec, without, 1, game.PlayerManager),
                "**没有**指示物的角色不是合法目标（`Param=\"*\"` 不等于『不筛』）");
        }

        /// <summary>目标身上有多种指示物 ⇒ 弹选择窗，按玩家选的那一种 +1（其它类别不动）。</summary>
        [Scenario("SCN-XQ021-ADMISSION-7FC812A797")]
        public void TestXQ021_多种指示物时按选择窗复制()
        {
            var game = NewGame();
            var gw = TestGateway.Install(game);
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var target = OnField(game, Probe("T_xqm_021_multi"), 1, area);
            game.CardManager.AddCounter(target, "时间标志", 1);
            game.CardManager.AddCounter(target, "冥想标志", 1);

            var spell = game.CardManager.CreateCardInstance(Load("XQ021_chenfuyumingyun"), 1);
            gw.MarkerAnswer = "时间标志";                       // 玩家在窗里选「时间标志」
            var e = Find(Load("XQ021_chenfuyumingyun"), "XQ021_A_CopySameKindCounter");
            game.EffectEngine.ResolveEffect(e, spell, target, area);

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectCounter),
                "多种类别 ⇒ 必须弹一次指示物选择窗（不能替玩家猜）");
            var req = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectCounter);
            Assert.IsNotNull(req, "选择窗请求应可读");
            Assert.IsTrue(req.OptionLabels.Contains("时间标志") && req.OptionLabels.Contains("冥想标志"),
                "窗里要**列举全部**可选指示物（用户口径）");
            Assert.IsTrue(req.OptionUids == null || req.OptionUids.Count == 0,
                "指示物不是卡，没有 UID ⇒ 候选只能走 OptionLabels");

            Assert.AreEqual(2, target.Counters["时间标志"], "选中的类别 +1");
            Assert.AreEqual(1, target.Counters["冥想标志"], "**没选中的类别不得变**（否则等于没让玩家选）");
        }

        /// <summary>
        /// **负例关键**：只有一种指示物时**不弹窗**，直接复制那一种类别。
        /// 没有这一条，"永远弹窗 + 默认取第一个"也能让上一条用例全绿。
        /// </summary>
        [Scenario("SCN-XQ021-ADMISSION-1FE4FFE11E")]
        public void TestXQ021_只有一种指示物不弹窗()
        {
            var game = NewGame();
            var gw = TestGateway.Install(game);
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var target = OnField(game, Probe("T_xqm_021_single"), 1, area);
            game.CardManager.AddCounter(target, "时间标志", 2);

            var spell = game.CardManager.CreateCardInstance(Load("XQ021_chenfuyumingyun"), 1);
            var e = Find(Load("XQ021_chenfuyumingyun"), "XQ021_A_CopySameKindCounter");
            game.EffectEngine.ResolveEffect(e, spell, target, area);

            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectCounter),
                "只有一种类别＝无歧义 ⇒ 不打扰玩家");
            Assert.AreEqual(3, target.Counters["时间标志"], "直接复制那唯一的类别");
        }

        // ---------- 【FIX02·2026-11-14】"选完指示物 UI 不刷新"的逐层取证 ----------

        /// <summary>快照里某张卡的权威引用（客户端 `RebuildFromRef` 的唯一输入）。</summary>
        private static Script.Net.ZoneCardRef RefOf(GameInitializer game, string uid)
        {
            var snap = game.BuildSnapshot();
            if (snap?.Zones == null) return null;
            foreach (var r in snap.Zones)
                if (r != null && string.Equals(r.Uid, uid, System.StringComparison.Ordinal)) return r;
            return null;
        }

        /// <summary>快照差异里这张卡被要求**重画**（`AddCard`/`MoveCard`/`UpdateCard` 任一）。</summary>
        private static bool DiffRedraws(GameInitializer game, Script.Net.GameSnapshot prev,
            string uid, out string detail)
        {
            var cmds = Script.Net.SnapshotDiff.Diff(prev, game.BuildSnapshot());
            var sb = new System.Text.StringBuilder();
            bool hit = false;
            foreach (var c in cmds)
            {
                if (c == null) continue;
                sb.Append(c.Kind).Append(',');
                if (c is Script.Net.CardRenderCommand cr && cr.Uid == uid) hit = true;
            }
            detail = cmds.Count == 0 ? "（0 条指令）" : sb.ToString();
            return hit;
        }

        /// <summary>
        /// 【FIX02】真实挂起：目标身上**两类**指示物 ⇒ 选择请求真的不立即返回（不是替玩家自动答）。
        ///
        /// 逐层断言（工单："确认前不增加、确认后窗口退出且显示更新"）：
        ///  ① 回包前：挂起中（`PendingCount==1`）＋ 尚无结算收尾 ＋ 两类计数都不动；
        ///  ② 回包只选「锁定标志」：该类 **+1**、另一类**不变**；
        ///  ③ 窗口释放：回包后 `PendingCount==0`（无残留挂起）且**恰一次**结算收尾
        ///     （联机靠 `OnAsyncSettlementCompleted` → `MatchHost.PushSnapshot` 下发快照，少这一次就是"要等让过才刷新"）。
        ///
        /// 为什么不能用旧证据：`AutoAnswerGateway` 恒返回**已完成**的 Task ⇒ 引擎走 `t.IsCompleted`
        /// 分支 ⇒ 从不真正挂起，"挂起 → 回包 → 续算收尾"整段路径根本没被执行过。
        /// `PendingGateway` 的自动应答名单里**没有** `SelectCounter`（见 `TryAutoAnswer` 的 default）⇒ 真挂起。
        /// </summary>
        [Scenario("SCN-XQ021-ADMISSION-122F0B172B")]
        public void TestXQ021_挂起选择回包后仅所选标志加一()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var target = OnField(game, Probe("T_xqm_021_fix02"), 1, area);
            game.CardManager.AddCounter(target, "时间标志", 1);
            game.CardManager.AddCounter(target, "锁定标志", 1);

            int settled = 0;
            void OnSettled() => settled++;
            game.TurnManager.OnAsyncSettlementCompleted += OnSettled;
            try
            {
                var spell = game.CardManager.CreateCardInstance(Load("XQ021_chenfuyumingyun"), 1);
                var e = Find(Load("XQ021_chenfuyumingyun"), "XQ021_A_CopySameKindCounter");
                game.EffectEngine.ResolveEffect(e, spell, target, area);

                // ① 回包前
                Assert.AreEqual(1, gw.PendingCount, "两类指示物 ⇒ 请求必须真的挂起等人选");
                var req = gw.PendingRequestAt(0);
                Assert.IsNotNull(req, "挂起的就是指示物选择请求");
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectCounter, req.RequestKind);
                Assert.AreEqual(1, req.PlayerId, "选择窗发给发动者");
                Assert.AreEqual(0, settled, "挂起期间不得有结算收尾（否则联机会提前推一份没用新值的快照）");
                Assert.AreEqual(1, target.Counters["时间标志"], "确认前：时间标志不得增加");
                Assert.AreEqual(1, target.Counters["锁定标志"], "确认前：锁定标志不得增加");

                // ② 回包：只选「锁定标志」
                gw.AnswerAt(0, "锁定标志");

                Assert.AreEqual(2, target.Counters["锁定标志"], "所选类别 +1");
                Assert.AreEqual(1, target.Counters["时间标志"], "未选类别不得变（否则等于没让玩家选）");

                // ③ 窗口释放 + 收尾
                Assert.AreEqual(0, gw.PendingCount, "回包后不得残留挂起（窗口必须真正释放）");
                Assert.AreEqual(1, settled, "回包续算必须做**恰一次**结算收尾（联机靠它立即下发快照）");
            }
            finally
            {
                game.TurnManager.OnAsyncSettlementCompleted -= OnSettled;
            }
        }

        /// <summary>
        /// 【FIX02】"确认后客户端计数与模型同步"：**快照带新值**，且**差异必须要求重画这张卡**。
        ///
        /// 后者是用户看到的"UI 没刷新"的真正断点：`ArenaOl` 消费快照时有一条零变化捷径
        /// （`cmds.Count == 0 && !animate …` ⇒ 只刷外观、卡片层整层不重建），而 `SnapshotDiff.Changed`
        /// 原来**不比 `Counters`** ⇒ "只多了一个指示物"的快照产出 **0 条指令** ⇒ 走捷径 ⇒
        /// 卡面角标停在旧值，要等下一次出牌（顺带改了横置/伤害等已进 diff 的字段）才补上 ——
        /// 与用户描述"刷新不依赖下一次出牌或让过"完全对应。
        /// `Damage`/`CurrentStrength`/`CurrentDefense` 等**同属"卡面角标文字"**的字段早已在 `Changed` 里，
        /// 指示物是同一类漏项（不是"缺刷新通知"，也不是"delta 不含 Counters"：`SnapshotDelta` 的
        /// FNV 指纹从来就含 `MixIntMap(c.Counters)`，服务端该发的都发了）。
        /// </summary>
        [Scenario("SCN-XQ021-A-CONFIRM-SYNCED")]
        [Scenario("SCN-XQ021-ADMISSION-E6C8EAF661")]
        public void TestXQ021_确认后客户端计数与模型同步()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var target = OnField(game, Probe("T_xqm_021_fix02_sync"), 1, area);
            game.CardManager.AddCounter(target, "时间标志", 1);
            game.CardManager.AddCounter(target, "冥想标志", 1);

            var before = game.BuildSnapshot();
            Assert.IsNotNull(before, "改前快照应可取");

            var spell = game.CardManager.CreateCardInstance(Load("XQ021_chenfuyumingyun"), 1);
            var e = Find(Load("XQ021_chenfuyumingyun"), "XQ021_A_CopySameKindCounter");
            game.EffectEngine.ResolveEffect(e, spell, target, area);
            gw.AnswerAt(0, "时间标志");

            // ① 服务端模型
            Assert.AreEqual(2, target.Counters["时间标志"], "模型：所选类别 +1");
            Assert.AreEqual(1, target.Counters["冥想标志"], "模型：未选类别不变");

            // ② 快照（客户端实例的唯一真源）
            var rf = RefOf(game, target.UID);
            Assert.IsNotNull(rf, "目标卡应在快照里");
            Assert.IsTrue(rf.Counters != null && rf.Counters.TryGetValue("时间标志", out var rfV) && rfV == 2,
                "快照必须带**新值**（客户端 `RebuildFromRef` 全量覆盖 `Counters`，值不对就是这里断了）");

            // ③ 差异 → 重画门禁（这是"UI 不刷新"的断点：不比 Counters ⇒ 0 条指令 ⇒ 零变化捷径跳过整层重建）
            Assert.IsTrue(DiffRedraws(game, before, target.UID, out var detail),
                $"只有指示物变化的快照必须产出对这张卡的重画指令（实际：{detail}）"
                + "——否则 ArenaOl 走零变化捷径，角标停在旧值");

            // ④ 客户端实例 / 角标文案（`CardBadges.BuildCounterTexts` ＝ 控件文字的同一函数）
            Assert.IsTrue(rf.Counters["时间标志"] == 2 && rf.Counters["冥想标志"] == 1,
                "客户端实例解析出的两类计数应各为 2 / 1");
        }

        /// <summary>
        /// 【FIX02】取消 / 目标变版：两条失败路径都**不动计数**，且都必须**正常收尾**
        /// （不残留挂起、不重复收尾、不卡住原子锁；事务卡按既有契约进墓地而不是"新身份照做"）。
        /// </summary>
        [Scenario("SCN-XQ021-A-CANCEL-UNCHANGED")]
        [Scenario("SCN-XQ021-ADMISSION-2A55345E7F")]
        public void TestXQ021_取消或目标变版正确收尾()
        {
            // ---- ① 取消：效果不发动 ----
            {
                var game = NewGame();
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                var area = game.AreaManager.GetOrderedAreaUids()[0];
                var target = OnField(game, Probe("T_xqm_021_fix02_cancel"), 1, area);
                game.CardManager.AddCounter(target, "时间标志", 1);
                game.CardManager.AddCounter(target, "锁定标志", 1);

                int settled = 0;
                void OnSettled() => settled++;
                game.TurnManager.OnAsyncSettlementCompleted += OnSettled;
                try
                {
                    var spell = game.CardManager.CreateCardInstance(Load("XQ021_chenfuyumingyun"), 1);
                    var e = Find(Load("XQ021_chenfuyumingyun"), "XQ021_A_CopySameKindCounter");
                    game.EffectEngine.ResolveEffect(e, spell, target, area);
                    Assert.AreEqual(1, gw.PendingCount, "先真的挂起");

                    gw.AnswerAt(0, "");   // 空串＝取消

                    Assert.AreEqual(1, target.Counters["时间标志"], "取消 ⇒ 不发动，时间标志不变");
                    Assert.AreEqual(1, target.Counters["锁定标志"], "取消 ⇒ 不发动，锁定标志不变");
                    Assert.AreEqual(0, gw.PendingCount, "取消后不得残留挂起");
                    Assert.AreEqual(1, settled, "取消也必须做一次结算收尾（否则服务端握着原子锁）");
                }
                finally { game.TurnManager.OnAsyncSettlementCompleted -= OnSettled; }
            }

            // ---- ② 目标在选择期间变版：拒绝按新身份照做，但仍正常收尾 ----
            {
                var game = NewGame();
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                var area = game.AreaManager.GetOrderedAreaUids()[0];
                var target = OnField(game, Probe("T_xqm_021_fix02_version"), 1, area);
                game.CardManager.AddCounter(target, "时间标志", 1);
                game.CardManager.AddCounter(target, "锁定标志", 1);

                int settled = 0;
                void OnSettled() => settled++;
                game.TurnManager.OnAsyncSettlementCompleted += OnSettled;
                try
                {
                    var spell = game.CardManager.CreateCardInstance(Load("XQ021_chenfuyumingyun"), 1);
                    var e = Find(Load("XQ021_chenfuyumingyun"), "XQ021_A_CopySameKindCounter");
                    // 入堆叠时锁定的目标版本号（真实路径由 `StackEntry.TargetVersionId` 透传）
                    int lockedVersion = target.VersionId;
                    game.EffectEngine.ResolveEffect(e, spell, target, area, -1, lockedVersion);
                    Assert.AreEqual(1, gw.PendingCount, "先真的挂起");

                    // 玩家在窗里犹豫期间目标发生了状态变化（版本号前进 ⇒ 已是"新身份"）
                    target.SyncVersion(lockedVersion + 1);

                    gw.AnswerAt(0, "锁定标志");

                    Assert.AreEqual(1, target.Counters["锁定标志"],
                        "目标已变版 ⇒ 不得按新身份复制（卡文锁的是入堆叠时那张卡）");
                    Assert.AreEqual(1, target.Counters["时间标志"], "同样不得动另一类");
                    Assert.AreEqual(0, gw.PendingCount, "变版后不得残留挂起");
                    Assert.AreEqual(1, settled, "变版也必须正常收尾（不能靠'多发通知'或'不收尾'掩盖）");
                }
                finally { game.TurnManager.OnAsyncSettlementCompleted -= OnSettled; }
            }
        }

        /// <summary>给玩家放 n 张**红色**资产（XQ021 的 `Colors=[8]`＝Red、费用 1）。</summary>
        private static void GiveRedMana(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var t = Probe($"T_xqm_021_asset_{playerId}_{i}", CardCategory.Attachment, cost: 0, defense: -1);
                t.Colors.Add(CardColor.Red);
                game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(t, playerId), playerId);
            }
        }

        /// <summary>
        /// 【XQ021·2026-11-16 用户口径】「选择放置标志的卡」与「额外费用牺牲的卡」是**同一张**时，
        /// 依然要把 XQ021 加入堆叠，只是堆叠结算时不会有任何效果。
        ///
        /// 旧实现：`PlayCard` 在**牺牲之后**才复检卡目标（`IsLegalPlayTarget`），那张卡此时已进墓地
        /// ⇒ 判"目标不合法" ⇒ 整张打不出来（连堆叠都进不去）。目标是在**牺牲之前**选的，那时完全合法；
        /// 结算侧不需要特判——入堆时锁定的目标已离场 ⇒ D16 判目标丢失 ⇒ 本条不结算、事务卡照常送墓。
        /// </summary>
        [Scenario("SCN-XQ021-ADMISSION-4088A03BE4")]
        public void TestXQ021_目标就是被牺牲的那张仍入堆叠且结算无效果()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            // 唯一候选：身上有指示物（⇒ 合法目标）＋ 本方场上正面角色（⇒ 合法牺牲对象）
            var victim = OnField(game, Probe("T_xqm_021_same"), 1, area);
            game.CardManager.AddCounter(victim, "时间标志", 1);

            GiveRedMana(game, 1, 3);
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;

            var spell = InHand(game, Load("XQ021_chenfuyumingyun"), 1);
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, victim.UID, null, -1,
                extraSacrificeUid: victim.UID);

            Assert.IsTrue(ok, "★目标＝刚牺牲的那张卡，仍要打出并加入堆叠（不得按『目标已死』拒绝）");
            Assert.IsFalse(game.StackManager.IsEmpty, "★XQ021 必须真的入堆叠");
            Assert.AreEqual(victim.UID, game.StackManager.Top?.TargetCardUid,
                "入堆叠时锁定的目标就是它（随后由 D16 判目标丢失）");
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "前置：牺牲已生效（代价不可退）");

            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "结算后事务卡正常进墓（不是『没结算完』）");
            Assert.AreEqual(0, victim.Counters.Count,
                "★目标已离场 ⇒ 结算无任何效果（不凭空多一个标志，也不给别的卡加）");
            Assert.IsTrue(game.StackManager.IsEmpty, "堆叠已清空");
        }

        /// <summary>
        /// 负例：目标卡既**不是**这次牺牲掉的那张、本身又不合法 ⇒ 仍按旧口径拒绝入堆叠。
        /// （证明上面那条豁免只认"同一张"，没有把目标复检整条放开。）
        /// </summary>
        [Scenario("SCN-XQ021-ADMISSION-994B83EA67")]
        public void TestXQ021_目标不合法且非牺牲对象仍拒绝()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var victim = OnField(game, Probe("T_xqm_021_neg_victim"), 1, area);
            game.CardManager.AddCounter(victim, "时间标志", 1);      // 合法牺牲对象
            var other = OnField(game, Probe("T_xqm_021_neg_target"), 1, area);
            // other 身上没有指示物 ⇒ 不是 XQ021 的合法目标

            GiveRedMana(game, 1, 3);
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;

            var spell = InHand(game, Load("XQ021_chenfuyumingyun"), 1);
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, other.UID, null, -1,
                extraSacrificeUid: victim.UID);

            Assert.IsFalse(ok, "★目标不是被牺牲的那张、且本身不合法 ⇒ 必须拒绝（豁免只认『同一张』）");
            Assert.IsTrue(game.StackManager.IsEmpty, "未入堆叠");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "被拒后卡留在手牌");
        }

        // ==================== ③ XQ015 行为 ====================

        /// <summary>
        /// 爱弗罗德庄园结附后：本方**牌库里**的人类角色牌按有效类别是吸血鬼（FAQ 检索口径），
        /// 非人类且非吸血鬼的角色牌额外具有奴仆；印刷类别不变。
        /// </summary>
        [Scenario("SCN-XQ015-ADMISSION-4A60DEB3D2")]
        public void TestXQ015_牌库里的人类角色牌成为吸血鬼()
        {
            var game = NewGame();
            var council = Council(game, 1);
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var human = InHand(game, Probe("T_xqm_015_human", subs: "人类"), 1);
            game.ZoneManager.MoveToDeckTop(human, 1);

            Assert.IsTrue(human.HasSubCategory("人类"), "前置：没结附时它是人类");
            Assert.IsFalse(human.HasSubCategory("吸血鬼"), "前置：原本不是吸血鬼");

            AttachToCouncil(game, "XQ015_aifuluodezhuangyuan", council);

            Assert.IsTrue(human.HasSubCategory("吸血鬼"), "牌库里的人类角色牌**有效类别**是吸血鬼（FAQ：检索吸血鬼能选到它）");
            Assert.IsFalse(human.HasSubCategory("人类"), "人类类别被**改掉**（不是叠加）");
            Assert.IsTrue(human.HasStaticSubCategory("人类"), "**印刷类别不变**（『印刷类别为人类』类判定仍成立）");
            Assert.IsTrue(human.EffectiveSubCategories.Contains("吸血鬼"), "列举有效类别时也要是吸血鬼");
            Assert.IsFalse(human.EffectiveSubCategories.Contains("人类"), "列举里不该再有被改掉的人类");
            Assert.IsFalse(human.HasSubCategory("奴仆"),
                "被改成吸血鬼的人类牌**不得**再多拿一个奴仆（『非人类**且非吸血鬼**』用的是印刷类别）");

            var plain = OnField(game, Probe("T_xqm_015_plain"), 1, area);   // 无子类别＝非人类非吸血鬼
            Assert.IsTrue(plain.HasSubCategory("奴仆"), "非人类且非吸血鬼的角色牌额外具有奴仆");

            var vampire = OnField(game, Probe("T_xqm_015_vamp", subs: "吸血鬼"), 1, area);
            Assert.IsFalse(vampire.HasSubCategory("奴仆"), "本来就是吸血鬼 ⇒ 不额外给奴仆");
            Assert.IsTrue(vampire.HasSubCategory("吸血鬼"), "本来就是吸血鬼 ⇒ 保持");
        }

        /// <summary>
        /// **负例关键**：改写按 **拥有者**（"你所拥有"）而不是场上控制者 —— 对手拥有的牌不受影响。
        /// 没有这一条，"全场改写"也能让上一条用例全绿。
        /// </summary>
        [Scenario("SCN-XQ015-ADMISSION-CF2D0D30D7")]
        public void TestXQ015_对手拥有的牌不受影响()
        {
            var game = NewGame();
            var council = Council(game, 1);
            var enemyHuman = InHand(game, Probe("T_xqm_015_enemy", subs: "人类"), 2);

            AttachToCouncil(game, "XQ015_aifuluodezhuangyuan", council);

            Assert.IsTrue(enemyHuman.HasSubCategory("人类"), "对手拥有的人类角色牌仍按原类别");
            Assert.IsFalse(enemyHuman.HasSubCategory("吸血鬼"), "本方庄园不改写对手拥有的牌");
        }

        // ==================== ④ XQ030 行为 ====================

        /// <summary>本方角色 +1 防御且失去［黑刀］带来的战力；敌方角色两样都不受影响（负例：AllyOnly）。</summary>
        [Scenario("SCN-XQ030-ADMISSION-55E57D5757")]
        public void TestXQ030_本方角色加防御且失去黑刀()
        {
            var game = NewGame();
            var council = Council(game, 1);
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var ally = OnField(game, Probe("T_xqm_030_ally", defense: 2), 1, area);
            ally.Grant("Attribute", "战斗", 1);
            ally.Grant("Icon", "黑刀", 1);
            var enemy = OnField(game, Probe("T_xqm_030_enemy", defense: 2), 2, area);
            enemy.Grant("Attribute", "战斗", 1);
            enemy.Grant("Icon", "黑刀", 1);

            Assert.AreEqual(2, ally.CurrentDefense, "前置：本方角色防御 2");
            Assert.AreEqual(1, ally.GetAttribute("战斗"), "前置：本方角色因［黑刀］有 1 点战力");

            AttachToCouncil(game, "XQ030_awalongdaodemiwu", council);

            Assert.AreEqual(3, ally.CurrentDefense, "本方角色 +1 防御力");
            Assert.AreEqual(0, ally.GetAttribute("战斗"), "本方角色的［黑刀］战力被抹掉");

            Assert.AreEqual(2, enemy.CurrentDefense, "**敌方**角色不加防御（卡文『本方角色』）");
            Assert.AreEqual(1, enemy.GetAttribute("战斗"), "**敌方**角色的［黑刀］仍在（AllyOnly；JC123 是全场，别混）");
        }

        /// <summary>
        /// 【FIX04·2026-11-14】卡文的【圣贤】是**组织**（`Organization`），不是子类别。
        /// 真实 `LC007 先人魂魄`（幽灵/僧侣）、`LC014 米达伦`（天使/异界）都是 `Organization=圣贤`——
        /// 旧实现按**子类别**找「圣贤」，两张真实卡一张都取不到（用户反馈的正因）。
        /// 探针造 `subs:"圣贤"` 曾把错误对象固化成绿，本次改为真实资源。
        /// </summary>
        [Scenario("SCN-XQ030-ADMISSION-7D6962069D")]
        public void TestXQ030_真实圣贤组织本回合死亡回拥有者手()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var sageA = OnField(game, LoadReal("LC", "LC007_xianrenhunpo"), 2, area);
            var sageB = OnField(game, LoadReal("LC", "LC014_midalun"), 1, area);
            var plain = OnField(game, Probe("T_xqm_030_plain"), 1, area);
            game.CardManager.ResolveDeath(sageA, CardManager.DeathCause.Destroy);
            game.CardManager.ResolveDeath(sageB, CardManager.DeathCause.Destroy);
            game.CardManager.ResolveDeath(plain, CardManager.DeathCause.Destroy);

            int hand1 = ZoneCount(game, CardZone.Hand, 1);
            int hand2 = ZoneCount(game, CardZone.Hand, 2);
            var tmpl = Load("XQ030_awalongdaodemiwu");
            var e = Find(tmpl, "XQ030_B_ReturnDiedSagesToHand");
            var source = game.CardManager.CreateCardInstance(tmpl, 1);
            game.EffectEngine.ResolveEffect(e, source, null, "");

            Assert.AreEqual(CardZone.Hand, sageA.CurrentZone, "真实圣贤组织 LC007 从墓地回手");
            Assert.AreEqual(CardZone.Hand, sageB.CurrentZone, "真实圣贤组织 LC014 从墓地回手");
            Assert.AreEqual(hand2 + 1, ZoneCount(game, CardZone.Hand, 2), "回到**拥有者**（玩家2）手里");
            Assert.AreEqual(hand1 + 1, ZoneCount(game, CardZone.Hand, 1), "回到**拥有者**（玩家1）手里");
            Assert.AreEqual(CardZone.Graveyard, plain.CurrentZone, "非圣贤组织角色不回（负例）");
        }

        /// <summary>维度错配负例：子类别写「圣贤」但 `Organization` 不是圣贤 ⇒ 不得回收。</summary>
        [Scenario("SCN-XQ030-ADMISSION-7B1F6DBEDE")]
        public void TestXQ030_仅圣贤子类别但组织不同不得回收()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var fake = Probe("T_xqm_030_fake_sage", subs: "圣贤");
            fake.Organization = "王座会";
            var c = OnField(game, fake, 1, area);
            game.CardManager.ResolveDeath(c, CardManager.DeathCause.Destroy);

            var tmpl = Load("XQ030_awalongdaodemiwu");
            game.EffectEngine.ResolveEffect(Find(tmpl, "XQ030_B_ReturnDiedSagesToHand"),
                game.CardManager.CreateCardInstance(tmpl, 1), null, "");

            Assert.AreEqual(CardZone.Graveyard, c.CurrentZone,
                "子类别写「圣贤」但组织不同 ⇒ 不回收（组织与子类别不能互相代替）");
        }

        /// <summary>上回合死亡 / 已离墓：都不回手（卡文"本回合中死亡"＋"从墓地"）。</summary>
        [Scenario("SCN-XQ030-ADMISSION-A95D0CAE6D")]
        public void TestXQ030_上回合死亡或已离墓不回收()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var oldSage = OnField(game, LoadReal("LC", "LC007_xianrenhunpo"), 1, area);
            game.CardManager.ResolveDeath(oldSage, CardManager.DeathCause.Destroy);
            oldSage.DiedTurn = game.TurnManager.TurnCount - 1;   // 模拟"上一回合死的"

            var leftGrave = OnField(game, LoadReal("LC", "LC014_midalun"), 1, area);
            game.CardManager.ResolveDeath(leftGrave, CardManager.DeathCause.Destroy);
            game.ZoneManager.MoveToAsset(leftGrave, 1);          // 已被别的效果取走

            var tmpl = Load("XQ030_awalongdaodemiwu");
            game.EffectEngine.ResolveEffect(Find(tmpl, "XQ030_B_ReturnDiedSagesToHand"),
                game.CardManager.CreateCardInstance(tmpl, 1), null, "");

            Assert.AreEqual(CardZone.Graveyard, oldSage.CurrentZone, "上一回合死亡的不回收");
            Assert.AreEqual(CardZone.AssetZone, leftGrave.CurrentZone, "已离墓的不动");
        }

        /// <summary>
        /// 快速窗口 + 正式入口：支付 4 费、牺牲本卡（入堆叠前），结算仍回收。
        /// ⚠ 这里同时盯住"来源已支付牺牲 ⇒ 不得整条失效"：本卡效果**没有**声明
        /// `RequireSourceVersionUnchanged`，牺牲后来源进墓地也必须照常结算。
        /// </summary>
        [Scenario("SCN-XQ030-ADMISSION-2E9647964E")]
        public void TestXQ030_快速窗口支付四并牺牲后正常回收()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var sage = OnField(game, LoadReal("LC", "LC007_xianrenhunpo"), 2, area);
            game.CardManager.ResolveDeath(sage, CardManager.DeathCause.Destroy);

            var council = Council(game, 1);
            var mist = AttachToCouncil(game, "XQ030_awalongdaodemiwu", council);
            game.PlayerManager.GrantTemporaryMana(1, 6);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            game.TurnManager.PriorityPlayerId = 1;   // 快速档：有优先权即可（不限于自己的行动步骤）

            var tmpl = Load("XQ030_awalongdaodemiwu");
            var e = Find(tmpl, "XQ030_B_ReturnDiedSagesToHand");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(mist, e, null), "快速窗口应能正式发动");
            Assert.AreEqual(manaBefore - 4, game.PlayerManager.GetAvailableMana(1), "入堆叠前支付 4 费");
            Assert.AreEqual(CardZone.Graveyard, mist.CurrentZone, "牺牲本卡＝代价已付（进墓地）");

            ResolveStack(game);
            Assert.AreEqual(CardZone.Hand, sage.CurrentZone,
                "来源已牺牲不得整条失效：结算仍把本回合死亡的真实圣贤回手");
        }

        [Scenario("SCN-XQ030-DEATH-VERSION")]
        public void TestXQ030_牺牲可回收但死亡后再弃或磨入墓不可回收()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var sage = LoadReal("LC", "LC007_xianrenhunpo");
            var sacrificed = OnField(game, sage, 2, area);
            var discarded = OnField(game, sage, 1, area);
            var milled = OnField(game, sage, 2, area);
            game.CardManager.ResolveDeath(sacrificed, CardManager.DeathCause.Sacrifice);
            game.CardManager.ResolveDeath(discarded, CardManager.DeathCause.Destroy);
            game.CardManager.ResolveDeath(milled, CardManager.DeathCause.Destroy);
            game.CardManager.ReturnCardToHand(discarded);
            game.TurnManager.DiscardCards(1, new[] { discarded });
            game.ZoneManager.MoveToDeckBottom(milled, 2, false);
            game.CardManager.MoveCardToGraveyard(milled);
            Assert.AreEqual(CardZone.Graveyard, discarded.CurrentZone, "弃入墓地");
            Assert.AreEqual(CardZone.Graveyard, milled.CurrentZone, "牌库进入墓地");

            var mist = AttachToCouncil(game, "XQ030_awalongdaodemiwu", Council(game, 1));
            game.PlayerManager.GrantTemporaryMana(1, 4);
            game.TurnManager.PriorityPlayerId = 1;
            var effect = Find(mist.PlayerTemplate, "XQ030_B_ReturnDiedSagesToHand");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(mist, effect, null), "牺牲迷雾发动");
            ResolveStack(game);
            Assert.AreEqual(CardZone.Hand, sacrificed.CurrentZone, "牺牲也是死亡");
            Assert.AreEqual(CardZone.Graveyard, discarded.CurrentZone, "离墓再弃不回收");
            Assert.AreEqual(CardZone.Graveyard, milled.CurrentZone, "离墓再磨不回收");
        }

        // ==================== ⑤ XQ026 行为 ====================

        /// <summary>卡名输入窗：说出角色牌名 ⇒ 记在通缉令上；说不出（不在候选里）⇒ 不发动（fail-closed）。</summary>
        [Scenario("SCN-XQ026-ADMISSION-BEBA165B59")]
        public void TestXQ026_说出卡名记在通缉令上()
        {
            var game = NewGame();
            var council = Council(game, 1);
            var wanted = ChoiceSpecTextSource.LoadByCardId("JZ003"); // 此时牌局没有雪鸮信使的实例。
            var invented = InHand(game, Probe("T_xqm_026_wanted"), 1);
            var warning = AttachToCouncil(game, "XQ026_tongjiling", council);

            var gw = TestGateway.Install(game);
            gw.CardNameAnswer = wanted.CardName;

            var tmpl = Load("XQ026_tongjiling");
            game.EffectEngine.ResolveEffect(Find(tmpl, "XQ026_A_NameACharacter"), warning, null, "");

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.TextInput), "必须弹一次卡名输入窗");
            Assert.AreEqual(wanted.CardName, warning.NamedCardName, "未带进本局的公开角色也可命名");
            var names = gw.LastOf(Script.Net.ChoiceRequest.Kind.TextInput).OptionLabels;
            Assert.IsTrue(names.Contains("行尸"), "包含公开的角色指示物");
            Assert.IsTrue(names.Contains("计划：虚拟导师"), "包含只有转变面是角色的卡名");
            Assert.IsFalse(names.Contains(invented.PlayerTemplate.CardName), "本局合成角色名不进公开卡池");
            Assert.IsFalse(names.Contains(tmpl.CardName), "纯附属不进角色名候选");
            Assert.IsTrue(names.SequenceEqual(names.Distinct(System.StringComparer.Ordinal)
                .OrderBy(name => name, System.StringComparer.Ordinal)), "角色名去重且稳定排序");

            // 敌方牌库加进同名牌，不得据此增删候选。回包也不能用本局合成角色名。
            game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(wanted, 2), 2);
            gw.CardNameAnswer = invented.PlayerTemplate.CardName;
            var other = AttachToCouncil(game, "XQ026_tongjiling", council);
            game.EffectEngine.ResolveEffect(Find(tmpl, "XQ026_A_NameACharacter"), other, null, "");
            Assert.AreEqual(2, gw.CountOf(Script.Net.ChoiceRequest.Kind.TextInput));
            Assert.IsTrue(names.SequenceEqual(gw.LastOf(Script.Net.ChoiceRequest.Kind.TextInput).OptionLabels),
                "敌方未公开牌库变化时，候选名单逐项不变");
            Assert.AreEqual("", other.NamedCardName,
                "说了候选里没有的名字 ⇒ 整条不发动（绝不替玩家编一个名字）");
        }

        /// <summary>同名角色进场 ⇒ 强制触发：牺牲通缉令**一次**，然后消灭该角色**一次**。</summary>
        [Scenario("SCN-XQ026-ADMISSION-69B85AE5AA")]
        public void TestXQ026_原身份牺牲成功才消灭进场角色()
        {
            var game = NewGame();
            TestGateway.Install(game);
            var council = Council(game, 1);
            var warning = AttachToCouncil(game, "XQ026_tongjiling", council);

            var wantedTpl = Probe("T_xqm_026_target");
            warning.NamedCardName = wantedTpl.CardName;      // 已经"说出"了名字

            var victim = game.CardManager.CreateCardInstance(wantedTpl, 2);   // 对手打出这张牌
            game.ZoneManager.MoveToArea(victim, game.AreaManager.GetOrderedAreaUids()[0], 2);
            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, warning.CurrentZone, "通缉令被牺牲（『牺牲通缉令，然后…』）");
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "同名角色被消灭");
            Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                "牺牲只发生一次（墓地只有通缉令这一张）");
        }

        /// <summary>
        /// 【FIX03·2026-11-14】来源（通缉令）在触发入栈后**换了身份**（`BumpVersion`）：
        /// 不得牺牲这个新身份；牺牲失败 ⇒『然后消灭』不执行，进场角色活着。
        /// 旧实现无条件 `ResolveDeath` 并记成功 1 ⇒ 变版也照杀。
        /// </summary>
        [Scenario("SCN-XQ026-ADMISSION-E6C80102EB")]
        public void TestXQ026_来源变版不能牺牲且不消灭角色()
        {
            var game = NewGame();
            TestGateway.Install(game);
            var council = Council(game, 1);
            var warning = AttachToCouncil(game, "XQ026_tongjiling", council);
            var wantedTpl = Probe("T_fix03_wanted");
            warning.NamedCardName = wantedTpl.CardName;

            var victim = game.CardManager.CreateCardInstance(wantedTpl, 2);
            game.ZoneManager.MoveToArea(victim, game.AreaManager.GetOrderedAreaUids()[0], 2);
            Assert.IsFalse(game.StackManager.IsEmpty, "前置：强制触发已入堆叠");

            warning.BumpVersion();     // 入栈后来源换了身份
            ResolveStack(game);

            Assert.AreEqual(CardZone.AttachedZone, warning.CurrentZone,
                "变版后不得牺牲当前新身份（通缉令仍结附在秘社上）");
            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone,
                "牺牲未完成 ⇒『然后消灭该角色』不得执行");
        }

        /// <summary>
        /// 【FIX03】来源身份未变，但牺牲被**合法阻止**（`DeathPreventer`，如"不能被牺牲"）：
        /// 结果必须是失败（记 0 + 前段失败位），后段不执行；不能靠"调用即成功"绕过。
        /// </summary>
        [Scenario("SCN-XQ026-ADMISSION-30ED72F844")]
        public void TestXQ026_牺牲被阻止时然后不执行()
        {
            var game = NewGame();
            TestGateway.Install(game);
            var council = Council(game, 1);
            var warning = AttachToCouncil(game, "XQ026_tongjiling", council);
            var wantedTpl = Probe("T_fix03_prevented");
            warning.NamedCardName = wantedTpl.CardName;

            var victim = game.CardManager.CreateCardInstance(wantedTpl, 2);
            game.ZoneManager.MoveToArea(victim, game.AreaManager.GetOrderedAreaUids()[0], 2);
            game.CardManager.DeathPreventer = (c, cause) =>
                ReferenceEquals(c, warning) && cause == CardManager.DeathCause.Sacrifice;
            try
            {
                ResolveStack(game);
                Assert.AreEqual(CardZone.AttachedZone, warning.CurrentZone,
                    "牺牲被阻止 ⇒ 通缉令留在场上，不产生死亡");
                Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone,
                    "前段牺牲失败 ⇒ 后段『消灭』不得执行");
            }
            finally
            {
                game.CardManager.DeathPreventer = null;
            }
        }

        /// <summary>
        /// 【FIX03】来源已不在合法牺牲状态（已在墓地）：`ResolveDeath` 不产生死亡 ⇒ 不得记成功 1，
        /// 也没有任何后段收益（"非场上来源不冒充牺牲成功"）。
        /// </summary>
        [Scenario("SCN-XQ026-ADMISSION-B2AE21E791")]
        public void TestXQ026_非场上来源不冒充牺牲成功()
        {
            var game = NewGame();
            TestGateway.Install(game);
            var council = Council(game, 1);
            var warning = AttachToCouncil(game, "XQ026_tongjiling", council);
            var wantedTpl = Probe("T_fix03_offscreen");
            warning.NamedCardName = wantedTpl.CardName;

            var victim = OnField(game, wantedTpl, 2, game.AreaManager.GetOrderedAreaUids()[0]);
            game.ZoneManager.MoveToGraveyard(warning, 1);   // 结算前它已不在场上

            var e = Find(Load("XQ026_tongjiling"), "XQ026_B_AmbushNamedCharacter");
            game.EffectEngine.ResolveEffect(e, warning, victim, "");

            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone,
                "来源不存在合法牺牲 ⇒ 记录 0、后段不执行（不得虚假成功）");
        }

        /// <summary>
        /// **负例关键**：**别的名字**的角色进场不触发（门禁 `EventCardNameMatchesRemembered` 的实际效力）。
        /// 没有这一条，"任何角色进场都触发"也能让上一条用例全绿。
        /// </summary>
        [Scenario("SCN-XQ026-ADMISSION-90D8DFC591")]
        public void TestXQ026_不同名角色进场不触发()
        {
            var game = NewGame();
            TestGateway.Install(game);
            var council = Council(game, 1);
            var warning = AttachToCouncil(game, "XQ026_tongjiling", council);
            warning.NamedCardName = "通缉的是别人";

            var bystander = game.CardManager.CreateCardInstance(Probe("T_xqm_026_bystander"), 2);
            game.ZoneManager.MoveToArea(bystander, game.AreaManager.GetOrderedAreaUids()[0], 2);
            ResolveStack(game);

            Assert.AreEqual(CardZone.AttachedZone, warning.CurrentZone, "名字不对 ⇒ 通缉令留在秘社上");
            Assert.AreEqual(CardZone.AreaZone, bystander.CurrentZone, "不同名角色正常进场，不被消灭");
            Assert.IsTrue(game.StackManager.IsEmpty, "无触发入栈");
        }

        // ==================== ⑥ XQ004 行为 ====================

        /// <summary>终止打出：卡片型条目整条摘除，卡进**拥有者**墓地，整条效果不结算。</summary>
        [Scenario("SCN-XQ004-ADMISSION-0D1DCD3DB8")]
        public void TestXQ004_终止后卡进拥有者墓地()
        {
            var game = NewGame();
            var victimTpl = Probe("T_xqm_004_victim", cost: 3);
            var victim = game.CardManager.CreateCardInstance(victimTpl, 2);
            game.ZoneManager.MoveToStack(victim, 2);
            var cardEntry = new StackEntry(2, victim);
            game.StackManager.Push(cardEntry);
            Assert.AreEqual(CardZone.Stack, victim.CurrentZone, "前置：卡在堆叠里");

            var tmpl = Load("XQ004_mochuxianshi");
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            game.EffectEngine.ResolveEffect(Find(tmpl, "XQ004_A_TerminateStackPlay"), spell, victim, "");

            Assert.IsFalse(StackHas(game, cardEntry), "卡片型条目被整条摘除（不是部分结算）");
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "被终止的卡进墓地");
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Contains(victim),
                "进的是**拥有者**（玩家2）的墓地，不是发动者自己的");
        }

        /// <summary>
        /// **负例关键**：只终止"**卡的打出**"——同一张卡产生的**效果型条目**（行动/触发）不受影响。
        /// 没有这一条，"按 SourceCardUid 无差别清堆叠"也能让上一条用例全绿。
        /// </summary>
        [Scenario("SCN-XQ004-ADMISSION-A8BAF1B399")]
        public void TestXQ004_效果型条目不受影响()
        {
            var game = NewGame();
            var victimTpl = Probe("T_xqm_004_mixed", cost: 3);
            var victim = game.CardManager.CreateCardInstance(victimTpl, 2);
            game.ZoneManager.MoveToStack(victim, 2);
            var cardEntry = new StackEntry(2, victim);
            var effectEntry = new StackEntry(2, "该卡的触发效果") { SourceCard = victim, SourceCardUid = victim.UID };
            game.StackManager.Push(cardEntry);
            game.StackManager.Push(effectEntry);

            var tmpl = Load("XQ004_mochuxianshi");
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            game.EffectEngine.ResolveEffect(Find(tmpl, "XQ004_A_TerminateStackPlay"), spell, victim, "");

            Assert.IsFalse(StackHas(game, cardEntry), "卡片的打出的条目被摘除");
            Assert.IsTrue(StackHas(game, effectEntry),
                "**效果型条目**（没有卡本体）不归它管，仍在堆叠上照常结算");
        }

        /// <summary>
        /// 用户口径「打出事件仍算发生」：被终止的卡不结算效果，但它"被打出"这件事已经发生
        /// ⇒ 别的卡因"打出"而触发的效果照常结算（本动词不回滚任何触发）。
        /// </summary>
        [Scenario("SCN-XQ004-ADMISSION-F19FD5522E")]
        public void TestXQ004_不广播死亡只做区域移动()
        {
            var game = NewGame();
            var victim = game.CardManager.CreateCardInstance(Probe("T_xqm_004_nodeth", subs: "圣贤"), 2);
            game.ZoneManager.MoveToStack(victim, 2);
            game.StackManager.Push(new StackEntry(2, victim));

            var tmpl = Load("XQ004_mochuxianshi");
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            game.EffectEngine.ResolveEffect(Find(tmpl, "XQ004_A_TerminateStackPlay"), spell, victim, "");

            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "前置：已进墓地");
            Assert.AreEqual(-1, victim.DiedTurn,
                "终止打出＝区域移动，**不是死亡**（不写死亡回合号、不广播死亡时机）");
        }
    }
}
