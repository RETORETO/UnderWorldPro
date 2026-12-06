using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【LC 卡效果·批 A】2026-11-07。洛城惊变首轮批量：**九张零新原语卡** ＋ **三个纯加小原语**。
    ///
    /// 配套原语（都是「加」不是「改」，缺省＝旧行为逐字不变）：
    ///  · `DealDamage` 的 `Args` 末尾加 `"创伤"` 标记（`HasArg` 判定 ⇒ `isTrauma:true`）；
    ///  · `ActionVerb.RemoveTrauma` 新动词（移除「创伤标志」；2026-11-16 起 `CardInstance.Trauma`
    ///    只是该标志个数的**派生视图**，落地仍在 `Counters`，故移除走 `RemoveCounter` 同一通道）；
    ///  · `Seal` 的 `Args[0]` 新增 `"墓地"` 来源（复用 `FilterSealHandCandidates` 筛选）。
    ///
    /// 覆盖口径（每条效果至少一条**负例**，否则"恒真"实现也能全绿）：
    ///  · LC003 副名筛选只认「猛禽」；「另一个」⇒ 自身不可选；
    ///  · LC012 只给**本方**角色加防；敌方/自身不可选；
    ///  · LC017 墓地只封印**法术/阴**；不合格牌留在墓地；
    ///  · LC019/LC020 只清**目标**的创伤，同地区其他角色不动；
    ///  · `RemoveTrauma` 数量位只移除指定点数；
    ///  · LC027 创伤**不是伤害**（`Damage==0`）；不加标记的 `DealDamage` 才是伤害；
    ///  · LC028 不能被响应（`PlayTiming.NonResponsive`）。
    /// </summary>
    public class LCCardBatchATests : TestRunner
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

        private static CardInstance InGraveyard(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToGraveyard(c, pid);
            return c;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        // ==================== ① 结构 ====================

        /// <summary>LC003：撤回 + 行动横置 + 副名「猛禽」筛选 + 机动直到回合结束。</summary>
        public void TestLC003_结构_撤回与副名筛选()
        {
            var tmpl = Load("LC003_xidakelunzeduya");
            Assert.IsNotNull(Find(tmpl, "LC003_0_Withdraw"), "卡文『撤回』⇒ 关键词条目");

            var e = Find(tmpl, "LC003_1_GrantManeuverToRaptorAlly");
            Assert.IsNotNull(e, "应有『行动，横置：给副名猛禽的角色机动』");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "场上角色的激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "卡文『**行动**，横置』");
            Assert.IsTrue((e.ActivateCondition ?? "").Contains("横置"), "代价＝横置本角色");
            Assert.AreEqual(0, e.Cost, "卡文没有数字 ⇒ 费用 0（横置已作代价）");

            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标大类＝角色");
            Assert.IsTrue(e.Target.Restrictions != null
                          && e.Target.Restrictions.Contains(TargetRestriction.SubCardName),
                "『副名为…』⇒ SubCardName 筛选");
            Assert.AreEqual("“猛禽”战术小组", e.Target.Param, "副名取值必须与印刷完整副名一致");
            Assert.IsFalse(e.Target.CanTargetSelf, "卡文『**另一个**』⇒ 自身不可选");

            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.Gain, e.Actions[0].Verb, "『获得机动』");
            Assert.AreEqual("机动", e.Actions[0].Args[0], "授予物＝机动");
            Assert.AreEqual("目标", e.Actions[0].Args[2], "对象＝本次目标");
            Assert.AreEqual("直到回合结束", e.Duration, "卡文『直到回合结束』（时效登记，到期还原）");
        }

        /// <summary>LC012：快速行动横置 + 本地区另一个本方角色 +1 防。</summary>
        public void TestLC012_结构_快速行动横置加防()
        {
            var e = Find(Load("LC012_awalongyinshi"), "LC012_1_GrantDefenseToLocalAllyUntilEndOfTurn");
            Assert.IsNotNull(e, "应有『快速行动，横置：本方目标 +1 防』");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "场上角色的激活能力");
            Assert.AreEqual("快速", e.ActivateWindow, "卡文『**快速**行动』");
            Assert.IsTrue((e.ActivateCondition ?? "").Contains("横置"), "代价＝横置本角色");
            Assert.IsTrue(e.Target.IsLocalZone, "『**本地区**的』");
            Assert.IsTrue(e.Target.Restrictions != null
                          && e.Target.Restrictions.Contains(TargetRestriction.Friendly), "『**本方**角色』");
            Assert.IsFalse(e.Target.CanTargetSelf, "『**另一个**』⇒ 自身不可选");
            Assert.AreEqual(ActionVerb.Gain, e.Actions[0].Verb, "『获得 +1 防御力』");
            Assert.AreEqual("防御", e.Actions[0].Args[0], "账本键是『防御』（不是『防御力』）");
            Assert.AreEqual("1", e.Actions[0].Args[1]);
            Assert.AreEqual("直到回合结束", e.Duration, "『直到回合结束』");
        }

        /// <summary>LC017：屏障 + 准备步骤从墓地封印法术/阴牌 + 然后预测1。</summary>
        public void TestLC017_结构_屏障与墓地封印预测()
        {
            var tmpl = Load("LC017_jianglian");
            Assert.IsNotNull(Find(tmpl, "LC017_0_Barrier"), "卡文『屏障』⇒ 关键词条目");

            var e = Find(tmpl, "LC017_1_SealGraveyardThenPredict");
            Assert.IsNotNull(e, "应有『准备步骤：封印墓地法术/阴牌，然后预测1』");
            Assert.AreEqual(EffectTiming.OnTurnStarted, e.Timing, "『**准备步骤**触发』");
            Assert.IsFalse(e.Forced, "卡文没写『强制』⇒ 可选");

            Assert.AreEqual(2, e.Actions.Count, "两条动作：封印 → 预测");
            Assert.AreEqual(ActionVerb.Seal, e.Actions[0].Verb, "先封印");
            Assert.AreEqual("墓地", e.Actions[0].Args[0], "来源＝**墓地**（本批新增的来源分支）");
            Assert.AreEqual("自身", e.Actions[0].Args[1], "宿主＝江莲自己");
            Assert.AreEqual("子类别:法术,阴", e.Actions[0].Args[3], "筛选：法术 或 阴（`,`＝OR）");

            Assert.AreEqual(ActionVerb.Predict, e.Actions[1].Verb, "然后预测");
            Assert.AreEqual("1", e.Actions[1].Args[0], "『预测**1**』");
            Assert.IsTrue(e.Actions[1].ThenDependent, "『**然后**预测1』⇒ 封印未落地则跳过预测");
        }

        /// <summary>LC019：公开 + 行动2 + 移除目标全部创伤。</summary>
        public void TestLC019_结构_公开行动2移除创伤()
        {
            var tmpl = Load("LC019_waikeyisheng");
            Assert.IsNotNull(Find(tmpl, "LC019_0_Public"), "卡文『公开』⇒ 关键词条目");

            var e = Find(tmpl, "LC019_1_RemoveAllTraumaFromLocalTarget");
            Assert.IsNotNull(e, "应有『行动2：移除目标所有创伤』");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "场上角色的激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "卡文『**行动**2』");
            Assert.AreEqual(2, e.Cost, "卡文『行动**2**』");
            Assert.IsTrue(e.Target.IsLocalZone, "『**本地区**的目标角色』");
            Assert.IsTrue(e.Target.CanTargetSelf, "卡文没写『其他』⇒ 判据㉕：允许取自身");
            Assert.AreEqual(ActionVerb.RemoveTrauma, e.Actions[0].Verb, "移除创伤（本批新增动词）");
            Assert.AreEqual("目标", e.Actions[0].Args[0], "对象＝本次目标");
            Assert.AreEqual("全部", e.Actions[0].Args.Count > 1 ? e.Actions[0].Args[1] : "全部",
                "『**所有**创伤标志』⇒ 数量位缺省＝全部");
        }

        /// <summary>LC020：进场触发 + 移除本地区目标全部创伤。</summary>
        public void TestLC020_结构_进场触发移除创伤()
        {
            var e = Find(Load("LC020_xinlizixunshi"), "LC020_1_RemoveAllTraumaFromLocalTarget");
            Assert.IsNotNull(e, "应有『进场触发：移除目标所有创伤』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "卡文『**进场触发**』");
            Assert.IsFalse(e.Forced, "卡文没写『强制』⇒ 可选");
            Assert.IsTrue(e.Target.IsLocalZone, "『**本地区**的目标角色』");
            Assert.IsTrue(e.Target.CanTargetSelf, "卡文没写『其他』⇒ 允许取自身");
            Assert.AreEqual(ActionVerb.RemoveTrauma, e.Actions[0].Verb, "移除创伤");
        }

        /// <summary>LC023：现身触发 + 先横置自身再横置本地区目标。</summary>
        public void TestLC023_结构_现身横置自身与目标()
        {
            var e = Find(Load("LC023_angelujingji"), "LC023_1_TapSelfAndLocalTargetOnReveal");
            Assert.IsNotNull(e, "应有『现身触发：横置自身和目标』");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing,
                "卡文『**现身**触发』＝ UncoverTrigger（与 EnterTrigger 互不重叠）");
            Assert.IsFalse(e.Forced, "卡文只写『现身触发：』、无『强制』⇒ 可放弃（十问 §三-3）");
            Assert.IsTrue(e.Target.IsLocalZone, "『**本地区**的目标角色』");
            Assert.IsTrue(e.Target.CanTargetSelf,
                "判据㉕：卡文没写「另一个」⇒ 默认允许取自身（结构审计裁定，2026-11-07）");
            Assert.AreEqual(2, e.Actions.Count, "两条动作：横置自身 → 横置目标");
            Assert.AreEqual(ActionVerb.Tap, e.Actions[0].Verb);
            Assert.AreEqual("自身", e.Actions[0].Args[0], "先横置安格鲁自己");
            Assert.AreEqual(ActionVerb.Tap, e.Actions[1].Verb);
            Assert.AreEqual("目标", e.Actions[1].Args[0], "再横置目标");
        }

        /// <summary>LC024：进场触发 + 预测2 + 然后抓一张。</summary>
        public void TestLC024_结构_进场预测抓牌()
        {
            var e = Find(Load("LC024_linzhongnvwu"), "LC024_1_Predict2ThenDraw");
            Assert.IsNotNull(e, "应有『进场触发：预测2，然后抓一张』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "卡文『**进场触发**』");
            Assert.IsFalse(e.Forced, "卡文只写『进场触发：』、无『强制』⇒ 可放弃（十问 §三-3）");
            Assert.AreEqual(2, e.Actions.Count, "两条动作：预测 → 抓牌");
            Assert.AreEqual(ActionVerb.Predict, e.Actions[0].Verb);
            Assert.AreEqual("2", e.Actions[0].Args[0], "『预测**2**』");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[1].Verb, "『然后抓一张牌』");
            Assert.AreEqual("1", e.Actions[1].Args[0]);
            Assert.IsTrue(e.Actions[1].ThenDependent, "『**然后**』⇒ 预测未完成则不抓");
        }

        /// <summary>LC027：非资产 + 行动 + 造成 1 点创伤（`DealDamage` 的创伤标记）。</summary>
        [Scenario("SCN-LC027-ADMISSION-64D83E3898") ]
        public void TestLC027_结构_非资产创伤标记()
        {
            var tmpl = Load("LC027_juji");
            Assert.IsNotNull(Find(tmpl, "LC027_0_NonAsset"), "卡文前缀『非资产』");
            Assert.AreEqual(1, tmpl.TargetRules?.Count ?? 0, "打出目标一条规则");
            Assert.AreEqual(TargetKind.Character, tmpl.TargetRules[0].Kind, "『对**目标角色**』");

            var e = Find(tmpl, "LC027_1_DealTraumaToTarget");
            Assert.IsNotNull(e, "应有『造成1点创伤』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出结算");
            Assert.AreEqual(PlayTiming.MainPhase, e.PlayTiming, "卡文『行动』（主阶段可打出）");
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[0].Verb, "复用 DealDamage");
            Assert.AreEqual("1", e.Actions[0].Args[0], "『1点』");
            Assert.AreEqual("创伤", e.Actions[0].Args[1], "『**创伤**』标记（缺省会变成普通伤害）");
        }

        /// <summary>LC028：非资产 + 不能被响应 + 消灭目标暗藏者。</summary>
        [Scenario("SCN-LC028-ADMISSION-36AAD5CA5C") ]
        public void TestLC028_结构_不能被响应消灭暗藏者()
        {
            var tmpl = Load("LC028_xingxun");
            Assert.IsNotNull(Find(tmpl, "LC028_0_NonAsset"), "卡文前缀『非资产』");
            Assert.AreEqual(TargetKind.Covert, tmpl.TargetRules?[0].Kind, "『目标**暗藏者**』");

            var e = Find(tmpl, "LC028_1_DestroyTargetCovert");
            Assert.IsNotNull(e, "应有『消灭目标暗藏者』");
            Assert.AreEqual(PlayTiming.NonResponsive, e.PlayTiming, "卡文『刑讯**不能被响应**』");
            Assert.AreEqual(TargetKind.Covert, e.Target.Kind, "目标大类＝暗藏者");
            Assert.AreEqual(ActionVerb.Destroy, e.Actions[0].Verb, "『消灭』");
            Assert.AreEqual("目标", e.Actions[0].Args[0]);
        }

        // ==================== ② LC003 行为 ====================

        /// <summary>只有副名「猛禽」的角色是合法目标；普通角色与自身都不是（负例）。</summary>
        [Scenario("SCN-LC003-ADMISSION-354E48B9AE") ]
        public void TestLC003_只认副名猛禽且排除自身()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var raptorTpl = Load("LC002_chenganguohuangque");
            var raptor = OnField(game, raptorTpl, 2, area);
            var plain = OnField(game, Probe("T_lc_003_plain"), 1, area);
            var partialTpl = Probe("T_lc_003_partial");
            partialTpl.SubCardName = "猛禽";
            var partial = OnField(game, partialTpl, 1, area);

            // 自身：造一张**同样带「猛禽」副名**的卡当来源，才能真验到 CanTargetSelf 生效
            // LC003 本体也有此完整副名；使用探针副本避免共享模板状态。
            var selfTpl = Probe("T_lc_003_self");
            selfTpl.SubCardName = "“猛禽”战术小组";
            var self = OnField(game, selfTpl, 1, area);

            var spec = Find(Load("LC003_xidakelunzeduya"), "LC003_1_GrantManeuverToRaptorAlly").Target;
            var picked = TargetZonePool.CollectUnified(spec, 1, game.CardManager, game.ZoneManager,
                game.PlayerManager, area, self);

            Assert.IsTrue(picked.Contains(raptor),
                "副名『猛禽』的角色是合法目标（**敌方也算**：卡文没写『本方』）");
            Assert.IsFalse(picked.Contains(plain),
                "**没有**该副名的角色不在候选里（负例：漏了副名筛选这条就红）");
            Assert.IsFalse(picked.Contains(partial), "副卡名只含猛禽但不等于完整副名时不可选");
            Assert.IsFalse(picked.Contains(self),
                "自身不在候选里（『**另一个**』；自身也带猛禽副名 ⇒ 这条只在 CanTargetSelf 生效时才绿）");
        }

        // ==================== ③ LC012 行为 ====================

        /// <summary>只给本地区**本方**角色加防；敌方与自身都不是合法目标（负例）。</summary>
        [Scenario("SCN-LC012-ADMISSION-E86C5AD25F") ]
        public void TestLC012_只加本方且排除敌方与自身()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var ally = OnField(game, Probe("T_lc_012_ally"), 1, area);
            var enemy = OnField(game, Probe("T_lc_012_enemy"), 2, area);
            var self = OnField(game, Load("LC012_awalongyinshi"), 1, area);

            // 自身排除必须走**候选收集**（`Matches` 只看单卡属性，不看"是不是来源本身"）。
            var spec = Find(Load("LC012_awalongyinshi"), "LC012_1_GrantDefenseToLocalAllyUntilEndOfTurn").Target;
            var picked = TargetZonePool.CollectUnified(spec, 1, game.CardManager, game.ZoneManager,
                game.PlayerManager, area, self);

            Assert.IsTrue(picked.Contains(ally), "本地区本方角色在候选里");
            Assert.IsFalse(picked.Contains(enemy),
                "**敌方**角色不在候选里（负例：漏了 Friendly 这条就红）");
            Assert.IsFalse(picked.Contains(self), "自身不在候选里（『另一个』）");
        }

        // ==================== ④ LC017 行为 ====================

        /// <summary>墓地里的**法术/阴**牌被封印到江莲上；不合格的牌留在墓地（负例）。</summary>
        [Scenario("SCN-LC017-ADMISSION-BF23277136") ]
        public void TestLC017_墓地法术牌封印到江莲()
        {
            var game = NewGame();
            TestGateway.Clear(game);                      // 无网关 ⇒ 确定性兜底取第一张合格牌
            var area = FirstArea(game);
            var jianglian = OnField(game, Load("LC017_jianglian"), 1, area);

            var spell = InGraveyard(game, Probe("T_lc_017_spell", CardCategory.Sorcery, subs: "法术"), 1);
            var human = InGraveyard(game, Probe("T_lc_017_human", subs: "人类"), 1);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "前置：法术牌在墓地");

            game.EffectEngine.ResolveEffect(
                Find(Load("LC017_jianglian"), "LC017_1_SealGraveyardThenPredict"), jianglian, null, area);

            Assert.AreEqual(CardZone.SealedZone, spell.CurrentZone, "墓地里的法术牌被封印");
            Assert.IsTrue(ReferenceEquals(jianglian, spell.SealedBy), "封印在**江莲**上");
            Assert.AreEqual(CardZone.Graveyard, human.CurrentZone,
                "**非**法术/阴的牌不动（负例：漏了 Args[3] 筛选就会把普通角色也封进来）");
        }

        /// <summary>墓地没有合格牌 ⇒ 不做无意义封印（`MarkActionIneffective`），且不误封别的牌。</summary>
        [Scenario("SCN-LC017-ADMISSION-9395CD6F4C") ]
        public void TestLC017_墓地无合格牌则不封印()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var jianglian = OnField(game, Load("LC017_jianglian"), 1, area);
            var human = InGraveyard(game, Probe("T_lc_017_only_human", subs: "人类"), 1);

            game.EffectEngine.ResolveEffect(
                Find(Load("LC017_jianglian"), "LC017_1_SealGraveyardThenPredict"), jianglian, null, area);

            Assert.AreEqual(CardZone.Graveyard, human.CurrentZone, "无合格候选 ⇒ 谁都不封");
            Assert.IsTrue(jianglian.SealedCards == null || jianglian.SealedCards.Count == 0,
                "江莲的封印区仍为空");
        }

        // ==================== ⑤ LC019 / LC020 行为 ====================

        /// <summary>行动2清空**目标**的创伤；同地区其他角色不受影响（负例）。</summary>
        [Scenario("SCN-LC019-ADMISSION-E227230184") ]
        public void TestLC019_只清目标创伤()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var doctor = OnField(game, Load("LC019_waikeyisheng"), 1, area);

            var patient = OnField(game, Probe("T_lc_019_patient", defense: 10), 2, area);
            game.CardManager.DealDamageToInstance(patient, 3, isTrauma: true);
            var bystander = OnField(game, Probe("T_lc_019_other", defense: 10), 2, area);
            game.CardManager.DealDamageToInstance(bystander, 2, isTrauma: true);
            Assert.AreEqual(3, patient.Trauma, "前置：目标有 3 点创伤");
            Assert.AreEqual(0, patient.Damage, "前置：创伤不是伤害");

            game.EffectEngine.ResolveEffect(
                Find(Load("LC019_waikeyisheng"), "LC019_1_RemoveAllTraumaFromLocalTarget"),
                doctor, patient, area);

            Assert.AreEqual(0, patient.Trauma, "『移除该角色上的**所有**创伤标志』");
            Assert.AreEqual(2, bystander.Trauma,
                "同地区**其他**角色不受影响（负例：写成群体移除这条就红）");
        }

        /// <summary>进场触发同样只清目标创伤（与 LC019 共用动词，负例同上）。</summary>
        [Scenario("SCN-LC020-ADMISSION-BA71EE003E") ]
        public void TestLC020_进场只清目标创伤()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var counselor = OnField(game, Load("LC020_xinlizixunshi"), 1, area);

            var patient = OnField(game, Probe("T_lc_020_patient", defense: 10), 1, area);
            game.CardManager.DealDamageToInstance(patient, 2, isTrauma: true);
            var other = OnField(game, Probe("T_lc_020_other", defense: 10), 1, area);
            game.CardManager.DealDamageToInstance(other, 1, isTrauma: true);

            game.EffectEngine.ResolveEffect(
                Find(Load("LC020_xinlizixunshi"), "LC020_1_RemoveAllTraumaFromLocalTarget"),
                counselor, patient, area);

            Assert.AreEqual(0, patient.Trauma, "目标创伤清空");
            Assert.AreEqual(1, other.Trauma, "其他角色不动（负例）");
        }

        /// <summary>`RemoveTrauma` 的 `Args[1]` 数量位：只移除指定点数，剩余保留（原语负例）。</summary>
        public void TestRemoveTrauma_数量位只移除指定点数()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var source = OnField(game, Probe("T_lc_rt_src"), 1, area);
            var victim = OnField(game, Probe("T_lc_rt_victim", defense: 10), 1, area);
            game.CardManager.DealDamageToInstance(victim, 3, isTrauma: true);

            var e = new EffectData
            {
                EffectId = "T_LC_RT_ONE",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveTrauma,
                        Args = new Array<string> { "目标", "1" },
                    },
                },
            };
            game.EffectEngine.ResolveEffect(e, source, victim, area);
            Assert.AreEqual(2, victim.Trauma, "『移除 1 点』⇒ 3 → 2（**不是**全清）");

            var e2 = new EffectData
            {
                EffectId = "T_LC_RT_ALL",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveTrauma,
                        Args = new Array<string> { "目标" },
                    },
                },
            };
            game.EffectEngine.ResolveEffect(e2, source, victim, area);
            Assert.AreEqual(0, victim.Trauma, "数量位缺省 ⇒ 全部移除");
        }

        // ==================== ⑥ LC023 / LC024 行为 ====================

        /// <summary>现身触发同时横置自身与目标（对手角色也可选）。</summary>
        [Scenario("SCN-LC023-ADMISSION-2834579A40") ]
        public void TestLC023_横置自身与目标()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var angelu = OnField(game, Load("LC023_angelujingji"), 1, area);
            var enemy = OnField(game, Probe("T_lc_023_enemy"), 2, area);
            Assert.IsFalse(angelu.IsTapped, "前置：未横置");

            game.EffectEngine.ResolveEffect(
                Find(Load("LC023_angelujingji"), "LC023_1_TapSelfAndLocalTargetOnReveal"),
                angelu, enemy, area);

            Assert.IsTrue(angelu.IsTapped, "『横置安格鲁，“荆棘”』");
            Assert.IsTrue(enemy.IsTapped, "『和本地区的目标角色』（卡文没写本方 ⇒ 对手角色也算）");
        }

        /// <summary>进场触发抓一张牌（预测在无网关时按原序兜底，不消耗牌库）。</summary>
        public void TestLC024_进场抓一张牌()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var witch = OnField(game, Load("LC024_linzhongnvwu"), 1, area);

            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            game.EffectEngine.ResolveEffect(
                Find(Load("LC024_linzhongnvwu"), "LC024_1_Predict2ThenDraw"), witch, null, area);

            Assert.AreEqual(handBefore + 1, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "『然后抓一张牌』");
        }

        // ==================== ⑦ LC027 行为（创伤 ≠ 伤害） ====================

        /// <summary>带「创伤」标记 ⇒ 只加创伤、不加伤害；不带的 ⇒ 只加伤害（负例）。</summary>
        [Scenario("SCN-LC027-ADMISSION-DA0178A87B") ]
        public void TestLC027_造成创伤而不是伤害()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var sniper = OnField(game, Load("LC027_juji"), 1, area);

            var victim = OnField(game, Probe("T_lc_027_victim", defense: 5), 2, area);
            game.EffectEngine.ResolveEffect(
                Find(Load("LC027_juji"), "LC027_1_DealTraumaToTarget"), sniper, victim, area);

            Assert.AreEqual(1, victim.Trauma, "『造成1点创伤』");
            Assert.AreEqual(0, victim.Damage,
                "创伤**不是伤害**（负例：`DealDamage` 漏了『创伤』标记这条就红）");

            var normal = new EffectData
            {
                EffectId = "T_LC_027_NORMAL",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1" } },
                },
            };
            var victim2 = OnField(game, Probe("T_lc_027_plain", defense: 5), 2, area);
            game.EffectEngine.ResolveEffect(normal, sniper, victim2, area);
            Assert.AreEqual(1, victim2.Damage, "不带标记 ⇒ 普通伤害（缺省行为逐字不变）");
            Assert.AreEqual(0, victim2.Trauma, "不带标记不产生创伤");
        }

        /// <summary>
        /// 创伤参与死亡判定（规则书 §13.1/§13.2）。2026-11-16 起创伤是「创伤标志」⇒ 从**上限**里扣，
        /// 判据读的是削减后的上限（等价于老的加法式，但只在"上限"这一侧计一次）。
        /// </summary>
        [Scenario("SCN-LC027-ADMISSION-89007E25B6") ]
        public void TestLC027_创伤与伤害并计死亡()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var sniper = OnField(game, Load("LC027_juji"), 1, area);
            var victim = OnField(game, Probe("T_lc_027_die", defense: 2), 2, area);
            game.CardManager.DealDamageToInstance(victim, 1, isTrauma: false);
            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "前置：1 伤害 < 2 防御，还活着");

            game.EffectEngine.ResolveEffect(
                Find(Load("LC027_juji"), "LC027_1_DealTraumaToTarget"), sniper, victim, area);

            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone,
                "1 伤害 + 1 创伤 ⇒ 上限 2−1＝1、伤害 1 ⇒ 1 ≥ 1 ⇒ 死亡（创伤经上限参与判定）");
        }

        // ==================== ⑧ LC005（B 类：补「领域忠诚」参数化谓词后落地） ====================

        /// <summary>LC005：进场触发 + 圣忠诚门禁 + 本地区另一个目标 + 放置「+1防御力标志」。</summary>
        public void TestLC005_结构_进场触发与圣忠诚门禁()
        {
            var e = Find(Load("LC005_jiaotangzhishi"), "LC005_1_GrantDefenseMarkIfDivineLoyalty");
            Assert.IsNotNull(e, "应有『若资产区有【圣】则放置一个+1防御力标志』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing,
                "用户 2026-11-07 拍板：卡文没写时机词 ⇒ 按**进场触发**落");
            Assert.IsFalse(e.Forced, "卡文没有『强制』⇒ 可放弃（十问 §三-3）");

            Assert.IsNotNull(e.Condition, "需要『若你的资产区具有【圣】』门禁");
            Assert.AreEqual("DomainLoyaltyAtLeast", e.Condition.Predicate, "参数化领域忠诚谓词");
            Assert.AreEqual("圣,1", e.Condition.Param, "【圣】＝神圣领域忠诚 ≥ 1");

            Assert.IsTrue(e.Target.IsLocalZone, "『**本地区**的』");
            Assert.IsFalse(e.Target.CanTargetSelf, "『**另一个**』⇒ 自身不可选");
            Assert.IsTrue(e.Target.Restrictions == null
                          || !e.Target.Restrictions.Contains(TargetRestriction.Friendly),
                "『另一个目标角色』没写本方 ⇒ **不限敌我**（加了 Friendly 这条就红）");

            // 【2026-11-09 用户裁定】「放置一个+1防御力标志」＝**真标志**（指示物），不是 7c 账本的"防御"属性：
            // 标志要能被"移除标志/搬运标志"类效果单独取走，并能在卡面标志区计数。
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Actions[0].Verb, "『放置…标志』⇒ PlaceCounter（真标志）");
            Assert.AreEqual("防御力标志", e.Actions[0].Args[0], "标志名＝防御力标志（每个提供 +1 防御力）");
            Assert.AreEqual("1", e.Actions[0].Args[1], "放置 1 个");
            Assert.AreEqual("目标", e.Actions[0].Args[2], "对象＝本次目标");
            Assert.AreEqual("瞬时", e.Duration, "放置动作是瞬时的（标志本身持久，由 `Counters` 承载）");
        }

        /// <summary>谓词本体：资产区有无【圣】决定真假；别的领域、阈值不够都不算（负例）。</summary>
        public void TestLC005_圣忠诚谓词()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var deacon = OnField(game, Load("LC005_jiaotangzhishi"), 1, area);
            var ee = game.EffectEngine;

            Assert.IsFalse(ee.EvaluateCondition("DomainLoyaltyAtLeast", deacon, null, null, 1, area, "圣,1"),
                "资产区没有【圣】⇒ 不满足（负例：谓词恒真这条就红）");

            var divine = Probe("T_lc_005_divine", defense: -1);
            divine.MagicDomains.Add(MagicDomain.Divine);
            game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(divine, 1), 1);

            Assert.IsTrue(ee.EvaluateCondition("DomainLoyaltyAtLeast", deacon, null, null, 1, area, "圣,1"),
                "资产区有 1 张【圣】⇒ 满足");
            Assert.IsFalse(ee.EvaluateCondition("DomainLoyaltyAtLeast", deacon, null, null, 1, area, "圣,2"),
                "只有 1 点【圣】要求 2 点 ⇒ 不满足（负例：漏了阈值比较这条就红）");

            var mind = Probe("T_lc_005_mind", defense: -1);
            mind.MagicDomains.Add(MagicDomain.Mind);
            game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(mind, 1), 1);
            Assert.IsFalse(ee.EvaluateCondition("DomainLoyaltyAtLeast", deacon, null, null, 1, area, "星,1"),
                "换一个领域（星空）⇒ 仍不满足（负例：忽略 param 写死领域这条就红）");
        }

        /// <summary>条件满足 ⇒ 目标 +1 防；其他角色与自身都不受影响（负例）。</summary>
        [Scenario("SCN-LC005-ADMISSION-D35BA4C380") ]
        public void TestLC005_进场给目标加防()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var deacon = OnField(game, Load("LC005_jiaotangzhishi"), 1, area);
            var ally = OnField(game, Probe("T_lc_005_ally", defense: 2), 1, area);
            var enemy = OnField(game, Probe("T_lc_005_enemy", defense: 2), 2, area);

            var divine = Probe("T_lc_005_divine2", defense: -1);
            divine.MagicDomains.Add(MagicDomain.Divine);
            game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(divine, 1), 1);

            game.EffectEngine.ResolveEffect(
                Find(Load("LC005_jiaotangzhishi"), "LC005_1_GrantDefenseMarkIfDivineLoyalty"),
                deacon, enemy, area);

            Assert.AreEqual(3, enemy.CurrentDefense,
                "**敌方**角色也是合法目标（卡文没写本方）⇒ 2 → 3");
            Assert.AreEqual(1, enemy.Counters.TryGetValue(CardInstance.DefenseMarkCounter, out var mk) ? mk : 0,
                "目标身上应有 1 个「防御力标志」（真标志，不是属性）");
            Assert.AreEqual(2, ally.CurrentDefense,
                "同地区其他本方角色不动（负例：写成群体加防这条就红）");
            Assert.AreEqual(1, deacon.CurrentDefense, "自身不加（『另一个』：目标另指）");

            // 自身排除必须走候选收集（`Matches` 只看单卡属性，不看"是不是来源本身"）。
            var spec = Find(Load("LC005_jiaotangzhishi"), "LC005_1_GrantDefenseMarkIfDivineLoyalty").Target;
            var picked = TargetZonePool.CollectUnified(spec, 1, game.CardManager, game.ZoneManager,
                game.PlayerManager, area, deacon);
            Assert.IsFalse(picked.Contains(deacon), "自身不在候选里（『另一个』）");
            Assert.IsTrue(picked.Contains(ally) && picked.Contains(enemy), "本地区双方角色都在候选里");
        }

        /// <summary>没有【圣】⇒ 一点防御都不加（门禁负例）。</summary>
        [Scenario("SCN-LC005-ADMISSION-B3E5138864") ]
        public void TestLC005_无圣忠诚不加防()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var deacon = OnField(game, Load("LC005_jiaotangzhishi"), 1, area);
            var target = OnField(game, Probe("T_lc_005_no_divine", defense: 2), 1, area);

            game.EffectEngine.ResolveEffect(
                Find(Load("LC005_jiaotangzhishi"), "LC005_1_GrantDefenseMarkIfDivineLoyalty"),
                deacon, target, area);

            Assert.AreEqual(2, target.CurrentDefense,
                "条件不满足 ⇒ 动作整段跳过（负例：门禁没接上这条就红）");
            Assert.AreEqual(1, deacon.CurrentDefense, "自己也不加");
        }

        /// <summary>
        /// 【2026-11-09 用户裁定】「+1防御力标志」必须是**可互动的标志**，不能是直接 +1 防御属性：
        /// ① 数量可叠加 ⇒ N 个标志 = +N 防御；② 被"移除标志"类效果移除后防御**同步回落**；
        /// ③ 标志参与防御计算的同时，7c 账本的「防御」属性仍独立生效（两者可叠加）。
        /// 三条任一落空 ⇒ 说明又退化成"直接加属性"，本用例就红。
        /// </summary>
        [Scenario("SCN-LC005-ADMISSION-9769468D69") ]
        public void TestLC005_防御力标志可叠加且移除后防御回落()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var target = OnField(game, Probe("T_lc_005_mark", defense: 2), 1, area);

            Assert.AreEqual(2, target.CurrentDefense, "前置：印刷防御 2、无标志");

            game.CardManager.AddCounter(target, CardInstance.DefenseMarkCounter, 1);
            Assert.AreEqual(3, target.CurrentDefense, "放 1 个标志 ⇒ 2 → 3（标志参与防御计算）");

            game.CardManager.AddCounter(target, CardInstance.DefenseMarkCounter, 2);
            Assert.AreEqual(5, target.CurrentDefense, "再放 2 个（共 3 个）⇒ 2 + 3 = 5（可叠加）");

            // 与 7c 账本的属性**分开累计**：属性 +2 且标志 ×3 ⇒ 7（如果标志被折进属性，这里会是 5）
            target.Grant("Attribute", "防御", 2);
            target.RebuildAttributeFields();
            Assert.AreEqual(7, target.CurrentDefense, "属性 +2 与标志 ×3 **叠加**（不是互相覆盖）");
            target.Grant("Attribute", "防御", -2);
            target.RebuildAttributeFields();

            game.CardManager.RemoveCounter(target, CardInstance.DefenseMarkCounter, 1);
            Assert.AreEqual(4, target.CurrentDefense, "移除 1 个标志 ⇒ 5 - 1 = 4（防御**同步回落**）");

            game.CardManager.RemoveCounter(target, CardInstance.DefenseMarkCounter, 5);
            Assert.AreEqual(2, target.CurrentDefense, "标志全清 ⇒ 回到印刷防御 2");
            Assert.IsFalse(target.Counters.ContainsKey(CardInstance.DefenseMarkCounter), "标志计数归零后键被移除");
        }
    }
}
