using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ 卡效果·批 C2】结附 + 图标替换 / 印刷值改写族（2026-11-02）。
    /// 本批的**同一组原语**＝"结附之后持续改变**别人的图标/印刷值**"，四张卡各自暴露一件新东西：
    ///   · `EffectData.IconRewrites`（`IconRewriteSpec`）＝**持续型群体图标替换**（XQ013 四→一、XQ043 三对三）；
    ///   · `ActivateCondition` 新增 `"牺牲本卡"` 别名 ＋ `MassTargetPool` 的"离场回落死亡地"（XQ007）；
    ///   · `ActionVerb.MoveToZone` 新增 `"牌库顶"` 目的区 ＋ `Gain{"费用减少", …, "打出,现身"}`（XQ039）。
    ///
    /// 覆盖：XQ013 焚血之道、XQ043 具现化、XQ007 圣水、XQ039 方碑徽记。
    ///
    /// ⚠ 断言口径（本批重点）：
    ///  · 图标改写必须验**两侧**——`HasIcon(目标图标)`（新产出）＋ `IsIconRewritten(来源图标)`（读侧过滤）；
    ///    印刷图标本身**不进** `_grantedIcons` 账本，所以不能用 `HasIcon(来源) == false` 当"被改写了"的证据。
    ///  · 持续注册是否生效一律用 `HasKeyword`/账本类接口，不用 `HasActiveKeyword`（它会回落到模板，假绿）。
    /// </summary>
    public class XQCardBatchC2Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261104 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);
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

        /// <summary>探针角色：可指定防御/势力（势力>0 ⇒ 印刷［黑星］）/先手调查（>0 ⇒ ［白眼］）/魔法领域。</summary>
        private static PlayerCardData Probe(string uid, int defense = 3, int power = 0,
            int firstStrikeInvestigation = 0, bool magicDomain = false, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = defense,
                Power = power, FirstStrikeInvestigation = firstStrikeInvestigation,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            if (magicDomain) t.MagicDomains.Add(MagicDomain.Mind);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static void PlayableFor(GameInitializer game, int pid, CardColor color, int mana)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
            for (int i = 0; i < mana; i++)
            {
                var assetTpl = new PlayerCardData
                {
                    UID = $"T_xqc2_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                assetTpl.Colors.Add(color);
                assetTpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(assetTpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        /// <summary>推堆叠：固定次数让过（不早退——响应窗口要双方各自让过才结算）。</summary>
        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static CardInstance CardInHand(GameInitializer game, string uid, int pid)
        {
            var c = game.CardManager.CreateCardInstance(Load(uid), pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static CardInstance CouncilOf(GameInitializer game, int pid)
        {
            var cards = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, pid);
            Assert.IsTrue(cards.Count > 0, $"玩家{pid} 秘社区应有 1 张秘社（默认卡组自带）");
            return cards[0];
        }

        // ==================== ① XQ013 焚血之道（结附秘社 · 四图标→黑刀 · 至多一个道途） ====================

        /// <summary>结构：结附本方秘社；静止规则"至多一个道途"；图标替换＝**一条映射承载四个来源图标**。</summary>
        public void TestXQ013_结构_秘社结附与四图标改黑刀()
        {
            var tmpl = Load("XQ013_fenxuezhidao");
            Assert.IsNotNull(tmpl.TargetRules, "XQ013 应声明打出目标规则");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "只有一条目标规则");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "『结附于本方秘社』");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "本方秘社");

            var st = Find(tmpl, "XQ013_A_UniquePathAtMostOne");
            Assert.IsNotNull(st, "应有『你只能操控至多一个道途』");
            Assert.AreEqual(EffectTiming.Static, st.Timing, "静止规则");
            Assert.AreEqual(StaticKind.UniquePathAtMostOne, st.StaticEffects[0].Kind, "道途上限＝PathRule 消费的静止标记");

            var rw = Find(tmpl, "XQ013_B_RewriteAllyVampireIcons");
            Assert.IsNotNull(rw, "应有持续图标替换");
            Assert.AreEqual(EffectTiming.Continuous, rw.Timing, "持续效果");
            Assert.AreEqual(1, rw.IconRewrites.Count,
                "**四个来源图标 → 同一个黑刀 ⇒ 一条映射**（拆两条会让 7e 叠加层重复转移数值）");
            var spec = rw.IconRewrites[0];
            Assert.AreEqual(4, spec.SrcIcons.Count, "黑眼/黑星/白眼/白星 四个来源");
            foreach (var icon in new[] { "黑眼", "黑星", "白眼", "白星" })
                Assert.IsTrue(spec.SrcIcons.Contains(icon), $"来源图标应包含 {icon}");
            Assert.AreEqual("黑刀", spec.DstIcon, "全部替换成［黑刀］");
            Assert.AreEqual(IconRewriteVictim.AllyCharactersOfSubCategory, spec.Victim, "范围＝本方角色");
            Assert.AreEqual("吸血鬼", spec.Param, "子类别＝吸血鬼");
        }

        /// <summary>
        /// 行为：结附本方秘社 ⇒ **本方**吸血鬼的［黑星］被改写成［黑刀］（战斗 +1、势力 -1）；
        /// **敌方**吸血鬼不受影响。
        /// </summary>
        [Scenario("SCN-XQ013-ADMISSION-45BF433B43")]
        public void TestXQ013_本方吸血鬼图标被改写成黑刀()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Blue, 5);   // XQ013 Colors=[6]＝Blue，忠诚需 3
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var mine = OnField(game, Probe("T_xqc2_013_mine", power: 1, subs: "吸血鬼"), 1, a0);
            var theirs = OnField(game, Probe("T_xqc2_013_theirs", power: 1, subs: "吸血鬼"), 2, a0);
            Assert.AreEqual(1, mine.CurrentPower, "前置：本方吸血鬼印刷势力 1（＝一张［黑星］）");
            Assert.AreEqual(0, mine.CurrentStrength, "前置：本来没有战斗");

            var council = CouncilOf(game, 1);
            var card = CardInHand(game, "XQ013_fenxuezhidao", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, council.UID),
                "前置：结附于本方秘社应能打出");
            ResolveStack(game);

            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, "结附秘社的附属落在附属区");
            Assert.IsTrue(mine.HasIcon("黑刀"), "**本方吸血鬼获得［黑刀］**（改写产出）");
            Assert.IsTrue(mine.IsIconRewritten("黑星"), "**［黑星］被读侧过滤掉**（这是「被改写」的直接证据）");
            Assert.AreEqual(1, mine.CurrentStrength, "战斗 +1（黑星 1 点转成黑刀 1 点）");
            Assert.AreEqual(0, mine.CurrentPower, "势力 -1（来源被改走）");

            Assert.IsFalse(theirs.HasIcon("黑刀"), "**敌方吸血鬼不该被改写**（否则说明『本方』筛选被忽略）");
            Assert.IsFalse(theirs.IsIconRewritten("黑星"), "敌方的［黑星］仍照常存在");
            Assert.AreEqual(1, theirs.CurrentPower, "敌方势力不变");
        }

        // ==================== ② XQ043 具现化（结附地区 · 灵体三对三图标替换） ====================

        /// <summary>结构：结附地区；**三对三必须三条映射**；范围＝所结附地区内的灵体角色。</summary>
        public void TestXQ043_结构_三条映射()
        {
            var tmpl = Load("XQ043_juxianhua");
            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules[0].Kind, "结附于目标地区");

            var rw = Find(tmpl, "XQ043_A_RewriteSpiritIconsInArea");
            Assert.IsNotNull(rw, "应有持续图标替换");
            Assert.AreEqual(3, rw.IconRewrites.Count, "**三条映射**（白眼→黑眼 / 白刀→黑刀 / 白星→黑星）");

            var map = new System.Collections.Generic.Dictionary<string, string>();
            foreach (var s in rw.IconRewrites)
            {
                Assert.AreEqual(1, s.SrcIcons.Count, "每条映射只有一个来源图标（一条记录只有一个目标图标）");
                map[s.SrcIcons[0]] = s.DstIcon;
                Assert.AreEqual(IconRewriteVictim.CharactersInAttachedAreaWithKeyword, s.Victim,
                    "范围＝所结附地区内**具有该关键字**的角色（P01：灵体是关键字，不是子类别）");
                Assert.AreEqual("灵体", s.Param, "Param 承载关键字＝灵体");
            }
            Assert.AreEqual("黑眼", map["白眼"], "白眼 → 黑眼");
            Assert.AreEqual("黑刀", map["白刀"], "白刀 → 黑刀");
            Assert.AreEqual("黑星", map["白星"], "白星 → 黑星");
        }

        /// <summary>
        /// 【F06·2026-11-13】卡面必须显式写明「结附于目标地区」与「持续：」。原文本写成
        /// "所有位于**具现化地区所结附地区**内"——既缺宿主声明（玩家看不出它结附在地区上）、
        /// 又把"地区"重复了一遍（病句），且整句没有「持续：」前缀 ⇒ 审计里它落到"无前缀散句"。
        /// 本条同时核对实现侧两项声明与卡面一致：`TargetRules[0].Kind==Area` ＋ `Timing=Continuous`/`Scope=AttachTarget`；
        /// 三对图标映射保持不变（**不涉及**关键词筛选实现，S01/G05 仍冻结）。
        /// </summary>
        public void TestXQ043_模板声明地区结附与持续()
        {
            var tmpl = Load("XQ043_juxianhua");
            string text = string.Join(" ", tmpl.Effects);

            Assert.IsTrue(text.StartsWith("结附于目标地区", System.StringComparison.Ordinal),
                "卡面必须以『结附于目标地区』开头（原文本没有宿主声明）");
            Assert.IsTrue(text.Contains("持续："), "常驻效果必须写『持续：』（与 XQ013/XQ025 同款前缀）");
            Assert.IsFalse(text.Contains("具现化地区所结附地区"),
                "『具现化地区所结附地区』是病句（地区重复），应改为『具现化**所结附的地区**』");
            Assert.IsTrue(text.Contains("所结附地区") || text.Contains("所结附的地区"),
                "措辞须指明受影响范围＝本卡所结附的那个地区");
            foreach (var icon in new[] { "白眼", "黑刀", "白星", "黑眼", "白刀", "黑星" })
                Assert.IsTrue(text.Contains(icon), $"三对映射的图标『{icon}』不得漏写");

            Assert.IsNotNull(tmpl.TargetRules, "实现侧：应有打出目标规则");
            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules[0].Kind, "实现侧：打出目标＝地区");
            var rw = Find(tmpl, "XQ043_A_RewriteSpiritIconsInArea");
            Assert.IsNotNull(rw, "应有持续图标替换");
            Assert.AreEqual(EffectTiming.Continuous, rw.Timing, "实现侧：持续");
            Assert.AreEqual(ZoneScope.AttachTarget, rw.Scope, "实现侧：生效范围＝所结附的目标");
            Assert.AreEqual(3, rw.IconRewrites.Count, "三对映射仍是三条");
        }

        /// <summary>
        /// 行为（P01）：结附 a0 ⇒ 该地区**真有【灵体】关键字**的角色（真实卡 XQ041 启迪之梦）［白星］→［黑星］；
        /// 同地区**只有同名子类别「灵体」而没有该关键字**的探针不变（子类别前置已收回旧分支，不再误伤）；
        /// **别的地区**的真灵体不变；来源离场后精确还原。
        /// </summary>
        [Scenario("SCN-XQ043-A-ATTACHED-AREA-SCOPE")]
        [Scenario("SCN-XQ043-ADMISSION-198F110AC7")]
        public void TestXQ043_只改写所结附地区内的灵体()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 5);   // XQ043 Colors=[5]＝Purple
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);

            // 真灵体：XQ041 启迪之梦（印刷【灵体】**关键字**；FirstStrikePower=1 ⇒［白星］；子类别只有「梦境」）
            var spiritHere = OnField(game, Load("XQ041_qidizhimeng"), 1, a0);
            // 反例①：子类别写「灵体」但**没有**灵体关键字 ⇒ 不得命中
            var subOnlyHere = OnField(game, Probe("T_xqc2_043_subonly", firstStrikeInvestigation: 1, subs: "灵体"), 1, a0);
            // 反例②：真灵体但在别的地区
            var spiritElsewhere = OnField(game, Load("XQ041_qidizhimeng"), 2, a1);

            Assert.IsTrue(spiritHere.HasKeyword("灵体"), "前置：XQ041 进场后真的持有【灵体】关键字");
            Assert.IsFalse(spiritHere.HasSubCategory("灵体"), "前置：它的子类别只有『梦境』（灵体不是子类别）");
            Assert.IsFalse(subOnlyHere.HasKeyword("灵体"), "前置：该探针只有同名子类别、没有关键字");
            Assert.AreEqual(1, spiritHere.FirstStrikePowerTotal, "前置：灵体印刷先手势力 1（＝［白星］）");

            var card = CardInHand(game, "XQ043_juxianhua", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, a0, null),
                "前置：结附于地区应能打出");
            ResolveStack(game);

            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, "结附地区后落在附属区");
            Assert.IsTrue(spiritHere.HasIcon("黑星"), "**本地区灵体的［白星］改写成［黑星］**");
            Assert.IsTrue(spiritHere.IsIconRewritten("白星"), "［白星］被读侧过滤");
            Assert.AreEqual(1, spiritHere.CurrentPower, "势力 +1（白星转黑星）");
            Assert.AreEqual(0, spiritHere.FirstStrikePowerTotal, "先手势力 -1（来源被改走）");

            Assert.IsFalse(subOnlyHere.HasIcon("黑星"), "**只有同名子类别、没有关键字 ⇒ 不改写**");
            Assert.AreEqual(1, subOnlyHere.CurrentFirstStrikeInvestigation, "它的先手调查不变");

            Assert.IsFalse(spiritElsewhere.HasIcon("黑星"), "**别的地区的灵体不改写**（地区筛选）");
            Assert.AreEqual(1, spiritElsewhere.FirstStrikePowerTotal, "它处灵体的先手势力不变");

            // 来源离场 ⇒ 精确还原（7e 层按账本先撤销再重算）
            game.CardManager.DestroyInstance(card);
            Assert.IsFalse(spiritHere.IsIconRewritten("白星"), "来源离场后［白星］不再被读侧过滤");
            Assert.IsFalse(spiritHere.HasIcon("黑星"), "改写产出的［黑星］必须撤掉");
            Assert.AreEqual(1, spiritHere.FirstStrikePowerTotal, "先手势力还原");
            Assert.AreEqual(0, spiritHere.CurrentPower, "势力还原");
        }

        // ==================== ③ XQ007 圣水（结附本方角色 · 牺牲圣水 · 本地区魔法领域角色印刷防御=1） ====================

        /// <summary>结构：本方角色目标；快速行动＋**牺牲本卡**为发动代价；群体＋"具有魔法领域图标"筛选；印刷防御成为 1。</summary>
        public void TestXQ007_结构_牺牲圣水改印刷防御()
        {
            var tmpl = Load("XQ007_shengshui");
            Assert.AreEqual(TargetKind.Character, tmpl.TargetRules[0].Kind, "结附于目标角色");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "本方角色");

            var e = Find(tmpl, "XQ007_1_SacrificeSetPrintedDefenseOne");
            Assert.IsNotNull(e, "应有『快速行动，牺牲圣水：…』");
            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing, "附属的激活能力");
            Assert.AreEqual("快速行动", e.ActivateWindow, "『快速行动』");
            Assert.IsTrue(e.ActivateCondition != null && e.ActivateCondition.Contains("牺牲本卡"),
                "**『牺牲圣水』＝发动代价，token 写『牺牲本卡』**（附属卡不该写『角色』）");
            Assert.AreEqual(MassMode.AllInArea, e.Target.MassMode, "『所有位于本地区…的角色』＝群体");
            Assert.IsFalse(e.Target.AllAreas, "**只限本地区**（不是全部争夺区）");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.HasMagicDomainIcon),
                "『具有魔法领域图标』筛选");
            Assert.AreEqual(ActionVerb.Gain, e.Actions[0].Verb, "动作＝Gain");
            Assert.AreEqual("印刷防御力", e.Actions[0].Args[0], "改的是**印刷**防御力（换基准，不是 ±N）");
            Assert.AreEqual("1", e.Actions[0].Args[1], "成为 1");
            Assert.IsTrue(e.Duration.Contains("回合结束"), "**Duration 必须含『回合结束』**，否则 Gain 不登记时效项");
        }

        /// <summary>
        /// 行为：牺牲圣水 ⇒ 本地区**有魔法领域**的角色印刷防御成为 1；无魔法领域的不变。
        /// （同时验证"牺牲后集合仍能解析出地区"——靠 `MassTargetPool` 的死亡地回落，否则集合为空。）
        /// </summary>
        [Scenario("SCN-XQ007-ADMISSION-B7FFE2D80B")]
        public void TestXQ007_牺牲后本地区魔法领域角色印刷防御成为1()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Green, 5);   // XQ007 Colors=[3]＝Green
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var withDomain = OnField(game, Probe("T_xqc2_007_dom", defense: 3, magicDomain: true, subs: "人类"), 1, a0);
            var noDomain = OnField(game, Probe("T_xqc2_007_nodom", defense: 3, magicDomain: false, subs: "人类"), 1, a0);
            Assert.AreEqual(3, withDomain.CurrentDefense, "前置：有魔法领域的角色防御 3");
            Assert.AreEqual(3, noDomain.CurrentDefense, "前置：无魔法领域的角色防御 3");

            var card = CardInHand(game, "XQ007_shengshui", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, withDomain.UID),
                "前置：结附于本方角色应能打出");
            ResolveStack(game);
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, "结附后落在附属区");

            var e = Find(Load("XQ007_shengshui"), "XQ007_1_SacrificeSetPrintedDefenseOne");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, e, null), "牺牲圣水应能发动");
            ResolveStack(game);

            Assert.AreEqual(1, withDomain.CurrentDefense,
                "**具有魔法领域图标的角色：印刷防御力成为 1**");
            Assert.AreEqual(3, noDomain.CurrentDefense,
                "**无魔法领域图标的角色不受影响**（否则说明筛选被忽略）");
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "**圣水自身作为代价进墓地**");
        }

        // ==================== ④ XQ039 方碑徽记（结附秘社 · 减费 / 墓地角色置顶） ====================

        /// <summary>结构：结附本方秘社；两个快速行动能力（横置本卡）；① 一次性减费（含"翻面"通道）② 墓地角色置顶。</summary>
        public void TestXQ039_结构_两个快速行动()
        {
            var tmpl = Load("XQ039_fangbeihuiji");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "结附于本方秘社");

            var cost = Find(tmpl, "XQ039_1_NextFangbeiCostMinusOne");
            Assert.IsNotNull(cost, "应有『快速行动，横置：下一张【方碑序列】牌费用 -1』");
            Assert.AreEqual(EffectTiming.AttachmentActivated, cost.Timing, "附属的激活能力");
            Assert.AreEqual("快速行动", cost.ActivateWindow, "『快速行动』");
            Assert.IsTrue(cost.ActivateCondition != null && cost.ActivateCondition.Contains("横置"),
                "『横置』＝横置本卡（发动代价）");
            Assert.AreEqual(0, cost.Cost, "① 未写数字 ⇒ 费用 0");
            var g = cost.Actions[0];
            Assert.AreEqual(ActionVerb.Gain, g.Verb, "动作＝Gain");
            Assert.AreEqual("费用减少", g.Args[0], "费用修正");
            Assert.AreEqual("1", g.Args[1], "减 1");
            Assert.AreEqual("组织:方碑序列", g.Args[2], "只作用于【方碑序列】牌");
            Assert.AreEqual("一次性", g.Args[3], "**『下一张』＝一次性**（用掉即失效）");
            Assert.AreEqual("打出,现身", g.Args[4], "**『正面打出或翻面』两条付费通道都要**");
            Assert.IsTrue(cost.Duration.Contains("回合结束"), "Duration 含『回合结束』，否则 Gain 不登记费用修正");

            var top = Find(tmpl, "XQ039_2_GraveyardCharacterToDeckTop");
            Assert.IsNotNull(top, "应有『快速行动2，横置：墓地角色牌置牌库顶』");
            Assert.AreEqual(2, top.Cost, "**『快速行动2』的 2 是费用**");
            Assert.AreEqual(TargetKind.Graveyard, top.Target.Kind, "目标在墓地");
            Assert.AreEqual("类别:角色", top.Target.Filter, "只取角色牌");
            Assert.IsTrue(top.Target.Restrictions.Contains(TargetRestriction.Friendly), "『**你**墓地』");
            Assert.AreEqual(ActionVerb.MoveToZone, top.Actions[0].Verb, "动作＝移动");
            Assert.AreEqual("目标", top.Actions[0].Args[0], "移动目标卡");
            Assert.AreEqual("牌库顶", top.Actions[0].Args[1], "**目的区＝牌库顶**（本批新增分支）");
            Assert.AreEqual("自己", top.Actions[0].Args[3], "放进**你的**牌库（不是拥有者的）");
        }

        /// <summary>行为：墓地中的角色牌 → **你的牌库顶**（牌库索引 0）。</summary>
        [Scenario("SCN-XQ039-2-LEGAL")]
        [Scenario("SCN-XQ039-ADMISSION-4AFE4DD152")]
        public void TestXQ039_墓地角色牌置牌库顶()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 5);   // XQ039 的 Colors=[7]＝Black
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var council = CouncilOf(game, 1);
            var card = CardInHand(game, "XQ039_fangbeihuiji", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, council.UID),
                "前置：结附于本方秘社应能打出");
            ResolveStack(game);
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, "结附秘社的附属落在附属区");

            var deadTpl = Probe("T_xqc2_039_dead", defense: 2, subs: "人类");
            var dead = game.CardManager.CreateCardInstance(deadTpl, 1);
            game.ZoneManager.MoveToGraveyard(dead, 1);
            Assert.AreEqual(CardZone.Graveyard, dead.CurrentZone, "前置：角色牌已在墓地");

            bool ok = game.EffectEngine.ActivateAbility(card, Find(Load("XQ039_fangbeihuiji"),
                "XQ039_2_GraveyardCharacterToDeckTop"), dead);
            Assert.IsTrue(ok, "『快速行动2，横置：墓地角色牌置牌库顶』应能发动");
            ResolveStack(game);

            Assert.AreEqual(CardZone.Deck, dead.CurrentZone, "**墓地角色牌进了牌库**");
            var deck = game.ZoneManager.GetZoneCards(CardZone.Deck, 1);
            Assert.IsTrue(deck.Count > 0, "牌库不应为空");
            Assert.IsTrue(ReferenceEquals(deck[0], dead), "**必须落在牌库顶**（索引 0），不是牌库底");
            Assert.IsTrue(card.IsTapped, "横置本卡（发动代价）");
        }
    }
}
