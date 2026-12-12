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
    /// 【XQ 卡效果·批 K】2026-11-04。两张卡、三个新口径：
    ///
    ///  · **XQ022 州议员贝伦·希恩斯**：「双方玩家都能够发动此能力」＝ `EffectData.ActivatableByBothSides`
    ///    （候选逐效果判控制者 + 权威门禁按**发动者**判优先权/窗口 + **发动者付费**）；
    ///    另含「只要未横置，双方不能打出事务牌」＝ `BlockPlayCategory{"事务"}` + `SelfUntapped`
    ///    （与 XQ001 同一个坑：必须 `Continuous`，写 `Static` 静默失效）。
    ///  · **XQ006 入梦的费南迪尔**：「防止…受到的所有**非战斗**伤害」＝ 新 `StaticKind.PreventNonCombatDamage`
    ///    （持续规则；战斗伤害维度由 `CardManager.CurrentDamageIsCombat` 提供）；
    ///    另有「进场触发：把同地区已横置的角色封印在**本方秘社**上」＝ `Seal` 新宿主令牌 `本方秘社`。
    /// </summary>
    public class XQCardBatchKTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261115 };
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

        private static PlayerCardData Probe(string uid, int cost = 1, int defense = 3,
            CardCategory cat = CardCategory.Character)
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
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        /// <summary>单动作效果（直接走 `ResolveEffect`，省掉入堆叠/取目标的脚手架）。</summary>
        private static EffectData OneAction(ActionVerb verb, params string[] args)
        {
            var act = new EffectAction { Verb = verb };
            foreach (var a in args) act.Args.Add(a);
            return new EffectData
            {
                EffectId = "T_" + verb,
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction> { act },
                Duration = "瞬时",
            };
        }

        /// <summary>把某玩家摆成"此刻有优先权、处在自己的行动步骤"（激活门禁的前置条件）。</summary>
        private static void Priority(CardManager cm, TurnManager tm, int pid)
        {
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
        }

        private static bool HasAbilityFor(GameInitializer game, int pid, string effectId)
        {
            var list = ActivateEligibility.GetEligibleAbilities(pid, game.TurnManager, game.PlayerManager,
                game.CardManager);
            foreach (var (_, e) in list)
                if (e != null && e.EffectId == effectId) return true;
            return false;
        }

        private static EffectData AbilityOf(GameInitializer game, int pid, string effectId)
        {
            var list = ActivateEligibility.GetEligibleAbilities(pid, game.TurnManager, game.PlayerManager,
                game.CardManager);
            foreach (var (_, e) in list)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        // ==================== 结构 ====================

        /// <summary>XQ022：未横置封锁事务牌（Continuous + SelfUntapped + BlockPlayCategory）+ 双向可发动。</summary>
        public void TestXQ022_结构_未横置封锁事务牌且双向可发动()
        {
            var tmpl = Load("XQ022_zhouyiyuanbeilunxiensi");
            Assert.IsNotNull(tmpl, "XQ022 应可加载");

            var block = Find(tmpl, "XQ022_1_BlockSorceryWhileUntapped");
            Assert.IsNotNull(block, "应有『持续：只要…未横置，双方玩家就不能打出事务牌』");
            Assert.AreEqual(EffectTiming.Continuous, block.Timing,
                "登记表类规则必须 Continuous（写 Static 只会 AddStaticFlag ⇒ 登记表恒空、静默失效）");
            Assert.IsNotNull(block.PrereqSpec, "『只要未横置』必须结构化声明，否则横置后不解除");
            Assert.AreEqual(PrereqKind.SelfUntapped, block.PrereqSpec.Kind, "前提＝来源卡自身未横置");
            Assert.AreEqual(1, block.StaticEffects.Count, "一条静止规则");
            Assert.AreEqual(StaticKind.BlockPlayCategory, block.StaticEffects[0].Kind, "打出类别封锁");
            Assert.AreEqual("事务", block.StaticEffects[0].Param, "卡文『事务牌』");

            var act = Find(tmpl, "XQ022_2_TapOrUntapSelfBothSides");
            Assert.IsNotNull(act, "应有『快速行动1：横置或重置』");
            Assert.AreEqual(EffectTiming.CharacterActivated, act.Timing, "角色激活能力");
            Assert.AreEqual("快速", act.ActivateWindow, "卡文『快速行动』");
            // 【2026-11-17 用户实报】卡面印的是『行动②』：费用 2（旧断言 1 把错值钉死了）
            Assert.AreEqual(2, act.Cost, "卡文『快速行动2』——2 是费用");
            Assert.IsTrue(act.ActivatableByBothSides, "卡文『双方玩家都能够发动此能力』");
            Assert.IsNotNull(act.Modes, "『横置**或**重置』＝二选一模式");
            Assert.AreEqual(2, act.Modes.Count, "两个模式");
            Assert.AreEqual(ActionVerb.Tap, act.Modes[0].Actions[0].Verb, "模式①：横置");
            Assert.AreEqual("自身", act.Modes[0].Actions[0].Args[0], "作用在来源卡自己身上");
            Assert.AreEqual(ActionVerb.Untap, act.Modes[1].Actions[0].Verb, "模式②：重置");
        }

        /// <summary>XQ006：非战斗伤害防止（持续规则）+ 进场封印到本方秘社（含两条目标筛选）。</summary>
        public void TestXQ006_结构_非战斗伤害防止与封印本方秘社()
        {
            var tmpl = Load("XQ006_rumengdefeinandier");
            Assert.IsNotNull(tmpl, "XQ006 应可加载");

            var ward = Find(tmpl, "XQ006_1_PreventNonCombatDamage");
            Assert.IsNotNull(ward, "应有『防止…受到的所有非战斗伤害』");
            Assert.AreEqual(EffectTiming.Continuous, ward.Timing,
                "防的是「接下来会被打的伤害」＝替代式/常驻语义；写触发只会防住结算那一瞬间");
            Assert.AreEqual(1, ward.StaticEffects.Count, "一条静止规则");
            Assert.AreEqual(StaticKind.PreventNonCombatDamage, ward.StaticEffects[0].Kind,
                "非战斗伤害防止（本批新增）");

            var seal = Find(tmpl, "XQ006_2_SealTappedCharacterOntoCouncil");
            Assert.IsNotNull(seal, "应有『进场触发：把同地区已横置的角色封印在本方秘社上』");
            Assert.AreEqual(EffectTiming.EnterTrigger, seal.Timing, "进场触发");
            Assert.AreEqual(TargetKind.Character, seal.Target.Kind, "目标是角色");
            bool hasLocal = false, hasTapped = false;
            foreach (var r in seal.Target.Restrictions)
            {
                if (r == TargetRestriction.LocalZone) hasLocal = true;
                if (r == TargetRestriction.Tapped) hasTapped = true;
            }
            Assert.IsTrue(hasLocal, "卡文『位于**相同地区**』⇒ LocalZone");
            Assert.IsTrue(hasTapped, "卡文『**已横置**的角色』⇒ Tapped");
            Assert.AreEqual(ActionVerb.Seal, seal.Actions[0].Verb, "封印");
            Assert.AreEqual("目标", seal.Actions[0].Args[0], "被封印者＝本次目标");
            Assert.AreEqual("本方秘社", seal.Actions[0].Args[1], "宿主＝本方秘社（本批新增宿主令牌）");
        }

        // ==================== XQ022 行为 ====================

        /// <summary>
        /// XQ022 核心：**对手**（非控制者）也能发动，且**由发动者付费**。
        /// 摆位刻意让控制者 P1 一点费用都没有：若实现按控制者收费，这次发动必然失败。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-3DF3E4695B")]
        public void TestXQ022_对手也能发动且由发动者付费()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1, area);
            Priority(game.CardManager, game.TurnManager, 2);   // 优先权在**对手**手上
            game.PlayerManager.GrantTemporaryMana(2, 3);       // 只有对手有费用

            Assert.IsTrue(HasAbilityFor(game, 2, "XQ022_2_TapOrUntapSelfBothSides"),
                "『双方玩家都能够发动此能力』⇒ 对手的候选里必须出现这条能力");
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1), "前置：控制者没有任何费用");

            var e = AbilityOf(game, 2, "XQ022_2_TapOrUntapSelfBothSides");
            Assert.IsNotNull(e, "应能取到该效果");
            bool ok = game.EffectEngine.ActivateAbility(card, e, null, -1, null, null);
            Assert.IsTrue(ok, "对手必须能发动（费用由对手支付）");
            Assert.AreEqual(1, game.PlayerManager.GetAvailableMana(2), "发动者付费：对手 3 → 1（费用 2）");
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1), "控制者仍为 0（没有被偷偷扣费）");
        }

        /// <summary>控制者自己发动时仍按旧口径由控制者付费（缺省分支逐字不变）。</summary>
        [Scenario("SCN-XQ022-ADMISSION-08FB5F6E81")]
        public void TestXQ022_控制者发动仍由控制者付费()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1, area);
            Priority(game.CardManager, game.TurnManager, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            game.PlayerManager.GrantTemporaryMana(2, 3);

            var e = AbilityOf(game, 1, "XQ022_2_TapOrUntapSelfBothSides");
            Assert.IsNotNull(e, "控制者的候选里当然有这条能力");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, e, null, -1, null, null), "控制者可以发动");
            Assert.AreEqual(1, game.PlayerManager.GetAvailableMana(1), "控制者付费：3 → 1（费用 2）");
            Assert.AreEqual(3, game.PlayerManager.GetAvailableMana(2), "对手的费用不动");
        }

        /// <summary>未横置时双方都打不出事务牌；来源横置 ⇒ 解封（前提 SelfUntapped 实时重判）。</summary>
        [Scenario("SCN-XQ022-ADMISSION-3E11408972")]
        public void TestXQ022_未横置封锁事务牌横置后解封()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1, area);

            var sorcery = Probe("T_k_sorcery", cat: CardCategory.Sorcery);
            var character = Probe("T_k_char", cat: CardCategory.Character);

            Assert.IsTrue(game.EffectEngine.IsPlayCategoryBlocked(sorcery), "未横置 ⇒ 事务牌被封锁");
            Assert.IsFalse(game.EffectEngine.IsPlayCategoryBlocked(character), "只封事务，角色牌不受影响");

            card.SetTapped(true);   // 业务收口：发 TappedChanged → 持续效果重判
            Assert.IsFalse(game.EffectEngine.IsPlayCategoryBlocked(sorcery), "来源横置 ⇒ 封锁解除");

            card.SetTapped(false);
            Assert.IsTrue(game.EffectEngine.IsPlayCategoryBlocked(sorcery), "重置回去 ⇒ 封锁恢复");
        }

        // ==================== XQ022 激活的「选择一项」（2026-11-16 用户反馈） ====================

        /// <summary>
        /// 【用户反馈第 2/4 条】"激活效果后无法选择横置或重置"＋"效果使用后不论卡原本是什么状态均无变化"。
        ///
        /// 同一根因：激活路径**从不询问 `Modes`** ⇒ 入堆叠 `ModeIndex=-1` ⇒ 结算 `ActionsFor(-1)` 落到
        /// 空的 `Actions` ⇒ 发动成功却什么都没发生。现口径：服务端第⓪步向**发动者**下发
        /// `SelectEffectMode`（与打出时的「选择一项」同一面板），所选模式随条目入堆叠锁定。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-5A52CDBE61")]
        public void TestXQ022_激活前须由发动者选定模式并记录进条目()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1, area);
            Priority(game.CardManager, game.TurnManager, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);

            var e = AbilityOf(game, 1, "XQ022_2_TapOrUntapSelfBothSides");
            Assert.IsNotNull(e, "前置：控制者的候选里有这条能力");

            var gw = new AutoAnswerGateway { ModeChoice = 0 };   // 模式 1＝横置
            game.TurnManager.InputGateway = gw;

            bool ok = game.TurnManager.ActivateAbilityWithChoicesAsync(1, card.UID, e.EffectId, null, -1)
                .GetAwaiter().GetResult();

            Assert.IsTrue(ok, "服务端接管流程应完成");
            Assert.IsTrue(gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectEffectMode) >= 1,
                "★激活前必须先弹『横置 / 重置』二选一（此前一次都不问 ⇒ 结算拿到空动作序列）");
            var modeReq = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectEffectMode);
            Assert.AreEqual(1, modeReq.PlayerId, "问的是**发动者**（不是来源控制者）");
            Assert.AreEqual(2, modeReq.OptionLabels.Count, "两个选项：横置 / 重置");
            Assert.AreEqual(0, game.StackManager.Top?.ModeIndex ?? -1,
                "★入堆叠即锁定所选模式（0＝横置）；-1 会让结算执行空动作序列");
        }

        /// <summary>选「横置」⇒ 结算后卡**真的横置**（旧实现：发动成功但状态毫无变化）。</summary>
        [Scenario("SCN-XQ022-ADMISSION-F354B58CC7")]
        public void TestXQ022_选横置模式结算后真的横置()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1, area);
            Priority(game.CardManager, game.TurnManager, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            Assert.IsFalse(card.IsTapped, "前置：未横置");

            var e = AbilityOf(game, 1, "XQ022_2_TapOrUntapSelfBothSides");
            var gw = new AutoAnswerGateway { ModeChoice = 0 };   // 横置
            game.TurnManager.InputGateway = gw;

            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, card.UID, e.EffectId, null, -1)
                .GetAwaiter().GetResult(), "发动成功");
            Assert.IsTrue(Drain(game), "堆叠应跑空");
            Assert.IsTrue(card.IsTapped, "★结算后卡必须真的横置（旧实现：毫无变化）");
        }

        /// <summary>选「重置」⇒ 结算后卡**真的重置**（对照：证明模式真的按玩家所选执行）。</summary>
        [Scenario("SCN-XQ022-ADMISSION-FD8137D039")]
        public void TestXQ022_选重置模式结算后真的重置()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1, area);
            card.SetTapped(true);                                  // 前置：已横置
            Priority(game.CardManager, game.TurnManager, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);

            var e = AbilityOf(game, 1, "XQ022_2_TapOrUntapSelfBothSides");
            var gw = new AutoAnswerGateway { ModeChoice = 1 };      // 重置
            game.TurnManager.InputGateway = gw;

            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, card.UID, e.EffectId, null, -1)
                .GetAwaiter().GetResult(), "发动成功");
            Assert.AreEqual(1, game.StackManager.Top?.ModeIndex ?? -1, "入堆叠锁定模式 2（重置）");
            Assert.IsTrue(Drain(game), "堆叠应跑空");
            Assert.IsFalse(card.IsTapped, "★结算后卡必须真的重置");
        }

        /// <summary>
        /// 负例：取消模式选择 ⇒ **整次激活中止**（不入堆叠、不扣费、卡状态不变）。
        /// 模式选定在付费之前（与打出路径同口径），所以取消不会留下"付了钱却没效果"。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-9F5D05646C")]
        public void TestXQ022_取消模式选择则不发动()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1, area);
            Priority(game.CardManager, game.TurnManager, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            var e = AbilityOf(game, 1, "XQ022_2_TapOrUntapSelfBothSides");
            game.TurnManager.InputGateway = new AutoAnswerGateway { CancelAll = true };

            bool ok = game.TurnManager.ActivateAbilityWithChoicesAsync(1, card.UID, e.EffectId, null, -1)
                .GetAwaiter().GetResult();

            Assert.IsFalse(ok, "取消选模式 ⇒ 不发动（fail-closed）");
            Assert.IsTrue(game.StackManager.IsEmpty, "未入堆叠");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "不得先扣费");
            Assert.IsFalse(card.IsTapped, "卡状态不变");
        }

        /// <summary>
        /// 【用户反馈第 3 条】"XQ022 的效果对手无法激活，直接判定忽略了
        /// `双击激活忽略：州议员贝伦·希恩斯 控制者=1 ≠ 本方=2`"。
        ///
        /// 三处门禁都要放行，缺一即"点了没反应"：① 客户端双击的"只能点自己的卡"；② 服务端合法性投影
        /// 只为查看者**自己的**场上卡枚举可发动（截图里那条卡根本不进 `ActivatableUids`）；
        /// ③ 服务端接管时把问话对象取成来源控制者。这里锁②（①③由 `TestXQ022_对手也能发动且由发动者付费`
        /// 与上面的模式用例覆盖）。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-6728D77421")]
        public void TestXQ022_投影里对手也看得到这条能力()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1, area);
            Priority(game.CardManager, game.TurnManager, 2);   // 优先权在**对手**手上
            game.PlayerManager.GrantTemporaryMana(2, 3);

            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, 2);
            Assert.IsNotNull(view, "对手的合法性投影应可生成");
            Assert.IsTrue(view.ActivatableUids.Contains(card.UID),
                "★对手的投影里必须包含这张卡：否则客户端不高亮、双击被本地门禁挡掉（用户实测日志）");

            // 效果能力清单也要下发（客户端据此走"服务端接管"分支，而不是本地同步激活）
            bool sawAbility = false;
            foreach (var a in view.ActivationAbilities)
                if (a != null && a.SourceUid == card.UID
                    && a.EffectId == "XQ022_2_TapOrUntapSelfBothSides") sawAbility = true;
            Assert.IsTrue(sawAbility, "对手的投影里也要有这条能力的清单条目");
        }

        // ==================== XQ022 真实打出（FIX01·2026-11-14） ====================

        /// <summary>铺全色域资产（同时满足费用来源与忠诚需求）。</summary>
        private static void GiveMana(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var tpl = Probe($"T_k_asset_{playerId}_{i}", cost: 0, cat: CardCategory.Attachment);
                tpl.Defense = -1;
                foreach (CardColor c in System.Enum.GetValues<CardColor>()) tpl.Colors.Add(c);
                foreach (MagicDomain d in System.Enum.GetValues<MagicDomain>()) tpl.MagicDomains.Add(d);
                game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(tpl, playerId), playerId);
            }
        }

        private static CardInstance ToHand(GameInitializer game, PlayerCardData tpl, int playerId)
        {
            var c = game.CardManager.CreateCardInstance(tpl, playerId);
            game.ZoneManager.MoveToHand(c, playerId);
            return c;
        }

        /// <summary>把堆叠跑空并返回是否跑空。</summary>
        private static bool Drain(GameInitializer game, int maxPasses = 40)
        {
            for (int i = 0; i < maxPasses && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            return game.StackManager.IsEmpty;
        }

        /// <summary>
        /// 【FIX01】XQ022 未横置在场时：**双方**的真实角色牌都必须能经正式入口打出并落进所选地区；
        /// 只有事务牌被封锁。这是用户反馈的直接回归（"XQ022 导致无法正常打出角色牌"）。
        /// ★负例：把 3.6 门禁改回"只看登记表非空"（不看类别）⇒ 本条两条打出断言红。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-AE66B499DA")]
        public void TestXQ022_未横置时双方角色牌正常打出()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            string area = areas[0];
            var boss = OnField(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1, area);
            Assert.IsFalse(boss.IsTapped, "前置：XQ022 未横置");
            GiveMana(game, 1, 8);
            GiveMana(game, 2, 8);

            // ① 控制者侧：真实角色牌（费用 1 / 忠诚可满足）
            Priority(game.CardManager, game.TurnManager, 1);
            var c1 = ToHand(game, Load("XQ023_jinshendebanshiyuan"), 1);
            int mana1 = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, c1.UID, targetUid: area),
                "★XQ022 未横置时，控制者打出的**角色牌**不得被事务封锁误拦");
            Assert.AreEqual(mana1 - c1.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(1),
                "按印刷费用正常付费");
            Assert.IsTrue(Drain(game), "打出应能正常结算完成");
            Assert.AreEqual(CardZone.AreaZone, c1.CurrentZone, "角色牌已落在争夺区");
            Assert.AreEqual(area, c1.ZoneDetailId, "落在所选地区");

            // ② 对手侧：同一条封锁对双方生效，但**只封事务**
            Priority(game.CardManager, game.TurnManager, 2);
            var c2 = ToHand(game, Load("XQ036_shengjiachongdeqingliyuan"), 2);
            int mana2 = game.PlayerManager.GetAvailableMana(2);
            Assert.IsTrue(game.TurnManager.PlayCard(2, c2.UID, targetUid: area),
                "★对手打出的角色牌同样不得被误拦");
            Assert.AreEqual(mana2 - c2.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(2),
                "由对手自己付费");
            Assert.IsTrue(Drain(game), "对手的打出同样正常结算");
            Assert.AreEqual(CardZone.AreaZone, c2.CurrentZone);
            Assert.AreEqual(area, c2.ZoneDetailId);
        }

        /// <summary>
        /// 【FIX01】XQ022 **这张角色牌本身**也必须能从手牌正面打出（用户原报「不能正常打出角色牌」，
        /// 编号更正后指向 XQ022）。它与别人不同之处只有【公开】＋自带事务封锁，
        /// 两条都不构成"自己打不出来"的理由。
        /// ★负例：若封锁登记表把来源**自己**也算进被封对象（按来源在场就拒发同类卡），本条红。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-074C7B8D2A")]
        public void TestXQ022_自身可从手牌正面打出()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            string area = areas[0];
            GiveMana(game, 1, 8);
            Priority(game.CardManager, game.TurnManager, 1);

            var self = ToHand(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            bool ok = game.TurnManager.PlayCard(1, self.UID, targetUid: area);
            Assert.IsTrue(ok, "★XQ022 自己必须能正常正面打出（角色牌，不受『不能打出事务牌』影响）");
            Assert.AreEqual(manaBefore - self.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(1),
                "按印刷费用 3 正常付费");
            Assert.IsTrue(Drain(game), "结算应能跑完");
            Assert.AreEqual(CardZone.AreaZone, self.CurrentZone, "已落在争夺区");
            Assert.AreEqual(area, self.ZoneDetailId, "落在所选地区");
            Assert.IsFalse(self.IsCovert, "【公开】⇒ 正面在场");
            Assert.IsFalse(self.IsTapped, "刚进场是未横置 ⇒ 它的封锁立即生效");
            Assert.IsTrue(game.EffectEngine.IsPlayCategoryBlocked(Load("XQ034_linggan")),
                "自己进场后封锁立刻成立（未横置）");
        }

        /// <summary>
        /// 【FIX01】封锁只针对**事务**，且随来源横置／重置／离场实时增减；角色牌在每种状态下都不受影响。
        /// 全部走正式入口（`PlayCard`），不只断言判据返回值。
        /// ★负例：`TryParseCategoryCn` 把"事务"解析成 Character ⇒ 本条的"事务被拒/角色可打"全反。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-3D507721BF")]
        public void TestXQ022_事务封锁随横置重置离场更新()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            string area = areas[0];
            var boss = OnField(game, Load("XQ022_zhouyiyuanbeilunxiensi"), 1, area);
            GiveMana(game, 1, 8);
            Priority(game.CardManager, game.TurnManager, 1);

            // ① 未横置：事务被拒，且**不扣费**（拒绝发生在支付之前）
            Priority(game.CardManager, game.TurnManager, 1);
            var s1 = ToHand(game, Load("XQ034_linggan"), 1);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, s1.UID, targetUid: area),
                "★未横置 ⇒ 事务牌被拒（合法禁令，不能为了修 FIX01 而解除）");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1),
                "被拒时不得扣费（非法上行在不可逆支付前拒绝）");
            Assert.AreEqual(CardZone.Hand, s1.CurrentZone, "被拒的事务牌留在手牌");

            // ② 角色牌在同一状态下照常能打
            var c1 = ToHand(game, Load("XQ023_jinshendebanshiyuan"), 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, c1.UID, targetUid: area),
                "★同一状态下角色牌不受该禁令影响");
            Assert.IsTrue(Drain(game));

            // ③ 横置来源 ⇒ 事务解封
            boss.SetTapped(true);
            Priority(game.CardManager, game.TurnManager, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, s1.UID, targetUid: area),
                "★来源横置 ⇒ 封锁解除，事务可打出");
            Assert.IsTrue(Drain(game));
            Assert.AreEqual(CardZone.Graveyard, s1.CurrentZone, "事务结算后进墓地");

            // ④ 重置来源 ⇒ 再次封锁
            boss.SetTapped(false);
            Priority(game.CardManager, game.TurnManager, 1);
            var s2 = ToHand(game, Load("XQ034_linggan"), 1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, s2.UID, targetUid: area),
                "★重置回去 ⇒ 封锁恢复（前提 SelfUntapped 实时重判）");

            // ⑤ 来源离场 ⇒ 不残留禁令
            game.CardManager.ResolveDeath(boss, CardManager.DeathCause.Destroy);
            Priority(game.CardManager, game.TurnManager, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, s2.UID, targetUid: area),
                "★来源离场 ⇒ 禁令不残留，事务可打出");
        }

        // ==================== XQ006 行为 ====================

        /// <summary>
        /// 只带"非战斗伤害防止"这一条规则的探针卡。
        /// 为什么不直接拿 XQ006 测战斗/创伤：XQ006 还有**灵体**，灵体同样防止战斗伤害
        /// （"对手在本地区的魔法领域图标更少"时就防），会把"战斗伤害没被这条规则防住"
        /// 掩盖成"被灵体防住了"——那是**假绿**。规则本身用纯净探针验，卡是否挂上规则由结构用例 + 最后一条断言验。
        /// </summary>
        private static PlayerCardData WardProbe(string uid, int defense = 5)
        {
            var t = Probe(uid, defense: defense);
            var e = new EffectData
            {
                EffectId = uid + "_ward",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                Duration = "常驻",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.PreventNonCombatDamage },
                },
            };
            t.EffectDataList.Add(e);
            return t;
        }

        /// <summary>效果伤害（非战斗）被防止：防御力不减（真实卡 XQ006，验证整链装配）。</summary>
        [Scenario("SCN-XQ006-ADMISSION-3545B5F98B")]
        public void TestXQ006_非战斗伤害被防止()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load("XQ006_rumengdefeinandier"), 1, area);

            Assert.IsTrue(game.EffectEngine.HasNonCombatDamageShield(card),
                "真实卡进场后必须登记这条持续规则（登记表只在 Continuous 分支被填）");

            game.CardManager.DealDamageToInstance(card, 2);
            // ⚠ 断言 `Damage` 而不是 `CurrentDefense`：伤害记在 `Damage` 上，`CurrentDefense` 不会随伤害变
            //   （用防御力断言"防住了"是**假绿**——不防止时防御力也照样不变，本批第一版就踩了这个）。
            Assert.AreEqual(0, card.Damage, "非战斗（效果）伤害必须被防止：一点都没写进去");
        }

        /// <summary>
        /// **负例关键**：战斗伤害照常落地（`isCombat: true`）。
        /// 没有这一半，"防止一切伤害"也能让上一条用例全绿（负例实测：把判别函数里的 `!isCombat` 删掉 ⇒ 本用例红在
        /// 「期望 2 实际 0」，而"非战斗"那条照旧绿）。
        /// ⚠ 诚实记录的鉴别力边界：本用例**直接调** `DealDamageToInstance(..., isCombat: true)`，
        ///   不经过 `CombatManager` ⇒ "战斗分配处到底有没有传 true"这一步**没有用例守住**
        ///   （把 `CombatManager` 那处改成 false，本套件仍然全绿——实测过）。
        ///   真正的战场口径要等一次战斗对抗的端到端用例，登记在《原语缺口台账》#63。
        /// </summary>
        [Scenario("SCN-XQ006-ADMISSION-B26E31ABFD")]
        public void TestXQ006_战斗伤害只受灵体条件影响()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, WardProbe("T_k_ward_combat"), 1, area);

            game.CardManager.DealDamageToInstance(card, 2, isTrauma: false, allowRedirect: true,
                unpreventable: false, isCombat: true);
            Assert.AreEqual(2, card.Damage, "仅防非战斗伤害的探针仍承受战斗伤害");

            var spirit = OnField(game, Load("XQ006_rumengdefeinandier"), 1, area);
            spirit.Grant("Attribute", "防御", 2);
            Assert.IsTrue(DamageRules.IsSpiritPrevention(spirit, game.ZoneManager), "真实卡本方领域领先");
            game.CardManager.DealDamageToInstance(spirit, 1, isTrauma: false, allowRedirect: true, unpreventable: false, isCombat: true);
            Assert.AreEqual(0, spirit.Damage, "此时由灵体防止战斗伤害");
            OnField(game, Load("XQ006_rumengdefeinandier"), 2, area);
            Assert.IsFalse(DamageRules.IsSpiritPrevention(spirit, game.ZoneManager), "双方领域相等");
            game.CardManager.DealDamageToInstance(spirit, 1, isTrauma: false, allowRedirect: true, unpreventable: false, isCombat: true);
            Assert.AreEqual(1, spirit.Damage, "灵体条件不满足，持续防止不拦截战斗伤害");
            game.CardManager.DealDamageToInstance(spirit, 1);
            Assert.AreEqual(1, spirit.Damage, "独立的持续防止仍拦截非战斗伤害");
        }

        /// <summary>创伤不是伤害 ⇒ 也不在防止范围内（与灵体/光能盾同口径）。</summary>
        [Scenario("SCN-XQ006-ADMISSION-FECA54B058")]
        public void TestXQ006_创伤不被防止()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, WardProbe("T_k_ward_trauma"), 1, area);

            game.CardManager.DealDamageToInstance(card, 1, isTrauma: true);
            Assert.AreEqual(1, card.Trauma, "创伤不是伤害（13.1）⇒ 本规则不防止");
            Assert.AreEqual(0, card.Damage, "创伤不进 Damage 账（两条账本分开）");
        }

        /// <summary>封印到"本方秘社"：把与来源同地区、已横置的角色封印进秘社的封印区。</summary>
        [Scenario("SCN-XQ006-ADMISSION-923DFB891F")]
        public void TestXQ006_封印到本方秘社()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var source = OnField(game, Load("XQ006_rumengdefeinandier"), 1, area);
            var victim = OnField(game, Probe("T_k_tapped"), 2, area);
            victim.SetTapped(true);

            var councils = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1);
            Assert.IsTrue(councils != null && councils.Count > 0, "前置：P1 的秘社卡在场");

            game.EffectEngine.ResolveEffect(OneAction(ActionVerb.Seal, "目标", "本方秘社"), source, victim);

            Assert.AreEqual(CardZone.SealedZone, victim.CurrentZone, "被封印者进入封印区");
            Assert.IsTrue(ReferenceEquals(councils[0], victim.SealedBy),
                "封印宿主＝本方秘社（不是来源卡、不是目标卡自己）");
        }
    }
}
