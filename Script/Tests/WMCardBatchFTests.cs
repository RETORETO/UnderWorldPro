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
    /// 【WM 卡效果·批 F】2026-11-11 —— 远程原语落地后的"解阻塞"批（12 条效果）。
    ///
    /// 本批吃的全是机制侧 2026-11-10 那一轮补的原语，**每一条都对着一个具体的失败模式**：
    ///  · 「达成推进N时」⇒ `OnMarkerPlaced` ＋ `CardMarkerAtLeast`：此前 `TurnManager.AdvancePlan` 直改
    ///    `CardInstance.Counters`、不广播事件，所以这类触发**永远收不到**（静默永不触发）；
    ///  · 前缀关键词（【暴露】声望／【隐秘】机动）⇒ 触发合成通道改走 `InherentKeywordRule.HasActiveInherentKeyword`：
    ///    此前只对「传闻」读前提，其余前缀关键词在**没有标志时也触发**（静默多触发）；
    ///  · 「至多 N 个」⇒ `RemoveCounter` 的 `"至多"` 参数位：写成"至少"会在只有 1 个标志时整条不生效；
    ///  · 「抓**直到**手牌 N 张」⇒ `DrawTo`：用 `Draw` 顶替会在手牌 3 张时抓 4 张（数字全错且不报错）；
    ///  · 「若目标是某子类别」⇒ 目标侧谓词 `目标具有子类别`：**不得**改用候选筛选（会泄漏暗藏者正面信息）。
    ///
    /// 断言取向：每种写法都钉住"**写错了会变成什么**"，而不是只断言"字段非空"。
    /// 行为面另有一条真引擎用例（WM034 群体消灭跨地区 + 排除自身）。
    /// </summary>
    public class WMCardBatchFTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/WM/";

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

        private static EffectGrant Grant(EffectData e, string kind, string value)
            => e?.ContinuousGrants?.FirstOrDefault(g => g != null && g.Kind == kind && g.Value == value);

        private static bool HasArg(EffectAction a, string value)
            => a?.Args != null && a.Args.Any(x => string.Equals(x, value, System.StringComparison.Ordinal));

        // ==================== ① 计划族「达成推进N时」 ====================

        /// <summary>
        /// 三张计划卡的推进触发共同契约：`OnMarkerPlaced` ＋ `CardMarkerAtLeast{推进标志,N}` ＋ `Forced`。
        ///
        /// 判别力：若改写回"扫场上实例的其它时机"（如 `OnCounterChanged`）或把条件写成 `Always`，
        /// 都会在没有推进标志时触发/永远不触发——本用例按 `Timing`、`Predicate`、`Param` 三处同时钉。
        /// </summary>
        public void Test计划族_达成推进N的触发形态()
        {
            var cases = new[]
            {
                ("WM010_jihuasaergongzhidi", "WM010_4_Advance2PutCost3OnDeckTop", "2"),
                ("WM045_jihuaxinzhixu",      "WM045_4_Advance3LatentAll",         "3"),
                ("WM047_jihuabeiaowufu",     "WM047_4_Advance5DestroyMagicDomain", "5"),
            };
            foreach (var (uid, id, n) in cases)
            {
                var tmpl = Load(uid);
                var e = Find(tmpl, id);
                Assert.IsNotNull(e, $"{uid}：应有推进触发条目");
                Assert.AreEqual(EffectTiming.OnMarkerPlaced, e.Timing,
                    $"{uid}：『达成推进N时』必须走 OnMarkerPlaced（推进标志放置事件）");
                Assert.IsTrue(e.Forced, $"{uid}：卡文写『强制触发』⇒ Forced=true（不是可选）");
                Assert.IsNotNull(e.Condition, $"{uid}：必须判『卡上有 N 个推进标志』");
                Assert.AreEqual("CardMarkerAtLeast", e.Condition.Predicate, $"{uid}：判据＝卡上标志数");
                Assert.AreEqual($"推进标志,{n}", e.Condition.Param, $"{uid}：门槛＝推进标志 {n} 个");
                // 计划卡是结附在秘社上的附属：触发时来源在 AttachedZone
                Assert.AreEqual(ZoneScope.AttachTarget, e.Scope,
                    $"{uid}：生效区＝结附态（写 AreaZone 会在触发时判『不在生效区』而整条丢掉）");
                // 牺牲本计划在动作序列里，且必须最先执行（卡文"牺牲…，然后…"）
                Assert.AreEqual(ActionVerb.Sacrifice, e.Actions[0].Verb, $"{uid}：先牺牲本计划");
            }
        }

        /// <summary>
        /// WM010：目标＝印刷费用≥3 的角色（`CostAtLeast`，**不限归属**），去向＝拥有者牌库顶。
        ///
        /// 判别力：把 `CostAtLeast` 换成 `CostAtMost` 会放行便宜角色；写 `PutToArea` 会进场而不是回牌库顶。
        /// </summary>
        [Scenario("SCN-WM010-WIRING-F7B582BD6A")]
        public void TestWM010_费用门槛与去向()
        {
            var tmpl = Load("WM010_jihuasaergongzhidi");
            var e = Find(tmpl, "WM010_4_Advance2PutCost3OnDeckTop");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "WM010：目标是角色");
            Assert.IsTrue(e.Target.NeedsSelection, "WM010：『目标…角色』⇒ 需要选一个");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.CostAtLeast),
                "WM010：印刷费用≥3 是**静态费用**门槛");
            Assert.AreEqual("3", e.Target.Param, "WM010：门槛 3");
            Assert.IsFalse(e.Target.Restrictions.Contains(TargetRestriction.Friendly),
                "WM010：卡文没写『本方』⇒ 不得限本方");
            Assert.AreEqual(ActionVerb.PutCardOnDeckTop, e.Actions[1].Verb, "WM010：置于牌库顶");
            Assert.IsTrue(HasArg(e.Actions[1], "目标"), "WM010：对象＝已选定的角色");
        }

        /// <summary>
        /// WM045：`MassSequential` ＋ `MassInArea` —— 这条是"逐卡动作 + 一次性动作"混排的唯一正确写法。
        ///
        /// 判别力：漏写 `MassSequential` 会让**整段动作序列对每张角色各跑一遍** ⇒ 洗混被执行 N 次，
        /// 且"没有角色"时连牺牲都不发生（`MassTargetPool` 集合为空 ⇒ foreach 不进入）。
        /// 本用例按三处钉：`MassSequential=true`、牺牲动作**不带** `MassInArea`、翻面动作**带** `MassInArea`。
        /// </summary>
        [Scenario("SCN-WM045-WIRING-6C082DB430")]
        public void TestWM045_逐卡翻面与一次性洗混()
        {
            var tmpl = Load("WM045_jihuaxinzhixu");
            var e = Find(tmpl, "WM045_4_Advance3LatentAll");
            Assert.IsTrue(e.Target.MassMode == MassMode.AllInArea, "WM045：群体");
            Assert.IsTrue(e.Target.AllAreas, "WM045：『所有角色』⇒ 全场，不限本地区");
            Assert.IsTrue(e.Target.IncludeCovert, "WM045：『所有角色』含已是暗藏者");
            Assert.IsTrue(e.Target.MassSequential, "WM045：动作按顺序执行（牺牲一次、翻面逐张、洗混一次）");
            Assert.IsFalse(e.Actions[0].MassInArea, "WM045：牺牲是**一次性**动作，不得标 MassInArea");
            Assert.AreEqual(ActionVerb.Latent, e.Actions[1].Verb, "WM045：翻面为暗藏者");
            Assert.IsTrue(e.Actions[1].MassInArea, "WM045：翻面必须逐卡执行");
            Assert.AreEqual(ActionVerb.ShuffleCovert, e.Actions[2].Verb, "WM045：洗混");
            Assert.IsFalse(e.Actions[2].MassInArea, "WM045：洗混是**一次性**动作（它自己扫全场）");
        }

        /// <summary>WM047：『具有魔法领域图标』走 `HasMagicDomainIcon`，不是 `Filter="领域:…"`。</summary>
        [Scenario("SCN-WM047-WIRING-C87C42856F")]
        public void TestWM047_魔法领域图标筛选()
        {
            var tmpl = Load("WM047_jihuabeiaowufu");
            var e = Find(tmpl, "WM047_4_Advance5DestroyMagicDomain");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.HasMagicDomainIcon),
                "WM047：『具有魔法领域图标』＝HasMagicDomainIcon（任一领域即可）");
            Assert.IsTrue(e.Target.AllAreas, "WM047：全场，不限本地区");
            Assert.AreEqual(ActionVerb.Destroy, e.Actions[1].Verb, "WM047：消灭");
            Assert.IsTrue(e.Actions[1].MassInArea, "WM047：逐张消灭");
        }

        // ==================== ② 前缀关键词（本轮修复的核心） ====================

        /// <summary>
        /// 【暴露】声望 / 【隐秘】机动：前提必须挂在**持续效果**上，且关键词走 `ContinuousGrants`。
        ///
        /// 判别力：这两种关键词都是**触发型**（触发形态由 `_triggerTemplates` 合成：声望→`Renown()`，
        /// 机动→`Maneuver()`）。若改写成"显式加一条模板条目"，会**绕过前提**且和合成通道各收一次（双触发）。
        /// 因此这里断言：① 有前提；② grants 里只有 Keyword、且**没有**任何 `ManeuverTrigger` 显式条目。
        /// </summary>
        [Scenario("SCN-WM041-WIRING-B53C25DCAC")]
        [Scenario("SCN-WM071-WIRING-0F024F0CBA")]
        public void Test前缀关键词_暴露声望与隐秘机动()
        {
            var cases = new[]
            {
                ("WM041_aerfaxiansheng", "WM041_2_RenownIfExposed", CouncilMarks.Exposed, "声望"),
                ("WM071_beilandanna",    "WM071_2_ManeuverIfSecret", CouncilMarks.Secret, "机动"),
            };
            foreach (var (uid, id, mark, kw) in cases)
            {
                var tmpl = Load(uid);
                var e = Find(tmpl, id);
                Assert.IsNotNull(e, $"{uid}：应有关键词条目");
                Assert.AreEqual(EffectTiming.Continuous, e.Timing, $"{uid}：持续授予");
                Assert.IsNotNull(e.PrereqSpec, $"{uid}：【{mark}】前缀必须挂前提");
                Assert.AreEqual(PrereqKind.CouncilMark, e.PrereqSpec.Kind, $"{uid}：前提种类＝秘社标志");
                Assert.AreEqual(mark, e.PrereqSpec.Param, $"{uid}：前提是【{mark}】");
                Assert.IsNotNull(Grant(e, "Keyword", kw), $"{uid}：授予关键词「{kw}」");
            }

            // 触发形态只能由 `_triggerTemplates` 合成（声望→OnPowerCombatEnded，机动→ManeuverTrigger）：
            // 显式再写一条会**绕过前提**，且与合成通道各收一次（双触发）。
            Assert.AreEqual(0,
                Load("WM041_aerfaxiansheng").EffectDataList.Count(x => x != null && x.Timing == EffectTiming.OnPowerCombatEnded),
                "WM041：声望不得显式写 OnPowerCombatEnded 条目（会绕开【暴露】前提且双触发）");
            Assert.AreEqual(0,
                Load("WM071_beilandanna").EffectDataList.Count(x => x != null && x.Timing == EffectTiming.ManeuverTrigger),
                "WM071：机动不得显式写 ManeuverTrigger 条目（会绕开【隐秘】前提且双触发）");
        }

        // ==================== ③ 至多 / 抓至 / 目标子类别 ====================

        /// <summary>
        /// WM016-3：「移除**至多**两个」＝`RemoveCounter` 的 `"至多"` 参数位。
        ///
        /// 判别力：漏掉 `"至多"` 会退回"至少"语义——目标秘社上只有 1 个标志时**整条动作无效**
        /// （玩家点了没反应，日志只写"不足，需要 2 个"）。
        /// </summary>
        [Scenario("SCN-WM016-WIRING-2A366692D5")]
        [Scenario("SCN-WM016-WIRING-6F3CEAB719")]
        public void TestWM016_至多移除与隐秘后加白眼()
        {
            var tmpl = Load("WM016_genzong");

            var rm = Find(tmpl, "WM016_3_RemoveAtMostTwoSecret");
            Assert.IsNotNull(rm, "WM016：应有『移除至多两个』条目");
            Assert.AreEqual(ActionVerb.RemoveCounter, rm.Actions[0].Verb, "WM016：移除标志");
            Assert.IsTrue(HasArg(rm.Actions[0], "至多"),
                "WM016：必须带『至多』——写成定值会在标志不足时整条不生效");
            Assert.AreEqual("隐秘", rm.Actions[0].Args[0], "WM016：移除的是【隐秘】");
            Assert.AreEqual(PlayTiming.Response, rm.PlayTiming, "WM016：『快速行动』＝响应窗口可打出");
            Assert.IsNotNull(tmpl.TargetRules, "WM016：『目标秘社』⇒ 打出目标规则");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "WM016：目标是秘社");

            var eye = Find(tmpl, "WM016_1_WhiteEyeIfParticipated");
            Assert.IsNotNull(eye, "WM016：应有本能对抗后加白眼条目");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, eye.Timing, "WM016：『在本次隐秘对抗后』");
            Assert.AreEqual("子类别:猎手,仙灵", eye.Target.Filter,
                "WM016：『猎手或仙灵』＝同一段内逗号（OR）；段之间 `;` 才是 AND");
            Assert.AreEqual("白眼", eye.Actions[0].Args[0], "WM016：获得白眼");
            Assert.AreEqual("直到回合结束", eye.Duration, "WM016：直到回合结束（TimedMod 到期撤销）");
        }

        /// <summary>
        /// WM053-3：「抓若干张，**直到**手牌等于四张」＝`DrawTo`。
        ///
        /// 判别力：改成 `Draw{"4"}` 会在手牌 3 张时抓 4 张（应抓 1 张）；而且两种写法都"不报错"，
        /// 只能靠断言动词名拦住。
        /// </summary>
        [Scenario("SCN-WM053-WIRING-D879F5889D")]
        public void TestWM053_抓至四张()
        {
            var tmpl = Load("WM053_xueshujiaoliuhuiyi");
            var e = Find(tmpl, "WM053_3_DrawToFour");
            Assert.IsNotNull(e, "WM053：应有『抓至四张』条目");
            Assert.AreEqual(ActionVerb.DrawTo, e.Actions[0].Verb,
                "WM053：『直到手牌 N 张』必须用 DrawTo；用 Draw 会按固定张数抓");
            Assert.AreEqual("4", e.Actions[0].Args[0], "WM053：目标是手牌 4 张");
            Assert.AreEqual("自己", e.Actions[0].Args[1], "WM053：只补自己");
        }

        /// <summary>
        /// WM064-3：「若目标本方暗藏者的正面是罪犯类别」＝**目标侧条件**，不是候选筛选。
        ///
        /// 判别力：若把 `罪犯` 写进 `Target.Filter` / `Restrictions`，候选池就只剩罪犯——
        /// 玩家一眼就能看出哪个暗藏者是罪犯（**正面信息泄漏**，行为改变而非等价实现）。
        /// </summary>
        [Scenario("SCN-WM064-WIRING-C6D2A5A9C0")]
        public void TestWM064_暗藏者正面子类别()
        {
            var tmpl = Load("WM064_jumangwenshen");
            var e = Find(tmpl, "WM064_3_RevealCriminalCovert");
            Assert.IsNotNull(e, "WM064：应有『令其现身』条目");
            Assert.AreEqual(TargetKind.Covert, e.Target.Kind, "WM064：目标必须是暗藏者");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.Friendly), "WM064：『本方』暗藏者");
            Assert.IsTrue(string.IsNullOrEmpty(e.Target.Filter),
                "WM064：候选**不得**按子类别筛（会泄漏暗藏者正面身份）");
            Assert.IsFalse(e.Target.Restrictions.Contains(TargetRestriction.CurrentSubCategory)
                        || e.Target.Restrictions.Contains(TargetRestriction.StaticSubCategory),
                "WM064：子类别判定只在结算动作上进行");
            Assert.IsTrue(e.Condition == null || e.Condition.Predicate == "Always", "发动前不能检查暗藏者正面类别");
            Assert.AreEqual("目标具有子类别", e.Actions[0].RequirePredicate, "WM064：结算时检查目标类别");
            Assert.AreEqual("罪犯", e.Actions[0].RequireParam, "WM064：罪犯");
            Assert.AreEqual(ActionVerb.Uncover, e.Actions[0].Verb, "WM064：令其现身");
        }

        // ==================== ④ 相邻移动 / 封印手牌换关键词 ====================

        /// <summary>WM078-3：「行动2 … 每回合一次」＋ 落点只能是相邻地区。</summary>
        [Scenario("SCN-WM078-WIRING-9A62C58FBF")]
        public void TestWM078_相邻地区移动每回合一次()
        {
            var tmpl = Load("WM078_mixueliequan");
            var e = Find(tmpl, "WM078_3_MoveAdjacentOncePerTurn");
            Assert.IsNotNull(e, "WM078：应有『移动到相邻地区』条目");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "WM078：角色激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "WM078：卡文写『行动』（不是快速行动）");
            Assert.AreEqual(2, e.Cost, "WM078：『行动2』＝2 费");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "WM078：每回合只能发动一次");
            Assert.IsTrue(e.NeedsAreaTarget, "WM078：要选一个地区");
            Assert.IsTrue(e.AreaTargetAdjacentOnly,
                "WM078：落点必须限**相邻**（漏了就能原地不动或跳到任意地区）");
            Assert.AreEqual(ActionVerb.Move, e.Actions[0].Verb, "WM078：移动");
        }

        /// <summary>
        /// WM070-3 的封印属于发动代价；机动是独立的结算动作。
        /// </summary>
        [Scenario("SCN-WM070-WIRING-11F3D07DA6")]
        public void TestWM070_封印手牌换机动()
        {
            var tmpl = Load("WM070_siqi");
            var e = Find(tmpl, "WM070_3_SealHumanForManeuver");
            Assert.IsNotNull(e, "WM070：应有『封印手牌换机动』条目");
            Assert.AreEqual(ActionVerb.Seal, e.CardCost.CostAction.Verb, "WM070：封印手牌");
            Assert.AreEqual("手牌", e.CardCost.FromZone, "WM070：被封印者来自手牌");
            Assert.AreEqual("自身", e.CardCost.CostAction.Args[1], "WM070：封印在丝琪上");
            Assert.AreEqual("子类别:人类", e.CardCost.Filter, "WM070：只允许人类牌");
            Assert.AreEqual(1, e.Actions.Count);
            Assert.AreEqual(ActionVerb.Gain, e.Actions[0].Verb, "WM070：获得机动");
            Assert.AreEqual("机动", e.Actions[0].Args[0], "WM070：机动");
            Assert.AreEqual("直到回合结束", e.Duration, "WM070：直到本回合结束");
        }

        // ==================== ⑤ WM037 戴森的计谋（整卡新建） ====================

        /// <summary>
        /// WM037-2：「若本方秘社为计时者」＝谓词 `秘社是`（**卡名**，不是组织名）。
        ///
        /// 判别力：写成 `秘社组织` 会比对"组织名"（鸣钟教派之类），与"计时者"永远不相等 ⇒
        /// 整条效果**静默永不触发**。两者都是字符串谓词，只有参数语义不同，极易混淆。
        /// </summary>
        [Scenario("SCN-WM037-WIRING-A84BD29A46")]
        public void TestWM037_秘社卡名前提与时间标志()
        {
            var tmpl = Load("WM037_daisendejimou");
            var e = Find(tmpl, "WM037_2_TimeMarkerIfChronologist");
            Assert.IsNotNull(e, "WM037：应有『秘社为计时者则放时间标志』条目");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, e.Timing, "WM037：『在本次隐秘对抗后』");
            Assert.IsNotNull(e.Condition, "WM037：需要秘社前提");
            Assert.AreEqual("秘社是", e.Condition.Predicate,
                "WM037：『秘社为计时者』必须用**卡名**谓词 `秘社是`；`秘社组织`／`秘社为` 比对的是组织名");
            Assert.AreEqual("计时者", e.Condition.Param, "WM037：计时者（MSJC013 的 CardName）");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "WM037：目标第一大类＝角色");
            Assert.AreEqual(TargetKind.Attachment, e.Target.KindAlt, "WM037：目标第二大类＝附属（两个是 OR）");
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Actions[0].Verb, "WM037：放置时间标志");
            Assert.AreEqual("时间标志", e.Actions[0].Args[0], "WM037：时间标志");
        }

        /// <summary>
        /// WM037-3：三条动作的顺序与两个语义坑
        ///  ① 「置于手中」＝`DrawFromBottom` 带 `不计抓牌`（否则会广播 `OnDraw`，误触发"对手抓牌时"类效果）；
        ///  ② 「场上有四个或更多时间标志」＝`BoardMarkerAtLeast`（**全场**），不是 `AreaMarkerAtLeast`（本地区）；
        ///  ③ 「你可以」＝`Optional`。
        /// </summary>
        [Scenario("SCN-WM037-WIRING-88F9F469D9")]
        public void TestWM037_弃牌取牌底与可选隐秘对抗()
        {
            var tmpl = Load("WM037_daisendejimou");
            var e = Find(tmpl, "WM037_3_DiscardThenDrawBottom");
            Assert.IsNotNull(e, "WM037：应有行动能力条目");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "WM037：事务卡");
            Assert.AreEqual(PlayTiming.MainPhase, e.PlayTiming, "WM037：『行动』＝主阶段");
            Assert.AreEqual(ActionVerb.Discard, e.Actions[0].Verb, "WM037：先弃一张");
            Assert.AreEqual(ActionVerb.DrawFromBottom, e.Actions[1].Verb, "WM037：从牌库**底**取两张");
            Assert.IsTrue(HasArg(e.Actions[1], "不计抓牌"),
                "WM037：『置于手中』不是抓牌——漏 `不计抓牌` 会广播 OnDraw，误触发对手抓牌类效果");
            Assert.AreEqual(ActionVerb.SecretDuel, e.Actions[2].Verb, "WM037：再进行一次隐秘对抗");
            Assert.AreEqual("BoardMarkerAtLeast", e.Actions[2].RequirePredicate,
                "WM037：『场上』＝全场标志数；写成 AreaMarkerAtLeast 会缩成本地区");
            Assert.AreEqual("时间标志,4", e.Actions[2].RequireParam, "WM037：门槛 4 个时间标志");
            Assert.IsTrue(e.Actions[2].Optional, "WM037：卡文『你可以』⇒ 可以不做");
        }

        // ==================== ⑥ WM041-4 打出一张公开角色牌 ====================

        /// <summary>
        /// WM041-4：事件卡门禁走 `EventCardFilter`（`DeckSearchFilter` 语法，`;`＝AND）。
        ///
        /// 判别力：写成 `关键字:公开,类别:角色`（逗号）会变成 **OR**——任何公开牌或任何角色牌都触发，
        /// 触发面被放大到几乎每次打牌；而 `;` 与 `,` 只差一个字符、日志都正常。
        /// </summary>
        [Scenario("SCN-WM041-WIRING-DA4D91487B")]
        public void TestWM041_打出公开角色牌放暴露()
        {
            var tmpl = Load("WM041_aerfaxiansheng");
            var e = Find(tmpl, "WM041_4_ExposedOnPublicCharacterPlay");
            Assert.IsNotNull(e, "WM041：应有『打出公开角色牌』条目");
            Assert.AreEqual(EffectTiming.OnCardPlayed, e.Timing, "WM041：打出一张卡时");
            Assert.IsTrue(e.Forced, "WM041：卡文『强制触发』");
            Assert.AreEqual("本方", e.EventCardRelation, "WM041：只认**本方**打出");
            Assert.AreEqual("类别:角色", e.EventCardFilter);
            Assert.IsTrue(e.EventCardMustBePublic, "事件检查当前公开");
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Actions[0].Verb, "WM041：放置【暴露】");
            Assert.AreEqual("暴露", e.Actions[0].Args[0], "WM041：暴露标志");
            Assert.AreEqual("己方秘社", e.Actions[0].Args[2],
                "WM041：落点＝本方秘社（不得写成『自身』——自身是角色，标志要放秘社）");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[1].Verb, "WM041：然后抓一张");
        }

        // ==================== ⑦ WM034 群体消灭（真引擎） ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261111 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static CardInstance Probe(GameInitializer game, int owner, string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 3,
            };
            tmpl._effectsInjected = true;
            var inst = game.CardManager.CreateCardInstance(tmpl, owner);
            return inst;
        }

        /// <summary>
        /// WM034-3：『消灭所有**其他**角色』必须
        ///  ① 跨地区（`AllAreas`）——只认本地区会漏掉别的地区；
        ///  ② 含敌方与己方；
        ///  ③ **不含**来源卡自身（`CanTargetSelf` 缺省 false）。
        ///
        /// 三条都单独断言：任一条写错，另外两条仍会绿，所以必须每条独立可判。
        /// </summary>
        [Scenario("SCN-WM034-WIRING-D0F670EC36")]
        public void TestWM034_消灭所有其他角色跨地区且不含自身()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, "前置：至少两个地区");

            var tmpl = Load("WM034_xiaoshidewuerde");
            var wm = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(wm, areas[0], 1);

            var mine = Probe(game, 1, "T_wm034_mine");
            game.ZoneManager.MoveToArea(mine, areas[0], 1);       // 同地区的本方角色
            var enemy = Probe(game, 2, "T_wm034_enemy");
            game.ZoneManager.MoveToArea(enemy, areas[0], 2);      // 同地区的敌方角色
            var far = Probe(game, 2, "T_wm034_far");
            game.ZoneManager.MoveToArea(far, areas[1], 2);        // **别的地区**的敌方角色

            game.EffectEngine.ResolveEffect(Find(tmpl, "WM034_3_DestroyAllOthers"), wm, null);

            Assert.IsTrue(far.IsDying || far.CurrentZone == CardZone.Graveyard,
                "跨地区：别的地区的角色也必须被消灭（漏 AllAreas 时它会活着）");
            Assert.IsTrue(mine.IsDying || mine.CurrentZone == CardZone.Graveyard,
                "不限敌我：本方其他角色也要被消灭");
            Assert.IsTrue(enemy.IsDying || enemy.CurrentZone == CardZone.Graveyard,
                "敌方角色要被消灭");
            Assert.IsFalse(wm.IsDying,
                "『所有**其他**角色』⇒ 来源卡自身不在集合内（漏 CanTargetSelf 缺省值会连自己一起灭）");
        }
    }
}
