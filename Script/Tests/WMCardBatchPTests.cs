using System.Linq;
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
    /// 【WM 卡效果·批 P】2026-11-19 —— 额外费用乘算 / 非资产 / 秘社结附＋牺牲 / 【隐秘】创伤 /
    /// 封印宿主自判 / 资产区打出 / 结附角色与地区：
    ///
    ///  · WM024-1「敌方秘社每有一个【暴露】，打出或**付费现身**费用 -2」＝`ContinuousCostModSpec.AmountExpr`
    ///    乘算表达式 ＋ `CostScope="打出,现身"` ＋ `Scope=HandOrArea`（本批新增枚举值）。
    ///  · WM051-1「非资产」＝`KeywordEffects.NonAsset()`（手牌区生效）。
    ///  · WM055-1「结附于本方秘社」＝`TargetRules{Council,Friendly}`；③「行动，横置：有【隐秘】则牺牲」。
    ///    （②「法术牌结算后改封印」于 2026-11-30 补做，用例在 `WmGapCardTests`。）
    ///  · WM067-1「【隐秘】创伤1」＝**条件授予**（`PrereqSpec{CouncilMark,隐秘,1}`），不是无条件。
    ///  · WM068-1「每当有卡牌被封印在**幽明生**上时」——`OnSealed` 的 `SourceCard` 是**被封印的牌**，
    ///    故新增 `SealedHostIsSelf`（不是 `SealedHostKind=Character`，那会把别人的封印也算进来）。
    ///    本用例**跑真实封印**做正反两向断言。
    ///  · WM086-1「若你操控超能力者，可从本方资产区打出」＝`PlayPermissionZone/PlayPermissionSelfOnly`
    ///    ＋ `PrereqSpec{ControlsSubCategoryCharacter,超能力者}`。
    ///  · WM096-1「结附于目标角色」/ WM098-1「结附于目标地区」。
    ///    （WM098 ②「敌方传闻牌改封印」③「离场时封印牌洗回拥有者牌库」于 2026-11-30 补做，用例在 `WmGapCardTests`。）
    /// </summary>
    public class WMCardBatchPTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/WM/";
        private const string CouncilPath = "res://Cards/Data/CouncilCards/WM/MSWM02_gongzhonganquanweiyuanhui.tres";

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(Dir + uid + ".tres");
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

        private static bool HasGrant(EffectData e, string kind, string value)
        {
            if (e?.ContinuousGrants == null) return false;
            foreach (var g in e.ContinuousGrants)
                if (g != null && g.Kind == kind && g.Value == value) return true;
            return false;
        }

        /// <summary>秘社未就位时放一张（`CouncilMarks.Add` 需要秘社卡在场才记标志）。</summary>
        private static void EnsureCouncil(GameInitializer g, int pid)
        {
            if (CouncilMarks.GetCouncil(g.ZoneManager, pid) != null) return;
            var tmpl = ResourceLoader.Load<CouncilCardData>(CouncilPath);
            Assert.IsNotNull(tmpl, "秘社模板应可加载");
            g.ZoneManager.MoveToCouncil(g.CardManager.CreateCardInstance(tmpl, pid), pid);
        }

        /// <summary>WM024：额外费用乘算 ＋ 打出/现身双通道（含真实求值）。</summary>
        [Scenario("SCN-WM024-WIRING-038FBE1530")]
        [Scenario("SCN-WM024-BOUNDARY-038FBE1530")]
        public void TestWM024_额外费用乘算与双通道()
        {
            var tmpl = Load("WM024_alamuteshashou");
            var e = Find(tmpl, "WM024_1_ExtraCostPerExposed");
            Assert.IsNotNull(e, "「额外费用」必须存在");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续修正");
            Assert.AreEqual(ZoneScope.HandOrArea, e.Scope, "手牌(打出)与争夺区(现身)都要生效");

            var mod = e.ContinuousCostMod;
            Assert.IsNotNull(mod, "必须走持续费用修正");
            Assert.AreEqual("乘算:2:计数:秘社标志:暴露:对手", mod.AmountExpr,
                "「每有一个…减少2」＝乘算；阵营只认 自己/对手（写“敌方”会求值失败、静默不减费）");
            Assert.AreEqual("打出,现身", mod.CostScope, "「打出**或**付费现身」＝两条通道共用一条声明");
            Assert.IsFalse(mod.PerTurn, "整回合持续，不是“每回合首次”");
            Assert.AreEqual("阿剌穆特杀手", mod.Filter, "只减本卡，不是所有牌");

            // 真实求值：敌秘社 0 / 2 个【暴露】
            var g = JzWmFixture.Game();
            EnsureCouncil(g, 2);
            var inst = g.CardManager.CreateCardInstance(Load("WM024_alamuteshashou"), 1);
            g.ZoneManager.MoveToHand(inst, 1);
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, inst, "阿剌穆特杀手", "王座会", "打出"),
                "敌方秘社没有【暴露】⇒ 不减费");
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Exposed, 2);
            Assert.AreEqual(4, g.EffectEngine.GetCostModification(1, inst, "阿剌穆特杀手", "王座会", "打出"),
                "2 个【暴露】⇒ -4（乘算 2×2）");
            Assert.AreEqual(4, g.EffectEngine.GetCostModification(1, inst, "阿剌穆特杀手", "王座会", "现身"),
                "付费现身的费用同样 -4");
            // 「敌方」不是「任意一方」：本方秘社的【暴露】不计
            EnsureCouncil(g, 1);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 2);
            Assert.AreEqual(4, g.EffectEngine.GetCostModification(1, inst, "阿剌穆特杀手", "王座会", "打出"),
                "本方秘社的【暴露】不计入（仍是 -4）");

            // 前面那张放在**手牌**的副本本身也会给折扣（HandOrArea 匹配手牌），先把它挪走，
            // 让本段只留下"暗藏实例自身"这一个变量。
            g.ZoneManager.MoveToGraveyard(inst, 1);

            // —— 真实**暗藏**实例自身（2026-11-30 修复点）——
            // 旧断言只把牌放手牌，暗藏门禁没被触发；而"付费现身"恰恰发生在它**暗藏**在争夺区的时候。
            var covert = g.CardManager.CreateCardInstance(Load("WM024_alamuteshashou"), 1);
            g.ZoneManager.MoveToArea(covert, g.AreaManager.GetOrderedAreaUids()[0], 1);
            covert.SetCovert(true);
            Assert.IsTrue(covert.IsCovert, "前置：这张卡确实暗藏在争夺区");
            Assert.AreEqual(4, g.EffectEngine.GetCostModification(1, covert, "阿剌穆特杀手", "王座会", "现身"),
                "★暗藏中的自己必须读到自己的减费（付费现身就是这个状态；"
                + "修复前 `ActiveDeclarations` 跳过 `IsCovert` ⇒ 读到 0，表现为完全不减费）");

            // 另一张同名牌同样暗藏 ⇒ 不得叠加（只放宽"自身这一条"，不放宽其它暗藏来源）
            var otherCovert = g.CardManager.CreateCardInstance(Load("WM024_alamuteshashou"), 1);
            g.ZoneManager.MoveToArea(otherCovert, g.AreaManager.GetOrderedAreaUids()[1], 1);
            otherCovert.SetCovert(true);
            Assert.AreEqual(4, g.EffectEngine.GetCostModification(1, covert, "阿剌穆特杀手", "王座会", "现身"),
                "★另一份暗藏的同名实例不贡献折扣（暗藏者的持续效果仍不提前生效，只放宽自身）");

            // ★【R01·2026-11-30】"阿剌穆特杀手的所需费用就减少2"是**本实例**的费用修正。
            // 旧实现第二段"扫其它来源"会把同方另一张同名**手牌**副本、场上**正面**同名角色都算成来源，
            // 于是同一份减费被叠加（敌方 2 暴露时 -4 变 -8）。`SelfOnly` 落地后这三项都必须仍是 -4。
            var handCopy = g.CardManager.CreateCardInstance(Load("WM024_alamuteshashou"), 1);
            g.ZoneManager.MoveToHand(handCopy, 1);
            Assert.AreEqual(4, g.EffectEngine.GetCostModification(1, covert, "阿剌穆特杀手", "王座会", "现身"),
                "★同方另有一张同名**手牌**副本 ⇒ 不得叠加（HandOrArea 在手牌也命中生效区，是旧缺陷来源）");

            var faceUpCopy = g.CardManager.CreateCardInstance(Load("WM024_alamuteshashou"), 1);
            g.ZoneManager.MoveToArea(faceUpCopy, g.AreaManager.GetOrderedAreaUids()[1], 1);
            Assert.IsFalse(faceUpCopy.IsCovert, "前置：这是一张正面同名角色");
            Assert.AreEqual(4, g.EffectEngine.GetCostModification(1, covert, "阿剌穆特杀手", "王座会", "现身"),
                "★同方另有一张同名**正面角色** ⇒ 不得叠加");
            // 打出通道同样只吃自身那一条
            Assert.AreEqual(4, g.EffectEngine.GetCostModification(1, handCopy, "阿剌穆特杀手", "王座会", "打出"),
                "★打出通道：手牌里三张同名，被报价的这张只减一次（-4）");

            // 敌方手里的同名牌不给自己减（控制者不同）
            var enemyCopy = g.CardManager.CreateCardInstance(Load("WM024_alamuteshashou"), 2);
            g.ZoneManager.MoveToHand(enemyCopy, 2);
            Assert.AreEqual(4, g.EffectEngine.GetCostModification(1, covert, "阿剌穆特杀手", "王座会", "现身"),
                "敌方的同名副本与本次报价无关");

            // 3 暴露 ⇒ -6（乘算 2×3；副本仍在手牌/场上，仍不叠加）
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Exposed, 1);
            Assert.AreEqual(6, g.EffectEngine.GetCostModification(1, covert, "阿剌穆特杀手", "王座会", "现身"),
                "3 暴露 ⇒ -6（乘算 2×3，仍不叠加副本）");

            // 1 暴露 ⇒ -2（另起一局：暴露是累加的，同一局里减不回去）
            var g2 = JzWmFixture.Game();
            EnsureCouncil(g2, 2);
            CouncilMarks.Add(g2.ZoneManager, g2.CardManager, 2, CouncilMarks.Exposed, 1);
            var one = g2.CardManager.CreateCardInstance(Load("WM024_alamuteshashou"), 1);
            g2.ZoneManager.MoveToHand(one, 1);
            var oneCopy = g2.CardManager.CreateCardInstance(Load("WM024_alamuteshashou"), 1);
            g2.ZoneManager.MoveToHand(oneCopy, 1);
            Assert.AreEqual(2, g2.EffectEngine.GetCostModification(1, one, "阿剌穆特杀手", "王座会", "打出"),
                "1 暴露 ⇒ -2；手牌里另一张同名副本不叠加（否则 -4）");
        }

        /// <summary>
        /// WM024-2 现身袭击：X＝敌方秘社【暴露】数；「若有声望角色**因此效果**死亡，抓一张牌」。
        ///
        /// 这是**动态袭击**：`KeywordEffects.StrikeExpr` ＋ `DealDamage{"$X"}`。
        /// ⚠ 本用例走的是**直接 `ResolveEffect`**（没有触发收集上下文，`eventAmount = -1`），
        /// 所以这里验的是"表达式本身能求对值"。**真实对局**里 X 在**收集时锁定**
        /// （`TriggerRegistry` → `StackEffectInstance.EventAmount`），结算期不重算——
        /// 响应窗口里增减【暴露】不改伤害，见 `WmFeedbackD4Tests`。
        /// 抓牌那半是**同一效果的第二条动作**（`RequirePredicate="本次袭击致死了声望角色"`），
        /// 不是独立 `OnCardDied` 触发 —— 卡文没有第二个「触发：」前缀，写成触发会多给一次排序选择权。
        /// </summary>
        [Scenario("SCN-WM024-UNCOVER-STRIKE-EXPOSED")]
        public void TestWM024_现身袭击暴露数并因声望角色死亡抓牌()
        {
            var tmpl = Load("WM024_alamuteshashou");
            var e = Find(tmpl, "WM024_2_UncoverStrikePerExposed");
            Assert.IsNotNull(e, "② 现身袭击必须存在");
            Assert.IsTrue(e.IsStrike, "必须标 `IsStrike`（收集阶段按来源逐条独立收集）");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing, "现身触发");
            Assert.AreEqual("计数:秘社标志:暴露:对手", e.ValueExpr, "X＝敌方秘社【暴露】数（阵营写“对手”）");
            Assert.AreEqual(2, e.Actions.Count, "两条动作：袭击 → （条件）抓牌");
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[0].Verb, "① 袭击＝造成伤害");
            Assert.AreEqual("$X", e.Actions[0].Args[0], "点数走动态 X，不是写死数字");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[1].Verb, "② 抓一张牌");
            Assert.AreEqual("1", e.Actions[1].Args[0], "抓 1 张");
            Assert.AreEqual("本次袭击致死了声望角色", e.Actions[1].RequirePredicate,
                "“因此效果死亡”＝本次袭击的致死归因，不是“本回合有角色死过”");

            var g = JzWmFixture.Game();
            EnsureCouncil(g, 2);
            var killer = JzWmFixture.Field(g, tmpl, 1);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Exposed, 2);

            // ① 无声望目标：防御 3 吃 2 点不死 ⇒ 不抓牌
            var plainT = JzWmFixture.Probe("plain", "罪犯");
            plainT.Defense = 3;
            var plain = JzWmFixture.Field(g, plainT, 2);
            int hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            g.EffectEngine.ResolveEffect(e, killer, plain, JzWmFixture.Area(g));
            Assert.AreEqual(2, plain.Damage, "X=2（敌方秘社 2 个【暴露】）⇒ 造成 2 点伤害");
            Assert.AreEqual(hand, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "没打死人 ⇒ 不抓牌（且目标不是声望角色）");

            // ② 声望角色：防御 2 ⇒ 恰好致死 ⇒ 抓一张
            var renownT = JzWmFixture.Probe("renown", "罪犯");
            renownT.Defense = 2;
            renownT.EffectDataList.Add(KeywordEffects.RenownKeyword());   // 卡面固有声望
            var renown = JzWmFixture.Field(g, renownT, 2);
            Assert.IsTrue(renown.HasActiveKeyword("声望"), "用例前提：目标确实是声望角色");
            hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            g.EffectEngine.ResolveEffect(e, killer, renown, JzWmFixture.Area(g));
            Assert.AreEqual(CardZone.Graveyard, renown.CurrentZone, "② 2 点伤害致死（已进墓地）");
            Assert.AreEqual(hand + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "★ 声望角色因本次袭击死亡 ⇒ 抓一张牌");

            // ③ 同样被打死、但**不是声望角色** ⇒ 不抓（归因必须按"死者是不是声望角色"逐卡判）
            var plainDeadT = JzWmFixture.Probe("plainDead", "罪犯");
            plainDeadT.Defense = 2;
            var plainDead = JzWmFixture.Field(g, plainDeadT, 2);
            Assert.IsFalse(plainDead.HasActiveKeyword("声望"), "用例前提：这不是声望角色");
            hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            g.EffectEngine.ResolveEffect(e, killer, plainDead, JzWmFixture.Area(g));
            Assert.AreEqual(CardZone.Graveyard, plainDead.CurrentZone, "③ 确实被打死了");
            Assert.AreEqual(hand, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "③ 死的是普通角色 ⇒ 不抓牌（“声望角色”是条件，不是“有角色死就行”）");
        }

        /// <summary>WM051：非资产（手牌期生效）。</summary>
        [Scenario("SCN-WM051-WIRING-A7E541BAB6")]
        public void TestWM051_非资产()
        {
            var tmpl = Load("WM051_menghuanpaoying");
            var e = Find(tmpl, "WM051_1_NonAsset");
            Assert.IsNotNull(e, "「非资产」必须存在");
            Assert.IsNull(e.PrereqSpec, "卡文无【暴露】/【隐秘】前缀 ⇒ 无条件");
            Assert.AreEqual(ZoneScope.HandZone, e.Scope, "手牌期即生效（建立资产发生在手牌）");
            Assert.IsTrue(HasGrant(e, "Keyword", "非资产"), "授予「非资产」关键字");
        }

        /// <summary>WM055：结附本方秘社 ＋ 行动横置有【隐秘】则牺牲本卡。</summary>
        [Scenario("SCN-WM055-WIRING-A968150E09")]
        [Scenario("SCN-WM055-BOUNDARY-A968150E09")]
        public void TestWM055_结附秘社与有隐秘牺牲()
        {
            var tmpl = Load("WM055_walundingdechucunka");

            Assert.IsNotNull(tmpl.TargetRules, "「结附于本方秘社」必须写在打出目标规则里");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "一个结附目标");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "结附目标是秘社");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "限本方");

            var e = Find(tmpl, "WM055_3_SacrificeIfSecret");
            Assert.IsNotNull(e, "「行动，横置」必须存在");
            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing, "附属激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "「行动」窗口");
            Assert.AreEqual("横置本角色", e.ActivateCondition, "代价是横置自身（本作惯例写法）");
            Assert.AreEqual(0, e.Cost, "「行动，」后无数字 ⇒ 0");
            Assert.AreEqual(1, e.Actions.Count, "只有一个动作");
            Assert.AreEqual(ActionVerb.Sacrifice, e.Actions[0].Verb, "牺牲本卡");
            Assert.AreEqual(0, e.Actions[0].Args.Count, "无参 ⇒ 缺省对象＝来源卡自身");
            Assert.AreEqual("CouncilMarkAtLeast", e.Condition?.Predicate, "「若本方秘社上有【隐秘】」");
            Assert.AreEqual("隐秘,1", e.Condition?.Param, "【隐秘】≥1");

            var g = BtFixture.Game();
            EnsureCouncil(g, 1);
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            var inst = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(inst, council);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Secret, 1);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(inst, e, null));
            Assert.IsFalse(inst.IsTapped);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(inst, e, null));
            Assert.IsTrue(inst.IsTapped);
            Assert.AreEqual(CardZone.AttachedZone, inst.CurrentZone);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, inst.CurrentZone);
            Assert.IsFalse(council.AttachedCards.Contains(inst));
        }

        /// <summary>WM067：【隐秘】创伤1 ＝ 条件授予。</summary>
        [Scenario("SCN-WM067-WIRING-233A9052C2")]
        [Scenario("SCN-WM067-BOUNDARY-233A9052C2")]
        public void TestWM067_隐秘创伤1()
        {
            var tmpl = Load("WM067_jianmingtubianti");
            var e = Find(tmpl, "WM067_1_SecretTrauma1");
            Assert.IsNotNull(e, "「【隐秘】创伤1」必须存在");
            Assert.IsNotNull(e.PrereqSpec, "【隐秘】＝条件授予，不能无条件");
            Assert.AreEqual(PrereqKind.CouncilMark, e.PrereqSpec.Kind, "前提是秘社标志");
            Assert.AreEqual(CouncilMarks.Secret, e.PrereqSpec.Param, "标志＝【隐秘】（不是【暴露】）");
            Assert.AreEqual(1, e.PrereqSpec.Amount, "至少 1 个");
            Assert.IsTrue(HasGrant(e, "Attribute", "创伤"), "走属性通道授予「创伤」");
            Assert.AreEqual(1, e.ContinuousGrants[0].Amount, "创伤 1 点");

            // 真实前提判定：无【隐秘】时不生效；有则生效。
            // 【WM067-2·2026-11-30】**本卡未横置时自己那圈隐秘框也算空白**（"双方卡牌"含自己），
            // 所以"有【隐秘】⇒ 创伤1"必须在本卡**已横置**的状态下才看得到；
            // 未横置 + 有【隐秘】的组合由 `WmGapCardTests.TestWM067_未横置时隐秘能力框视作空白` 断言为 0。
            var g = JzWmFixture.Game();
            EnsureCouncil(g, 1);
            var inst = JzWmFixture.Field(g, Load("WM067_jianmingtubianti"), 1, 0);
            inst.IsTapped = true;                       // 横置 ⇒ 本卡不再封锁隐秘框
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Secret, 1);
            Assert.AreEqual(0, inst.GetAttribute("创伤"));
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.AreEqual(1, inst.GetAttribute("创伤"));
            g.CardManager.RemoveCounter(CouncilMarks.GetCouncil(g.ZoneManager, 1), CouncilMarks.Secret, 1);
            Assert.AreEqual(0, inst.GetAttribute("创伤"));
        }

        /// <summary>WM068：「被封印在**本卡**上」触发（正反两向真实封印）。</summary>
        [Scenario("SCN-WM068-WIRING-9CCB3F5435")]
        [Scenario("SCN-WM068-BOUNDARY-9CCB3F5435")]
        public void TestWM068_封印宿主自判()
        {
            var tmpl = Load("WM068_youmingsheng");
            var e = Find(tmpl, "WM068_1_SealedOnSelfPlaceMark");
            Assert.IsNotNull(e, "封印触发必须存在");
            Assert.AreEqual(EffectTiming.OnSealed, e.Timing, "「每当有卡牌被封印…时」");
            Assert.IsTrue(e.SealedHostIsSelf, "宿主必须是**本卡**（不能用宿主种类代替身份）");
            Assert.AreEqual(TargetKind.None, e.SealedHostKind, "用身份判定，不用种类筛选");
            Assert.AreEqual(3, e.MaxUsesPerTurn, "「每回合至多发动三次」");
            Assert.IsFalse(e.Forced, "卡文无「强制」⇒ 可选结算");
            Assert.AreEqual(ActionVerb.PlaceToken, e.Actions[0].Verb, "放势力标志");
            Assert.AreEqual("势力标志", e.Actions[0].Args[0], "标志类型");
            Assert.AreEqual("1", e.Actions[0].Args[1], "一枚");

            // 真实封印：宿主＝本卡 ⇒ 收集；宿主＝别的角色 ⇒ 不收集
            var g = JzWmFixture.Game();
            var host = JzWmFixture.Field(g, Load("WM068_youmingsheng"), 1, 0);
            var other = JzWmFixture.Field(g, JzWmFixture.Probe("TS_wmp_other_host"), 1, 0);
            const string id = "WM068_1_SealedOnSelfPlaceMark";

            var a = g.CardManager.CreateCardInstance(JzWmFixture.Probe("TS_wmp_seal_a"), 1);
            Assert.IsTrue(g.TurnManager.SealCard(a, host), "封印到幽明生上应成功");
            Assert.IsTrue(g.StackManager.Entries.Any(x => x.EffectDataEffect?.EffectId == id),
                "宿住＝幽明生本卡 ⇒ 必须收集到触发");
            DrainStack(g);

            var b = g.CardManager.CreateCardInstance(JzWmFixture.Probe("TS_wmp_seal_b"), 1);
            Assert.IsTrue(g.TurnManager.SealCard(b, other), "封印到别的角色上应成功");
            Assert.IsFalse(g.StackManager.Entries.Any(x => x.EffectDataEffect?.EffectId == id),
                "宿主不是本卡 ⇒ 绝不能收集（写成 SealedHostKind=Character 就会在这里多触发一次）");
            string area = host.ZoneDetailId;
            int first = g.AreaManager.GetPowerMark(area, 1);
            Assert.AreEqual(1, first);
            for (int n = 2; n <= 4; n++)
            {
                var sealedCard = g.CardManager.CreateCardInstance(JzWmFixture.Probe($"wm068-sealed-{n}"), 1);
                Assert.IsTrue(g.TurnManager.SealCard(sealedCard, host));
                Assert.AreEqual(n <= 3, g.StackManager.Entries.Any(x => x.EffectDataEffect?.EffectId == id));
                DrainStack(g);
                Assert.AreEqual(System.Math.Min(n, 3), g.AreaManager.GetPowerMark(area, 1));
            }
        }

        [Scenario("SCN-WM068-COUNTS-ACCEPTED-STACK-ENTRIES")]
        public void TestWM068_同批四次封印最多入栈三次且未结算也计数()
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, Load("WM068_youmingsheng"));
            const string id = "WM068_1_SealedOnSelfPlaceMark";
            var gateway = TestGateway.Install(game, new AutoAnswerGateway { DeclineTriggerOrder = true });
            Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, "WM005_jiangongshijie"), host));
            Assert.IsTrue(game.StackManager.IsEmpty, "排序时放弃不入栈");
            Assert.AreEqual(0, host.GetAbilityUsesThisTurn(id));

            gateway.DeclineTriggerOrder = false;
            gateway.Requests.Clear();
            game.TurnManager.EnterAtomic();
            try
            {
                for (int n = 0; n < 4; n++)
                    Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, "WM005_jiangongshijie"), host));
                Assert.IsTrue(game.StackManager.IsEmpty, "原子操作内仅收集");
            }
            finally { game.TurnManager.ReleaseAtomicAndFlushTriggers(); }
            Assert.AreEqual(1, gateway.Requests.Count(r => r.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTriggerOrder));
            Assert.AreEqual(3, game.StackManager.Entries.Count(e => e.EffectDataEffect?.EffectId == id));
            Assert.AreEqual(3, host.GetAbilityUsesThisTurn(id), "全部尚未结算，入栈已占用三次");

            // 模拟一个条目被摘除，确认次数不会因未结算而返还。
            var removed = game.StackManager.Top;
            Assert.AreEqual(1, game.StackManager.RemoveWhere(entry => ReferenceEquals(entry, removed)).Count);
            DrainStack(game);
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(host.ZoneDetailId, 1));
            Assert.AreEqual(3, host.GetAbilityUsesThisTurn(id));
            Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, "WM005_jiangongshijie"), host));
            Assert.IsTrue(game.StackManager.IsEmpty, "未结算的已入栈条目同样占用次数");

            game.CardManager.ResetAllAbilityUsesThisTurn();
            Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, "WM005_jiangongshijie"), host));
            Assert.AreEqual(id, game.StackManager.Top?.EffectDataEffect?.EffectId);
            DrainStack(game);
            Assert.AreEqual(3, game.AreaManager.GetPowerMark(host.ZoneDetailId, 1));
        }

        /// <summary>WM086：操控超能力者时可从资产区打出（含前置失效）。</summary>
        [Scenario("SCN-WM086-WIRING-3825BF6591")]
        public void TestWM086_资产区打出()
        {
            var tmpl = Load("WM086_gekongyuwu");
            var e = Find(tmpl, "WM086_1_PlayFromAssetIfPsychic");
            Assert.IsNotNull(e, "资产区打出许可必须存在");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续");
            Assert.AreEqual(ZoneScope.AssetZone, e.Scope, "卡此刻在资产区，生效区必须匹配");
            Assert.AreEqual("资产区", e.PlayPermissionZone, "允许的来源区");
            Assert.IsTrue(e.PlayPermissionSelfOnly, "只许可本卡（不是所有牌都能从资产区打出）");
            Assert.IsNotNull(e.PrereqSpec, "「若你操控超能力者」＝持续前提");
            Assert.AreEqual(PrereqKind.ControlsSubCategoryCharacter, e.PrereqSpec.Kind, "按子类别判操控");
            Assert.AreEqual("超能力者", e.PrereqSpec.Param, "子类别＝超能力者");

            var g = JzWmFixture.Game();
            var inst = g.CardManager.CreateCardInstance(Load("WM086_gekongyuwu"), 1);
            g.ZoneManager.MoveToAsset(inst, 1);
            Assert.IsFalse(g.EffectEngine.HasPlaySourcePermission(inst, 1),
                "没有操控超能力者 ⇒ 资产区的本卡不能打出");

            var psychic = JzWmFixture.Field(g, JzWmFixture.Probe("TS_wmp_psychic", "超能力者"), 1, 0);
            Assert.IsTrue(g.EffectEngine.HasPlaySourcePermission(inst, 1),
                "操控超能力者 ⇒ 可从资产区打出");

            g.ZoneManager.MoveToGraveyard(psychic, 1);
            Assert.IsFalse(g.EffectEngine.HasPlaySourcePermission(inst, 1),
                "超能力者离场 ⇒ 许可立即消失（实时求值）");
        }

        /// <summary>WM096 / WM098：结附目标（角色 / 地区）。</summary>
        public void TestWM096与WM098_结附目标()
        {
            var cage = Load("WM096_hupoqiulong");
            Assert.IsNotNull(cage.TargetRules, "「结附于目标角色」必须写在打出目标规则里");
            Assert.AreEqual(1, cage.TargetRules.Count, "一个结附目标");
            Assert.AreEqual(TargetKind.Character, cage.TargetRules[0].Kind, "结附目标是角色");
            Assert.IsFalse(cage.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly),
                "卡文没限本方 ⇒ 敌方角色也能锁");

            var well = Load("WM098_kujing");
            Assert.IsNotNull(well.TargetRules, "「结附于目标地区」必须写在打出目标规则里");
            Assert.AreEqual(1, well.TargetRules.Count, "一个结附目标");
            Assert.AreEqual(TargetKind.Area, well.TargetRules[0].Kind, "结附目标是地区");
            Assert.IsFalse(well.TargetRules[0].Restrictions.Contains(TargetRestriction.LocalZone),
                "卡文没限本地区 ⇒ 任意地区");
        }
    }
}
