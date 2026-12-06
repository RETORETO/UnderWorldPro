using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 O】2026-11-17 —— 公开前缀 / 光环前提与范围 / 秘社结附 / 计数型放标志 / 进场组合：
    ///
    ///  · WM013-1「公开」＝无条件 `KeywordEffects.Public()`；③「行动，横置」＝角色激活、
    ///    `Cost=0`、「相邻地区」＝`NeedsAreaTarget + AreaTargetAdjacentOnly`、两条 `Move` 落点相同；
    ///    ② 副名减费 ⛔（`CostModFilter` 无副名筛选 ＋ 打出/现身共用额度无通道）。
    ///  · WM030-2「【隐秘】【隐秘】」＝`PrereqSpec{CouncilMark,隐秘,**2**}`；
    ///    「所有本方邪教徒」＝光环，来源也按当前类别和各能力条件筛选。
    ///  · WM044-1「结附于本方秘社」＝`TargetRules{Council,Friendly}`；
    ///    ④「若本方秘社为**哨兵**」＝谓词 `秘社是`（**卡名**，不是组织——哨兵与公安委员会组织同为「国家机构」）。
    ///  · WM060-2「X＝本地区其他本方罪犯数」＝`ValueExpr` 八段计数 ＋ `"$X"`；
    ///    ③「每当一个其他本方罪犯进场」＝抓/弃/遏制三个动作（节点 `WM060_4`，编号跳过 3 是断句假条目残留，非重复效果）。
    ///  · WM074-2「所有**本地区**的角色获得迟缓」＝`AuraRelation="双方" + AuraLocalZoneOnly`；
    ///    行动1 横置＝`Predict` 后 `PlaceCounter{"暴露","1","己方秘社"}`。
    /// </summary>
    public class WMCardBatchOTests : TestRunner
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

        private static bool HasRestriction(TargetSpec spec, TargetRestriction r)
        {
            if (spec?.Restrictions == null) return false;
            foreach (var x in spec.Restrictions) if (x == r) return true;
            return false;
        }

        private static bool HasGrant(EffectData e, string kind, string value)
        {
            if (e?.ContinuousGrants == null) return false;
            foreach (var g in e.ContinuousGrants)
                if (g != null && g.Kind == kind && g.Value == value) return true;
            return false;
        }

        /// <summary>WM013：公开前缀 ＋ 横置带本地区另一个本方角色去相邻地区。</summary>
        [Scenario("SCN-WM013-WIRING-2C1E008DF2")]
        [Scenario("SCN-WM013-WIRING-85EF74390C")]
        public void TestWM013_公开与相邻双移动()
        {
            var tmpl = Load("WM013_zhihuichejiubao");

            var pub = Find(tmpl, "WM013_1_Public");
            Assert.IsNotNull(pub, "「公开」必须存在");
            Assert.IsNull(pub.PrereqSpec, "无【暴露】/【隐秘】前缀 ⇒ 无条件");
            Assert.IsTrue(HasGrant(pub, "Keyword", "公开"), "授予「公开」");

            var mv = Find(tmpl, "WM013_3_MoveSelfAndAllyToAdjacent");
            Assert.IsNotNull(mv, "「行动，横置」必须存在");
            Assert.AreEqual(EffectTiming.CharacterActivated, mv.Timing, "角色激活能力");
            Assert.AreEqual("行动", mv.ActivateWindow, "「行动」窗口");
            Assert.AreEqual("横置本角色", mv.ActivateCondition, "代价是横置自身");
            Assert.AreEqual(0, mv.Cost, "卡文无数字费用 ⇒ 0");
            Assert.IsTrue(mv.NeedsAreaTarget, "「移动到一个相邻地区」⇒ 另选地区");
            Assert.IsTrue(mv.AreaTargetAdjacentOnly, "「**相邻**」⇒ 只能槽位 ±1、不含本地区");
            Assert.AreEqual(TargetKind.Character, mv.Target?.Kind, "目标角色");
            Assert.IsTrue(HasRestriction(mv.Target, TargetRestriction.Friendly), "「本方」");
            Assert.IsTrue(HasRestriction(mv.Target, TargetRestriction.LocalZone), "「本地区」");
            Assert.IsFalse(mv.Target.CanTargetSelf, "「另一个」⇒ 不能选本卡自己");
            Assert.AreEqual(2, mv.Actions.Count, "本卡 + 另一个角色 ⇒ 两条移动");
            Assert.AreEqual(ActionVerb.Move, mv.Actions[0].Verb, "先移本卡");
            Assert.AreEqual("自身", mv.Actions[0].Args[0], "「将指挥车…移动」");
            Assert.AreEqual(ActionVerb.Move, mv.Actions[1].Verb, "再移目标角色");
            Assert.AreEqual("目标", mv.Actions[1].Args[0], "「和本地区的另一个本方角色」");
        }

        /// <summary>
        /// WM013-2（D02·2026-11-28）：每回合第一张「副名＝“猛禽”战术小组」的牌费用 -2，
        /// 打出与付费现身**共用同一份额度**。
        ///
        /// 判别力：
        ///  · `CostScope` 去掉「现身」⇒ ②（现身通道）红；
        ///  · `CostScope` 拆成两条各写一个通道 ⇒ ③ 红（两条各自还剩额度，一回合减两次）；
        ///  · `Filter` 换成卡名/子类别 ⇒ ① 的副名命中红（副名筛选是本轮新增的 `副名:` 前缀）。
        /// </summary>
        [Scenario("SCN-WM013-FIRST-RAPTOR-DISCOUNT")]
        public void TestWM013_副名首张减费双通道共用额度()
        {
            // ① 声明口径
            var tmpl = Load("WM013_zhihuichejiubao");
            var e = Find(tmpl, "WM013_2_FirstRaptorCostMinusTwoPerTurn");
            Assert.IsNotNull(e, "「每回合第一张副名“猛禽”战术小组的牌 -2」必须已落地");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续效果");
            Assert.IsNotNull(e.ContinuousCostMod, "走玩家级费用修正通道");
            Assert.AreEqual(2, e.ContinuousCostMod.Amount, "减 2（正值＝减费）");
            Assert.AreEqual("副名:“猛禽”战术小组", e.ContinuousCostMod.Filter, "按**副名**筛选（整串相等）");
            Assert.IsTrue(e.ContinuousCostMod.PerTurn, "每回合可再生的一次性");
            Assert.IsTrue(e.ContinuousCostMod.CostScope.Contains("打出")
                          && e.ContinuousCostMod.CostScope.Contains("现身"),
                "① 一条声明同时覆盖打出与付费现身（共用一份额度）");

            // ②③④ 行为：真实对局
            var g = JzWmFixture.Game();
            JzWmFixture.Field(g, Load("WM013_zhihuichejiubao"), 1, 0);

            PlayerCardData Raptor(string uid) => new()
            {
                UID = uid, CardName = "探针_" + uid, Cost = 5,
                CategoryFlag = CardCategory.Character, Defense = 2,
                SubCardName = "“猛禽”战术小组", _effectsInjected = true,
            };
            var raptor = g.CardManager.CreateCardInstance(Raptor("t_raptor"), 1);
            var plain = g.CardManager.CreateCardInstance(
                new PlayerCardData
                {
                    UID = "t_plain", CardName = "探针_plain", Cost = 5,
                    CategoryFlag = CardCategory.Character, Defense = 2, _effectsInjected = true,
                }, 1);

            Assert.AreEqual(2, EffectEngine.Instance.GetCostModification(1, raptor, raptor.PlayerTemplate?.CardName, ""),
                "① 副名命中 ⇒ 打出费 -2");
            Assert.AreEqual(0, EffectEngine.Instance.GetCostModification(1, plain, plain.PlayerTemplate?.CardName, ""),
                "① 副名不同的牌不减");

            // ② 现身通道同样命中（同一条登记，不是另一条）
            Assert.AreEqual(2, EffectEngine.Instance.GetCostModification(1, raptor, raptor.PlayerTemplate?.CardName,
                    "", "现身"), "② 付费现身通道同样 -2");

            // ③ 共用额度：用打出消费掉之后，**现身通道也一起没了**
            EffectEngine.Instance.ConsumeCostModification(1, raptor, "", "打出");
            Assert.AreEqual(0, EffectEngine.Instance.GetCostModification(1, raptor, raptor.PlayerTemplate?.CardName, ""),
                "③ 本回合打出用掉 ⇒ 打出通道不再减");
            Assert.AreEqual(0, EffectEngine.Instance.GetCostModification(1, raptor, raptor.PlayerTemplate?.CardName,
                    "", "现身"), "③ 现身通道共用同一份额度 ⇒ 同样不再减（拆两条会在这里露馅）");

            // ④ 下回合自动恢复（两条通道一起恢复）
            g.TurnManager.NextTurn();
            Assert.AreEqual(2, EffectEngine.Instance.GetCostModification(1, raptor, raptor.PlayerTemplate?.CardName, ""),
                "④ 新回合恢复：打出通道");
            Assert.AreEqual(2, EffectEngine.Instance.GetCostModification(1, raptor, raptor.PlayerTemplate?.CardName,
                    "", "现身"), "④ 新回合恢复：现身通道");
        }

        /// <summary>WM030：双【隐秘】⇒ 本方邪教徒（含自己）获得［黑眼］。</summary>
        [Scenario("SCN-WM030-WIRING-59D05A544A")]
        public void TestWM030_双隐秘邪教徒黑眼()
        {
            var tmpl = Load("WM030_kuangrexinzhong");
            var aura = Find(tmpl, "WM030_2_BlackEyeIfTwoSecret");
            Assert.IsNotNull(aura, "【隐秘】【隐秘】光环必须存在");
            Assert.IsTrue(aura.IsAura, "「所有本方邪教徒角色」＝光环");
            Assert.AreEqual("本方", aura.AuraRelation, "本方");
            Assert.AreEqual("邪教徒", aura.AuraFilterSubCategory, "只给邪教徒");
            Assert.IsTrue(aura.AuraFiltersApplyToSource, "符合邪教徒条件的来源也计入候选");
            Assert.IsNotNull(aura.PrereqSpec, "前提是条件授予");
            Assert.AreEqual(PrereqKind.CouncilMark, aura.PrereqSpec.Kind, "秘社标志前提");
            Assert.AreEqual(CouncilMarks.Secret, aura.PrereqSpec.Param, "【隐秘】");
            Assert.AreEqual(2, aura.PrereqSpec.Amount, "「【隐秘】【隐秘】」＝两个，不是缺省 1");
            Assert.IsTrue(HasGrant(aura, "Icon", "黑眼"), "授予［黑眼］");
        }

        /// <summary>WM044：结附本方秘社 ＋ 哨兵则锁定目标暗藏者。</summary>
        [Scenario("SCN-WM044-WIRING-260C2DEE1D")]
        public void TestWM044_结附秘社与哨兵锁定()
        {
            var tmpl = Load("WM044_qingbaofenxizhongxin");

            Assert.IsNotNull(tmpl.TargetRules, "「结附于本方秘社」必须由打出目标规则承担");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "只允许一个结附目标");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "结附目标是秘社");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "「本方」秘社");

            var lockCovert = Find(tmpl, "WM044_4_LockCovertIfSentinel");
            Assert.IsNotNull(lockCovert, "进场触发必须存在");
            Assert.AreEqual(EffectTiming.EnterTrigger, lockCovert.Timing, "「进场触发」");
            Assert.AreEqual("秘社是", lockCovert.Condition?.Predicate, "按秘社**卡名**判定（组织会把公安委员会也算成哨兵）");
            Assert.AreEqual("哨兵", lockCovert.Condition?.Param, "卡名＝哨兵");
            Assert.AreEqual(TargetKind.Covert, lockCovert.Target?.Kind, "「目标暗藏者」");
            Assert.AreEqual(ActionVerb.PlaceCounter, lockCovert.Actions[0].Verb, "「放置一个锁定标志」");
            Assert.AreEqual("锁定标志", lockCovert.Actions[0].Args[0], "标志名");
            Assert.AreEqual("目标", lockCovert.Actions[0].Args[2], "放在目标暗藏者上");
        }

        /// <summary>WM060：【暴露】公开／现身计数放标志／进场抓弃遏制。</summary>
        [Scenario("SCN-WM060-WIRING-69ABDFA68F")]
        [Scenario("SCN-WM060-WIRING-4763EF1446")]
        [Scenario("SCN-WM060-WIRING-B140C0392F")]
        public void TestWM060_暴露公开与计数放标志()
        {
            var tmpl = Load("WM060_duoqingdaliya");

            var pub = Find(tmpl, "WM060_1_ExposedPublic");
            Assert.IsNotNull(pub, "【暴露】公开必须存在");
            Assert.IsNotNull(pub.PrereqSpec, "【暴露】＝条件授予");
            Assert.AreEqual(CouncilMarks.Exposed, pub.PrereqSpec.Param, "标志是【暴露】");
            Assert.IsTrue(HasGrant(pub, "Keyword", "公开"), "授予「公开」");

            var uncover = Find(tmpl, "WM060_2_UncoverPlaceTokensByOtherCriminals");
            Assert.IsNotNull(uncover, "现身触发必须存在");
            Assert.AreEqual(EffectTiming.UncoverTrigger, uncover.Timing, "「现身触发」");
            Assert.IsTrue(uncover.ValueExpr.Contains("排除自身"), "「**其他**本方罪犯」⇒ 计数排除自身");
            Assert.IsTrue(uncover.ValueExpr.Contains("罪犯"), "子类别＝罪犯");
            Assert.IsTrue(uncover.ValueExpr.Contains("本地区"), "范围＝本地区");
            Assert.AreEqual(ActionVerb.PlaceToken, uncover.Actions[0].Verb, "放置势力标志");
            Assert.AreEqual("势力标志", uncover.Actions[0].Args[0], "标志类型");
            Assert.AreEqual("$X", uncover.Actions[0].Args[1], "数量＝动态 X");

            var enter = Find(tmpl, "WM060_4_EnterDrawDiscardCurb");
            Assert.IsNotNull(enter, "进场时效果必须存在");
            Assert.AreEqual(EffectTiming.EnterTriggerOther, enter.Timing, "每当其他本方罪犯进场");
            Assert.AreEqual(3, enter.Actions.Count, "抓 / 弃 / 遏制 三个动作");
            Assert.AreEqual(ActionVerb.Draw, enter.Actions[0].Verb, "① 抓一张");
            Assert.AreEqual(ActionVerb.Discard, enter.Actions[1].Verb, "② 弃一张");
            Assert.AreEqual("自己", enter.Actions[1].Args[1], "弃的是**自己**的牌");
            Assert.IsTrue(enter.Actions[1].ThenDependent, "「然后」⇒ 从属");
            Assert.AreEqual(ActionVerb.Curb, enter.Actions[2].Verb, "③ 遏制2");
            Assert.AreEqual("2", enter.Actions[2].Args[0], "2 个标志");
            Assert.AreEqual("对手", enter.Actions[2].Args[1], "被遏制者＝对手");
        }

        /// <summary>WM074：结附地区 ＋ 本地区双方迟缓 ＋ 行动1预测并放【暴露】。</summary>
        [Scenario("SCN-WM074-WIRING-43FAE111E9")]
        [Scenario("SCN-WM074-WIRING-3D1444E898")]
        public void TestWM074_地区迟缓与预测放暴露()
        {
            var tmpl = Load("WM074_xiaojingfenchadehuayuan");

            Assert.IsNotNull(tmpl.TargetRules, "「结附于目标地区」必须有打出目标规则");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "一个结附目标");
            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules[0].Kind, "结附目标是地区");

            var aura = Find(tmpl, "WM074_2_AuraLocalSlow");
            Assert.IsNotNull(aura, "本地区迟缓光环必须存在");
            Assert.IsTrue(aura.IsAura, "「所有本地区的角色」＝光环");
            Assert.AreEqual("双方", aura.AuraRelation, "卡文没限定本方 ⇒ 双方");
            Assert.IsTrue(aura.AuraLocalZoneOnly, "「**本地区**」");
            Assert.IsFalse(aura.AuraIncludesSelf, "地区附属不是角色，不含自身");
            Assert.IsTrue(HasGrant(aura, "Keyword", SlowKeywordRule.Keyword), "授予「迟缓」");

            var act = Find(tmpl, "WM074_3_PredictThenExposed");
            Assert.IsNotNull(act, "行动1 横置必须存在");
            Assert.AreEqual(EffectTiming.AttachmentActivated, act.Timing, "附属激活能力");
            Assert.AreEqual("行动", act.ActivateWindow, "「行动」窗口");
            Assert.AreEqual("横置本角色", act.ActivateCondition, "代价＝横置自身");
            Assert.AreEqual(1, act.Cost, "「行动1」＝1 点费用");
            Assert.AreEqual(ActionVerb.Predict, act.Actions[0].Verb, "① 预测1");
            Assert.AreEqual("1", act.Actions[0].Args[0], "预测 1 张");
            Assert.AreEqual(ActionVerb.PlaceCounter, act.Actions[1].Verb, "② 放【暴露】");
            Assert.AreEqual("暴露", act.Actions[1].Args[0], "标志名");
            Assert.AreEqual("己方秘社", act.Actions[1].Args[2], "落点＝本方秘社（走 CouncilMarks，含互斥抵消）");
        }
    }
}
