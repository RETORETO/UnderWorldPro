using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【S06·2026-11-14】对象**身份**与事件历史事实（`IDENTITY.LOCK`）。
    ///
    /// <para>修的是什么（JC 报告 J07 ＋ XQ 报告 Q08 ＋ 死亡事实三该）：</para>
    ///  · 延后动作（入堆叠 → 挂起 → 续算 → 生效）原先只比**版本号**，甚至什么都不比：
    ///    "本卡/自身/该角色"类动作在来源换身份后仍会把效果落到**新身份**上，或从"取不到"静默回落 `target`
    ///    （=落到封印卡自己身上）；
    ///  · 死亡触发的结算发生在"卡已进墓地"之后：`ResetToBaseState()` 清运行期授予、
    ///    进墓地会把控制者重置成拥有者 ⇒ 用实时状态判"本方灵体角色死亡"会答错。
    ///
    /// <para>本套件钉住四件事：</para>
    ///  ① <see cref="LockedCardRef"/> 的三种失败可区分（身份／版本／未锁定旧数据）；
    ///  ② **生产入栈后变版 ⇒ 不处理新身份**（JC100 减防宿主、JC110 横置宿主），并配未变版正常对照；
    ///  ③ 死亡瞬间的**当前有效关键词**与**控制者**按事件事实保存（灵体被授予后死亡、夺控角色死亡）；
    ///  ④ J07／Q08 列出的卡**声明**确实打开了动作级身份锁（防止以后被静默删掉）。
    ///
    /// <para>口径纪律：未锁定（旧条目/旧存档）一律走原路径、不新增失败；本套件不通过构造原子期响应窗口造场景，
    /// 变版都发生在"条目已入堆叠、尚未结算"这一真实窗口内（宿主回手／回场）。</para>
    /// </summary>
    public class RuleManagementIdentityTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261114 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string dir, string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(dir + file + ".tres");
            Assert.IsNotNull(tmpl, "应能加载模板：" + file);
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Effect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, int defense = 3,
            CardCategory cat = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0, CategoryFlag = cat, Defense = defense,
            };
            t.SubCategories.Add("人类");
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

        private static void GiveAssets(GameInitializer game, int pid, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var tmpl = new PlayerCardData
                {
                    UID = $"T_s06_asset_{pid}_{i}", CardName = "探针资产",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                foreach (CardColor c in System.Enum.GetValues<CardColor>()) tmpl.Colors.Add(c);
                foreach (MagicDomain d in System.Enum.GetValues<MagicDomain>()) tmpl.MagicDomains.Add(d);
                tmpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(tmpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        private static void Drain(GameInitializer game)
        {
            for (int i = 0; i < 60 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>触发排序视图桩：全部触发直接入堆叠（不排序、不弹窗）——与 JPEG 批的测试同款。</summary>
        private sealed class 直接入栈触发视图 : Script.Interfaces.ITriggerView
        {
            public readonly List<StackEffectInstance> Collected = new List<StackEffectInstance>();

            public void OpenTriggerOrderForPlayer(int ownerPlayerId, List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                if (triggers != null) Collected.AddRange(triggers);
                onEnterStack?.Invoke(triggers);
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked) => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<StackEffectInstance> entries) { }
        }

        // ==================== ① 引用锁本体：三种失败可区分 ====================

        /// <summary>
        /// 只有版本号是不够的：**另一张卡**可能恰好同版本号。锁定必须带 UID，
        /// 否则"旧条目的来源已换成另一张卡"会被判成"还是原来那张"。
        /// </summary>
        public void TestLockedCardRef_身份不符与版本变化可区分()
        {
            var game = NewGame();
            var area = Area(game, 0);
            var a = OnField(game, Probe("T_s06_lock_a"), 1, area);
            var b = OnField(game, Probe("T_s06_lock_b"), 1, area);

            var locked = LockedCardRef.Lock(a, LockPurpose.Source, "TestLockedCardRef");
            Assert.IsTrue(locked.IsLocked, "有实例 ⇒ 必须真的锁住（UID＋版本）");
            Assert.AreEqual(a.VersionId, locked.Version, "锁定版本＝锁定时的 VersionId");
            Assert.AreEqual(LockCheck.Match, locked.Check(a), "同一实例未变版 ⇒ Match");

            // ① 同版本号但**另一张卡** ⇒ 身份不符（只比版本号的旧实现会判成 Match）
            Assert.AreEqual(a.VersionId, b.VersionId, "前置：两张探针的版本号相同（这正是只比版本号会漏的原因）");
            Assert.AreEqual(LockCheck.IdentityChanged, locked.Check(b), "UID 不符 ⇒ IdentityChanged");

            // ② 同 UID 但版本变了 ⇒ 版本变化
            var before = a.VersionId;
            a.BumpVersion();
            Assert.AreNotEqual(before, a.VersionId, "前置：BumpVersion 确实改了版本号");
            Assert.AreEqual(LockCheck.VersionChanged, locked.Check(a), "同 UID 变版 ⇒ VersionChanged");

            // ③ 旧数据/未锁定 ⇒ NoLock，调用方必须走原路径（不新增失败）
            var none = LockedCardRef.Unlocked(LockPurpose.Source);
            Assert.IsFalse(none.IsLocked, "未锁定");
            Assert.AreEqual(LockCheck.NoLock, none.Check(a), "未锁定 ⇒ NoLock（fail-open，旧行为逐字不变）");

            // ④ 锁定对象消失
            Assert.AreEqual(LockCheck.NotFound, locked.Check(null), "实例不存在 ⇒ NotFound");
            Assert.IsTrue(LockedCardRef.Blocks(LockCheck.IdentityChanged), "身份不符必须阻断");
            Assert.IsFalse(LockedCardRef.Blocks(LockCheck.NoLock), "未锁定**不得**阻断");
        }

        // ==================== ② JC100：封印宿主离场/变版 ====================

        /// <summary>
        /// 【J07·JC100】**未变版对照**：宿主不动 ⇒ 正常 -1 防御力，结果记 Completed。
        /// 没有这条，"减防永远不发生"也能让下面两条通过。
        /// </summary>
        [Scenario("SCN-JC100-3-NORMAL")]
        public void TestJC100_宿主未变版正常减防()
        {
            var game = NewGame();
            var area = Area(game, 0);
            GiveAssets(game, 1, 2);
            var host = OnField(game, Probe("T_s06_100_host", defense: 3), 1, area);
            var jc100 = game.CardManager.CreateCardInstance(Load(JcDir, "JC100_jianyahuanxiang"), 1);
            game.ZoneManager.MoveToHand(jc100, 1);

            TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = true });
            game.TurnManager.SetTriggerView(new 直接入栈触发视图());

            Assert.IsTrue(game.TurnManager.SealCard(jc100, host), "前置：封印成功（广播 OnSealed）");
            var entry = game.StackManager.Top;
            Assert.IsNotNull(entry, "支付后该触发应已入堆叠");
            Assert.IsNotNull(entry.SealedHostLock, "入栈时必须携带**封印宿主事实锁**（S06）");
            Assert.AreEqual(host.UID, entry.SealedHostLock.Uid, "锁的 UID＝宿主");
            Assert.AreEqual(LockPurpose.SealedHost, entry.SealedHostLock.Purpose, "用途＝封印宿主");

            Drain(game);
            Assert.AreEqual(2, host.CurrentDefense, "3 防御 −1 ⇒ 2（对照：宿主没被移动，效果照常）");
        }

        [Scenario("SCN-JC100-DECLINE-TRIGGER-PUBLISHES-UNLOCKED-RESPONSE")]
        public void TestJC100_放弃触发或选择不支付后发布可响应快照()
        {
            foreach (bool declinePayment in new[] { false, true })
            {
                var game = BtFixture.Game();
                string area = Area(game, 0);
                var host = OnField(game, Probe("T_jc100_decline_host"), 1, area);
                var fang = BtFixture.Hand(game, "JC100_jianyahuanxiang");
                var quickTemplate = JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi");
                var quick = Effect(quickTemplate, "WM004_2_QuickFlickerSelf");
                var first = OnField(game, quickTemplate, 1, area);
                var response = OnField(game, quickTemplate, 1, area);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(first, quick, null));
                var waiting = game.StackManager.Top;
                Assert.IsNotNull(waiting, "已有真实快速能力在等待结算");

                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
                Script.Net.GameSnapshot published = null;
                game.TurnManager.OnAsyncSettlementCompleted += () => published = game.BuildSnapshotFor(1);
                int mana = game.PlayerManager.GetAvailableMana(1);
                int defense = host.CurrentDefense;
                Assert.IsTrue(game.TurnManager.SealCard(fang, host));
                Assert.IsTrue(game.TurnManager.IsAtomicLocked);
                var order = gateway.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                Assert.AreEqual("JC100_3_PayToWeakenSealingHost", order.OptionEffectIds[0]);
                if (declinePayment)
                {
                    gateway.AnswerOrderAt(0, 0);
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
                    gateway.AnswerAt(0, "__optpay_no");
                }
                else gateway.CancelAt(0);

                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "放弃时不付费");
                Assert.AreEqual(defense, host.CurrentDefense, "放弃时宿主不减防");
                Assert.AreEqual(waiting, game.StackManager.Top, "原有堆叠等待正常响应");
                Assert.IsNotNull(published, "排序收尾必须发布权威快照");
                Assert.IsTrue(published.View.ActivatableUids.Contains(response.UID), "客户端必须在终态快照中恢复快速能力");
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(response, quick, null));
                Assert.AreEqual(response.UID, game.StackManager.Top.SourceCardUid, "下一次快速能力可实际入堆叠");
            }
        }

        /// <summary>
        /// 【J07·JC100】**宿主回手**（真实响应窗口内合法移动）：旧触发不得把 -1 防御落到任何卡上，
        /// 结果记 `NotPerformed`。
        /// 旧实现：宿主已不在场 ⇒ `Source.SealedBy` 空 ⇒ 解析回落 `target`（＝宿主/封印卡）⇒ 静默扣防。
        /// </summary>
        [Scenario("SCN-CONTRACT-SEALED-HOST-LEFT")]
        [Scenario("SCN-JC100-3-HOST-LEFT-NO-EFFECT")]
        public void TestJC100_宿主离场后结算不落到任何卡()
        {
            var game = NewGame();
            var area = Area(game, 0);
            GiveAssets(game, 1, 2);
            var host = OnField(game, Probe("T_s06_100_leave", defense: 3), 1, area);
            var jc100 = game.CardManager.CreateCardInstance(Load(JcDir, "JC100_jianyahuanxiang"), 1);
            game.ZoneManager.MoveToHand(jc100, 1);
            int sealedDefenseBefore = jc100.CurrentDefense;

            TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = true });
            game.TurnManager.SetTriggerView(new 直接入栈触发视图());

            Assert.IsTrue(game.TurnManager.SealCard(jc100, host), "前置：封印成功");
            Assert.IsNotNull(game.StackManager.Top, "前置：已入堆叠（效果尚未结算）");

            // 入堆叠之后、结算之前：宿主回手（这是对手用真实响应能做到的合法移动）
            game.ZoneManager.MoveToHand(host, host.OwnerId);
            Assert.AreEqual(CardZone.Hand, host.CurrentZone, "前置：宿主已在手牌");

            Drain(game);

            Assert.AreEqual(3, host.CurrentDefense, "离场宿主的防御不得被旧触发改动（旧实现会静默扣 1）");
            Assert.AreEqual(sealedDefenseBefore, jc100.CurrentDefense,
                "**不得回落成封印卡自己**（旧实现取不到宿主时的兜底就是它）");
            var outcome = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(outcome, "Gain 必须留下结果记录");
            Assert.AreEqual(ActionOutcomeKind.NotPerformed, outcome.Kind,
                "封印宿主事实失配 ⇒ NotPerformed（不是'做成 0 点'）");
        }

        /// <summary>
        /// 【J07·JC100】**宿主回手再回场**（同 UID、版本已变 = 新身份）：旧触发不得把 -1 防御加到新身份。
        /// 与上一条的区别：上一条"取不到宿主"，这条"取得到但已不是那个身份"——两条失败原因不同，都要拦。
        /// </summary>
        [Scenario("SCN-CONTRACT-IDENTITY-STALE")]
        [Scenario("SCN-JC100-3-HOST-VERSION-CHANGED")]
        public void TestJC100_宿主变版后不处理新身份()
        {
            var game = NewGame();
            var area = Area(game, 0);
            GiveAssets(game, 1, 2);
            var host = OnField(game, Probe("T_s06_100_rever", defense: 3), 1, area);
            var jc100 = game.CardManager.CreateCardInstance(Load(JcDir, "JC100_jianyahuanxiang"), 1);
            game.ZoneManager.MoveToHand(jc100, 1);

            TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = true });
            game.TurnManager.SetTriggerView(new 直接入栈触发视图());

            Assert.IsTrue(game.TurnManager.SealCard(jc100, host), "前置：封印成功");
            var entry = game.StackManager.Top;
            Assert.IsNotNull(entry, "前置：已入堆叠");
            Assert.IsNotNull(entry?.SealedHostLock, "前置：入栈条目必须带锁（无锁时下面的版本比对无意义）");
            if (entry?.SealedHostLock == null) return;
            int lockedVersion = entry.SealedHostLock.Version;

            // 回手 → 回场（同 UID、新身份）
            game.ZoneManager.MoveToHand(host, host.OwnerId);
            game.ZoneManager.MoveToArea(host, area, host.OwnerId);
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, "前置：宿主已回到场上");
            Assert.AreNotEqual(lockedVersion, host.VersionId,
                "前置：回手再回场必 BumpVersion（同 UID 的新身份）");

            Drain(game);

            Assert.AreEqual(3, host.CurrentDefense, "旧条目不得把 -1 防御加到**新身份**上");
            var outcome = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(outcome, "Gain 必须留下结果记录");
            Assert.AreEqual(ActionOutcomeKind.NotPerformed, outcome.Kind, "版本已变 ⇒ NotPerformed");
        }

        // ==================== ② JC110：封印宿主变版不横置新身份 ====================

        /// <summary>
        /// 【J07·JC110】「被封印时：横置或重置**该角色**」——宿主回手再回场后，
        /// 旧触发**不得横置新身份**，也不得回落成横置封印卡自己。
        /// </summary>
        [Scenario("SCN-JC110-2-HOST-VERSION-CHANGED")]
        public void TestJC110_事件宿主变版不横置新身份()
        {
            var game = NewGame();
            var area = Area(game, 0);
            GiveAssets(game, 1, 2);
            var host = OnField(game, Probe("T_s06_110_host", defense: 3), 1, area);
            var jc110 = game.CardManager.CreateCardInstance(Load(JcDir, "JC110_xianrendelvdi"), 1);
            game.ZoneManager.MoveToHand(jc110, 1);
            host.SetTapped(false);

            TestGateway.Install(game, new AutoAnswerGateway { ModeChoice = 0 });   // 模式①＝横置
            game.TurnManager.SetTriggerView(new 直接入栈触发视图());

            Assert.IsTrue(game.TurnManager.SealCard(jc110, host), "前置：封印成功（广播 OnSealed）");
            var entry = game.StackManager.Top;
            Assert.IsNotNull(entry, "前置：已入堆叠");
            Assert.IsNotNull(entry.SealedHostLock, "入栈时必须携带封印宿主事实锁");
            int lockedVersion = entry.SealedHostLock.Version;

            game.ZoneManager.MoveToHand(host, host.OwnerId);
            game.ZoneManager.MoveToArea(host, area, host.OwnerId);
            Assert.AreNotEqual(lockedVersion, host.VersionId, "前置：宿主已是新身份");

            Drain(game);

            Assert.IsFalse(host.IsTapped, "旧条目不得横置**变版后的新身份**（旧实现会照旧横置）");
            Assert.IsFalse(jc110.IsTapped, "也不得回落成横置封印卡自己");
            var outcome = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(outcome, "Tap 必须留下结果记录");
            Assert.AreEqual(ActionOutcomeKind.NotPerformed, outcome.Kind, "宿主事实失配 ⇒ NotPerformed");
        }

        // ==================== ③ 死亡事实：当前有效关键词 / 控制者 ====================

        /// <summary>
        /// 【JC105 门禁】"另一个本方**灵体**角色死亡"里的"灵体"是**死亡那一刻**的当前有效关键词。
        /// 运行期授予的灵体在离场时被清空 ⇒ 结算阶段读实时值会答"没有"（条件静默不成立）。
        /// </summary>
        public void Test死亡事实_运行期灵体死亡后仍按事件事实判定()
        {
            var game = NewGame();
            var area = Area(game, 0);
            var victim = OnField(game, Probe("T_s06_spirit", defense: 2), 1, area);
            Assert.IsFalse(victim.HasActiveKeyword("灵体"), "前置：探针本身不是灵体");

            victim.Grant("Keyword", "灵体", 1);
            Assert.IsTrue(victim.HasActiveKeyword("灵体"), "前置：已运行期授予灵体");
            Assert.IsFalse(game.CardManager.GetInstance(victim.UID) == null, "前置：实例在册");

            // 真实死亡流程（DestroyInstance → ResolveDeath → 广播 → 进墓地 → ResetToBaseState）
            game.CardManager.DestroyInstance(victim, 2);
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "前置：已进墓地");
            Assert.IsFalse(victim.HasActiveKeyword("灵体"), "离场清空了运行期授予 ⇒ **实时值**已不是灵体");
            Assert.IsTrue(victim.HadActiveKeywordAtDeath("灵体"),
                "死亡瞬间的当前有效关键词必须保留（否则 JC105 的门禁在结算阶段恒不成立）");
            Assert.IsFalse(victim.HadActiveKeywordAtDeath("声望"), "没授予过的关键词不得凭空为真");
        }

        /// <summary>
        /// 【S06】死亡卡的**控制者按死亡事实**取：夺控来的敌方角色死亡后进墓地会被重置成拥有者，
        /// 用实时控制者会把"我方角色死亡"判成敌方（JC031/JC090/JC105 的门禁都读这条）。
        /// </summary>
        [Scenario("SCN-CONTRACT-DEATH-FACT")]
        [Scenario("SCN-JC031-1-CONTROLLED-THEN-DIED")]
        public void Test死亡事实_夺控角色死亡仍按死亡时控制者判定()
        {
            var game = NewGame();
            var area = Area(game, 0);
            var victim = OnField(game, Probe("T_s06_takeover", defense: 2), 2, area);   // 原本是 P2 的卡
            // 夺控（与 `ZoneManager.TransferOwnership` 的公开可观测结果同一件事：控制者换人、拥有者不变）。
            // 该 helper 是 private，故此处只改控制者——被测的是"死亡时控制者事实"，不是夺控流程本身。
            victim.ControllerId = 1;
            Assert.AreEqual(2, victim.OwnerId, "前置：拥有者仍是 P2");
            Assert.AreEqual(1, victim.ControllerId, "前置：控制者是 P1");

            game.CardManager.DestroyInstance(victim, 1);

            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "前置：已死亡");
            Assert.AreEqual(2, victim.ControllerId, "前置：进墓地会把控制者重置成拥有者");
            Assert.AreEqual(1, victim.ControllerAtDeathOrNow,
                "死亡事实里的控制者＝P1（夺控方），不是拥有者 P2");
        }

        /// <summary>
        /// 【源码契约】死亡阵营判定必须读**死亡事实**入口，不能退回实时 `ControllerId`。
        ///
        /// 为什么需要这条：上面的属性用例只验 `ControllerAtDeathOrNow` 本身，
        /// 谓词若被改回 `contextCard.ControllerId`（负例 `s06-neg34` 实测**不会变红**），
        /// 行为缺陷就静默回来了。故按源码契约锁字面量与顺序（与 `ArenaInputFocusTests` 同款写法）。
        /// </summary>
        public void TestContract_死亡阵营判定读死亡事实()
        {
            using var f = Godot.FileAccess.Open("res://Script/Manager/EffectEngine.cs",
                Godot.FileAccess.ModeFlags.Read);
            Assert.IsTrue(f != null, "应能读到 EffectEngine.cs（export 的 include_filter 需含 Script/**/*.cs）");
            string src = f.GetAsText();

            int iAlly = src.IndexOf("case \"DiedAllyCharacter\"", System.StringComparison.Ordinal);
            int iSpirit = src.IndexOf("case \"DiedAllySpiritCharacter\"", System.StringComparison.Ordinal);
            int iVamp = src.IndexOf("case \"DiedVampireCharacter\"", System.StringComparison.Ordinal);
            Assert.IsTrue(iAlly > 0, "应存在 `case \"DiedAllyCharacter\"` 分支");
            Assert.IsTrue(iSpirit > iAlly, "`DiedAllySpiritCharacter` 应排在 `DiedAllyCharacter` 之后");
            Assert.IsTrue(iVamp > iSpirit, "`DiedVampireCharacter` 应排在 `DiedAllySpiritCharacter` 之后");

            string allyBlock = src.Substring(iAlly, iSpirit - iAlly);
            string spiritBlock = src.Substring(iSpirit, iVamp - iSpirit);
            Assert.IsTrue(allyBlock.Contains("contextCard.ControllerAtDeathOrNow"),
                "`DiedAllyCharacter` 必须读死亡时控制者（实时 `ControllerId` 在进墓地后已被重置成拥有者）；按**可执行调用**匹配，注释提到不算");
            Assert.IsTrue(spiritBlock.Contains("contextCard.ControllerAtDeathOrNow"),
                "`DiedAllySpiritCharacter` 同样必须读死亡时控制者");
            Assert.IsTrue(spiritBlock.Contains("contextCard.HadActiveKeywordAtDeath"),
                "`DiedAllySpiritCharacter` 的『灵体』必须读死亡瞬间事实（离场会清运行期授予）");
        }

        // ==================== ④ 结附宿主事件事实锁（S06 推广·2026-11-16） ====================

        /// <summary>
        /// 探针附属：快速行动（无代价）→ 在 `"结附宿主"` 上放一个时间标志。
        /// 与真卡 WM038「进场时：在受此结附的角色上放置一个时间标志」同一个动作口径
        /// （`PlaceCounter` ＋ 主体 `"结附宿主"`），只是把"进场触发"换成"激活"，便于在入堆叠后精确制造窗口。
        /// </summary>
        private static PlayerCardData HostCounterProbe(string uid)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针附属_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Attachment, Defense = -1,
            };
            t.SubCategories.Add("装备");
            t.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_CounterOnAttachHost",
                CardText = "快速行动：在受此结附的角色上放置一个时间标志。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速",
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "时间标志", "1", "结附宿主" },
                    },
                },
                Duration = "瞬时",
            });
            t._effectsInjected = true;
            return t;
        }

        private static int CounterOf(CardInstance c, string marker)
            => c?.Counters != null && c.Counters.TryGetValue(marker, out int n) ? n : 0;

        /// <summary>把一个探针附属结附到宿主并发动其"在结附宿主上放标志"的能力（返回入堆叠条目）。</summary>
        private static (CardInstance att, StackEntry entry) ActivateHostCounter(
            GameInitializer game, CardInstance host, string attUid)
        {
            var att = game.CardManager.CreateCardInstance(HostCounterProbe(attUid), 1);
            game.ZoneManager.AttachAndRegister(att, host);
            Assert.IsTrue(ReferenceEquals(host, att.AttachedTo), "前置：附属已结附到宿主");
            var e = Effect(att.PlayerTemplate, attUid + "_CounterOnAttachHost");
            Assert.IsNotNull(e, "前置：探针应有『在结附宿主上放标志』的能力");
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.EffectEngine.ActivateAbility(att, e, null), "前置：快速行动能力应能发动");
            var entry = game.StackManager.Top;
            Assert.IsNotNull(entry, "前置：已入堆叠（尚未结算）");
            return (att, entry);
        }

        /// <summary>
        /// 【正对照】宿主没被动过 ⇒ 标志照常放到**那个宿主**上，且入堆叠条目确实带了结附宿主锁。
        /// 没有这条，下面"不落到新宿主"用"永远不放置"也能通过。
        /// </summary>
        [Scenario("SCN-ATTACH-HOST-NORMAL")]
        public void TestAttachHost_宿主未变正常放到宿主上()
        {
            var game = NewGame();
            var area = Area(game, 0);
            var hostA = OnField(game, Probe("T_s06_ah_a", defense: 3), 1, area);
            int lockedVersion = hostA.VersionId;

            var (_, entry) = ActivateHostCounter(game, hostA, "T_s06_ah_att");

            Assert.IsNotNull(entry.AttachHostLock, "入堆叠必须携带**结附宿主事实锁**（S06 推广）");
            Assert.AreEqual(hostA.UID, entry.AttachHostLock.Uid, "锁的 UID＝入堆叠时的宿主");
            Assert.AreEqual(lockedVersion, entry.AttachHostLock.Version, "锁的版本＝宿主入堆叠时的版本");
            Assert.AreEqual(LockPurpose.AttachHost, entry.AttachHostLock.Purpose, "用途＝结附宿主");
            Assert.AreEqual("PushActivationToStack", entry.AttachHostLock.LockPoint, "锁定点＝激活入堆叠");

            Drain(game);

            Assert.AreEqual(1, CounterOf(hostA, "时间标志"), "宿主没动 ⇒ 照常在其上放一个时间标志");
        }

        /// <summary>
        /// 【负例·核心】入堆叠后该附属被**重新结附到另一个角色**（XQ047 类效果真实可做），
        /// 旧条目不得把"受此结附的角色"理解成新宿主。
        ///
        /// 旧实现：`"结附宿主"` 结算时实时读 `source.AttachedTo` ⇒ 标志落到**新宿主**。
        /// 附属自己的身份锁（`RequireSourceVersionUnchanged`）拦不住：换的是**宿主**，不是附属。
        /// </summary>
        [Scenario("SCN-CONTRACT-ATTACH-HOST-STALE")]
        [Scenario("SCN-ATTACH-HOST-REATTACHED")]
        public void TestAttachHost_重新结附后不落到新宿主()
        {
            var game = NewGame();
            var area = Area(game, 0);
            var hostA = OnField(game, Probe("T_s06_ah_a2", defense: 3), 1, area);
            var hostB = OnField(game, Probe("T_s06_ah_b2", defense: 3), 1, area);

            var (att, entry) = ActivateHostCounter(game, hostA, "T_s06_ah_att2");
            Assert.IsNotNull(entry.AttachHostLock, "前置：入堆叠已锁宿主");
            if (entry.AttachHostLock == null) return;

            // 入堆叠之后、结算之前：同一张附属被重新结附到另一个角色（合法窗口内的真实操作）
            game.ZoneManager.AttachAndRegister(att, hostB);
            Assert.IsTrue(ReferenceEquals(hostB, att.AttachedTo), "前置：附属已改结附到**新宿主**");

            Drain(game);

            Assert.AreEqual(0, CounterOf(hostB, "时间标志"), "不得把『受此结附的角色』理解成重新结附后的新宿主");
            Assert.AreEqual(1, CounterOf(hostA, "时间标志"), "仍按入堆叠时锁定的宿主结算（事件事实）");
        }

        /// <summary>
        /// 【兼容】"牺牲本卡"类代价（JZ011／JC093／LC026）在**入堆叠之前**就已牺牲 ⇒ 此刻 `AttachedTo` 已清空
        /// ⇒ 不锁定，结算仍走既有 `ResolveAttachHost` 的**死亡快照兜底**（`AttachHostUidAtDeath`）。
        /// 这条钉的是"新判定不许打断旧路径"：锁换成失败语义会让这些卡的收益整段静默丢失。
        /// </summary>
        [Scenario("SCN-ATTACH-HOST-FAILOPEN")]
        public void TestAttachHost_牺牲本卡代价未锁定仍走死亡快照()
        {
            var game = NewGame();
            var area = Area(game, 0);
            var host = OnField(game, Probe("T_s06_ah_fo_host", defense: 3), 1, area);

            var t = HostCounterProbe("T_s06_ah_fo_att");
            var e0 = Effect(t, "T_s06_ah_fo_att_CounterOnAttachHost");
            e0.ActivateCondition = "牺牲本卡";      // 「牺牲本卡：受此结附的角色…」——代价在入堆叠前付清
            var att = game.CardManager.CreateCardInstance(t, 1);
            game.ZoneManager.AttachAndRegister(att, host);

            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.EffectEngine.ActivateAbility(att, e0, null), "前置：牺牲代价能力应能发动");
            Assert.AreEqual(CardZone.Graveyard, att.CurrentZone, "前置：代价已付（本卡已进墓地）");
            Assert.IsNull(att.AttachedTo, "前置：牺牲后实时 `AttachedTo` 已清空");

            var entry = game.StackManager.Top;
            Assert.IsNotNull(entry, "前置：已入堆叠");
            Assert.IsNull(entry.AttachHostLock, "入堆叠时已无宿主 ⇒ **不锁定**（旧条目兼容路径）");

            Drain(game);

            Assert.AreEqual(1, CounterOf(host, "时间标志"),
                "未锁定 ⇒ 仍按死亡快照把标志放到受此结附的角色（新判定不得打断旧路径）");
        }

        // ==================== ④ 声明门禁：J07／Q08 的动作身份锁不许被删 ====================
        /// <summary>
        /// 【J07】11 张 JC 卡的"本卡"延后动作必须声明动作级身份锁。
        /// 这里按**模板数据**断言（不是源码扫描）：声明被删/被改成 false 时本用例即红。
        /// </summary>
        public void Test声明_JC场景本卡动作已接身份锁()
        {
            var expectations = new (string card, string effectId, ActionVerb verb, int actionIndex)[]
            {
                ("JC027_huayuandijingxiang", "JC027_A_BecomeGoblinCharacter", ActionVerb.TransformForm, 0),
                ("JC041_jinpo", "JC041_A_RevealSelfFromCovertInWater", ActionVerb.Uncover, 0),
                ("JC045_zhongbaijisi", "JC045_1_DeathPlaceTimeMarker", ActionVerb.PlaceCounter, 0),
                ("JC048_zuzhoushalou", "JC048_1_PreparePlaceDamageSacrifice", ActionVerb.PlaceCounter, 0),
                ("JC054_menggusiwangruchong", "JC054_2_EndStepLatent", ActionVerb.Latent, 0),
                ("JC069_jingquan", "JC069_2_MoveToLockedThenGainDarkEye", ActionVerb.Move, 0),
                ("JC069_jingquan", "JC069_2_MoveToLockedThenGainDarkEye", ActionVerb.Gain, 1),
                ("JC072_boxuedexianzhe", "JC072_1_RenownOnInvestigationWon", ActionVerb.Gain, 0),
                ("JC088_zhiyeshashou", "JC088_2_Latent", ActionVerb.Latent, 0),
                ("JC114_haoqideheike", "JC114_1_RevealHandOptionalSacrificeDiscard", ActionVerb.SacrificeSelfOptional, 1),
                ("JC119_shoumiren", "JC119_1_SealHandFaceDown", ActionVerb.Seal, 0),
                ("JC121_kongmingyushou", "JC121_C_EnterAttachToLocalAlly", ActionVerb.Attach, 0),
            };
            foreach (var (card, effectId, verb, idx) in expectations)
            {
                var tmpl = Load(JcDir, card);
                var e = Effect(tmpl, effectId);
                Assert.IsNotNull(e, $"{card} 应有 {effectId}");
                var acts = e.Actions;
                Assert.IsTrue(acts != null && acts.Count > idx, $"{card}/{effectId} 动作数应 > {idx}");
                Assert.AreEqual(verb, acts[idx].Verb, $"{card}/{effectId} 第 {idx} 个动作应是 {verb}");
                Assert.IsTrue(acts[idx].RequireSourceVersionUnchanged,
                    $"{card}/{effectId} 的 {verb} 是**本卡延后动作** ⇒ 必须声明 RequireSourceVersionUnchanged（J07）");
            }
        }

        /// <summary>【Q08】5 张 XQ 卡的"本卡"延后动作必须声明动作级身份锁。</summary>
        public void Test声明_XQ场景本卡动作已接身份锁()
        {
            var tap = Load(XqDir, "XQ011_yilishabaizhigengniao");
            var tapEffect = Effect(tap, "XQ011_1_EnterTapSelfThenDestroyHighDefense");
            Assert.IsNotNull(tapEffect, "XQ011 应有『横置自身然后消灭』效果");
            Assert.IsTrue(tapEffect.Actions[0].RequireSourceVersionUnchanged, "XQ011 ① 横置自身须锁本卡身份");

            var xq022 = Load(XqDir, "XQ022_zhouyiyuanbeilunxiensi");
            var xq022Effect = Effect(xq022, "XQ022_2_TapOrUntapSelfBothSides");
            Assert.IsNotNull(xq022Effect, "XQ022 应有『横置或重置本卡』效果");
            Assert.IsTrue(xq022Effect.Modes[0].Actions[0].RequireSourceVersionUnchanged, "XQ022 模式①须锁");
            Assert.IsTrue(xq022Effect.Modes[1].Actions[0].RequireSourceVersionUnchanged, "XQ022 模式②须锁");

            var xq026 = Load(XqDir, "XQ026_tongjiling");
            var xq026Effect = Effect(xq026, "XQ026_A_NameACharacter");
            Assert.IsNotNull(xq026Effect, "XQ026 应有『说出角色牌名称』效果");
            Assert.IsTrue(xq026Effect.Actions[0].RequireSourceVersionUnchanged, "XQ026 记名动作须锁本卡身份");

            var xq029 = Load(XqDir, "XQ029_atakelaanhunshi");
            var xq029Effect = Effect(xq029, "XQ029_1_GainDarkEyeRenownThenDeckBottom");
            Assert.IsNotNull(xq029Effect, "XQ029 应有『本卡获得黑眼与声望』效果");
            Assert.IsTrue(xq029Effect.Actions[0].RequireSourceVersionUnchanged, "XQ029 黑眼须锁");
            Assert.IsTrue(xq029Effect.Actions[1].RequireSourceVersionUnchanged, "XQ029 声望须锁");

            var xq047 = Load(XqDir, "XQ047_fangdanzhanshubeixin");
            var xq047Effect = Effect(xq047, "XQ047_1_ReattachToAnother");
            Assert.IsNotNull(xq047Effect, "XQ047 应有『把本卡重新结附』效果");
            Assert.IsTrue(xq047Effect.Actions[0].RequireSourceVersionUnchanged, "XQ047 重新结附须锁本卡身份");
        }
    }
}
