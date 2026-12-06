using System.Linq;
using Cards.Effects.PlayerCards.WM;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 D】2026-11-09 —— 帷幕包第 4 批 20 张。
    ///
    /// 本批吃的是四件事：
    ///  · **前缀关键词族**（`【隐秘】X` / `【暴露】X`）：前提一律走 `PrereqSpec = PrereqKind.CouncilMark`，
    ///    不得把"秘社有标志"写成谓词或写死；
    ///  · **群体口径**（WM009「所有附属」）：`MassMode.AllInArea` ＋ `AllAreas` ＋ 动作 `MassInArea`，
    ///    三者缺一就会静默退化成"本地区一个"；
    ///  · **卡数据开关**（WM010/045/046/047/092 计划族）：`SecretPlan`／`SecretPlanNeedsCovertMark`／
    ///    `CanAdvance` 写在 `PlayerCardData` 上，写进 `EffectDataList` 完全无效；
    ///  · **堆叠卡目标**（WM008）：`TargetKind.StackCard` ＋ `TargetSpec.Filter`（`类别:事务`）。
    ///
    /// 说明：本类以**声明契约**为主（快、无引擎依赖），行为面由台账备注里的缺口清单承接；
    /// 需要真引擎的用例在 `WMCardBatchBTests`（WM039 移除暴露得黑眼）。
    /// </summary>
    public class WMCardBatchDTests : TestRunner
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

        private static EffectData WithTiming(PlayerCardData tmpl, EffectTiming timing)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.Timing == timing) return e;
            return null;
        }

        private static EffectGrant Grant(EffectData e, string kind, string value)
            => e?.ContinuousGrants?.FirstOrDefault(g => g != null && g.Kind == kind && g.Value == value);

        /// <summary>断言某条持续效果带【隐秘】/【暴露】前提（秘社标志）。</summary>
        private static void AssertCouncilMarkPrereq(EffectData e, string mark, string where)
        {
            Assert.IsNotNull(e?.PrereqSpec, $"{where}：前缀关键词必须挂前提（PrereqSpec）");
            Assert.AreEqual(PrereqKind.CouncilMark, e.PrereqSpec.Kind, $"{where}：前提种类＝秘社标志");
            Assert.AreEqual(mark, e.PrereqSpec.Param, $"{where}：前提是【{mark}】");
            Assert.AreEqual(1, e.PrereqSpec.Amount, $"{where}：至少 1 个");
        }

        // ==================== WM005 剑宫使节 ====================

        /// <summary>
        /// 【暴露】护卫2 ⇒ 前提 ＋ 属性通道（不是 `Keyword`）；「当你赢得一次隐秘对抗时」⇒
        /// `OnSecretDuelWon` ＋ `WinnerIsSelf`（不是 `OnSecretDuelEnded`，后者含平局）。
        /// </summary>
        [Scenario("SCN-WM005-WIRING-02DAFC7690")]
        [Scenario("SCN-WM005-WIRING-DF3C06D414")]
        public void TestWM005_暴露护卫与赢得对抗抓牌()
        {
            var tmpl = Load("WM005_jiangongshijie");

            var guard = Find(tmpl, "WM005_2_GuardIfExposed");
            Assert.IsNotNull(guard, "应有【暴露】护卫2");
            AssertCouncilMarkPrereq(guard, CouncilMarks.Exposed, "WM005-2");
            var g = Grant(guard, "Attribute", "护卫");
            Assert.IsNotNull(g, "护卫走**属性**账本（与 KeywordEffects.Guard 同构）");
            Assert.AreEqual(2, g.Amount, "护卫 2");

            var draw = Find(tmpl, "WM005_3_DrawOnWinSecretDuel");
            Assert.IsNotNull(draw, "应有赢得隐秘对抗触发");
            Assert.AreEqual(EffectTiming.OnSecretDuelWon, draw.Timing, "时机＝赢得隐秘对抗");
            Assert.AreEqual("WinnerIsSelf", draw.Condition?.Predicate, "只有『你赢』才触发");
            Assert.AreEqual(ActionVerb.Draw, draw.Actions[0].Verb, "抓一张牌");
            Assert.AreEqual("1", draw.Actions[0].Args[0], "抓 1 张");
        }

        // ==================== WM008 扭曲命运 ====================

        /// <summary>
        /// 「终止目标堆叠中的**事务牌**」：目标大类 `StackCard`（堆叠里的实体卡）＋
        /// `Filter = 类别:事务`。`TargetZonePool` 对**所有**大类都消费 `spec.Filter`（含 StackCard），
        /// 所以这条筛选是真的在生效，不是装饰。
        /// </summary>
        [Scenario("SCN-WM008-WIRING-06782E3BDB")]
        public void TestWM008_终止堆叠事务牌()
        {
            var tmpl = Load("WM008_niuqumingyun");

            var nonAsset = WithTiming(tmpl, EffectTiming.Continuous);
            Assert.IsNotNull(nonAsset, "应有「非资产」持续条目");
            Assert.IsNotNull(Grant(nonAsset, "Keyword", "非资产"), "非资产＝关键字授予");

            var e = Find(tmpl, "WM008_2_TerminateStackSorcery");
            Assert.IsNotNull(e, "应有终止堆叠效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出即结算");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "「快速行动」＝响应档");
            Assert.AreEqual(TargetKind.StackCard, e.Target.Kind, "目标是堆叠里的实体卡");
            Assert.AreEqual("类别:事务", e.Target.Filter, "卡文限『事务牌』⇒ 必须写筛选（否则任意堆叠卡都能终止）");
            Assert.AreEqual(ActionVerb.TerminateStackPlay, e.Actions[0].Verb, "终止＝TerminateStackPlay");
        }

        // ==================== WM009 尘归尘 ====================

        /// <summary>
        /// 「消灭**所有**附属」＝全场群体：`MassMode.AllInArea` ＋ `AllAreas` ＋ 动作 `MassInArea`。
        /// 三者缺一的表现：只消灭本地区一个（不报错），所以三个都要断言。
        /// </summary>
        [Scenario("SCN-WM009-WIRING-B21B864BD0")]
        public void TestWM009_消灭所有附属是全场群体()
        {
            var tmpl = Load("WM009_chenguichen");

            var e = Find(tmpl, "WM009_3_DestroyAllAttachments");
            Assert.IsNotNull(e, "应有消灭所有附属");
            Assert.AreEqual(TargetKind.Attachment, e.Target.Kind, "只针对附属（角色不受影响）");
            Assert.AreEqual(MassMode.AllInArea, e.Target.MassMode, "群体口径");
            Assert.IsTrue(e.Target.AllAreas, "「所有」＝全场，不是本地区");
            Assert.IsFalse(e.Target.NeedsSelection, "不选单目标");
            Assert.AreEqual(ActionVerb.Destroy, e.Actions[0].Verb, "消灭");
            Assert.IsTrue(e.Actions[0].MassInArea, "对集合里每张卡各执行一次");
        }

        // ==================== WM010 / WM045 / WM046 / WM047 / WM092 计划族 ====================

        /// <summary>
        /// 计划族前置段：`SecretPlan`（可背面朝上结附秘社）＋ `SecretPlanNeedsCovertMark`（【隐秘】才允许秘密打出）
        /// ＋ `CanAdvance`（`TurnManager.AdvancePlan` 的唯一判据）＋ 打出目标＝本方秘社。
        ///
        /// 这三项是**卡数据**字段：写进 `EffectDataList` 会完全失效（按钮不出现、也不报错）。
        /// </summary>
        public void TestWM010_秘密计划与可推进写在卡数据上()
        {
            var tmpl = Load("WM010_jihuasaergongzhidi");

            Assert.IsTrue(tmpl.SecretPlan, "「秘密计划」＝卡数据 SecretPlan");
            Assert.IsTrue(tmpl.SecretPlanNeedsCovertMark, "「【隐秘】秘密计划」＝只有本方秘社有【隐秘】才能秘密打出");
            Assert.IsTrue(tmpl.CanAdvance, "「可推进」＝卡数据 CanAdvance");

            Assert.AreEqual(1, tmpl.TargetRules.Count, "只有一条打出目标规则");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "结附于秘社");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "**本方**秘社");

            var nonAsset = WithTiming(tmpl, EffectTiming.Continuous);
            Assert.IsNotNull(Grant(nonAsset, "Keyword", "非资产"), "「非资产」");

            // 「达成推进2时」未落地：缺推进标志放置的广播（见台账备注/缺口清单）
            Assert.IsNull(Find(tmpl, "WM010_4_AdvanceTwo"), "推进达成触发本轮**未实现**（缺 OnMarkerPlaced 广播），不得留下假实现");
        }

        /// <summary>045/046/047/092 与 010 同族，前置段必须逐字一致（改一处就要同步全部）。</summary>
        public void TestWM045_计划族前置段一致()
        {
            var uids = new[]
            {
                "WM045_jihuaxinzhixu", "WM046_jihuatianyan",
                "WM047_jihuabeiaowufu", "WM092_jihuashenmixueyanjiu",
            };
            foreach (var uid in uids)
            {
                var tmpl = Load(uid);
                Assert.IsTrue(tmpl.SecretPlan, $"{uid}：SecretPlan");
                Assert.IsTrue(tmpl.SecretPlanNeedsCovertMark, $"{uid}：SecretPlanNeedsCovertMark");
                Assert.IsTrue(tmpl.CanAdvance, $"{uid}：CanAdvance");
                Assert.IsNotNull(tmpl.TargetRules, $"{uid}：应有打出目标规则");
                Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, $"{uid}：结附于秘社");
                Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), $"{uid}：本方秘社");
            }
        }

        // ==================== 前缀关键词族一致性 ====================

        /// <summary>
        /// 【隐秘】/【暴露】前缀关键词的统一口径：持续条目 ＋ `PrereqSpec = CouncilMark`。
        /// 逐卡核对，避免"某张漏了前提 ⇒ 没标志也生效"这种只在特定卡上出现的静默错误。
        /// </summary>
        [Scenario("SCN-WM025-WIRING-4294D855CB")]
        [Scenario("SCN-WM031-WIRING-5EF907A433")]
        [Scenario("SCN-WM050-WIRING-AC6E27BF8E")]
        [Scenario("SCN-WM050-WIRING-63A3398357")]
        [Scenario("SCN-WM066-WIRING-7F71B7A86A")]
        [Scenario("SCN-WM066-WIRING-73E6777D55")]
        public void TestWM005_025_031_050_066_关键词前提齐全()
        {
            // (卡, 效果Id, 标志, 期望授予 kind, 值, 期望 Scope)
            var cases = new (string Uid, string Id, string Mark, string Kind, string Value, ZoneScope Scope)[]
            {
                ("WM025_angelamanniu",       "WM025_2_BarrierIfSecret",  CouncilMarks.Secret,  "Keyword", "屏障",   ZoneScope.AreaZone),
                ("WM031_lingnveemo",         "WM031_2_ConfusionIfExposed", CouncilMarks.Exposed, "Keyword", "混乱",   ZoneScope.AreaZone),
                ("WM050_gaowenkaersen",      "WM050_1_PublicIfExposed", CouncilMarks.Exposed, "Keyword", "公开",   ZoneScope.HandZone),
                ("WM050_gaowenkaersen",      "WM050_2_FamousIfSecret",  CouncilMarks.Secret,  "Keyword", FamousKeywordRule.Keyword, ZoneScope.AreaZone),
                ("WM066_yuanchumuzhebeilasikesi", "WM066_1_SpiritIfSecret", CouncilMarks.Secret, "Keyword", "灵体", ZoneScope.AreaZone),
                ("WM066_yuanchumuzhebeilasikesi", "WM066_2_FamousIfSecret", CouncilMarks.Secret, "Keyword", FamousKeywordRule.Keyword, ZoneScope.AreaZone),
            };

            foreach (var c in cases)
            {
                var tmpl = Load(c.Uid);
                var e = Find(tmpl, c.Id);
                Assert.IsNotNull(e, $"{c.Uid}：缺效果 {c.Id}");
                AssertCouncilMarkPrereq(e, c.Mark, $"{c.Uid}/{c.Id}");
                Assert.IsNotNull(Grant(e, c.Kind, c.Value), $"{c.Uid}/{c.Id}：应授予 {c.Kind}={c.Value}");
                Assert.AreEqual(c.Scope, e.Scope, $"{c.Uid}/{c.Id}：生效区（公开＝手牌区，其余＝争夺区）");
            }

            // 「公开」必须在**手牌区**声明，否则手牌派遣暗藏时读不到（`HasPublicKeyword` 走模板层）。
            // ⚠ 已知限制：模板层 `HasInherentKeyword` **不读前提** ⇒ 无【暴露】标志时也会被当作"公开"
            //   （方向是**过严**：该角色永远不能秘密派遣，不会误放）。与「带前提的声望/威名/机动」同一根因，
            //   已记入缺口清单「前缀关键词的模板级消费点不读前提」。
            var wm050 = Load("WM050_gaowenkaersen");
            Assert.IsTrue(wm050.HasInherentKeyword("公开"), "关键词必须真的声明在 ContinuousGrants 里（否则手牌区读不到）");
        }

        /// <summary>【隐秘】传闻家族：卡侧只声明关键词，触发模板由引擎按关键词合成。</summary>
        [Scenario("SCN-WM006-WIRING-A296EDB3E7")]
        [Scenario("SCN-WM016-WIRING-0A6B1738AB")]
        [Scenario("SCN-WM073-WIRING-A94EC9727C")]
        public void TestWM006_016_073_隐秘传闻一致()
        {
            var famousIds = new[]
            {
                ("WM006_alansituomanv30", "WM006_2_FamousIfSecret"),
                ("WM016_genzong",         "WM016_2_FamousIfSecret"),
                ("WM073_shenyuandehuhuan", "WM073_1_FamousIfSecret"),
            };
            foreach (var (uid, effectId) in famousIds)
            {
                var tmpl = Load(uid);
                var e = Find(tmpl, effectId);
                Assert.IsNotNull(e, $"{uid}：应有持续条目");
                AssertCouncilMarkPrereq(e, CouncilMarks.Secret, uid);
                Assert.IsNotNull(Grant(e, "Keyword", FamousKeywordRule.Keyword), $"{uid}：授予传闻");

                // 不得把 `Famous()` 塞进效果表：那会绕开"前提"判断（没标志也触发），
                // 而且会和关键词合成通道**各收一次** ⇒ 双触发。传闻模板的时机是 OnEnterGraveyard。
                Assert.IsNull(WithTiming(tmpl, EffectTiming.OnEnterGraveyard),
                    $"{uid}：传闻只能声明关键词，不得再写 OnEnterGraveyard 效果条目");
            }
        }

        // ==================== 无条件关键词族 ====================

        /// <summary>领袖/混乱/创伤/不能被装备结附/机动/非资产 这些**无前提**关键词走工厂方法与属性/静止通道。</summary>
        [Scenario("SCN-WM034-WIRING-0130E21E3B")]
        [Scenario("SCN-WM034-WIRING-A185F19B33")]
        [Scenario("SCN-WM041-WIRING-C934A91296")]
        [Scenario("SCN-WM070-WIRING-66B018B7B7")]
        [Scenario("SCN-WM071-WIRING-415CADB9AF")]
        [Scenario("SCN-WM071-WIRING-897AC848A1")]
        [Scenario("SCN-WM071-WIRING-46A3745832")]
        [Scenario("SCN-WM071-WIRING-EBB991F3C3")]
        [Scenario("SCN-WM078-WIRING-0E47A8CD0C")]
        [Scenario("SCN-WM078-WIRING-C32597AC85")]
        [Scenario("SCN-WM082-WIRING-1FFB7E77BB")]
        [Scenario("SCN-WM082-WIRING-3B7498A273")]
        [Scenario("SCN-WM082-WIRING-9C10B18C83")]
        public void TestWM034_041_070_071_078_082_087_无条件关键词()
        {
            // WM034 领袖 ＋ 时间标志1（同一行两条效果）
            var wm034 = Load("WM034_xiaoshidewuerde");
            Assert.IsNotNull(Grant(Find(wm034, "WM034_1_Leader"), "Keyword", "领袖"), "WM034：领袖");
            var marker = Find(wm034, "WM034_1b_Marker");
            Assert.IsNotNull(marker, "WM034：时间标志1");
            Assert.AreEqual(EffectTiming.EnterTrigger, marker.Timing, "标志是进场触发放置");
            Assert.AreEqual(ActionVerb.PlaceCounter, marker.Actions[0].Verb, "放标志");
            Assert.AreEqual("时间标志", marker.Actions[0].Args[0], "时间标志");

            // WM041 领袖（【暴露】声望本轮阻塞：触发型关键词不做前提门禁）
            Assert.IsNotNull(Grant(Find(Load("WM041_aerfaxiansheng"), "WM041_1_Leader"), "Keyword", "领袖"), "WM041：领袖");

            // WM070 混乱 / WM071 领袖＋混乱
            Assert.IsNotNull(Grant(Find(Load("WM070_siqi"), "WM070_1_Confusion"), "Keyword", "混乱"), "WM070：混乱");
            var wm071 = Load("WM071_beilandanna");
            Assert.IsNotNull(Grant(Find(wm071, "WM071_1_Leader"), "Keyword", "领袖"), "WM071：领袖");
            Assert.IsNotNull(Grant(Find(wm071, "WM071_1b_Confusion"), "Keyword", "混乱"), "WM071：混乱");

            // WM071 转生：「从任何区域进墓地**或被封印**」⇒ 两条，`Scope` 必须分别落在墓地与封印区
            //（只写一条的表现：另一半静默不触发，因为 `IsEffectActiveInZone` 按触发时来源区判定）
            var rebirthG = Find(wm071, "WM071_3_RebirthFromGraveyard");
            Assert.IsNotNull(rebirthG, "WM071：转生（进墓地）");
            Assert.AreEqual(EffectTiming.OnEnterGraveyard, rebirthG.Timing, "WM071：进墓地时机（唯一出口 MoveToGraveyard）");
            Assert.AreEqual(ZoneScope.Graveyard, rebirthG.Scope, "WM071：触发时卡已在墓地");
            Assert.AreEqual(ActionVerb.ShuffleIntoDeck, rebirthG.Actions[0].Verb, "WM071：洗入拥有者牌库");
            Assert.AreEqual("自身", rebirthG.Actions[0].Args[0], "WM071：洗的是自己");
            var rebirthS = Find(wm071, "WM071_3b_RebirthFromSealed");
            Assert.IsNotNull(rebirthS, "WM071：转生（被封印）");
            Assert.AreEqual(EffectTiming.OnSealed, rebirthS.Timing, "WM071：被封印时机");
            Assert.AreEqual(ZoneScope.SealedZone, rebirthS.Scope, "WM071：`SealCard` 先移入封印区再广播 ⇒ 来源区＝封印区");

            // WM078 不能被装备结附（Static 通道）＋ 创伤2（属性通道）
            var wm078 = Load("WM078_mixueliequan");
            var stat = Find(wm078, "WM078_1_CannotBeAttached");
            Assert.AreEqual(EffectTiming.Static, stat.Timing, "WM078：不能被装备结附＝静止效果");
            Assert.AreEqual(StaticKind.CannotBeAttached, stat.StaticEffects[0].Kind, "WM078：静止种类");
            var trauma = Grant(Find(wm078, "WM078_1b_Trauma2"), "Attribute", "创伤");
            Assert.IsNotNull(trauma, "WM078：创伤走属性通道");
            Assert.AreEqual(2, trauma.Amount, "WM078：创伤2");

            // WM082 机动 ＋ 传闻 ＋ 不能被装备结附
            // ⚠ 机动与传闻的写法**不同**：卡面固有「机动」＝一条 `ManeuverTrigger`＋`Move` 的直接条目
            //   （`KeywordEffects.Maneuver()`，**不授予** Keyword）；「传闻」才是"持续授予关键词 + 引擎合成触发"。
            var wm082 = Load("WM082_luodandemilu");
            var maneuver = Find(wm082, "WM082_1_Maneuver");
            Assert.IsNotNull(maneuver, "WM082：机动");
            Assert.AreEqual(EffectTiming.ManeuverTrigger, maneuver.Timing, "WM082：机动＝对抗前窗口触发");
            Assert.AreEqual(ActionVerb.Move, maneuver.Actions[0].Verb, "WM082：机动＝移动到另一地区");
            Assert.IsNotNull(Grant(Find(wm082, "WM082_1b_Famous"), "Keyword", FamousKeywordRule.Keyword), "WM082：传闻");
            Assert.IsNotNull(Find(wm082, "WM082_1c_CannotBeAttached"), "WM082：不能被装备结附");

            // WM087 非资产
            Assert.IsNotNull(Grant(WithTiming(Load("WM087_gaoyangzhixue"), EffectTiming.Continuous), "Keyword", "非资产"),
                "WM087：非资产");
        }

        /// <summary>无条件传闻（WM012/017）只声明关键词，不额外写触发条目。</summary>
        public void TestWM012_017_传闻只声明关键词()
        {
            foreach (var uid in new[] { "WM012_haoyuegezhe", "WM017_peng" })
            {
                var tmpl = Load(uid);
                var e = WithTiming(tmpl, EffectTiming.Continuous);
                Assert.IsNotNull(Grant(e, "Keyword", FamousKeywordRule.Keyword), $"{uid}：授予传闻");
                Assert.IsNull(e.PrereqSpec, $"{uid}：无条件传闻不挂前提");
            }
        }
    }
}
