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
    /// 【P3·K4】JC036 初拥 —— **持续夺控 + 子类别改写**（用户 2026-09 §7.4b A16 口径）。
    ///
    /// 交付的机制：
    ///  · **持续夺控** `EffectData.ControlGain`（`Victim = AttachedHost`）：登记时经
    ///    `ZoneManager.ChangeController` 把宿主交给本卡控制者（只改 controller、物主不变、**卡不移动地区**、
    ///    **不刷版本号**）；注销（来源离场/解附/卡失效）时**归还给拥有者**（卡面 FAQ 原文）；
    ///  · **子类别改写** `ContinuousGrants{ Kind="SubCategoryRemove", Value="人类" }` + `{ Kind="SubCategory", Value="吸血鬼" }`
    ///    （落点＝宿主）：把**模板固有**的"人类"从**实例当前类别**里抹掉、追加"吸血鬼"，撤销时计数归零还原；
    ///    **印刷类别（模型数据）不变** → "印刷类别为人类"类判定照旧成立、"人类角色"类判定不再成立；
    ///  · **通用规则** `AttachmentRule`：宿主翻面为暗藏者 ⇒ 其上「结附于角色」的附属被消灭
    ///    （JC036 FAQ 第二条；用户口径＝做通用规则，不只对 JC036 生效）。
    ///
    /// 口径（A16）："没有写持续到回合结束的效果都持续尽可能久"——**不设版本号判据**：
    /// 初拥离场/被消灭时持续效果自然注销，被初拥角色离场时作为附属的初拥也一同进墓地，两条路径都落在注销分支。
    /// </summary>
    public class P3EmbraceTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 1)
        {
            var game = new GameInitializer { DebugSeed = 936 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static string FirstArea(GameInitializer game)
        {
            var uids = game.AreaManager?.GetOrderedAreaUids();
            return (uids != null && uids.Count > 0) ? uids[0] : "AreaSlot_1";
        }

        /// <summary>人类角色探针（印刷子类别含"人类"）。</summary>
        private static PlayerCardData HumanProbe(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 3,
            };
            tmpl.SubCategories.Add("人类");
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>普通附属探针（结附于角色）。</summary>
        private static PlayerCardData AttachmentProbe(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针附属_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Attachment, Defense = -1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>把附属结附到宿主（模拟生产路径的结附落地 + 持续效果登记）。</summary>
        private static void Attach(GameInitializer game, CardInstance host, CardInstance attachment)
        {
            attachment.IsAttached = true;
            attachment.AttachedTo = host;
            host.AttachedCards.Add(attachment);
            game.ZoneManager.MoveToAttachedZone(attachment, host.ZoneDetailId ?? FirstArea(game), attachment.ControllerId);
            game.EffectEngine.RegisterPersistent(attachment);
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>造一个"P2 的人类角色"，并由 P1 的初拥结附上去；返回 (host, chuyong)。</summary>
        private static (CardInstance host, CardInstance chuyong) Embrace(GameInitializer game, string hostUid = "TS_emb_host")
        {
            string area = FirstArea(game);
            var host = game.CardManager.CreateCardInstance(HumanProbe(hostUid), 2);   // 物主/控制者＝P2
            game.ZoneManager.MoveToArea(host, area, 2);
            var chuyong = game.CardManager.CreateCardInstance(Load("JC036_chuyong"), 1);   // P1 的初拥
            Attach(game, host, chuyong);
            return (host, chuyong);
        }

        // ==================== ① 结构 ====================

        public void TestEmbrace_结构()
        {
            var jc036 = Load("JC036_chuyong");
            Assert.IsNotNull(jc036, "JC036 卡数据可加载");
            Assert.IsNotNull(jc036.TargetRules, "有打出目标规则");
            Assert.AreEqual(TargetKind.Character, jc036.TargetRules[0].Kind, "结附于角色");
            Assert.IsTrue(jc036.TargetRules[0].Restrictions.Contains(TargetRestriction.StaticSubCategory),
                "打的目标＝**印刷类别**（模型数据）为人类的角色（卡文原文）");
            Assert.AreEqual("人类", jc036.TargetRules[0].Param, "印刷类别＝人类");

            var e = FindEffect(jc036, "JC036_A_EmbraceHost");
            Assert.IsNotNull(e, "有『获得控制权 + 类别改写』持续效果");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续效果（不是触发）");
            Assert.AreEqual(ZoneScope.AttachTarget, e.Scope, "结附于角色时生效");
            Assert.IsNotNull(e.ControlGain, "声明了持续夺控");
            Assert.AreEqual(ControlGainVictim.AttachedHost, e.ControlGain.Victim, "夺控对象＝结附宿主");
            Assert.IsTrue(e.GrantToHost, "类别改写的落点＝宿主");
            Assert.AreEqual(2, e.ContinuousGrants.Count, "两条授予：移除人类 + 追加吸血鬼");
            Assert.AreEqual("SubCategoryRemove", e.ContinuousGrants[0].Kind, "第一条＝移除子类别");
            Assert.AreEqual("人类", e.ContinuousGrants[0].Value, "移除『人类』");
            Assert.AreEqual("SubCategory", e.ContinuousGrants[1].Kind, "第二条＝追加子类别");
            Assert.AreEqual("吸血鬼", e.ContinuousGrants[1].Value, "追加『吸血鬼』");
        }

        // ==================== ② 夺控 + 类别改写（端到端） ====================

        [Scenario("SCN-JC-ADMIT-036")]
        public void TestEmbrace_夺控并改写类别()
        {
            var game = NewGame();
            var (host, chuyong) = Embrace(game);

            Assert.AreEqual(2, host.OwnerId, "前置：宿主物主＝P2");
            Assert.AreEqual(1, host.ControllerId, "P1 的初拥结附后，**控制权归 P1**");
            Assert.AreEqual(2, host.OwnerId, "物主不变（只是控制者换了）");
            Assert.AreEqual(FirstArea(game), host.ZoneDetailId, "**受控角色所在地区不变**");
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, "仍在争夺区（不因夺控易区）");
            Assert.AreEqual(1, game.EffectEngine.ControlGainCount, "登记了一条持续夺控");

            Assert.IsTrue(host.HasSubCategory("吸血鬼"), "类别改写：获得『吸血鬼』");
            Assert.IsFalse(host.HasSubCategory("人类"), "类别改写：失去『人类』（实例当前类别）");
            Assert.IsTrue(host.HasStaticSubCategory("人类"), "**印刷类别（模型数据）不变**：模板仍含『人类』");
            Assert.IsTrue(chuyong.AttachedTo == host, "结附关系保持");
        }

        // ==================== ③ 初拥离场 ⇒ 控制权归还拥有者 + 类别还原 ====================

        [Scenario("SCN-JC-ADMIT-036")]
        public void TestEmbrace_初拥离场归还控制权并还原类别()
        {
            var game = NewGame();
            var (host, chuyong) = Embrace(game);
            Assert.AreEqual(1, host.ControllerId, "前置：已被 P1 夺控");

            game.CardManager.DestroyInstance(chuyong);   // 初拥被消灭（离开场上）

            Assert.AreEqual(CardZone.Graveyard, chuyong.CurrentZone, "初拥进墓地");
            Assert.AreEqual(2, host.ControllerId, "控制权**归还拥有者**（FAQ 原文：交还给其拥有者）");
            Assert.AreEqual(0, game.EffectEngine.ControlGainCount, "夺控登记已注销");
            Assert.IsTrue(host.HasSubCategory("人类"), "类别改写撤销：『人类』回来");
            Assert.IsFalse(host.HasSubCategory("吸血鬼"), "类别改写撤销：『吸血鬼』消失");
        }

        // ==================== ④ 宿主翻面为暗藏者 ⇒ 初拥被消灭（FAQ 第二条） ====================

        [Scenario("SCN-JC-ADMIT-036")]
        public void TestEmbrace_宿主翻面为暗藏者则初拥被消灭()
        {
            var game = NewGame();
            var (host, chuyong) = Embrace(game);
            Assert.AreEqual(1, host.ControllerId, "前置：已被 P1 夺控");

            host.SetCovert(true);   // 因其他卡牌能力翻面为暗藏者

            Assert.AreEqual(CardZone.Graveyard, chuyong.CurrentZone,
                "FAQ 第二条：被初拥结附的角色翻面为暗藏者 → **初拥被消灭**（通用规则 AttachmentRule）");
            Assert.AreEqual(2, host.ControllerId, "该暗藏者的操控权交还给其拥有者");
            Assert.IsFalse(host.HasSubCategory("吸血鬼"), "改写一并还原");
            Assert.AreEqual(0, game.EffectEngine.ControlGainCount, "夺控登记已注销");
        }

        // ==================== ⑤ 通用规则：对其它「结附于角色」的附属同样生效 ====================

        public void TestEmbrace_通用规则影响其它附属且不误伤地区附属()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var host = game.CardManager.CreateCardInstance(HumanProbe("TS_emb_host2"), 1);
            game.ZoneManager.MoveToArea(host, area, 1);

            // A：结附于**角色**的附属 → 宿主翻面时被消灭
            var onHost = game.CardManager.CreateCardInstance(AttachmentProbe("TS_emb_att_card"), 1);
            Attach(game, host, onHost);

            // B：结附于**地区**的附属（无宿主）→ 不受影响
            var onArea = game.CardManager.CreateCardInstance(AttachmentProbe("TS_emb_att_area"), 1);
            game.ZoneManager.MoveToAttachedZone(onArea, area, 1);
            Assert.IsNull(onArea.AttachedTo, "前置：结附于地区（无宿主）");

            host.SetCovert(true);

            Assert.AreEqual(CardZone.Graveyard, onHost.CurrentZone, "结附于角色的附属被消灭（通用规则，不只 JC036）");
            Assert.AreEqual(CardZone.AttachedZone, onArea.CurrentZone, "结附于地区的附属不受影响");
        }

        // ==================== ⑥ "人类角色"读实例 vs "印刷类别为人类"读模型 ====================

        /// 【B-JC091-1】报障原话：「和初拥复查」——被初拥改写为吸血鬼的角色对 JC091〔人类角色〕不再合法，而〔印刷类别为人类〕仍成立。
        [Scenario("SCN-JC-ADMIT-036")]
        public void TestEmbrace_人类判定按实例而印刷判定按模型()
        {
            var game = NewGame();
            var (host, _) = Embrace(game);
            var jc036 = Load("JC036_chuyong");
            var jc091 = Load("JC091_mousha");
            var e091 = FindEffect(jc091, "JC091_1_DestroyHuman");

            // JC036 自身的结附限制写"**印刷类别**为人类" → 改写后**仍然成立**
            var (printRuleOk, _) = TargetValidity.Check(host, host, jc036.TargetRules[0], null, game.PlayerManager);
            Assert.IsTrue(printRuleOk, "『印刷类别为人类』读模型数据 → 改写后仍成立（故初拥不自毁）");

            // JC091 写的是"人类角色" → 读实例当前类别 → 被改写的吸血鬼**不再是合法目标**
            var (humanRuleOk, reason) = TargetValidity.Check(host, host, e091.Target, null, game.PlayerManager);
            Assert.IsFalse(humanRuleOk, "JC091『目标人类角色』对改写后的角色**不再合法**（用户 2026-09 口径）");
            Assert.AreEqual(TargetLossReason.Illegal, reason, "判为不合法（而非丢失）");

            // 对照：未被改写的人类角色仍然合法
            var plain = game.CardManager.CreateCardInstance(HumanProbe("TS_emb_plain"), 1);
            game.ZoneManager.MoveToArea(plain, FirstArea(game), 1);
            var (plainOk, _) = TargetValidity.Check(host, plain, e091.Target, null, game.PlayerManager);
            Assert.IsTrue(plainOk, "对照：普通人类角色仍可被 JC091 指定");
            // JC015/JC019 的"非人类"同口径（实例当前类别）→ 改写后的吸血鬼**合法**
            // 【2026-10-18】JC015 已移除卡级 TargetRules（它是"打出目标"字段），
            // 精筛改由**激活目标** `EffectData.Target.Restrictions` 声明 ⇒ 断言改读该处。
            var jc015 = Load("JC015_qumoren");
            Assert.IsTrue(FindEffect(jc015, "JC015_QuMoRen_Activate").Target
                    .Restrictions.Contains(TargetRestriction.NotCurrentSubCategory),
                "JC015『非人类』改为实例口径（NotCurrentSubCategory）");
            var jc019 = Load("JC019_mierdundezhenmoqiang");
            Assert.IsTrue(FindEffect(jc019, "JC019_1_GrantBlackBladeAndAbility").GrantedAbility.Target
                    .Restrictions.Contains(TargetRestriction.NotCurrentSubCategory),
                "JC019 授予能力的『非人类』同样改为实例口径");

            var notHumanOnly = new Array<TargetRestriction> { TargetRestriction.NotCurrentSubCategory };
            var plainHuman = game.CardManager.CreateCardInstance(HumanProbe("TS_emb_plain2"), 1);
            game.ZoneManager.MoveToArea(plainHuman, FirstArea(game), 1);
            Assert.IsTrue(TargetValidity.CheckRestrictions(notHumanOnly, "人类", host, 2, game.PlayerManager),
                "被改写的角色满足『非人类』（实例当前类别已无人类）");
            Assert.IsFalse(TargetValidity.CheckRestrictions(notHumanOnly, "人类", plainHuman, 2, game.PlayerManager),
                "对照：普通人类角色不满足『非人类』");
        }

        // ==================== ⑦ 快照投影：被改写掉的类别必须下行 ====================

        public void TestEmbrace_快照投影含被改写类别()
        {
            var game = NewGame();
            var (host, _) = Embrace(game);

            var r = ZoneManager.ProjectCard(host, host.CurrentZone, host.ControllerId);
            Assert.IsTrue(r.RemovedSubCategories.Contains("人类"), "投影：被改写掉的『人类』随快照下行");
            Assert.IsTrue(r.SubCategories.Contains("吸血鬼"), "投影：当前类别含『吸血鬼』");
            Assert.IsFalse(r.SubCategories.Contains("人类"), "投影：当前类别不含『人类』");
            Assert.AreEqual(1, r.ControllerId, "投影：控制者＝P1（夺控随快照下行）");

            // 客户端重建：模板固有 ∪ 快照 − 被改写掉的 → 与服务端同解
            var client = new CardInstance(host.PlayerTemplate, "client_emb_host");
            client.RestoreProjectedState(new List<StaticKind>(), r.SubCategories, r.RemovedSubCategories,
                r.GrantedKeywords, r.GrantedIcons, r.GrantedAttributes, 0, 0);
            Assert.IsFalse(client.HasSubCategory("人类"), "客户端：不再具有『人类』（否则两端判定分叉）");
            Assert.IsTrue(client.HasSubCategory("吸血鬼"), "客户端：具有『吸血鬼』");
            Assert.IsTrue(client.HasStaticSubCategory("人类"), "客户端：印刷类别仍为『人类』（模型数据）");
        }

        // ==================== ⑧ 无宿主不夺控 ====================

        public void TestEmbrace_无宿主不夺控()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var chuyong = game.CardManager.CreateCardInstance(Load("JC036_chuyong"), 1);
            game.ZoneManager.MoveToAttachedZone(chuyong, area, 1);   // 未结附于角色（无宿主）
            game.EffectEngine.RegisterPersistent(chuyong);

            Assert.IsNull(chuyong.AttachedTo, "前置：确实没有宿主");
            Assert.AreEqual(0, game.EffectEngine.ControlGainCount, "无宿主 → 不夺控（fail-closed）");
        }

        // ==================== ⑨ 【B-JC036-1】多个初拥同时结附 ====================

        /// <summary>
        /// 【B-JC036-1】报障原话：「类别被改为非人类还没测试（**多个初拥互相抢**）」。
        ///
        /// 两个不同控制者的初拥同时结附同一宿主时的确定语义（2026-11 实测行为）：
        ///  ① 控制权归**最后登记**的那个初拥的控制者（`ControlGain` 每次登记都 `ChangeController` 一次），
        ///     两条夺控**各自在册**（`ControlGainCount == 2`）；
        ///  ② 类别改写是**加权授予**，不是布尔覆盖：注销其中一个初拥，『吸血鬼』仍在（另一个还在授予），
        ///     只有最后一个注销时才还原（否则"两个初拥 ⇒ 撤一个就变回人类"是错的）；
        ///  ③ 每次注销都把控制权归还**拥有者**，全部注销后回到物主、类别完全还原。
        ///
        /// ⚠ 未定语义（不在本用例断言）：注销**中间那个**初拥后，是否应由"仍在本场的另一个初拥"重新夺控。
        /// 实测是直接归还拥有者（不重算剩余夺控）；该点已交用户裁定，定稿后再补判据。
        /// </summary>
        public void TestEmbrace_多个初拥_最后登记者夺控且类别只改写一次()
        {
            var game = NewGame();
            var (host, a) = Embrace(game);                                           // P1 的初拥
            Assert.AreEqual(1, host.ControllerId, "前置：P1 的初拥已夺控");

            var b = game.CardManager.CreateCardInstance(Load("JC036_chuyong"), 2);   // P2 的初拥
            Attach(game, host, b);

            Assert.AreEqual(2, host.ControllerId, "① 控制权归**最后登记**的初拥的控制者（P2）");
            Assert.AreEqual(2, game.EffectEngine.ControlGainCount, "两条夺控各自在册（不是只留最后一条）");
            Assert.AreEqual(2, host.AttachedCards.Count, "两个初拥都结附在宿主上");
            Assert.IsTrue(host.HasSubCategory("吸血鬼"), "类别已改写为吸血鬼");
            Assert.IsFalse(host.HasSubCategory("人类"), "人类已抹掉");
            Assert.AreEqual(2, host.OwnerId, "物主始终不变");

            game.CardManager.DestroyInstance(b);
            Assert.AreEqual(1, game.EffectEngine.ControlGainCount, "注销一个 ⇒ 只剩一条夺控");
            Assert.IsTrue(host.HasSubCategory("吸血鬼"),
                "② 还剩一个初拥 ⇒ 『吸血鬼』必须仍在（撤一个就还原＝把加权授予写成了布尔覆盖）");
            Assert.IsFalse(host.HasSubCategory("人类"), "还剩一个初拥 ⇒ 人类仍被抹掉");
            Assert.AreEqual(2, host.ControllerId, "③ 注销时归还拥有者");

            game.CardManager.DestroyInstance(a);
            Assert.AreEqual(0, game.EffectEngine.ControlGainCount, "两条都注销");
            Assert.AreEqual(2, host.ControllerId, "控制权最终在物主手上");
            Assert.IsTrue(host.HasSubCategory("人类"), "类别完全还原：人类回来");
            Assert.IsFalse(host.HasSubCategory("吸血鬼"), "类别完全还原：吸血鬼消失");
        }

        // ==================== ③ 打出阶段的目标判定（2026-11-27 用户口径） ====================
        //
        // 用户口径：「**JZ036 血祭**以角色上的附属为目标打出，然后直接牺牲角色（该附属的宿主），
        // 依然需要能正常打出，只是打出不会有任何效果」＋「打出时只要能付费/选择目标，效果就能进堆叠，
        // 后续处理失效会有目标系统兜底」＋「选目标时就要生成目标的**版本号快照**，结算时判丢失」。
        //
        // ⚠ 2026-11-27 用户更正：这一串报障里的卡号是 **JZ036**（血祭），不是 JC036（初拥）。
        //   `MapInstanceToTargetKind` 的互斥映射**本来就是对的**（血祭的 `TargetRules` 自带 Attachment），
        //   曾按误报加的"附属代理宿主"已回退（见 `TestEmbrace_不以角色上的附属为目标`）。
        // 真正要修的是系统层两处：
        //  ① 入堆叠前再判一次 `IsLegalPlayTarget`，豁免只枚举了两条代价通道（`extraSacrifice`／
        //     `extraRevealCards`）⇒ 目标在支付代价期间离场（牺牲宿主带走附属）就整张牌打不出；
        //  ② D16 的目标版本号登记点在 `StackManager.Push`（＝入堆叠那一刻，代价已付完）⇒ 记下的是
        //     "已经变过"的版本 ⇒ 结算比对恒等 ⇒ 丢失目标永远判不出来（效果照常生效）。

        private const string JzDir = "res://Cards/Data/PlayerCards/JZ/";

        private static PlayerCardData LoadJz(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(JzDir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static void EnterAction(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = playerId;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.EnterPhase(playerId == 1
                ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
        }

        private static void Asset(GameInitializer game, string uid, int playerId, CardColor color)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "资产_" + uid, Cost = 0,
                CategoryFlag = CardCategory.None, Defense = -1,
            };
            tmpl.Colors.Add(color);
            tmpl._effectsInjected = true;
            game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(tmpl, playerId), playerId);
        }

        /// <summary>
        /// 【2026-11-27 更正·用户裁定】"以角色上的附属为目标"指的是 **JZ036 血祭**
        /// （`TargetRules` 本身就含 `Attachment`），**不是** JC036 初拥。
        /// 初拥卡文是"目标**角色**"⇒ 附属不是角色 ⇒ 不合法才是正确行为。
        ///
        /// 这条留作**反例锚点**：曾按误报给 `IsLegalPlayTarget` 加过"结附于卡的附属 ⇒ 拿宿主参与判定"
        /// 的代理，效果是让所有"目标角色"的卡都能指定"角色身上的附属"（与卡文相反）——已回退。
        /// 负例：把那段代理加回来 ⇒ 本用例第一条断言红。
        /// </summary>
        public void TestEmbrace_不以角色上的附属为目标()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var host = game.CardManager.CreateCardInstance(HumanProbe("emb_c1_host"), 2);
            game.ZoneManager.MoveToArea(host, area, 2);
            var att = game.CardManager.CreateCardInstance(AttachmentProbe("emb_c1_att"), 1);
            Attach(game, host, att);

            var jc = game.CardManager.CreateCardInstance(Load("JC036_chuyong"), 1);
            game.ZoneManager.MoveToHand(jc, 1);

            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(jc, att),
                "★JC036 的目标是『角色』：附属不是角色，不得因为『它结附在角色上』被放行");
            Assert.AreEqual(TargetKind.Attachment, CardManager.MapInstanceToTargetKind(att),
                "粗筛映射照旧（附属就是附属）");
            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(jc, host),
                "对照组：以宿主本身（角色）为目标本来就合法");
        }

        /// <summary>
        /// 【2026-11-27 用户口径·JZ036 血祭】"以角色上的附属为目标打出，然后直接牺牲角色（宿主），
        /// 依然要能正常打出，只是打出不会有任何效果"＋"选目标时就要生成目标的**版本号快照**，
        /// 结算时判丢失"。
        ///
        /// 场景：A 是角色、B 结附于 A；血祭以 **B** 为目标，额外费用 `SacrificeMany` 牺牲 A ⇒ B 被 D49 带走。
        /// 三个断言面：
        ///  ① 打出必须成功入堆（旧实现：付费后再判一次 `IsLegalPlayTarget` ⇒ B 已离场 ⇒ 整张牌打不出）；
        ///  ② 条目的 `TargetVersionId` ＝**选目标那一刻**的版本（旧实现：Push 才登记 ⇒ 记成"已变过"的值）；
        ///  ③ 结算判丢失、无任何效果（地区上不得出现时间标志）。
        ///
        /// 负例：把入堆前的放行判据改回"付费后再判一次" ⇒ ① 红；去掉 `PlayCard` 里的版本号预置 ⇒ ② 红。
        /// </summary>
        public void TestEmbrace_JZ036以角色上的附属为目标并牺牲宿主()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var host = game.CardManager.CreateCardInstance(HumanProbe("emb_c2_host"), 1);
            game.ZoneManager.MoveToArea(host, area, 1);
            var att = game.CardManager.CreateCardInstance(AttachmentProbe("emb_c2_att"), 1);
            Attach(game, host, att);
            int verAtSelection = att.VersionId;

            var blood = game.CardManager.CreateCardInstance(LoadJz("JZ036_xueji"), 1);
            game.ZoneManager.MoveToHand(blood, 1);

            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(blood, att),
                "前置：血祭的 TargetRules 本来就含『附属』⇒ 以角色上的附属为目标合法");

            EnterAction(game);
            Asset(game, "emb_c2_loy1", 1, CardColor.Red);     // 血祭：红忠诚 1、费用 1
            game.PlayerManager.GrantTemporaryMana(1, 20);

            Assert.IsTrue(game.TurnManager.PlayCard(1, blood.UID, null, att.UID,
                    extraRevealUids: new List<string> { host.UID }),
                "★牺牲宿主（＝目标随之离场）后仍必须入堆叠");
            Assert.AreEqual(CardZone.Stack, blood.CurrentZone, "已进堆叠");
            Assert.AreEqual(CardZone.Graveyard, host.CurrentZone, "代价：宿主已牺牲");
            Assert.AreEqual(CardZone.Graveyard, att.CurrentZone, "宿主离场带走附属（目标此刻已失效）");
            Assert.IsTrue(att.VersionId != verAtSelection,
                $"前置：代价确实改了目标版本号（{verAtSelection} → {att.VersionId}）");

            var entry = game.StackManager.Entries[game.StackManager.Entries.Count - 1];
            Assert.AreEqual(att.UID, entry.TargetCardUid, "前置：条目锁定的目标＝附属 B");
            Assert.AreEqual(verAtSelection, entry.TargetVersionId,
                "★入堆条目带的是『选目标时』的版本号，不是『入堆时』（后者已被代价改过 ⇒ 丢失判不出来）");

            JzWmFixture.Settle(game);
            Assert.IsTrue(entry.TargetWasLost, "★结算必须判『目标丢失』");
            Assert.AreEqual(CardZone.Graveyard, blood.CurrentZone,
                "目标丢失 ⇒ 本条不结算、事务卡送墓（无任何效果）");
            Assert.AreEqual(0, game.AreaManager.GetAreaCounter(area, AreaManager.TimeMarkName),
                "★不得在该地区上放时间标志（效果确实没生效）");
        }
    }
}
