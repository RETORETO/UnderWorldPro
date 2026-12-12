using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【LC 卡效果·批 B4】2026-11-07。
    ///
    /// 本批第一件是「**墓地行动**」（LC026③）：在这之前引擎里"从非场上区域发动激活能力"**只有手牌**一条
    /// （K27 的 `Scope=HandZone`）。新增通道的关键是**别把权威门禁重写一遍**：
    /// `EffectEngine.ActivateAbility` 的第 0.8 步 `IsEffectActiveInZone` **本来就认** `Graveyard`
    /// （注释里明确写着"此前只靠候选/UI 约束，如墓地里发动的角色能力不会被拒"），
    /// 所以只需补两处**候选侧**：`GetEligibleAbilities` 的扫描来源 ＋ View 的双击入口。
    ///
    /// 覆盖：
    ///  · 结构：`Scope=Graveyard` ＋ 数字费用 1 ＋ 代价「横置一个名为无知路人的本方角色」＋ 动作回手；
    ///  · 候选：墓地里声明过墓地生效区的卡**进入**候选（未声明的**不进入**）；
    ///  · 代价：无知路人已横置 ⇒ 无候选 ⇒ 不可发动；
    ///  · 端到端：激活 → 代价横置 ＋ 本卡回手。
    /// </summary>
    public class LCCardBatchB4Tests : TestRunner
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

        private static PlayerCardData Probe(string uid, string cardName, CardCategory cat = CardCategory.Character,
            int cost = 1, int defense = 3, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName,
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

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        /// <summary>给玩家铺若干资产（费用来源）。</summary>
        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var tpl = Probe($"T_b4_asset_{playerId}_{i}", "资产", CardCategory.Attachment, 0, -1);
                // 全色域 ⇒ 同时满足**费用来源**与**忠诚需求**（否则会被"忠诚不足"挡在打出之前）
                foreach (CardColor c in System.Enum.GetValues<CardColor>()) tpl.Colors.Add(c);
                foreach (MagicDomain dm in System.Enum.GetValues<MagicDomain>()) tpl.MagicDomains.Add(dm);
                var asset = game.CardManager.CreateCardInstance(tpl, playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        /// <summary>推进到自己的行动步骤且持优先权、堆叠为空（"行动"类/打出类的前置）。</summary>
        private static void AdvanceToMyActionStep(GameInitializer game, int playerId = 1, int maxPasses = 120)
        {
            for (int i = 0; i < maxPasses; i++)
            {
                bool ready = (game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionFirst
                              || game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionSecond)
                             && game.TurnManager.PriorityPlayerId == playerId
                             && game.StackManager.IsEmpty;
                if (ready) return;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            }
        }

        /// <summary>把堆叠跑空（触发入堆叠后靠 Pass 推进）。</summary>
        private static void Drain(GameInitializer game)
        {
            for (int i = 0; i < 80 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① LC026③ 结构与候选 ====================

        /// <summary>
        /// LC026③：`Scope=Graveyard` ＋ 行动1 ＋ 代价「横置一个名为无知路人的**本方**角色」＋ 自身回手。
        /// ★负例：把 `Scope` 写回缺省（Specified→附属默认 AttachTarget）时，"墓地中也生效"两条会红。
        /// </summary>
        public void TestLC026_3_结构_墓地行动()
        {
            var tmpl = Load("LC026_moluotuofujiweijiu");
            var e = Find(tmpl, "LC026_3_GraveyardActionReturnToHand");
            Assert.IsNotNull(e, "应有『墓地行动1，横置一个名为无知路人的本方角色：将本卡从墓地移回手中』");

            Assert.AreEqual(ZoneScope.Graveyard, e.Scope,
                "『**墓地**行动』⇒ 生效区必须是墓地（缺省会是附属的 AttachTarget ⇒ 在墓地永远不生效）");
            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing, "附属的激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "卡文『**行动**1』");
            Assert.AreEqual(1, e.Cost, "卡文数字费用 1");

            Assert.IsNotNull(e.CardCost, "『横置一个名为无知路人的本方角色』⇒ 牌作代价");
            Assert.AreEqual("本方正面角色", e.CardCost.FromZone, "代价只接受本方正面角色");
            Assert.AreEqual("名称:无知路人", e.CardCost.Filter,
                "『**名为**无知路人』⇒ 精确卡名（`卡名:` 才是包含匹配）");
            Assert.IsTrue(e.CardCost.UntappedOnly, "已横置的角色不能当代价");
            Assert.IsFalse(e.CardCost.LocalZoneOnly,
                "**不能**限本地区：来源卡在墓地时 `ZoneDetailId` 为空，限了会恒无候选");
            Assert.AreEqual(ActionVerb.Tap, e.CardCost.CostAction.Verb, "代价动作＝横置");

            Assert.AreEqual(1, e.Actions.Count, "一个动作");
            Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[0].Verb, "『移回你的手中』");
            Assert.AreEqual("自身", e.Actions[0].Args[0], "移动的是本卡自己");
            Assert.AreEqual("手牌", e.Actions[0].Args[1], "去向＝手牌");
        }

        /// <summary>
        /// 候选扫描：墓地里的 LC026 **进入**候选；没声明墓地生效区的墓地卡**不进入**。
        /// ★负例：去掉 `GetEligibleAbilities` 里的墓地分支 ⇒ 第一条红；把扫描放宽成"整个墓地"⇒ 第二条红。
        /// </summary>
        public void TestLC026_3_候选_只收声明过墓地生效区的卡()
        {
            var game = NewGame();
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;

            var mol = game.CardManager.CreateCardInstance(Load("LC026_moluotuofujiweijiu"), 1);
            game.ZoneManager.MoveToGraveyard(mol, 1);

            // 一张**没有**墓地行动能力的普通角色卡，也放进同一个墓地
            var plain = game.CardManager.CreateCardInstance(Probe("T_b4_plain", "普通角色"), 1);
            game.ZoneManager.MoveToGraveyard(plain, 1);

            Assert.IsTrue(ActivateEligibility.HasGraveyardScopedActivation(mol),
                "LC026 声明了 `Scope=Graveyard` 的激活能力 ⇒ 属于『墓地行动』卡");
            Assert.IsFalse(ActivateEligibility.HasGraveyardScopedActivation(plain),
                "普通角色卡没有墓地行动能力（不该因为「在墓地」就变成可发动）");
            Assert.IsTrue(ActivateEligibility.IsDoubleClickActivationSource(mol),
                "View 的双击入口必须认墓地行动（否则玩家在墓地界面点不动这张卡）");
            Assert.IsFalse(ActivateEligibility.IsDoubleClickActivationSource(plain), "同上，普通卡不可双击发动");

        }

        /// <summary>
        /// 代价候选：无知路人**已横置** ⇒ CARDCOST 无候选 ⇒ 不可发动（不付出代价就能白拿回来是错的）。
        /// ★负例：把 `UntappedOnly` 关掉 ⇒ 本用例红（横置的也能当代价）。
        /// </summary>
        [Scenario("SCN-LC026-ADMISSION-8BA5748013") ]
        public void TestLC026_3_代价_已横置的无知路人不可用()
        {
            var game = NewGame();
            string area = FirstArea(game);
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;

            game.PlayerManager.GrantTemporaryMana(1, 3);   // 卡文要求 1 费；测试环境没有资产区，用临时费用给足

            var mol = game.CardManager.CreateCardInstance(Load("LC026_moluotuofujiweijiu"), 1);
            game.ZoneManager.MoveToGraveyard(mol, 1);
            var e = Find(mol.PlayerTemplate, "LC026_3_GraveyardActionReturnToHand");
            Assert.IsNotNull(e, "前置：墓地行动效果存在");

            var walker = OnField(game, Probe("T_b4_walker", "无知路人"), 1, area);

            bool okBefore = ActivateEligibility.CheckActivateEffect(mol, e, game.TurnManager, game.PlayerManager,
                game.CardManager, out string why);
            Assert.IsTrue(okBefore, "前置：无知路人未横置时**可以**发动；实际原因=" + (why ?? "(无)"));

            walker.SetTapped(true);

            bool okAfter = ActivateEligibility.CanActivateEffect(mol, e, game.TurnManager, game.PlayerManager,
                game.CardManager);
            Assert.IsFalse(okAfter, "无知路人已横置 ⇒ 没有合法代价候选 ⇒ **不可发动**（★关掉 UntappedOnly 时这里会红）");
        }

        /// <summary>
        /// 端到端：从墓地发动 → 无知路人被横置、付 1 费、本卡回手。
        /// ★负例：`Scope` 写回缺省时权威门禁（第 0.8 步 `IsEffectActiveInZone`）会直接拒绝 ⇒ 堆叠为空。
        /// </summary>
        [Scenario("SCN-LC026-ADMISSION-5A860186CA") ]
        public void TestLC026_3_行为_从墓地发动并回手()
        {
            var game = NewGame();
            string area = FirstArea(game);
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;

            game.PlayerManager.GrantTemporaryMana(1, 3);   // 同上：测试环境没有资产区

            var mol = game.CardManager.CreateCardInstance(Load("LC026_moluotuofujiweijiu"), 1);
            game.ZoneManager.MoveToGraveyard(mol, 1);
            var e = Find(mol.PlayerTemplate, "LC026_3_GraveyardActionReturnToHand");

            var walker = OnField(game, Probe("T_b4_walker2", "无知路人"), 1, area);
            var bystander = OnField(game, Probe("T_b4_other", "路人甲乙"), 1, area);

            Assert.AreEqual(CardZone.Graveyard, mol.CurrentZone, "前置：本卡在墓地");
            Assert.IsFalse(walker.IsTapped, "前置：无知路人未横置");

            // **候选枚举**里必须真的出现这张墓地卡（`GetEligibleAbilities` 的扫描来源）。
            // ★负例：去掉 `GetEligibleAbilities` 的墓地分支 ⇒ 这里红 ⇒ 玩家在 UI 上根本看不到这张卡可发动。
            var eligible = ActivateEligibility.GetEligibleAbilities(1, game.TurnManager, game.PlayerManager,
                game.CardManager);
            bool inCandidates = false;
            foreach (var (src, ability) in eligible)
                if (ReferenceEquals(src, mol) && ability != null
                    && ability.EffectId == "LC026_3_GraveyardActionReturnToHand") inCandidates = true;
            Assert.IsTrue(inCandidates, "墓地里的 LC026 必须出现在**可发动候选**里");
            int handBefore = game.TurnManager.GetHandOf(1).Count;
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            game.PlayerActionService.ActivateAbility(mol, e, null);

            Assert.IsFalse(game.StackManager.IsEmpty,
                "**激活成功并入堆叠**（★Scope 不是 Graveyard 时会被生效区门禁拒绝、堆叠为空）");
            Assert.IsTrue(walker.IsTapped, "代价：无知路人被横置");
            Assert.IsFalse(bystander.IsTapped, "同名以外的角色不受影响");
            Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "支付 1 费");

            for (int i = 0; i < 4 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.AreEqual(CardZone.Hand, mol.CurrentZone, "结算后本卡从墓地回到手中");
            Assert.AreEqual(handBefore + 1, game.TurnManager.GetHandOf(1).Count, "手牌 +1");
        }

        // ==================== ② LC002③ 创伤袭击 ====================

        /// <summary>
        /// LC002③「创伤袭击1」：与 `Strike(1)` 同构，唯一差别是**造成创伤**。
        /// ★负例：改成普通 `Strike(1)`（第二参数缺省）时，行为用例的"只有创伤、没有伤害"会红。
        /// </summary>
        public void TestLC002_3_结构_创伤袭击()
        {
            var tmpl = Load("LC002_chenganguohuangque");
            var e = Find(tmpl, "LC002_3_TraumaStrike1");
            Assert.IsNotNull(e, "应有『创伤袭击1』");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing, "袭击＝现身进场时触发");
            Assert.IsTrue(e.IsStrike, "必须标 `IsStrike`（收集阶段按袭击逐来源收集）");
            Assert.AreEqual(1, e.StrikeAmount, "数值 1");

            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "袭击只打角色（不含附属/暗藏者）");
            Assert.IsTrue(e.Target.IsLocalZone, "同地区");
            Assert.IsTrue(e.Target.CanTargetSelf, "袭击可指定自身（与 `Strike` 同口径）");

            Assert.AreEqual(1, e.Actions.Count);
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[0].Verb);
            Assert.AreEqual("1", e.Actions[0].Args[0], "数值 1（**不是**两段：袭击1 + 额外1创伤 那种读法已否）");
            Assert.AreEqual("创伤", e.Actions[0].Args[1],
                "★『创伤袭击』＝造成**创伤**而不是普通伤害（用户 2026-11-07 口径）");
        }

        /// <summary>
        /// LC002③ 行为：结算后目标**只有创伤、没有伤害**。
        /// ★负例：换成普通 `Strike(1)` ⇒「目标受到 1 点**伤害**」+「创伤为 0」两条一起红。
        /// </summary>
        [Scenario("SCN-LC002-ADMISSION-9DBDDB85EF") ]
        public void TestLC002_3_行为_造成创伤而非伤害()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var self = OnField(game, Probe("T_b4_striker", "程安国", CardCategory.Character, 4, 3), 1, area);
            var victim = OnField(game, Probe("T_b4_victim", "受害者", CardCategory.Character, 1, 5), 1, area);

            var e = Find(Load("LC002_chenganguohuangque"), "LC002_3_TraumaStrike1");
            Assert.IsNotNull(e, "前置：创伤袭击效果存在");

            EffectEngine.Instance.ResolveEffect(e, self, victim);

            Assert.AreEqual(1, victim.Trauma, "目标获得 1 点**创伤**");
            Assert.AreEqual(0, victim.Damage,
                "**没有普通伤害**（★换成普通 `Strike(1)` 时这里会红：伤害 1、创伤 0）");
        }

        // ==================== ③ LC009 辟邪十字架 ====================

        /// <summary>
        /// LC009 结构：① 条件式减费（`ConditionalDiscount`，"若结附目标是僧侣则 -2"）
        /// ② 宿主死亡触发（`EventCardIsAttachHost`，**不是** `EventCardMustBeSelf`）
        /// ③ 动作链：可选牺牲本卡 → 移到**死亡地** → 横置。
        ///
        /// ★负例方向：把 `EventCardIsAttachHost` 换成 `EventCardMustBeSelf` ⇒ 宿主死时本卡自己没死
        ///   （它被连带带走，但那次死亡的事件卡是它自己）⇒ 触发根本不收集，行为用例红；
        ///   把第 5 参从 `"死亡地"` 改成缺省 ⇒ 复活时推不出落点 ⇒「回到原地区」红。
        /// </summary>
        public void TestLC009_结构_条件减费与宿主死亡复活()
        {
            var tmpl = Load("LC009_bixieshizijia");

            Assert.IsNotNull(tmpl.ExtraCost, "『额外费用：若结附的目标是僧侣角色，则费用减少2』");
            Assert.AreEqual(ExtraCostKind.ConditionalDiscount, tmpl.ExtraCost.Kind,
                "★条件式**减**费（不是「必须支付」的额外费用）");
            Assert.AreEqual("僧侣", tmpl.ExtraCost.ConditionSubCategory, "条件＝目标具『僧侣』子类别");
            Assert.AreEqual(2, tmpl.ExtraCost.DiscountAmount, "减 2 费");
            Assert.IsFalse(tmpl.ExtraCost.Mandatory,
                "『若…则减』⇒ 目标不是僧侣也**照样能打出**（全额支付），不能阻塞");

            var e = Find(tmpl, "LC009_2_HostDiedRevive");
            Assert.IsNotNull(e, "应有『当受此结附的角色死亡时…』触发");
            Assert.AreEqual(EffectTiming.OnCardDied, e.Timing, "死亡时机");
            Assert.IsTrue(e.EventCardIsAttachHost,
                "★事件卡＝**结附宿主**（卡文主语是『受此结附的角色』）");
            Assert.IsFalse(e.EventCardMustBeSelf,
                "**不能**写成『死亡触发』＝本卡自己死（那是另一套语义）");
            Assert.IsTrue(e.TargetIsEventCard, "作用对象就是那个死掉的宿主");
            Assert.IsFalse(e.Forced, "『你可以…』⇒ 非强制（排序窗可放弃）");

            Assert.IsTrue(e.Condition.AskBranch, "R20：回场意愿");
            Assert.IsTrue(e.Condition.AskPrompt.Contains("移回场上"));
            Assert.AreEqual(2, e.Actions.Count, "R20：回场 → 横置，不再牺牲");
            Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[0].Verb);
            Assert.AreEqual("争夺区", e.Actions[0].Args[1]);
            Assert.AreEqual("死亡前控制者", e.Actions[0].Args[3]);
            Assert.AreEqual("死亡地", e.Actions[0].Args[4]);
            Assert.AreEqual(ActionVerb.Tap, e.Actions[1].Verb);
            Assert.IsTrue(e.Actions[1].ThenDependent, "回场成功后横置");
        }

        /// <summary>
        /// LC009行为（R20）：僧侣宿主死亡 → 回场意愿 → 选是后宿主回原地区并横置；附属已随宿主离场。
        ///
        /// 全程用 `PendingGateway.SuspendEffectMode` 让意愿窗真挂起，按SelectedIndices协议显式回答，
        /// 是/否分别核对结果，避免自动应答掩盖时序。
        /// </summary>
        public void TestLC009_行为_选是回场到死亡地并横置()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var gw = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true, SuspendEffectMode = true });

            var monk = OnField(game, Probe("T_b4_monk", "僧侣甲", CardCategory.Character, 2, 3, "僧侣"), 1, area);

            var cross = game.CardManager.CreateCardInstance(Load("LC009_bixieshizijia"), 1);
            cross.IsAttached = true;
            cross.AttachedTo = monk;
            monk.AttachedCards.Add(cross);
            game.ZoneManager.MoveToAttachedZone(cross, area, 1);
            game.EffectEngine.RegisterPersistent(cross);

            // 宿主死亡（连带把附属带走）
            game.CardManager.ResolveDeath(monk, CardManager.DeathCause.Destroy);
            Drain(game);

            Assert.IsTrue(gw.PendingCount >= 1,
                "宿主死亡后必须弹出『是否将该角色移回场上』0/1 窗（★触发没收集时这里红）");

            gw.AnswerModeAt(0, 0);   // R20：选是
            Drain(game);

            Assert.AreEqual(CardZone.AreaZone, monk.CurrentZone, "宿主被移回场上");
            Assert.AreEqual(area, monk.ZoneDetailId,
                "★回到**它之前所在的地区**（死亡地快照；改回缺省落点时这里会红）");
            Assert.IsTrue(monk.IsTapped, "回场后**横置**");
            Assert.AreEqual(CardZone.Graveyard, cross.CurrentZone, "附属随宿主离场已在墓地；回场不再支付牺牲");
        }

        /// <summary>
        /// LC009行为反向（R20）：同样场面下选否，宿主留在墓地。
        /// 这是回场意愿的拒绝分支，保留与选是结果的独立对照。
        /// </summary>
        public void TestLC009_行为_选否不复活()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var gw = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true, SuspendEffectMode = true });

            var monk = OnField(game, Probe("T_b4_monk2", "僧侣乙", CardCategory.Character, 2, 3, "僧侣"), 1, area);

            var cross = game.CardManager.CreateCardInstance(Load("LC009_bixieshizijia"), 1);
            cross.IsAttached = true;
            cross.AttachedTo = monk;
            monk.AttachedCards.Add(cross);
            game.ZoneManager.MoveToAttachedZone(cross, area, 1);
            game.EffectEngine.RegisterPersistent(cross);

            game.CardManager.ResolveDeath(monk, CardManager.DeathCause.Destroy);
            Drain(game);

            Assert.IsTrue(gw.PendingCount >= 1, "前置：弹了『是否回场』窗");
            gw.AnswerModeAt(0, 1);   // R20：选否
            Drain(game);

            Assert.AreEqual(CardZone.Graveyard, monk.CurrentZone,
                "R20：选否，宿主留在墓地");
        }

        /// <summary>
        /// LC009① 条件式减费的实际效力（端到端）：目标具『僧侣』⇒ 减 2；不具 ⇒ 减 0。
        /// 直接调 `TurnManager.PlayCard`，用 `Grp` 的可用费用断言"到底扣了多少"。
        /// ★负例：把 `ConditionSubCategory` 清空（＝恒减）⇒ 第二条红；把 `DiscountAmount` 改 0 ⇒ 第一条红。
        /// </summary>
        [Scenario("SCN-LC009-ADMISSION-6B0B78C7C8") ]
        public void TestLC009_1_行为_僧侣目标减2费非僧侣不减()
        {
            // —— 僧侣目标：应减 2 ——
            {
                var game = NewGame();
                string area = FirstArea(game);
                AdvanceToMyActionStep(game);
                GiveAssets(game, 1, 6);
                game.PlayerManager.ClearTemporaryMana(1);   // 临时费用会先被花掉，干扰"实付"计量 ⇒ 先清空
                var monk = OnField(game, Probe("T_b4_monk3", "僧侣丙", CardCategory.Character, 2, 3, "僧侣"), 1, area);
                var cross = game.CardManager.CreateCardInstance(Load("LC009_bixieshizijia"), 1);
                game.ZoneManager.MoveToHand(cross, 1);

                int before = game.PlayerManager.GetAvailableMana(1);
                bool ok = game.TurnManager.PlayCard(1, cross.UID, targetCardUid: monk.UID);
                Assert.IsTrue(ok, "前置：打到僧侣身上应成功");
                int paid = before - game.PlayerManager.GetAvailableMana(1);
                Assert.AreEqual(0, paid,
                    $"印刷费用 2，目标为僧侣 ⇒ 实付 0（减 2）；实际付了 {paid}");
            }

            // —— 非僧侣目标：全额 ——
            {
                var game = NewGame();
                string area = FirstArea(game);
                AdvanceToMyActionStep(game);
                GiveAssets(game, 1, 6);
                game.PlayerManager.ClearTemporaryMana(1);
                var soldier = OnField(game, Probe("T_b4_soldier", "士兵", CardCategory.Character, 2, 3, "人类"), 1, area);
                var cross = game.CardManager.CreateCardInstance(Load("LC009_bixieshizijia"), 1);
                game.ZoneManager.MoveToHand(cross, 1);

                int before = game.PlayerManager.GetAvailableMana(1);
                bool ok = game.TurnManager.PlayCard(1, cross.UID, targetCardUid: soldier.UID);
                Assert.IsTrue(ok, "前置：打到非僧侣身上也应成功（『若…则减』不阻塞）");
                int paid = before - game.PlayerManager.GetAvailableMana(1);
                Assert.AreEqual(2, paid,
                    $"★目标不是僧侣 ⇒ **全额 2 费**（写成无条件减费时这里会是 0）；实际付了 {paid}");
            }
        }

        // ==================== ④ LC014 米达伦：先兆 / 准备步骤 / 防止圣贤伤害 ====================

        private static EffectData OmenEffect()
            => Find(Load("LC014_midalun"), "LC014_3_4_OmenPreventDamage");

        /// <summary>造一张【圣贤】组织的目标角色（卡文「目标【圣贤】角色」）。</summary>
        private static CardInstance Sage(GameInitializer game, string uid, int pid, string area, bool isSage = true)
        {
            var tpl = Probe(uid, isSage ? "圣贤甲" : "普通人", CardCategory.Character, 2, 4);
            if (isSage) tpl.Organization = "圣贤";
            return OnField(game, tpl, pid, area);
        }

        /// <summary>把局面摆成「准备步骤 + 玩家1持优先权 + 费用充足 + 手上有本卡」。</summary>
        private static (GameInitializer game, string area, CardInstance omen, CardInstance sage, EffectData e)
            OmenScene(bool prepare = true)
        {
            var game = NewGame();
            string area = FirstArea(game);
            game.TurnManager.CurrentPhase = prepare
                ? global::TurnManager.TurnPhase.StartPrepare
                : global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 10);
            var omen = game.CardManager.CreateCardInstance(Load("LC014_midalun"), 1);
            game.ZoneManager.MoveToHand(omen, 1);
            var sage = Sage(game, "T_b4_sage_" + (prepare ? "p" : "n"), 1, area);
            return (game, area, omen, sage, OmenEffect());
        }

        /// <summary>快照里是否登记了「本卡被公开展示（先兆）」。</summary>
        private static bool HasOmenReveal(GameInitializer game, CardInstance omen)
        {
            foreach (var r in game.TurnManager.ToSnapshot().RevealLog)
                if (r.Card?.Uid == omen.UID && r.Note == "先兆") return true;
            return false;
        }

        /// <summary>
        /// LC014③/④ 结构：先兆展示 + 准备步骤白名单 + 每回合一次 + 圣贤筛选 + 防伤害。
        /// ★负例方向：去掉 OmenReveal / OnlyPhases / Filter / MaxUsesPerTurn 任一 ⇒ 本例红。
        /// </summary>
        public void TestLC014_结构_先兆准备步骤与防伤害()
        {
            var e = OmenEffect();
            Assert.IsNotNull(e, "应有『先兆·防止圣贤伤害』效果");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing);
            Assert.AreEqual(ZoneScope.HandZone, e.Scope, "手牌行动");
            Assert.IsTrue(e.OmenReveal, "★『先兆（从手中展示此牌）』⇒ 发动时公开展示本卡");
            Assert.AreEqual(PhaseGateRule.PreparePhaseName, e.OnlyPhases,
                "★『只能在准备步骤发动』⇒ 走 OnlyPhases 白名单");
            Assert.IsFalse(e.ActivateWindow.Contains("行动"),
                "★不能写成「行动」：那会走 CanEnterBasicActionMask，准备步骤永远发动不了");
            Assert.AreEqual(2, e.Cost, "「…，2：」");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "「每回合只能发动一次」");
            Assert.AreEqual("组织:圣贤", e.Target.Filter, "【圣贤】＝组织（同 JC081）");
            Assert.AreEqual(ActionVerb.PreventDamage, e.Actions[0].Verb);
            Assert.IsTrue(e.Duration.Contains("回合结束"), "「本回合中」＝时效项");
        }

        /// <summary>
        /// 准备步骤白名单判据本身（纯函数，不依赖发动是否成功）。
        /// ★负例：去掉 PhaseGateRule 里的 `PreparePhaseName` 分支 ⇒ 这里立刻红（未登记名永远 false）。
        /// </summary>
        public void TestLC014_行为_准备步骤白名单只认StartPrepare()
        {
            var game = NewGame();
            var e = OmenEffect();

            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.StartPrepare;
            Assert.IsTrue(PhaseGateRule.IsTokenActive(PhaseGateRule.PreparePhaseName, game.TurnManager),
                "准备步骤 ⇒ 白名单成立");
            Assert.IsFalse(PhaseGateRule.IsExcluded(e, game.TurnManager), "准备步骤 ⇒ 不可排除");

            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            Assert.IsFalse(PhaseGateRule.IsTokenActive(PhaseGateRule.PreparePhaseName, game.TurnManager),
                "行动步骤 ⇒ 白名单不成立");
            Assert.IsTrue(PhaseGateRule.IsExcluded(e, game.TurnManager),
                "★行动步骤 ⇒ 能力应被排除（去掉 OnlyPhases 时这里会红）");
        }

        /// <summary>
        /// 端到端：准备步骤发动成功 ⇒ 本卡被公开展示（先兆）、仍在手牌；非准备步骤发动被拒且**不展示**。
        /// ★负例：去掉 `OmenReveal` ⇒ 第一条红；去掉 `OnlyPhases` ⇒ 第二条结构/行为红。
        /// </summary>
        [Scenario("SCN-LC014-ADMISSION-9207A95DD5") ]
        public void TestLC014_行为_发动时公开展示且被拒不展示()
        {
            // —— 准备步骤：应成功并展示 ——
            {
                var (game, _, omen, sage, e) = OmenScene(prepare: true);
                bool ok = game.EffectEngine.ActivateAbility(omen, e, sage);
                Assert.IsTrue(ok, "准备步骤 + 优先权 + 费用充足 ⇒ 发动被接受");
                Assert.IsTrue(HasOmenReveal(game, omen),
                    "★『先兆』⇒ 快照里必须有一条本卡的公开展示事件（去掉 OmenReveal 时这里红）");
                Assert.AreEqual(CardZone.Hand, omen.CurrentZone,
                    "展示不改变规则状态：本卡**仍在手牌**");
            }
            // —— 非准备步骤：应被拒，且不产生展示 ——
            {
                var (game, _, omen, sage, e) = OmenScene(prepare: false);
                Assert.IsTrue(PhaseGateRule.IsExcluded(e, game.TurnManager), "前置：阶段排除成立");
                bool ok = game.EffectEngine.ActivateAbility(omen, e, sage);
                Assert.IsFalse(ok, "★非准备步骤 ⇒ 发动被拒（去掉 OnlyPhases 时这里会红）");
                Assert.IsFalse(HasOmenReveal(game, omen),
                    "发动被拒 ⇒ **不能**公开展示（先兆挂在『门禁通过之后』的意义）");
            }
        }

        /// <summary>
        /// 每回合一次：同一回合内第二次发动被次数上限拒绝。
        /// ★负例：把 MaxUsesPerTurn 改 0（不限次）⇒ 这里红。
        /// </summary>
        [Scenario("SCN-LC014-ADMISSION-6267AACF0D") ]
        [Scenario("SCN-LC014-TURN-INSTANCE-LIMIT", "TURN_INSTANCE_LIMIT")]
        public void TestLC014_行为_每回合只能发动一次()
        {
            var (game, _, omen, sage, e) = OmenScene(prepare: true);
            bool first = game.EffectEngine.ActivateAbility(omen, e, sage);
            Assert.IsTrue(first, "前置：第一次发动成功");

            // 计数器按「发动被接受」登记，与结算是否完成无关 ⇒ 直接再发一次即可
            bool second = game.EffectEngine.ActivateAbility(omen, e, sage);
            Assert.IsFalse(second, "★同回合第二次 ⇒ 被次数上限拒绝");
        }

        /// <summary>
        /// 目标筛选：【圣贤】组织命中，普通角色不命中。
        /// ★负例：清空 Target.Filter ⇒ 第二条红。
        /// </summary>
        [Scenario("SCN-LC014-ADMISSION-8E389B4660") ]
        public void TestLC014_行为_目标只认圣贤组织()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var sage = Sage(game, "T_b4_sage_f", 1, area, isSage: true);
            var plain = Sage(game, "T_b4_plain_f", 1, area, isSage: false);
            string filter = OmenEffect().Target.Filter;

            Assert.IsTrue(DeckSearchFilter.Matches(filter, sage), "圣贤组织 ⇒ 合法目标");
            Assert.IsFalse(DeckSearchFilter.Matches(filter, plain),
                "★普通角色 ⇒ 不是合法目标（清空 Filter 时这里会红）");
        }

        /// <summary>
        /// 防伤害：结算后目标角色身上有本回合护盾（普通伤害被拦，创伤照常）。
        /// ★负例：把动作换成别的 ⇒ 这里红。
        /// </summary>
        public void TestLC014_行为_防止目标本回合将受到的伤害()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var sage = Sage(game, "T_b4_sage_shield", 1, area);
            var omen = game.CardManager.CreateCardInstance(Load("LC014_midalun"), 1);
            game.ZoneManager.MoveToHand(omen, 1);
            var e = OmenEffect();

            var hook = game.CardManager.DamagePreventer;
            Assert.IsNotNull(hook, "前置：防伤害钩子已装配");
            Assert.IsFalse(hook(sage, 2, false), "前置：结算前没有护盾");

            EffectEngine.Instance.ResolveEffect(e, omen, sage);

            Assert.IsTrue(hook(sage, 2, false), "★结算后普通伤害被防止");
            Assert.IsFalse(hook(sage, 2, true), "创伤不受『防止伤害』影响");
        }

        // ==================== ⑤ LC013 远古先祖的回应 ====================

        private static EffectData Lc013Effect()
            => Find(Load("LC013_yuanguxianzudehuiying"), "LC013_1_PredictDrawOptionalSeal");

        /// <summary>给指定地区打上「黄昏」子类别（地区模板上，与 AreaHasSubCategory 同源）。</summary>
        private static void MarkDusk(GameInitializer game, string areaUid)
        {
            var inst = game.AreaManager.GetAreaInstance(areaUid);
            Assert.IsNotNull(inst, "前置：地区实例存在");
            var subs = inst.AreaTemplate?.SubCategories;
            Assert.IsNotNull(subs, "前置：地区模板有子类别表");
            if (!subs.Contains("黄昏")) subs.Add("黄昏");
        }

        /// <summary>
        /// LC013 结构：快速行动 + 目标黄昏地区 + 预测1 + 抓一张 + 可选封印到地区。
        /// ★负例方向：去掉 PlayAreaSubCategory / Optional / 改 Seal 的宿主 ⇒ 本例红。
        /// </summary>
        public void TestLC013_结构_快速行动与可选封印()
        {
            var tmpl = Load("LC013_yuanguxianzudehuiying");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "打出目标只有『地区』一项");
            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules[0].Kind, "打出时选目标地区");

            var e = Lc013Effect();
            Assert.IsNotNull(e);
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "快速行动");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing);
            Assert.AreEqual("黄昏", e.PlayAreaSubCategory,
                "★『目标黄昏地区』⇒ 地区子类别筛选（去掉时行为用例的权威复检会红）");
            Assert.AreEqual(TargetKind.None, e.Target.Kind, "目标地区是打出目标，不是结算期卡目标");

            Assert.AreEqual(3, e.Actions.Count, "预测1 → 抓一张 → 可选封印");
            Assert.AreEqual(ActionVerb.Predict, e.Actions[0].Verb);
            Assert.AreEqual("1", e.Actions[0].Args[0]);
            Assert.AreEqual(ActionVerb.Draw, e.Actions[1].Verb);
            Assert.AreEqual("1", e.Actions[1].Args[0]);
            Assert.AreEqual(ActionVerb.Seal, e.Actions[2].Verb);
            Assert.AreEqual("自身", e.Actions[2].Args[0], "封印的是本卡自己");
            Assert.AreEqual("目标地区", e.Actions[2].Args[1],
                "★宿主＝**地区**（不是『目标』卡；写错则封印静默跳过）");
            Assert.IsTrue(e.OptionalPlayAreaTarget, "R23：打出前可不取地区");
            Assert.IsFalse(e.Actions[2].Optional, "已在打出前确认封印，不在结算时重复询问");
            Assert.IsFalse(e.Actions[0].Optional);
            Assert.IsFalse(e.Actions[1].Optional);
            Assert.IsTrue(e.FaqNote.Contains("战役"), "FAQ：威胁进度-1 是战役专用，对战省略要写明");
        }

        /// <summary>
        /// 地区子类别判据（唯一真相源）：黄昏地区通过、普通地区不通过；未声明的卡恒通过。
        /// ★负例：清空 PlayAreaSubCategory ⇒ 第二条红。
        /// </summary>
        public void TestLC013_行为_只认黄昏地区()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, "前置：至少两个地区");
            string dusk = areas[0], plain = areas[1];
            MarkDusk(game, dusk);

            var tmpl = Load("LC013_yuanguxianzudehuiying");
            var ee = game.EffectEngine;
            Assert.IsTrue(ee.IsLegalPlayAreaTarget(dusk, tmpl), "黄昏地区 ⇒ 合法");
            Assert.IsFalse(ee.IsLegalPlayAreaTarget(plain, tmpl),
                "★普通地区 ⇒ 不合法（清空 PlayAreaSubCategory 时这里会红）");
            Assert.IsTrue(ee.IsLegalPlayAreaTarget(plain, Load("LC014_midalun")),
                "未声明子类别的卡 ⇒ 恒合法（老路径逐字不变）");

            var legal = ee.GetLegalAreaTargets(null, new EffectData
            {
                NeedsAreaTarget = true,
                PlayAreaSubCategory = "黄昏",
            }, null);
            Assert.IsTrue(legal.Contains(dusk) && !legal.Contains(plain),
                "激活/触发路径的 GetLegalAreaTargets 也读同一字段");
        }

        /// <summary>
        /// 权威复检：把本卡打到普通地区被拒，打到黄昏地区成功。
        /// ★负例：去掉 PlayCard 里的 IsLegalPlayAreaTarget 复检 ⇒ 第一条红。
        /// </summary>
        public void TestLC013_行为_打出到非黄昏地区被拒()
        {
            var tmpl = Load("LC013_yuanguxianzudehuiying");
            var areas = new System.Collections.Generic.List<string>();

            // —— 普通地区：应被拒 ——
            {
                var game = NewGame();
                areas = game.AreaManager.GetOrderedAreaUids();
                string plain = areas[1];
                AdvanceToMyActionStep(game);
                GiveAssets(game, 1, 6);
                var card = game.CardManager.CreateCardInstance(tmpl, 1);
                game.ZoneManager.MoveToHand(card, 1);
                bool ok = game.TurnManager.PlayCard(1, card.UID, targetUid: plain);
                Assert.IsFalse(ok, "★非黄昏地区 ⇒ 服务端权威复检拒绝打出");
            }
            // —— 黄昏地区：应成功 ——
            {
                var game = NewGame();
                areas = game.AreaManager.GetOrderedAreaUids();
                string dusk = areas[0];
                MarkDusk(game, dusk);
                AdvanceToMyActionStep(game);
                GiveAssets(game, 1, 6);
                var card = game.CardManager.CreateCardInstance(tmpl, 1);
                game.ZoneManager.MoveToHand(card, 1);
                bool ok = game.TurnManager.PlayCard(1, card.UID, targetUid: dusk);
                Assert.IsTrue(ok, "黄昏地区 ⇒ 可以打出（对照：上一条必须被拒）");
            }
        }

        /// <summary>
        /// R23：打出前锁地区表示选是，不取地区表示选否；完整执行预测、抓牌及地区封印。
        /// 目标地区与无地区分支分别核对实际封印结果，不再截取Seal动作模拟结算期选择。
        /// </summary>
        [Scenario("SCN-LC013-ADMISSION-13BBB9412D") ]
        public void TestLC013_行为_可选封印到目标地区()
        {
            foreach (bool doSeal in new[] { true, false })
            {
                var game = NewGame();
                string dusk = game.AreaManager.GetOrderedAreaUids()[0];
                MarkDusk(game, dusk);
                TestGateway.InstallAny(game, new AutoAnswerGateway { ForceChoiceFirst = doSeal });

                var card = game.CardManager.CreateCardInstance(Load("LC013_yuanguxianzudehuiying"), 1);
                game.ZoneManager.MoveToHand(card, 1);

                // R23：真实打出前给地区代表选是，空地区代表选否；执行完整预测→抓牌→封印。
                AdvanceToMyActionStep(game); GiveAssets(game, 1, 6);
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetUid: doSeal ? dusk : null));
                Drain(game);
                var areaInst = game.AreaManager.GetAreaInstance(dusk);
                bool sealedToArea = card.SealedBy != null && ReferenceEquals(card.SealedBy, areaInst);
                if (doSeal)
                    Assert.IsTrue(sealedToArea,
                        "★选『执行』⇒ 本卡封印在**地区实例**上（宿主写成『目标』时这里会红）");
                else
                    Assert.IsFalse(sealedToArea,
                        "★选『不执行』⇒ 不封印（去掉 Optional 时这里会红）");
            }
        }

        // ==================== ⑥ LC008 破除：弹窗多选横置僧侣减费 ====================

        private static PlayerCardData Monk(string uid, string name, params string[] sub)
            => Probe(uid, name, CardCategory.Character, 1, 3, sub);

        /// <summary>造一张可被「破除」指定的目标（非人类、非天使）。</summary>
        private static CardInstance DestroyTarget(GameInitializer game, string area, string uid)
            => OnField(game, Probe(uid, "奴仆", CardCategory.Character, 1, 3, "奴仆"), 1, area);

        /// <summary>
        /// LC008① 结构：额外费用＝多选横置僧侣（每个 -1），第 2 条效果不受影响。
        /// ★负例：改回 RevealHandCards / 清空 TapSubCategory ⇒ 本例红。
        /// </summary>
        public void TestLC008_结构_额外费用多选横置()
        {
            var tmpl = Load("LC008_pochu");
            Assert.IsNotNull(tmpl.ExtraCost, "『额外费用：横置任意数量的本方僧侣…』");
            Assert.AreEqual(ExtraCostKind.TapAnySubCategory, tmpl.ExtraCost.Kind,
                "★按数量线性减费 + 被选卡真横置（不是 JC081 的『展示手牌』）");
            Assert.AreEqual("僧侣", tmpl.ExtraCost.TapSubCategory, "候选限定子类别");
            Assert.IsFalse(tmpl.ExtraCost.Mandatory, "『任意数量』含 0 个 ⇒ 不阻塞打出");

            var e = Find(tmpl, "LC008_2_DestroyNonHumanNonAngel");
            Assert.IsNotNull(e, "第 2 条效果仍在");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming);
            Assert.AreEqual("!子类别:人类;!子类别:天使", e.Target.Filter);
        }

        /// <summary>
        /// 候选唯一判据：本方 + 场上 + 角色 + **未横置** + 具『僧侣』子类别。
        /// ★负例：去掉任一筛条件 ⇒ 对应断言红。
        /// </summary>
        public void TestLC008_行为_候选只认本方未横置僧侣()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var okMonk = OnField(game, Monk("T_b4_m_ok", "僧侣甲", "僧侣"), 1, area);
            var tapped = OnField(game, Monk("T_b4_m_tapped", "僧侣乙", "僧侣"), 1, area);
            tapped.SetTapped(true);
            var plain = OnField(game, Monk("T_b4_m_plain", "士兵", "人类"), 1, area);
            var enemy = OnField(game, Monk("T_b4_m_enemy", "敌方僧侣", "僧侣"), 2, area);

            var cands = game.TurnManager.GetExtraCostTapCandidates(1, "僧侣");
            Assert.AreEqual(1, cands.Count, "只剩未横置的本方僧侣");
            Assert.IsTrue(ReferenceEquals(cands[0], okMonk));
            Assert.IsFalse(cands.Contains(tapped), "★已横置的不能再次横置");
            Assert.IsFalse(cands.Contains(plain), "★非僧侣不合格");
            Assert.IsFalse(cands.Contains(enemy), "★敌方僧侣不合格");
        }

        /// <summary>
        /// 端到端：选 2 个僧侣 ⇒ 实付 3-2=1 且两张都被横置；不选 ⇒ 实付 3 且不横置。
        /// ★负例：去掉 extraDiscount=选中数 / 去掉支付阶段横置 ⇒ 对应断言红。
        /// </summary>
        [Scenario("SCN-LC008-ADMISSION-51D87A78D0") ]
        public void TestLC008_行为_选N个减N费并横置()
        {
            // —— 选 2 个 ——
            {
                var game = NewGame();
                string area = FirstArea(game);
                var m1 = OnField(game, Monk("T_b4_m_pay1", "僧侣丙", "僧侣"), 1, area);
                var m2 = OnField(game, Monk("T_b4_m_pay2", "僧侣丁", "僧侣"), 1, area);
                var victim = DestroyTarget(game, area, "T_b4_victim_pay");
                AdvanceToMyActionStep(game);
                GiveAssets(game, 1, 6);
                game.PlayerManager.ClearTemporaryMana(1);
                var card = game.CardManager.CreateCardInstance(Load("LC008_pochu"), 1);
                game.ZoneManager.MoveToHand(card, 1);

                int before = game.PlayerManager.GetAvailableMana(1);
                bool ok = game.TurnManager.PlayCard(1, card.UID, targetCardUid: victim.UID,
                    extraRevealUids: new System.Collections.Generic.List<string> { m1.UID, m2.UID });
                Assert.IsTrue(ok, "前置：选 2 个僧侣后应能打出");
                int paid = before - game.PlayerManager.GetAvailableMana(1);
                Assert.AreEqual(1, paid, $"基础费用 3 − 横置 2 个 = 实付 1；实际付了 {paid}");
                Assert.IsTrue(m1.IsTapped && m2.IsTapped, "★被选中的两张僧侣**真的被横置**");
            }
            // —— 一个都不选 ——
            {
                var game = NewGame();
                string area = FirstArea(game);
                var m1 = OnField(game, Monk("T_b4_m_free1", "僧侣戊", "僧侣"), 1, area);
                var victim = DestroyTarget(game, area, "T_b4_victim_free");
                AdvanceToMyActionStep(game);
                GiveAssets(game, 1, 6);
                game.PlayerManager.ClearTemporaryMana(1);
                var card = game.CardManager.CreateCardInstance(Load("LC008_pochu"), 1);
                game.ZoneManager.MoveToHand(card, 1);

                int before = game.PlayerManager.GetAvailableMana(1);
                bool ok = game.TurnManager.PlayCard(1, card.UID, targetCardUid: victim.UID);
                Assert.IsTrue(ok, "『任意数量』含 0 ⇒ 照样能打出");
                int paid = before - game.PlayerManager.GetAvailableMana(1);
                Assert.AreEqual(3, paid, $"★一个都不横置 ⇒ **全额 3 费**；实际付了 {paid}");
                Assert.IsFalse(m1.IsTapped, "没选就不该被横置");
            }
        }

        /// <summary>
        /// 权威复检：传一个非僧侣/已横置的 UID ⇒ 整次打出被拒（不扣费、不横置）。
        /// ★负例：去掉 TryResolveExtraCost 的合法性校验 ⇒ 这里红。
        /// </summary>
        [Scenario("SCN-LC008-ADMISSION-6510A2339F") ]
        public void TestLC008_行为_非法候选被拒()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var plain = OnField(game, Monk("T_b4_m_bad", "士兵乙", "人类"), 1, area);
            var victim = DestroyTarget(game, area, "T_b4_victim_bad");
            AdvanceToMyActionStep(game);
            GiveAssets(game, 1, 6);
            var card = game.CardManager.CreateCardInstance(Load("LC008_pochu"), 1);
            game.ZoneManager.MoveToHand(card, 1);

            bool ok = game.TurnManager.PlayCard(1, card.UID, targetCardUid: victim.UID,
                extraRevealUids: new System.Collections.Generic.List<string> { plain.UID });
            Assert.IsFalse(ok, "★非僧侣不能作为横置减费候选 ⇒ 整次打出被拒");
            Assert.IsFalse(plain.IsTapped, "被拒时不得有副作用（没横置）");
        }

        // ==================== ⑦ LC004 混乱（进场落点规则） ====================

        /// <summary>固定索引随机源：用于精确断言「随机到某地区 / 仍是原地区」。</summary>
        private sealed class FixedRng : Script.Game.IRandomSource
        {
            private readonly int _idx;
            public FixedRng(int idx) { _idx = idx; }
            public int Next(int maxExclusive) => maxExclusive <= 0 ? 0 : System.Math.Min(_idx, maxExclusive - 1);
            public int Next(int minInclusive, int maxExclusive)
                => minInclusive + Next(maxExclusive - minInclusive);
            public void Shuffle<T>(System.Collections.Generic.IList<T> list) { }
        }

        /// <summary>造一张只带「混乱」持续关键字、不带进场触发的探针角色（隔离落点测试）。</summary>
        private static CardInstance ConfusedProbe(GameInitializer game, string uid)
        {
            var tpl = Probe(uid, "混乱探针", CardCategory.Character, 1, 3);
            var kw = KeywordEffects.Confusion();
            kw.EffectId = uid + "_Confusion";
            tpl.EffectDataList.Add(kw);
            var c = game.CardManager.CreateCardInstance(tpl, 1);
            game.ZoneManager.MoveToHand(c, 1);
            return c;
        }

        /// <summary>按完整 res:// 路径加载真实卡（跨包用：XQ009 / JC064）。</summary>
        private static PlayerCardData LoadPath(string resPath)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(resPath);
            Assert.IsNotNull(tmpl, $"{resPath} 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>把真实卡放进指定地区并置为暗藏者（背面朝上）。</summary>
        private static CardInstance OnFieldCovert(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            c.SetCovert(true);
            return c;
        }

        /// <summary>把戒严（JC064）结附到某地区（与 `P4MartialLawTests` 同一生产路径）。</summary>
        private static CardInstance AttachMartialLaw(GameInitializer game, int playerId, string area)
        {
            var law = game.CardManager.CreateCardInstance(
                LoadPath("res://Cards/Data/PlayerCards/JC/JC064_jieyan.tres"), playerId);
            law.IsAttached = true;
            game.ZoneManager.MoveToAttachedZone(law, area, playerId);
            game.EffectEngine.RegisterPersistent(law);
            return law;
        }

        /// <summary>
        /// 直接给行动权＋行动阶段，**不结算**已入栈的进场触发。
        ///
        /// 为什么不能像别处那样 `AdvanceToMyActionStep` ＋ `Drain`：LC004 的进场强制触发会
        /// 「每位玩家各牺牲一个角色／附属／暗藏者／资产」，而夹具场上它自己就是唯一角色＋唯一暗藏者
        /// ⇒ 一结算就把它自己牺牲掉（实测日志：`牺牲 卡德兰大王`），后面的现身根本无从发生。
        /// 本单要验的是**落点与触发地区**，故把那条触发留在栈里不碰（与 `P4RevealExtraCostTests` 的
        /// `Ready(...)` 同一手法）。
        /// </summary>
        private static void ForceAction(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = playerId;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
        }

        /// <summary>计数随机源：转发给内层，并记录被调用次数（验"该掷才掷、不该掷一次都不掷"）。</summary>
        private sealed class CountingRng : Script.Game.IRandomSource
        {
            private readonly Script.Game.IRandomSource _inner;
            public int Calls;
            public CountingRng(Script.Game.IRandomSource inner) { _inner = inner; }
            public void Reset() => Calls = 0;
            public int Next(int maxExclusive) { Calls++; return _inner.Next(maxExclusive); }
            public int Next(int minInclusive, int maxExclusive) { Calls++; return _inner.Next(minInclusive, maxExclusive); }
            public void Shuffle<T>(System.Collections.Generic.IList<T> list) => _inner.Shuffle(list);
        }

        /// <summary>
        /// 触发广播记录器：把游戏的触发系统接到"记录总线"上（事件与地区上下文都记，收集照常进行）。
        /// 只看总线，不碰 TriggerRegistry 内部，故不会改变被测行为（与 `CouncilEffectBatch2Tests` 同款）。
        /// </summary>
        private sealed class TriggerRecorder
        {
            public readonly System.Collections.Generic.List<GameEvent> Events = new();
            public readonly System.Collections.Generic.List<string> Areas = new();

            /// <summary>`area` 传 null ⇒ 只按事件名计数（不筛地区）。</summary>
            public int CountOf(GameEvent evt, string area = null)
            {
                int n = 0;
                for (int i = 0; i < Events.Count; i++)
                {
                    if (Events[i] != evt) continue;
                    if (area != null && !string.Equals(Areas[i] ?? "", area, System.StringComparison.Ordinal)) continue;
                    n++;
                }
                return n;
            }

            public string Describe()
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < Events.Count; i++) sb.Append($"{Events[i]}@{Areas[i]}; ");
                return sb.ToString();
            }
        }

        /// <summary>把三个发点（TurnManager / CardManager / ZoneManager）全部改接"记录总线"。</summary>
        private static TriggerRecorder InstallRecorder(GameInitializer game)
        {
            var rec = new TriggerRecorder();
            var bus = new GameEventBus();
            var registry = new TriggerRegistry(bus);
            bus.SetDispatch((e, c) =>
            {
                rec.Events.Add(e);
                rec.Areas.Add(c?.TargetAreaId);
                registry.HandleEvent(e, c);
            });
            var emit = new TriggerEmitPoints(bus);
            game.TurnManager.SetTriggerSystem(registry, emit, bus);
            game.CardManager.SetTriggerEmitPoints(emit);
            game.ZoneManager.SetTriggerEmitPoints(emit);
            return rec;
        }

        /// <summary>
        /// LC004 结构：领袖 + 混乱（模板层固有关键字）+ 进场强制触发五个动作。
        /// ★负例：去掉混乱授予 / 改 Forced / 减少牺牲种类 ⇒ 本例红。
        /// </summary>
        [Scenario("SCN-LC004-ADMISSION-20EB3566CE") ]
        public void TestLC004_结构_混乱与进场强制触发()
        {
            var tmpl = Load("LC004_kadelandawang");
            Assert.IsTrue(tmpl.HasInherentKeyword("领袖"), "『领袖』是模板层固有关键字");
            Assert.IsTrue(tmpl.HasInherentKeyword("混乱"),
                "★『混乱』必须能在**进场那一帧**（RegisterPersistent 之前）从模板层读到");

            var e = Find(tmpl, "LC004_2_EnterEachPlayerDiscardAndSacrifice");
            Assert.IsNotNull(e);
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing);
            Assert.IsTrue(e.Forced, "『进场**强制**触发』");
            Assert.AreEqual(5, e.Actions.Count, "弃 1 张 + 四类牺牲");
            Assert.AreEqual(ActionVerb.Discard, e.Actions[0].Verb);
            Assert.AreEqual("每位玩家", e.Actions[0].Args[1]);
            Assert.AreEqual("角色", e.Actions[1].Args[0]);
            Assert.AreEqual("附属", e.Actions[2].Args[0]);
            Assert.AreEqual("暗藏者", e.Actions[3].Args[0]);
            Assert.AreEqual("资产", e.Actions[4].Args[0]);
            for (int i = 1; i <= 4; i++)
                Assert.AreEqual("每位玩家", e.Actions[i].Args[1]);
            Assert.IsFalse(e.Actions[0].ThenDependent, "弃牌是『然后』之前的前段");
            for (int i = 1; i <= 4; i++)
                Assert.IsTrue(e.Actions[i].ThenDependent,
                    "★卡文『然后』⇒ 四个牺牲动作必须标 ThenDependent 且连续到尾（用户 2026-10-28 口径）");
        }

        /// <summary>
        /// 判据纯函数：无混乱原样 / 有混乱按随机索引 / **含原地区**（有概率不变） / 戒严过滤 /
        /// **指定落点不参与决策**（用户 2026-11-22 口径）。
        /// ★负例：ResolveLanding 排除原地区 ⇒ 第三条红；不过滤 isBlocked ⇒ 第四条红。
        /// </summary>
        public void TestLC004_行为_混乱落点判据()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, "前置：至少两个地区");
            string a0 = areas[0], a1 = areas[1];
            var confused = ConfusedProbe(game, "T_b4_conf_rule");
            var plain = OnField(game, Probe("T_b4_plain_rule", "普通人"), 1, a0);

            Assert.IsTrue(ConfusionEntryRule.HasConfusion(confused), "模板层持续授予 ⇒ 混乱成立");
            Assert.IsFalse(ConfusionEntryRule.HasConfusion(plain), "普通卡没有混乱");
            Assert.AreEqual(a0, ConfusionEntryRule.ResolveLanding(plain, a0, areas, new FixedRng(1), null),
                "★无混乱 ⇒ 原样（老路径逐字不变）");
            Assert.AreEqual(a1, ConfusionEntryRule.ResolveLanding(confused, a0, areas, new FixedRng(1), null),
                "随机索引 1 ⇒ 落到地区 1");
            Assert.AreEqual(a0, ConfusionEntryRule.ResolveLanding(confused, a0, areas, new FixedRng(0), null),
                "★随机索引 0 ⇒ **仍是原本的地区**（用户口径：有概率不变）");
            Assert.AreEqual(a0, ConfusionEntryRule.ResolveLanding(confused, a0, areas, new FixedRng(1),
                    a => a == a1),
                "★FAQ：不能随机进入戒严地区（被拦的地区从随机池剔除）");
            Assert.AreEqual(a0, ConfusionEntryRule.ResolveLanding(confused, a0, areas, null, null),
                "无随机源 ⇒ fail-safe 原样");

            Assert.IsFalse(ConfusionEntryRule.IsEntry(CardZone.AreaZone, CardZone.AreaZone),
                "★争夺区→争夺区的机动不算『进入』（否则无限改道）");
            Assert.IsTrue(ConfusionEntryRule.IsEntry(CardZone.Hand, CardZone.AreaZone));
            Assert.IsTrue(ConfusionEntryRule.IsEntry(CardZone.Graveyard, CardZone.AreaZone));
            Assert.AreEqual(a1, ConfusionEntryRule.ResolveLanding(confused, a0, areas, new FixedRng(1), null),
                "★指定落点不参与决策：指定 A、随机索引 1 ⇒ B（不是以指定值为基准）");
        }

        /// <summary>
        /// 端到端（唯一进场出口）：混乱卡**从手牌**进场 ⇒ 落点被改；普通卡不变；
        /// **从墓地**进场同样被改（覆盖"通过别的卡置入"路径）。
        /// ★负例：去掉 MoveToArea 的重定向 / 只认运行层关键字 ⇒ 对应断言红。
        /// </summary>
        public void TestLC004_行为_所有进场路径都改落点()
        {
            // —— 从手牌进场（固定随机到 a1）——
            {
                var game = NewGame();
                var areas = game.AreaManager.GetOrderedAreaUids();
                game.TurnManager.SetRandomSource(new FixedRng(1));
                OnField(game, Probe("T_b4_hand_neighbour", "邻居"), 1, areas[1]);  // 邻居：改道与地区里有没有卡无关
                var confused = ConfusedProbe(game, "T_b4_conf_hand");
                game.ZoneManager.MoveToArea(confused, areas[0], 1);
                Assert.AreEqual(areas[1], confused.ZoneDetailId,
                    "★混乱：手牌进场 ⇒ 随机到地区 1（去掉重定向时这里会红）");
            }
            // —— 普通卡不变 ——
            {
                var game = NewGame();
                var areas = game.AreaManager.GetOrderedAreaUids();
                game.TurnManager.SetRandomSource(new FixedRng(1));
                var plain = game.CardManager.CreateCardInstance(Probe("T_b4_plain_entry", "普通人"), 1);
                game.ZoneManager.MoveToHand(plain, 1);
                game.ZoneManager.MoveToArea(plain, areas[0], 1);
                Assert.AreEqual(areas[0], plain.ZoneDetailId, "★无混乱 ⇒ 原落点不变");
            }
            // —— 从墓地进场（别的卡置入路径）——
            {
                var game = NewGame();
                var areas = game.AreaManager.GetOrderedAreaUids();
                game.TurnManager.SetRandomSource(new FixedRng(1));
                OnField(game, Probe("T_b4_gy_neighbour", "邻居"), 1, areas[1]);   // 同上
                var confused = ConfusedProbe(game, "T_b4_conf_gy");
                game.ZoneManager.MoveToGraveyard(confused, 1);
                game.ZoneManager.MoveToArea(confused, areas[0], 1);
                Assert.AreEqual(areas[1], confused.ZoneDetailId,
                    "★从墓地回场也走同一出口 ⇒ 同样随机改道");
            }
        }

        // ==================== ⑦-b FIX08（2026-11-14）：现身也吃「混乱」 ====================
        //
        // 上面四条用的是**探针**（只带关键字、不带进场触发），覆盖的是"进场/置入"这类**改区**路径
        // （`ZoneManager.MoveToArea` 唯一出口）。真正漏掉的是**现身**：暗藏者翻正＝原地翻面
        // （AreaZone → AreaZone），`MoveToArea` 的 `IsEntry(fromZone != AreaZone)` 判据整段跳过 ⇒
        // 卡文自带「混乱」的 LC004 无论玩家主动付费现身、还是被别的卡"免费令其现身"（`ActionVerb.Uncover`
        // / `EachPlayerPick` 翻面 / 闪烁），落点都**一次不掷**。用户口径原话：「…还是**现身触发**，
        // 还是通过别的卡置入地区，都随机进入地区（还是有概率随机进入原本的地区）」。
        //
        // 修法：在 `CardManager.RevealCard`（效果驱动现身的唯一收口）补同一份 `ConfusionEntryRule.ResolveLanding`，
        // 并把 `EnterTrigger`/`UncoverTrigger` 的地区上下文改成**最终**地区。
        // 下面四条用**真实 LC004**（模板层「混乱」＋进场强制触发）替代上面探针对"全部路径"的覆盖声明。

        /// <summary>
        /// 【2026-11-22 用户口径】混乱必须覆盖**从手牌真实打出**：原先指定的落点一律不作数
        /// （进场事件的地区上下文＝随机结果，不是玩家指定的那个）。
        /// ★负例：去掉 `ZoneManager.MoveToArea` 的混乱段 ⇒ 本条红（事件按指定地区 A 发）。
        /// </summary>
        public void TestLC004_真实从手牌打出吃混乱且指定落点不作数()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, "前置：至少两个地区");
            GiveAssets(game, 1, 10);
            game.PlayerManager.ClearTemporaryMana(1);
            var boss = game.CardManager.CreateCardInstance(Load("LC004_kadelandawang"), 1);
            game.ZoneManager.MoveToHand(boss, 1);
            ForceAction(game);
            var rec = InstallRecorder(game);
            game.TurnManager.SetRandomSource(new FixedRng(1));

            Assert.IsTrue(game.TurnManager.PlayCard(1, boss.UID, targetUid: areas[0]),
                "前置：真实打出成功");
            int guard = 0;
            while (!game.StackManager.IsEmpty && guard++ < 24)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.AreEqual(1, rec.CountOf(GameEvent.EnterTrigger, areas[1]),
                "★真实从手牌打出：进场事件按**随机结果 B** 发一次（指定 A 不作数）");
            Assert.AreEqual(0, rec.CountOf(GameEvent.EnterTrigger, areas[0]),
                "不得按玩家指定的地区 A 发进场事件");
        }

        /// <summary>
        /// 【2026-11-22 用户口径】混乱必须覆盖 **`move` 命令置入**：命令里写的地区不作数。
        /// ★负例：去掉 `ZoneManager.MoveToArea` 的混乱段 ⇒ 本条红（事件按命令指定的地区 1 发）。
        /// </summary>
        public void TestLC004_move命令置入吃混乱且指定落点不作数()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, "前置：至少两个地区");
            var boss = game.CardManager.CreateCardInstance(Load("LC004_kadelandawang"), 1);
            game.ZoneManager.MoveToHand(boss, 1);
            var rec = InstallRecorder(game);
            game.TurnManager.SetRandomSource(new FixedRng(1));

            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"move 1 {boss.UID} 1", out string err),
                $"前置：move 命令成功（{err}）");

            Assert.AreEqual(1, rec.CountOf(GameEvent.EnterTrigger, areas[1]),
                "★move 命令置入：进场事件按**随机结果 B** 发一次（命令里写的地区 1 不作数）");
            Assert.AreEqual(0, rec.CountOf(GameEvent.EnterTrigger, areas[0]),
                "不得按命令指定的地区 1 发进场事件");
        }

        /// <summary>
        /// 【FIX08】真实 LC004 暗藏在 A，固定随机到 B：**正式付费现身**后落在 B、费用正确，
        /// 进场／现身事件各一次且地区上下文＝**最终**地区 B。
        /// ★负例①：`TurnManager` 的 `UncoverTrigger` 改回用入栈时锁定的原地区 ⇒ 两条"地区 B"断言红；
        /// ★负例②（既有护栏）：去掉 `ZoneManager.MoveToArea` 的混乱段 ⇒ 落点断言红。
        /// </summary>
        [Scenario("SCN-LC004-ADMISSION-F72D053AC5") ]
        public void TestLC004_付费现身按混乱最终地区结算()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, "前置：至少两个地区");
            TestGateway.InstallAny(game, new AutoAnswerGateway());
            GiveAssets(game, 1, 10);

            // 定点暗藏到 A：随机索引 0 ⇒ 池的首个就是 areas[0]（否则放进去那一刻就被改道了）
            game.TurnManager.SetRandomSource(new FixedRng(0));
            var boss = OnFieldCovert(game, Load("LC004_kadelandawang"), 1, areas[0]);
            Assert.AreEqual(areas[0], boss.ZoneDetailId, "前置：LC004 已暗藏在 A");
            // B 先放一个邻居：混乱 FAQ「单独进入空地区 ⇒ 消灭自身」否则会把现身的那张直接杀掉，
            // 落点/触发地区就无从验起了（实测日志：`单独进入空地区 ⇒ 消灭自身`）。
            OnField(game, Probe("T_b4_paid_neighbour", "邻居"), 1, areas[1]);
            ForceAction(game);   // 不结算它的进场强制触发（否则它会把自己牺牲掉）

            var rec = InstallRecorder(game);
            game.TurnManager.SetRandomSource(new FixedRng(1));      // 现身重掷 ⇒ B
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            Assert.IsTrue(game.TurnManager.RevealCovert(1, boss.UID),
                "前置：付费现身应成功（费用与忠诚均满足）");
            Assert.AreEqual(manaBefore - 7, game.PlayerManager.GetAvailableMana(1),
                "现身费用＝印刷 7（混乱不改变费用）");
            Assert.AreEqual(CardZone.Stack, boss.CurrentZone, "现身先进堆叠等响应窗口");

            int guard = 0;
            while (boss.CurrentZone != CardZone.AreaZone && guard++ < 8)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.AreEqual(CardZone.AreaZone, boss.CurrentZone, "现身结算后回到地区");
            Assert.IsFalse(boss.IsCovert, "已翻为正面");
            Assert.AreEqual(areas[1], boss.ZoneDetailId,
                "★混乱：付费现身也随机改判到 B");
            Assert.AreEqual(1, rec.CountOf(GameEvent.EnterTrigger, areas[1]),
                "进场事件按**最终**地区 B 发一次");
            Assert.AreEqual(1, rec.CountOf(GameEvent.UncoverTrigger, areas[1]),
                "★现身事件按**最终**地区 B 发一次（用入栈时的原地区会红）");
            Assert.AreEqual(0, rec.CountOf(GameEvent.EnterTrigger, areas[0]),
                "不得再按原地区 A 发进场事件");
            Assert.AreEqual(0, rec.CountOf(GameEvent.UncoverTrigger, areas[0]),
                "不得再按原地区 A 发现身事件");
        }

        /// <summary>
        /// 【FIX08】「免费现身」（效果驱动、不付费）同样吃混乱：用**真实 XQ009「临时征召」**
        /// （快速行动：将目标本方暗藏者翻面且不需支付其费用）走完整打出→结算链，落到 B，
        /// 且不因混乱额外收费（只付临时征召自己的 4，不收 LC004 的 7）。
        /// ★负例：去掉 `CardManager.RevealCard` 的混乱段 ⇒ 落点断言红（这是本单真正的缺口）。
        /// </summary>
        [Scenario("SCN-LC004-ADMISSION-C40C7ADA35") ]
        public void TestLC004_免费现身也判混乱()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            TestGateway.InstallAny(game, new AutoAnswerGateway());
            GiveAssets(game, 1, 10);

            game.TurnManager.SetRandomSource(new FixedRng(0));
            var boss = OnFieldCovert(game, Load("LC004_kadelandawang"), 1, areas[0]);
            OnField(game, Probe("T_b4_free_neighbour", "邻居"), 1, areas[1]);   // 邻居：与混乱改判无关
            ForceAction(game);   // 同上：不结算会把它自己牺牲掉的进场强制触发

            var rec = InstallRecorder(game);
            var zhaozheng = game.CardManager.CreateCardInstance(
                LoadPath("res://Cards/Data/PlayerCards/XQ/XQ009_linshizhengzhao.tres"), 1);
            game.ZoneManager.MoveToHand(zhaozheng, 1);
            game.TurnManager.SetRandomSource(new FixedRng(1));   // 免费现身那一刻重掷 ⇒ B
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            Assert.IsTrue(game.TurnManager.PlayCard(1, zhaozheng.UID, targetCardUid: boss.UID),
                "前置：临时征召（真实卡）可对暗藏中的 LC004 打出");

            int guard = 0;
            while (boss.IsCovert && guard++ < 12)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.IsFalse(boss.IsCovert, "★真实效果已令其现身（免付费现身）");
            Assert.AreEqual(areas[1], boss.ZoneDetailId,
                "★混乱：效果驱动的免费现身同样随机改判（去掉 RevealCard 的混乱段这里会红）");
            Assert.AreEqual(manaBefore - 4, game.PlayerManager.GetAvailableMana(1),
                "只付临时征召的 4；混乱不额外收费，也不收 LC004 印刷的 7");
            Assert.AreEqual(1, rec.CountOf(GameEvent.UncoverTrigger, areas[1]),
                "现身事件按最终地区 B 发一次");
        }

        /// <summary>
        /// 边界：① 随机数**落回原地区** ⇒ 落点不变、照常存活；
        /// ② **戒严地区被排除**出随机池（原地区被戒严 ⇒ 只能落到别处）。
        /// ★负例：`ResolveLanding` 去掉 isBlocked 过滤 ⇒ ②红。
        /// （「改道进空地区不消灭」由独立用例 `TestLC004_混乱改道进空地区不消灭` 锁住。）
        /// </summary>
        [Scenario("SCN-LC004-ADMISSION-05D5A58CDD") ]
        public void TestLC004_原地区戒严与独处边界()
        {
            // —— ① 随机回原地区：不动、不消灭 ——
            {
                var game = NewGame();
                var areas = game.AreaManager.GetOrderedAreaUids();
                TestGateway.InstallAny(game, new AutoAnswerGateway());
                game.TurnManager.SetRandomSource(new FixedRng(0));
                var boss = OnFieldCovert(game, Load("LC004_kadelandawang"), 1, areas[0]);
                ForceAction(game);   // 不结算会把它自己牺牲掉的进场强制触发

                var rec = InstallRecorder(game);
                game.TurnManager.SetRandomSource(new FixedRng(0));   // 池首＝原地区 A
                game.CardManager.RevealCard(boss);                   // 效果驱动现身的唯一收口

                Assert.IsFalse(boss.IsCovert, "已现身");
                Assert.AreEqual(areas[0], boss.ZoneDetailId,
                    "★随机落回原地区 ⇒ 落点不变（用户口径：**有概率**随机进入原本的地区）");
                Assert.AreEqual(CardZone.AreaZone, boss.CurrentZone,
                    "★没改道 ⇒ 照常在场（不附带任何消灭）");
                Assert.AreEqual(1, rec.CountOf(GameEvent.UncoverTrigger, areas[0]),
                    "★现身事件按原地区发一次");
                Assert.AreEqual(0, rec.CountOf(GameEvent.OnCardDied), "不该产生任何死亡");
            }

            // —— ② 戒严地区被排除 ——
            {
                var game = NewGame();
                var areas = game.AreaManager.GetOrderedAreaUids();
                TestGateway.InstallAny(game, new AutoAnswerGateway());
                game.TurnManager.SetRandomSource(new FixedRng(0));
                var boss = OnFieldCovert(game, Load("LC004_kadelandawang"), 1, areas[0]);
                ForceAction(game);   // 不结算会把它自己牺牲掉的进场强制触发

                AttachMartialLaw(game, 2, areas[0]);                 // **原地区**被对手戒严
                OnField(game, Probe("T_b4_ml_neighbour", "邻居"), 1, areas[1]);   // 邻居：与落点无关
                var rec = InstallRecorder(game);
                game.TurnManager.SetRandomSource(new FixedRng(0));   // 池里只剩 areas[1] ⇒ 只能落 B
                game.CardManager.RevealCard(boss);

                Assert.AreEqual(areas[1], boss.ZoneDetailId,
                    "★FAQ：不能随机进入戒严地区 ⇒ 戒严的原地区被剔出随机池，只能改道到 B");
                Assert.AreEqual(CardZone.AreaZone, boss.CurrentZone, "改道后照常在场");
                Assert.AreEqual(0, rec.CountOf(GameEvent.UncoverTrigger, areas[0]),
                    "已改道 ⇒ 现身事件不按原地区（戒严区）发");
            }

        }

        /// <summary>
        /// 【2026-11-22 用户裁定】**删掉"因混乱进入仅有自身单独存在的地区须消灭自身"**（错误解读）。
        /// 本用例独立锁住这条裁定：改道到**空地区**也必须存活，不产生任何死亡。
        /// ★反回归：任何人把「独处消灭」加回来（MoveToArea 或 RevealCard 任一入口）⇒ 本条红。
        /// </summary>
        [Scenario("SCN-LC004-CONFUSION-EMPTY-AREA-SURVIVES")]
        public void TestLC004_混乱改道进空地区不消灭()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            TestGateway.InstallAny(game, new AutoAnswerGateway());
            game.TurnManager.SetRandomSource(new FixedRng(0));
            var boss = OnFieldCovert(game, Load("LC004_kadelandawang"), 1, areas[0]);
            ForceAction(game);   // 不结算会把它自己牺牲掉的进场强制触发

            var rec = InstallRecorder(game);
            game.TurnManager.SetRandomSource(new FixedRng(1));   // 改道到空的 B
            game.CardManager.RevealCard(boss);

            Assert.AreEqual(areas[1], boss.ZoneDetailId, "落点＝随机结果 B");
            Assert.AreEqual(CardZone.AreaZone, boss.CurrentZone,
                "★混乱改道进空地区 ⇒ **仍存活**（「独处消灭」已删除，别加回来）");
            Assert.AreEqual(0, rec.CountOf(GameEvent.OnCardDied), "★混乱不附带任何消灭/自毁");
        }

        /// <summary>
        /// 兼容护栏：① 无混乱的现身**原地且一次随机都不掷**；② 争夺区→争夺区的**机动不重掷**
        /// （否则会无限改道）；③ 原手牌／墓地进场仍照旧吃混乱（回归，防"为了现身改了 MoveToArea"）。
        /// ★负例：把 `RevealCard` 的混乱段挪到 `HasConfusion` 之外（无条件重掷）⇒ ①的 Calls 断言红。
        /// </summary>
        public void Test混乱兼容_普通现身与机动不重掷()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var rng = new CountingRng(new FixedRng(1));
            game.TurnManager.SetRandomSource(rng);

            // ① 无混乱：现身原地，一次随机都不掷
            var plain = OnField(game, Probe("T_b4_cmp_plain", "普通人"), 1, areas[0]);
            plain.SetCovert(true);
            rng.Reset();
            game.CardManager.RevealCard(plain);
            Assert.IsFalse(plain.IsCovert, "已现身");
            Assert.AreEqual(areas[0], plain.ZoneDetailId, "★无混乱 ⇒ 现身原地");
            Assert.AreEqual(0, rng.Calls, "★无混乱不掷随机（老路径逐字不变）");

            // ② 有混乱但争夺区→争夺区（机动/夺控）：不重掷
            game.TurnManager.SetRandomSource(new FixedRng(0));
            var confused = ConfusedProbe(game, "T_b4_cmp_conf");
            game.ZoneManager.MoveToArea(confused, areas[0], 1);
            Assert.AreEqual(areas[0], confused.ZoneDetailId, "前置：定点进场到 A");
            game.TurnManager.SetRandomSource(rng);
            rng.Reset();
            game.ZoneManager.MoveToArea(confused, areas[1], 1);
            Assert.AreEqual(areas[1], confused.ZoneDetailId, "★机动落点原样（那不是『进入』）");
            Assert.AreEqual(0, rng.Calls, "★机动不掷随机（否则会无限改道）");

            // ③ 手牌／墓地进场仍吃混乱（回归）
            {
                var g2 = NewGame();
                var a2 = g2.AreaManager.GetOrderedAreaUids();
                g2.TurnManager.SetRandomSource(new FixedRng(1));
                OnField(g2, Probe("T_b4_cmp_neighbour", "邻居"), 1, a2[1]);
                var fromHand = ConfusedProbe(g2, "T_b4_cmp_hand");
                g2.ZoneManager.MoveToArea(fromHand, a2[0], 1);
                Assert.AreEqual(a2[1], fromHand.ZoneDetailId, "从手牌进场仍随机改道");
                var fromGrave = ConfusedProbe(g2, "T_b4_cmp_grave");
                g2.ZoneManager.MoveToGraveyard(fromGrave, 1);
                g2.ZoneManager.MoveToArea(fromGrave, a2[0], 1);
                Assert.AreEqual(a2[1], fromGrave.ZoneDetailId, "从墓地置入地区仍随机改道");
            }
        }

        // ==================== ⑥ LC002④ 敌方高费角色进场免付费现身 ====================


        /// <summary>
        /// 结构：旁观进场 ＋ 印刷费用≥5 ＋ 敌方 ＋ **本地区** ＋ 暗藏态 ＋ 免付费但**仍查忠诚** ＋ 可选动作。
        /// ★负例：去掉任一原语开关 ⇒ 对应断言红。
        /// </summary>
        public void TestLC002_4_结构_免付费现身四要素()
        {
            var e = Find(Load("LC002_chenganguohuangque"), "LC002_4_FreeRevealOnBigEnemyEnter");
            Assert.IsNotNull(e, "应有『敌方印刷费用≥5 角色进入本地区时，若本卡暗藏则可免付费现身』");
            Assert.AreEqual(EffectTiming.EnterTriggerOther, e.Timing,
                "『当…进入本地区时』是**旁观进场**（事件卡是进场的那个敌方角色，不是本卡自己）");
            Assert.AreEqual("类别:角色;费用>=5", e.EventCardFilter, "★印刷费用 ≥5 的角色");
            Assert.AreEqual("敌方", e.EventCardRelation, "★敌方（同时天然排除自身）");
            Assert.IsTrue(e.EventCardSameAreaAsSelf, "★『进入**本地区**』");
            Assert.AreEqual(CovertTriggerMode.CovertOnly, e.TriggerCovertMode, "★『若…在暗藏者状态』");
            Assert.IsTrue(e.UncoverRequiresLoyalty, "★「不需支付其费用，但**仍需满足其忠诚需求**」");
            Assert.IsFalse(e.Forced, "『**你可以**令其现身』⇒ 非强制");
            Assert.AreEqual(1, e.Actions.Count);
            Assert.AreEqual(ActionVerb.Uncover, e.Actions[0].Verb, "现身＝翻面");
            Assert.IsTrue(e.Actions[0].Optional, "『你可以』⇒ 动作级可选");
        }

        /// <summary>
        /// 端到端：敌方费用 5 角色进入本地区 ⇒ 弹「是否现身」⇒ 选执行 ⇒ **翻面且一分钱不扣**。
        /// ★负例：去掉 Emit/收集门禁 ⇒ 不弹窗、仍暗藏；把费用改成实付 ⇒ 费用断言红。
        /// </summary>
        [Scenario("SCN-LC002-ADMISSION-5FF0065B83") ]
        public void TestLC002_4_行为_敌方高费角色进入本地区时免付费现身()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            GiveAssets(game, 1, 1);   // 全色域资产 ⇒ 满足 LC002 的「绿 1」忠诚需求

            var lc002 = game.CardManager.CreateCardInstance(Load("LC002_chenganguohuangque"), 1);
            game.ZoneManager.MoveToArea(lc002, area, 1);
            lc002.IsCovert = true;    // 暗藏者状态

            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            OnField(game, Probe("T_b4_big_enemy", "大敌", CardCategory.Character, 5, 3), 2, area);
            Drain(game);

            Assert.IsTrue(gw.PendingCount >= 1, "★应弹『是否令其现身』（可选动作；不收集时这里红）");
            gw.AnswerAt(0, Script.Manager.EffectEngine.DirectAskYesUid);   // 显式选「执行」
            Drain(game);

            Assert.IsFalse(lc002.IsCovert, "★敌方印刷费用 5 的角色进入本地区 ⇒ 程安国现身");
            Assert.AreEqual(CardZone.AreaZone, lc002.CurrentZone, "翻面不移动：仍在原地区");
            Assert.AreEqual(area, lc002.ZoneDetailId, "同上");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1),
                "★『不需支付其费用』：一分钱都没扣");
        }

        [Scenario("SCN-LC002-ARRIVAL-BY-MOVE")]
        public void TestLC002_敌方正面高费角色跨地区移入才触发现身()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            GiveAssets(game, 1, 1);
            var watcher = game.CardManager.CreateCardInstance(Load("LC002_chenganguohuangque"), 1);
            watcher.SetCovert(true);
            game.ZoneManager.MoveToArea(watcher, areas[0], 1);
            var enemy = OnField(game, Probe("lc002-move-enemy", "敌方角色", CardCategory.Character, 5, 3), 2, areas[1]);
            var ally = OnField(game, Probe("lc002-move-ally", "本方角色", CardCategory.Character, 5, 3), 1, areas[1]);
            game.ZoneManager.MoveToArea(ally, areas[0], 1);
            enemy.SetCovert(true);
            game.ZoneManager.MoveToArea(enemy, areas[0], 2);
            Drain(game);
            Assert.AreEqual(0, gw.PendingCount, "本方角色或暗藏者移入不触发");
            game.ZoneManager.MoveToArea(enemy, areas[1], 2);
            enemy.SetCovert(false);
            game.ZoneManager.MoveToArea(enemy, areas[1], 2);
            Drain(game);
            Assert.AreEqual(0, gw.PendingCount, "在其他地区或原地重放不触发");
            int mana = game.PlayerManager.GetAvailableMana(1);
            game.ZoneManager.MoveToArea(enemy, areas[0], 2);
            Drain(game);
            Assert.AreEqual(1, gw.PendingCount, "正面敌方高费角色移入本地区只触发一次");
            gw.AnswerAt(0, Script.Manager.EffectEngine.DirectAskYesUid);
            Drain(game);
            Assert.IsFalse(watcher.IsCovert, "可选现身真实落地");
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "不支付现身费用");
        }

        /// <summary>
        /// 三条不收集边界：印刷费用＜5 / 不在本地区 / 忠诚不满足（免付费**不等于**免忠诚）。
        /// ★负例：把 `费用>=5` 删掉 ⇒ 第一条红；去掉 `EventCardSameAreaAsSelf` ⇒ 第二条红；
        ///        去掉 `UncoverRequiresLoyalty`（只留结算侧）⇒ 第三条的「不弹窗」红。
        /// </summary>
        [Scenario("SCN-LC002-ADMISSION-A70AFB3EB0") ]
        public void TestLC002_4_行为_三个边界都不收集()
        {
            // —— ① 费用 4：不够格 ——
            {
                var game = NewGame();
                string area = FirstArea(game);
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                GiveAssets(game, 1, 1);
                var lc002 = game.CardManager.CreateCardInstance(Load("LC002_chenganguohuangque"), 1);
                game.ZoneManager.MoveToArea(lc002, area, 1);
                lc002.IsCovert = true;

                OnField(game, Probe("T_b4_small_enemy", "小敌", CardCategory.Character, 4, 3), 2, area);
                Drain(game);

                Assert.IsTrue(lc002.IsCovert, "★印刷费用 4 ＜5 ⇒ 不触发（把『费用>=5』删掉时这里会红）");
                Assert.AreEqual(0, gw.PendingCount, "同上：连窗都不该弹");
            }

            // —— ② 另一个地区：不是「本地区」——
            {
                var game = NewGame();
                var areas = game.AreaManager.GetOrderedAreaUids();
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                GiveAssets(game, 1, 1);
                var lc002 = game.CardManager.CreateCardInstance(Load("LC002_chenganguohuangque"), 1);
                game.ZoneManager.MoveToArea(lc002, areas[0], 1);
                lc002.IsCovert = true;

                OnField(game, Probe("T_b4_far_enemy", "他区大敌", CardCategory.Character, 5, 3), 2, areas[1]);
                Drain(game);

                Assert.IsTrue(lc002.IsCovert,
                    "★敌方大角色进的是**另一个**地区 ⇒ 不触发（去掉 EventCardSameAreaAsSelf 时这里红）");
                Assert.AreEqual(0, gw.PendingCount);
            }

            // —— ③ 忠诚不满足：免付费 ≠ 免忠诚 ——
            {
                var game = NewGame();
                string area = FirstArea(game);
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                // 刻意**不给**资产 ⇒ 绿忠诚 0 ＜ 1（LC002 要求「绿1」）
                var lc002 = game.CardManager.CreateCardInstance(Load("LC002_chenganguohuangque"), 1);
                game.ZoneManager.MoveToArea(lc002, area, 1);
                lc002.IsCovert = true;

                Assert.IsFalse(game.PlayerManager.CanPayLoyalty(1, lc002.PlayerTemplate),
                    "前置：本用例场面确实**不满足** LC002 的忠诚需求");

                OnField(game, Probe("T_b4_big_enemy2", "大敌2", CardCategory.Character, 5, 3), 2, area);
                Drain(game);

                Assert.IsTrue(lc002.IsCovert,
                    "★『但仍需满足其忠诚需求』：忠诚不够 ⇒ 不能现身（免付费 ≠ 免忠诚）");
                Assert.AreEqual(0, gw.PendingCount,
                    "★收集阶段就该拦下（不让玩家选一个注定做不成的选项）");
            }
        }

        /// <summary>
        /// 【2026-11-22·用户报障】「本地区印刷费用≥5 的**敌方角色翻面现身**」同样要触发 LC002 的免付费现身。
        ///
        /// 用户原话：「LC002进入本地区时除了现在的情况还需要本地区印刷费用大于等于5的敌方角色
        /// **翻面现身**也能触发」。两条现身入口都算：
        ///  ① **效果驱动现身** `CardManager.RevealCard`（原地翻正，不换区）；
        ///  ② **玩家付费现身** `TurnManager.RevealCovert`（先暗藏移入本地区——那一刻**不是**"角色进场"、
        ///     不触发；真正触发的是现身那一下）。
        ///
        /// 为什么不用改 LC002 本身：`RevealCard` 是**进场触发链的薄封装**（`EnterTrigger` + `UncoverTrigger`
        /// 双广播，D39），所以旁观进场收集天然覆盖"现身"这条；此前缺的只是守门。
        /// ★负例：把 `EventCardRelation` 从「敌方」改掉 ⇒ ① 的"弹窗"红；把 `费用>=5` 放宽到 4 ⇒ ③ 边界红。
        /// </summary>
        [Scenario("SCN-LC002-REVEAL-ARRIVAL", "AREA_ARRIVAL_REVEAL")]
        public void TestLC002_敌方高费角色翻面现身也触发现身()
        {
            // —— ① 效果驱动现身（原地翻正，同地区）——
            {
                var game = NewGame();
                var areas = game.AreaManager.GetOrderedAreaUids();
                string area = areas[0];
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                GiveAssets(game, 1, 1);
                var lc002 = game.CardManager.CreateCardInstance(Load("LC002_chenganguohuangque"), 1);
                game.ZoneManager.MoveToArea(lc002, area, 1);
                lc002.IsCovert = true;

                // 先在**别的地区**落场再置暗（落在本地区正面就会立刻触发一次，见上一条用例）
                var big = OnField(game, Probe("T_b4_reveal_big", "现身大敌", CardCategory.Character, 5, 3), 2, areas[1]);
                big.SetCovert(true);
                game.ZoneManager.MoveToArea(big, area, 2);    // 暗藏状态移入本地区
                Drain(game);
                Assert.AreEqual(0, gw.PendingCount,
                    "前置：暗藏者移入不算『角色进场』（`EventCardFilter=类别:角色` 不命中）⇒ 此刻不应收集");
                Assert.IsTrue(lc002.IsCovert, "前置：程安国仍是暗藏者");

                int manaBefore = game.PlayerManager.GetAvailableMana(1);
                game.CardManager.RevealCard(big);    // ★翻面现身（原地翻正）
                Drain(game);

                Assert.IsFalse(big.IsCovert, "前置：现身成功");
                Assert.IsTrue(gw.PendingCount >= 1,
                    "★本地区印刷费用≥5 的敌方角色**翻面现身**也必须能令程安国现身（此前只测了『移入』）");
                gw.AnswerAt(0, Script.Manager.EffectEngine.DirectAskYesUid);
                Drain(game);

                Assert.IsFalse(lc002.IsCovert, "★相邻的程安国免付费现身");
                Assert.AreEqual(CardZone.AreaZone, lc002.CurrentZone, "翻面不移动");
                Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1),
                    "★『不需支付其费用』：一分钱都没扣");
            }

            // —— ② 玩家付费现身（暗藏移入不触发，现身才触发）——
            {
                var game = NewGame();
                var areas = game.AreaManager.GetOrderedAreaUids();
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                GiveAssets(game, 1, 1);
                GiveAssets(game, 2, 6);          // 付费现身的费用来源
                var lc002 = game.CardManager.CreateCardInstance(Load("LC002_chenganguohuangque"), 1);
                game.ZoneManager.MoveToArea(lc002, areas[0], 1);
                lc002.IsCovert = true;

                var big = OnField(game, Probe("T_b4_paid_big", "付费现身大敌", CardCategory.Character, 5, 3), 2, areas[1]);
                big.SetCovert(true);
                game.ZoneManager.MoveToArea(big, areas[0], 2);   // 暗藏状态移入本地区
                Drain(game);
                Assert.IsTrue(lc002.IsCovert,
                    "前置：暗藏者移入**不是**角色进场（`EventCardFilter=类别:角色` 不命中）⇒ 不触发");

                game.TurnManager.FirstPlayerId = 2;
                game.TurnManager.PriorityPlayerId = 2;
                game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
                Assert.IsTrue(game.TurnManager.RevealCovert(2, big.UID), "前置：付费现身应被接受");
                Drain(game);

                Assert.IsFalse(big.IsCovert, "前置：付费现身成功");
                Assert.IsTrue(gw.PendingCount >= 1, "★付费现身与效果现身同一条链，同样触发 LC002");
            }

            // —— ③ 边界：费用 4 的敌方角色翻面现身 ⇒ 不触发 ——
            {
                var game = NewGame();
                string area = FirstArea(game);
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                GiveAssets(game, 1, 1);
                var lc002 = game.CardManager.CreateCardInstance(Load("LC002_chenganguohuangque"), 1);
                game.ZoneManager.MoveToArea(lc002, area, 1);
                lc002.IsCovert = true;

                var small = OnField(game, Probe("T_b4_reveal_small", "现身小敌", CardCategory.Character, 4, 3), 2, area);
                small.SetCovert(true);
                game.CardManager.RevealCard(small);
                Drain(game);

                Assert.IsFalse(small.IsCovert, "前置：小敌确实现了身");
                Assert.AreEqual(0, gw.PendingCount,
                    "★印刷费用 4 ＜5 ⇒ 现身也不触发（把『费用>=5』放宽时这里红）");
                Assert.IsTrue(lc002.IsCovert, "同上的行为侧断言");
            }
        }

        /// <summary>
        /// **结算侧**忠诚闸的独立探针（不带触发收集，直接发动一条 Uncover 能力）：
        /// 忠诚不足 ⇒ 不翻面；补上资产后同一能力 ⇒ 翻面且不扣费。
        /// ★负例：拆掉 `EffectEngine` 的 `UncoverRequiresLoyalty` 分支 ⇒ 第一条红（收集阶段的闸在本用例里没参与）。
        /// </summary>
        [Scenario("SCN-LC002-ADMISSION-1DA0602DC1") ]
        public void TestLC002_4_行为_结算侧忠诚闸独立生效()
        {
            var game = NewGame();
            string area = FirstArea(game);

            // 施术者：正面角色，带一条"令目标暗藏者现身（免付费但仍查忠诚）"的激活能力
            var actorTpl = Probe("T_b6_actor", "施术者");
            actorTpl.EffectDataList.Add(new EffectData
            {
                EffectId = "T_b6_reveal",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 0,
                UncoverRequiresLoyalty = true,
                Target = new TargetSpec { Kind = TargetKind.Covert, NeedsSelection = true, CanTargetSelf = true },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Uncover } },
            });
            var actor = OnField(game, actorTpl, 1, area);
            var e = Find(actor.PlayerTemplate, "T_b6_reveal");
            Assert.IsNotNull(e, "前置：探针能力存在");
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            AdvanceToMyActionStep(game, 1);

            // ① 忠诚不足（没有任何资产 ⇒ 绿 0 ＜ 1）：不翻面
            var covert1 = game.CardManager.CreateCardInstance(Load("LC002_chenganguohuangque"), 1);
            game.ZoneManager.MoveToArea(covert1, area, 1);
            covert1.IsCovert = true;
            Assert.IsFalse(game.PlayerManager.CanPayLoyalty(1, covert1.PlayerTemplate), "前置：忠诚确实不足");

            bool ok1 = game.EffectEngine.ActivateAbility(actor, e, covert1);
            Assert.IsTrue(ok1, "前置：能力本身应被接受（缺的是忠诚，不是行动窗口）");
            Drain(game);
            Assert.IsTrue(covert1.IsCovert,
                "★结算侧权威复检：忠诚不足 ⇒ 不翻面（拆掉 EffectEngine 那道闸时这里会红）");

            // ② 补上全色域资产（忠诚满足）：同一能力 ⇒ 翻面，且**不扣费**
            GiveAssets(game, 1, 1);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, covert1.PlayerTemplate), "前置：忠诚已满足");
            AdvanceToMyActionStep(game, 1);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            var covert2 = game.CardManager.CreateCardInstance(Load("LC002_chenganguohuangque"), 1);
            game.ZoneManager.MoveToArea(covert2, area, 1);
            covert2.IsCovert = true;

            bool ok2 = game.EffectEngine.ActivateAbility(actor, e, covert2);
            Assert.IsTrue(ok2, "前置：第二次发动也应被接受");
            Drain(game);
            Assert.IsFalse(covert2.IsCovert, "忠诚满足 ⇒ 现身");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1),
                "★效果驱动的现身不收费（『不需支付其费用』）");
        }

        // ==================== ⑦ LC029 组织营救（对战可用项：移回本方角色） ====================

        /// <summary>
        /// 结构：快速行动 ＋ 目标**本方**角色（含自身）＋ 移回**拥有者**手上；**两条模式**（移回 / 得 2 名誉点）。
        /// ★负例：去掉 Friendly ⇒ 结构红；把 PlayTiming 改成 MainPhase ⇒ 结构红。
        /// </summary>
        public void TestLC029_结构_快速行动移回本方角色()
        {
            var e = Find(Load("LC029_zuzhiyingjiu"), "LC029_1_BounceOwnCharacter");
            Assert.IsNotNull(e, "应有『快速行动：选择一项』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出结算");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "★『快速行动』");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind);
            Assert.IsTrue(e.Target.NeedsSelection, "需要选目标角色");
            Assert.IsTrue(e.Target.CanTargetSelf, "卡文未写『另一个』⇒ 可指定自己");
            Assert.IsNotNull(e.Target.Restrictions, "★『**本方**角色』必须限定归属");
            Assert.AreEqual(1, e.Target.Restrictions.Count);
            Assert.AreEqual(TargetRestriction.Friendly, e.Target.Restrictions[0]);
            Assert.AreEqual(1, e.Actions.Count);
            Assert.AreEqual(ActionVerb.Bounce, e.Actions[0].Verb, "『移回其拥有者手上』");
        }

        /// <summary>
        /// 结构：**选择一项**的两条模式——① 移回本方角色（带目标）；② 获得 2 名誉点（无目标）。
        /// 名誉点按 2026-11-08 用户口径＝**对战可用资源**、以指示物形式放在秘社上。
        /// ★负例：删掉 Modes ⇒ 红；模式2 写成 `Gain` 而不是 `PlaceCounter` ⇒ 红。
        /// </summary>
        public void TestLC029_结构_模式2获得两名誉点()
        {
            var e = Find(Load("LC029_zuzhiyingjiu"), "LC029_1_BounceOwnCharacter");
            Assert.IsTrue(e.HasModes, "★『选择一项』必须声明 Modes（原 FAQ『战役专用』已按新口径失效）");
            Assert.AreEqual(2, e.Modes.Count, "卡文两项");

            var m0 = e.ModeAt(0);
            Assert.AreEqual(TargetKind.Character, m0.Target.Kind, "模式1 目标＝角色");
            Assert.AreEqual(ActionVerb.Bounce, m0.Actions[0].Verb);

            var m1 = e.ModeAt(1);
            Assert.AreEqual(TargetKind.None, m1.Target.Kind, "★模式2 无目标（『你获得…』不指定任何卡/地区）");
            Assert.IsFalse(m1.Target.NeedsSelection, "无目标 ⇒ 不该要求玩家选");
            Assert.AreEqual(1, m1.Actions.Count);
            Assert.AreEqual(ActionVerb.PlaceCounter, m1.Actions[0].Verb,
                "★『获得名誉点』＝在秘社上放**名誉点指示物**（不是 Gain 属性通道）");
            Assert.AreEqual(global::Script.Manager.EffectEngine.RenownMarker, m1.Actions[0].Args[0]);
            Assert.AreEqual("2", m1.Actions[0].Args[1], "【名誉点】【名誉点】＝2 个");
            Assert.AreEqual("己方秘社", m1.Actions[0].Args[2], "★放在**本方秘社**上");
        }

        /// <summary>
        /// 端到端：模式2 打出 ⇒ 本方秘社上多 2 个名誉点指示物；对手秘社不受影响。
        /// ★负例：把 `己方秘社` 改成 `所有秘社` ⇒ 对手那侧也 +2，第二条断言红。
        /// </summary>
        [Scenario("SCN-LC029-ADMISSION-6BE3DEE7C8") ]
        public void TestLC029_行为_模式2获得两名誉点()
        {
            var game = NewGame();
            string area = FirstArea(game);
            AdvanceToMyActionStep(game, 1);
            GiveAssets(game, 1, 4);

            int mineBefore = game.EffectEngine.GetRenown(1);
            int theirsBefore = game.EffectEngine.GetRenown(2);

            var card = game.CardManager.CreateCardInstance(Load("LC029_zuzhiyingjiu"), 1);
            game.ZoneManager.MoveToHand(card, 1);

            bool ok = game.TurnManager.PlayCard(1, card.UID, modeIndex: 1);
            Assert.IsTrue(ok, "前置：模式2（无目标）应能打出");
            Drain(game);

            Assert.AreEqual(mineBefore + 2, game.EffectEngine.GetRenown(1),
                "★『你获得【名誉点】【名誉点】』⇒ 本方秘社 +2 个名誉点指示物");
            Assert.AreEqual(theirsBefore, game.EffectEngine.GetRenown(2), "对手秘社不动");
        }

        /// <summary>
        /// 端到端：打出 ⇒ 目标本方角色回手；**敌方**角色不是合法目标（被拒）。
        /// ★负例：去掉 `Friendly` ⇒ 第二条红（敌方角色也能被移回）。
        /// </summary>
        [Scenario("SCN-LC029-ADMISSION-64B8C1EED2") ]
        public void TestLC029_行为_只移回本方角色()
        {
            var game = NewGame();
            string area = FirstArea(game);
            AdvanceToMyActionStep(game, 1);
            GiveAssets(game, 1, 4);

            var mine = OnField(game, Probe("T_b6_mine", "本方角色"), 1, area);
            var theirs = OnField(game, Probe("T_b6_theirs", "敌方角色"), 2, area);

            var card = game.CardManager.CreateCardInstance(Load("LC029_zuzhiyingjiu"), 1);
            game.ZoneManager.MoveToHand(card, 1);

            bool badPlay = game.TurnManager.PlayCard(1, card.UID, targetCardUid: theirs.UID, modeIndex: 0);
            Assert.IsFalse(badPlay, "★『目标**本方**角色』：敌方角色不是合法目标（去掉 Friendly 时这里会红）");
            Assert.AreEqual(CardZone.AreaZone, theirs.CurrentZone, "被拒 ⇒ 敌方角色原地不动");

            bool ok = game.TurnManager.PlayCard(1, card.UID, targetCardUid: mine.UID, modeIndex: 0);
            Assert.IsTrue(ok, "前置：打到本方角色上应成功");
            Drain(game);

            Assert.AreEqual(CardZone.Hand, mine.CurrentZone,
                "★『移回其**拥有者**手上』⇒ 回到手牌（没进墓地/没留在场上）");
            Assert.AreEqual(1, mine.OwnerId, "拥有者仍是玩家1");
        }

        // ==================== ⑧ LC001 西比尔：持续检视自己牌库顶 ====================

        /// <summary>
        /// 结构：一条**静态授权**（`StaticKind.AllowInspectOwnDeckTop`），不是一次性 Predict/Inspect。
        /// ★负例：把 Timing 改成 CharacterActivated ⇒ 结构红。
        /// </summary>
        public void TestLC001_结构_持续检视牌库顶授权()
        {
            var e = Find(Load("LC001_xibier"), "LC001_1_InspectOwnDeckTopAnyTime");
            Assert.IsNotNull(e, "应有『持续：你可以随时检视你的牌库顶牌』");
            Assert.AreEqual(EffectTiming.Static, e.Timing, "★『持续』＝Static（不是一次性 Predict/Inspect）");
            Assert.AreEqual(ZoneScope.AreaZone, e.Scope, "正面在争夺区期间生效");
            Assert.IsNotNull(e.StaticEffects, "必须走静态通道");
            Assert.AreEqual(1, e.StaticEffects.Count);
            Assert.AreEqual(StaticKind.AllowInspectOwnDeckTop, e.StaticEffects[0].Kind);
        }

        /// <summary>
        /// 判据纯函数：正面在场 ⇒ 授权；暗藏 / 不在场 / 别人的卡 ⇒ 不授权。
        /// ★负例：去掉 `IsCovert` 复检 ⇒ 第二条红；去掉控制者比对 ⇒ 第三条红。
        /// </summary>
        public void TestLC001_行为_授权判据()
        {
            var game = NewGame();
            string area = FirstArea(game);

            Assert.IsFalse(DeckTopInspectRule.CanInspectOwnDeckTop(1, game.CardManager),
                "场上没有西比尔 ⇒ 不授权");

            var sybil = OnField(game, Load("LC001_xibier"), 1, area);
            Assert.IsTrue(DeckTopInspectRule.CanInspectOwnDeckTop(1, game.CardManager),
                "★西比尔正面在争夺区 ⇒ 控制者获得『随时检视自己牌库顶』");

            sybil.IsCovert = true;
            Assert.IsFalse(DeckTopInspectRule.CanInspectOwnDeckTop(1, game.CardManager),
                "★暗藏者不提供持续规则 ⇒ 授权失效（去掉 IsCovert 复检时这里会红）");
            sybil.IsCovert = false;

            Assert.IsFalse(DeckTopInspectRule.CanInspectOwnDeckTop(2, game.CardManager),
                "★授权只给**控制者**：对手不能借这张卡看自己的牌库顶（去掉控制者比对时这里会红）");
        }

        /// <summary>
        /// 快照按座位下发：授权者拿到 `DeckTopReveal`（且只是**顶那一张**），对手恒 null，
        /// 双方 `Zones` 里的牌库条目仍全是占位（顺序不泄露）。
        /// ★负例：去掉 `FilterDeckTopPeek` ⇒ 第一条红；把它改成"对所有人填" ⇒ 第二条红。
        /// </summary>
        public void TestLC001_行为_快照只发给授权者且不泄露顺序()
        {
            var game = NewGame();
            string area = FirstArea(game);
            OnField(game, Load("LC001_xibier"), 1, area);

            var deck1 = game.ZoneManager.GetZoneCards(CardZone.Deck, 1);
            Assert.IsTrue(deck1 != null && deck1.Count > 0, "前置：玩家1 牌库非空");
            string topUid = deck1[0].PlayerTemplate?.UID ?? "";

            var full = game.BuildSnapshot();
            Assert.IsNotNull(full, "前置：快照可构建");
            Assert.IsTrue(full.DeckTopPeekPlayers.Contains(1), "★快照应登记『玩家1 可检视自己牌库顶』");

            var v1 = Script.Net.SnapshotFilter.ForPlayer(full, 1);
            Assert.IsNotNull(v1.DeckTopReveal, "★授权者拿到牌库顶引用（不填时这里会红）");
            Assert.AreEqual(topUid, v1.DeckTopReveal.TemplateUid, "下发的必须是**牌库顶**那一张");
            Assert.AreEqual(1, v1.DeckTopReveal.ZoneOwnerId, "且是**自己**的牌库");

            var v2 = Script.Net.SnapshotFilter.ForPlayer(full, 2);
            Assert.IsNull(v2.DeckTopReveal, "★对手拿不到（改成对所有人填时这里会红）");

            // 牌库条目对双方都仍是占位 ⇒ 顺序/内容不泄露
            foreach (var r in v1.Zones)
                if (r != null && r.Zone == CardZone.Deck)
                    Assert.IsTrue(r.IsHidden, "★牌库条目仍必须是隐藏占位（顶牌走独立字段，不混进桶里）");
            foreach (var r in v2.Zones)
                if (r != null && r.Zone == CardZone.Deck)
                    Assert.IsTrue(r.IsHidden, "★对手侧同理");
        }

        /// <summary>
        /// 【FIX07·2026-11-14】授权与下发的顶牌**随状态变化实时更新**（不是建局时算一次就缓存）：
        /// ① 顶牌被抽走 ⇒ 下次下发的是**新**顶牌；② 来源变暗藏 ⇒ 立即撤销；
        /// ③ 恢复正面 ⇒ 回来；④ 夺控 ⇒ 授权**转移**给新控制者；⑤ 离场 ⇒ 撤销。
        ///
        /// 与界面侧 `GuiLC001_顶牌变更与来源失效立即更新` 同一口径（那边验控件，这边验投影）：
        /// 用户问题"LC001 在场时鼠标悬浮牌库不能看顶牌"的修复不能只是"某一次弹对了"。
        /// ★负例：把 `FillDeckTopPeekPlayers` 提到建局时算一次（缓存）⇒ ②④⑤ 全红。
        /// </summary>
        [Scenario("SCN-LC001-ADMISSION-C15D75C0A7") ]
        public void TestLC001_授权与快照随来源顶牌变化更新()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var sybil = OnField(game, Load("LC001_xibier"), 1, area);

            string TopUidOf(int seat)
                => Script.Net.SnapshotFilter.ForPlayer(game.BuildSnapshot(), seat).DeckTopReveal?.Uid;

            string topA = TopUidOf(1);
            Assert.IsFalse(string.IsNullOrEmpty(topA), "前置：授权后应下发顶牌 A");

            // ① 换顶
            var topCard = game.CardManager.GetInstance(topA);
            Assert.IsNotNull(topCard, "前置：顶牌实例应可取");
            game.ZoneManager.MoveToHand(topCard, 1);
            string topB = TopUidOf(1);
            Assert.IsFalse(string.IsNullOrEmpty(topB), "换顶后仍应有顶牌");
            Assert.IsFalse(string.Equals(topA, topB, System.StringComparison.Ordinal),
                "★顶牌被抽走后必须换成**新**顶牌（把顶牌结果缓存住会让这里红）");

            // ② 来源变暗藏 ⇒ 撤销
            sybil.SetCovert(true);
            Assert.IsNull(TopUidOf(1), "★暗藏者不提供持续规则 ⇒ 授权立即撤销");

            // ③ 恢复正面 ⇒ 回来
            sybil.SetCovert(false);
            Assert.AreEqual(topB, TopUidOf(1), "恢复正面后授权与顶牌都应回来");

            // ④ 夺控 ⇒ 转移（原控制者失去；新控制者按**自己的**牌库顶获得）
            sybil.ControllerId = 2;
            Assert.IsNull(TopUidOf(1), "★夺控后原控制者失去授权");
            Assert.IsFalse(string.IsNullOrEmpty(TopUidOf(2)), "★新控制者据自己的牌库顶获得授权");
            sybil.ControllerId = 1;

            // ⑤ 离场 ⇒ 撤销
            game.ZoneManager.MoveToGraveyard(sybil, 1);
            Assert.IsNull(TopUidOf(1), "★离场后授权撤销");
        }
    }
}
