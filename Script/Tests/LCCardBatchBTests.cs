using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【LC 卡效果·批 B1】2026-11-07。七张卡 + 四个纯加小原语。
    ///
    /// 本批的四个原语（都是「加」不是「改」，缺省＝旧行为逐字不变）：
    ///  · `Search` 的去向 `"墓地"`（LC016「寻找…**置于你的墓地**，然后洗牌」）；
    ///  · `计数:结附附属:子类别:自身`（LC030「每有一个**武器附属**结附于其上」）；
    ///  · `PrereqKind.HasAttachedSub`（LC018「若其上**结附有武器**，则获得创伤3」——**布尔**开关）；
    ///  · `EffectEngine.Gain` 的 `case "护卫":`（漏了会落 `default` 变 `Keyword` ⇒ 属性恒 0，静默失效）。
    ///
    /// 覆盖口径（每条新原语至少一条**负例**）：
    ///  · `计数:结附附属` 必须按**子类别**筛：挂一个非武器附属不得计数（★无脑数 `AttachedCards.Count` 会红）；
    ///  · `HasAttachedSub` 是**布尔**：2 个武器仍是创伤 3，不是 6（★误用 `ScaleExpr` 会红）；
    ///  · `Search` 去向 `墓地`：牌必须在**墓地**，不在手牌/牌库（★回落 `default`（手牌）会红）；
    ///  · `Gain{"护卫"}` 走**属性**通道：`GetAttribute("护卫")` 必须读到 N（★落 `default` 会红）。
    /// </summary>
    public class LCCardBatchBTests : TestRunner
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

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        /// <summary>把一张附属挂到宿主上（结附收口，效果引擎结算"结附"走的也是它）。</summary>
        private static CardInstance Attach(GameInitializer game, PlayerCardData tpl, int pid, CardInstance host)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.AttachAndRegister(c, host);
            EffectEngine.Instance.ReevaluatePrereqs(pid);
            return c;
        }

        private static CardInstance PutOnDeckTop(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        // ==================== ① 结构 ====================

        /// <summary>LC021/LC022：公开 + 护卫1（两张同构，值得一起锁死）。</summary>
        public void TestLC021_022_结构_公开与护卫1()
        {
            foreach (var uid in new[] { "LC021_chenzhidebaobiao", "LC022_tuiyijunren" })
            {
                var tmpl = Load(uid);
                var pub = Find(tmpl, uid.Substring(0, 5) + "_0_Public");
                Assert.IsNotNull(pub, $"{uid}：卡文『公开』⇒ 关键词条目");
                Assert.AreEqual(1, pub.ContinuousGrants.Count, "公开只授一个关键字");

                var guard = Find(tmpl, uid.Substring(0, 5) + "_1_Guard1");
                Assert.IsNotNull(guard, $"{uid}：应有『护卫1』条目");
                Assert.AreEqual(EffectTiming.Continuous, guard.Timing, "护卫是持续词条");
                Assert.AreEqual(ZoneScope.AreaZone, guard.Scope, "在争夺区即生效（横置也拦）");
                Assert.AreEqual(1, guard.ContinuousGrants.Count, "护卫只有一条授予");
                Assert.AreEqual("Attribute", guard.ContinuousGrants[0].Kind, "走**属性**通道（不是 Keyword）");
                Assert.AreEqual("护卫", guard.ContinuousGrants[0].Value, "属性名＝护卫");
                Assert.AreEqual(1, guard.ContinuousGrants[0].Amount, "点数＝1");
            }
        }

        /// <summary>LC030：护卫2 + 「每有一个武器附属」按计数缩放（★与 LC018 的布尔开关相对照）。</summary>
        public void TestLC030_结构_护卫2与按武器缩放()
        {
            var tmpl = Load("LC030_Jluobocihaidiao");

            var guard = Find(tmpl, "LC030_1_Guard2");
            Assert.IsNotNull(guard, "应有『护卫2』");
            Assert.AreEqual(2, guard.ContinuousGrants[0].Amount, "点数＝2");

            var e = Find(tmpl, "LC030_2_BlackBladeAndDefensePerWeapon");
            Assert.IsNotNull(e, "应有『每有一个武器附属获得黑刀和1防御力』");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续效果");
            Assert.IsNotNull(e.PrereqSpec, "需要按计数缩放");
            Assert.AreEqual("计数:结附附属:武器:自身", e.PrereqSpec.ScaleExpr,
                "计数表达式＝按其上**武器**附属数（本次新增）");
            Assert.AreEqual(PrereqKind.None, e.PrereqSpec.Kind, "不是布尔前提，是线性缩放");

            Assert.AreEqual(3, e.ContinuousGrants.Count, "黑刀存在性＋战力＋防御 三条通道");
            bool hasIcon = false, hasCombat = false, hasDefense = false;
            foreach (var g in e.ContinuousGrants)
            {
                if (g.Kind == "Icon" && g.Value == "黑刀") hasIcon = true;
                if (g.Kind == "Attribute" && g.Value == "战斗") hasCombat = true;
                if (g.Kind == "Attribute" && g.Value == "防御") hasDefense = true;
            }
            Assert.IsTrue(hasIcon, "［黑刀］要写 Icon 通道（展示/HasIcon）");
            Assert.IsTrue(hasCombat, "［黑刀］还要写 Attribute:战斗（只写 Icon 不改战力）");
            Assert.IsTrue(hasDefense, "『1 防御力』走 Attribute:防御（防御不是图标）");
        }

        /// <summary>LC007：灵体（Keyword）＋ 护卫1。</summary>
        public void TestLC007_结构_灵体与护卫1()
        {
            var tmpl = Load("LC007_xianrenhunpo");

            var lt = Find(tmpl, "LC007_1_LingTi");
            Assert.IsNotNull(lt, "卡文『灵体』⇒ 关键词条目");
            Assert.AreEqual("Keyword", lt.ContinuousGrants[0].Kind, "灵体走 Keyword 通道");
            Assert.AreEqual("灵体", lt.ContinuousGrants[0].Value);

            var g = Find(tmpl, "LC007_2_Guard1");
            Assert.IsNotNull(g, "应有『护卫1』");
            Assert.AreEqual(1, g.ContinuousGrants[0].Amount, "点数＝1");
        }

        /// <summary>LC018：**布尔**前提「其上结附有武器」＋ 死亡触发的完整口径。</summary>
        [Scenario("SCN-LC018-ADMISSION-C9287C2EFF") ]
        public void TestLC018_结构_武器布尔前提与死亡触发()
        {
            var tmpl = Load("LC018_fangbaogouzhuangtijiu");

            var e = Find(tmpl, "LC018_2_Trauma3WhileWeaponAttached");
            Assert.IsNotNull(e, "应有『若其上结附有武器则获得创伤3』");
            Assert.IsNotNull(e.PrereqSpec, "需要前提");
            Assert.AreEqual(PrereqKind.HasAttachedSub, e.PrereqSpec.Kind,
                "『结附有武器』是**布尔**前提（不是 ScaleExpr 线性缩放）");
            Assert.AreEqual("武器", e.PrereqSpec.Param, "子类别＝武器");
            Assert.AreEqual("", e.PrereqSpec.ScaleExpr, "布尔前提不得同时填 ScaleExpr（否则变成 ×N）");
            Assert.AreEqual("Attribute", e.ContinuousGrants[0].Kind, "创伤走属性通道");
            Assert.AreEqual("创伤", e.ContinuousGrants[0].Value);
            Assert.AreEqual(3, e.ContinuousGrants[0].Amount, "固定 +3");

            var died = Find(tmpl, "LC018_3_DiedDealDamageAllLocal");
            Assert.IsNotNull(died, "应有『死亡触发』");
            Assert.AreEqual(EffectTiming.OnCardDied, died.Timing, "死亡触发时机");
            Assert.IsTrue(died.EventCardMustBeSelf, "『死亡触发：』＝**本卡自己死**（项目硬规则）");
            Assert.AreEqual("DomainLoyaltyAtLeast", died.Condition.Predicate, "条件＝资产区领域忠诚");
            Assert.AreEqual("心,2", died.Condition.Param, "【心心】＝心灵 ≥ 2");
            Assert.AreEqual(MassMode.AllInArea, died.Target.MassMode, "『本地区的**所有**角色』＝群体");
            Assert.IsFalse(died.Target.NeedsSelection, "群体不需要选单个目标");
        }

        /// <summary>LC025：结附于**人类**角色，授予落点＝宿主（三通道）。</summary>
        public void TestLC025_结构_结附人类授予宿主()
        {
            var tmpl = Load("LC025_baiyinbishou");

            Assert.IsNotNull(tmpl.TargetRules, "打出目标是附属核心规则");
            Assert.IsTrue(tmpl.TargetRules.Count == 1, "单一目标规则");
            Assert.AreEqual(TargetKind.Character, tmpl.TargetRules[0].Kind, "『结附于目标人类角色』");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.CurrentSubCategory),
                "『**人类**角色』⇒ 子类别筛选");
            Assert.AreEqual("人类", tmpl.TargetRules[0].Param);

            var e = Find(tmpl, "LC025_2_GrantBlackBladeAndTrauma");
            Assert.IsNotNull(e, "应有『受此结附的角色获得黑刀和创伤1』");
            Assert.AreEqual(ZoneScope.AttachTarget, e.Scope, "结附于角色时生效");
            Assert.IsTrue(e.GrantToHost, "授予落点＝**宿主**（不是自己）");
            Assert.AreEqual(3, e.ContinuousGrants.Count, "黑刀存在性＋战力＋创伤");
        }

        /// <summary>LC002：威名 ＋ 隐匿。</summary>
        [Scenario("SCN-LC002-ADMISSION-7F0D45AA8A") ]
        public void TestLC002_结构_威名与隐匿()
        {
            var tmpl = Load("LC002_chenganguohuangque");

            var wm = Find(tmpl, "LC002_1_WeiMing");
            Assert.IsNotNull(wm, "卡文『威名』⇒ 关键词条目");
            Assert.AreEqual(EffectTiming.OnCombatWon, wm.Timing, "战斗获胜触发");
            Assert.AreEqual("WinnerIsSelfInSameArea", wm.Condition.Predicate, "须本卡控制者在本地区获胜");
            Assert.IsTrue(wm.RequireSourceUntapped, "横置的角色不提供其词条 ⇒ 须未横置");

            var st = Find(tmpl, "LC002_2_Stealth");
            Assert.IsNotNull(st, "卡文『隐匿』⇒ 关键词条目");
            Assert.AreEqual(ZoneScope.HandZone, st.Scope, "隐匿在手牌期就要生效（打出门禁发生在手牌）");
            Assert.AreEqual("隐匿", st.ContinuousGrants[0].Value);
        }

        [Scenario("SCN-LC002-INHERENT-WEIMING")]
        public void TestLC002_固有威名供场上关键词筛选()
        {
            var tmpl = Load("LC002_chenganguohuangque");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("威名"));
            var game = JzWmFixture.Game();
            var card = JzWmFixture.Field(game, tmpl);
            Assert.IsTrue(card.HasActiveKeyword("威名"));
            Assert.IsTrue(Script.Manager.DeckSearchFilter.Matches("关键字:威名", card));
        }

        /// <summary>LC016：创伤2 ＋ 准备步骤检索**到墓地**（★去向不是手牌）。</summary>
        [Scenario("SCN-LC016-ADMISSION-8CAE7EFCDB") ]
        public void TestLC016_结构_创伤2与检索到墓地()
        {
            var tmpl = Load("LC016_jiangyue");

            var tr = Find(tmpl, "LC016_1_Trauma1");
            Assert.IsNotNull(tr, "卡文『创伤2』⇒ 关键词条目");
            Assert.AreEqual("创伤", tr.ContinuousGrants[0].Value);
            Assert.AreEqual(2, tr.ContinuousGrants[0].Amount);

            var e = Find(tmpl, "LC016_2_PrepareSearchToGraveyardThenPowerMark");
            Assert.IsNotNull(e, "应有『准备步骤：检索→墓地→洗牌，然后放势力标志』");
            Assert.AreEqual(EffectTiming.OnTurnStarted, e.Timing, "『**准备步骤**触发』");
            Assert.IsFalse(e.Forced, "卡文只写『准备步骤触发：』、无『强制』⇒ 可放弃（十问 §三-3）");

            Assert.AreEqual(2, e.Actions.Count, "两个动作（洗牌由检索内置，不是第三个动作）");
            Assert.AreEqual(ActionVerb.Search, e.Actions[0].Verb, "先检索");
            Assert.AreEqual("子类别:法术,阴", e.Actions[0].Args[0], "『法术**或**阴牌』＝段内逗号（OR）");
            Assert.AreEqual("墓地", e.Actions[0].Args[1], "去向＝**墓地**（本批新增分支）");
            Assert.AreEqual(ActionVerb.PlaceToken, e.Actions[1].Verb, "然后放势力标志");
            Assert.AreEqual("势力标志", e.Actions[1].Args[0]);
            Assert.AreEqual(TargetKind.Area, e.Target.Kind, "『在**目标地区**上放置』⇒ 取地区目标");
        }

        // ==================== ② 原语行为（含负例）====================

        /// <summary>
        /// `Gain{"护卫",N}` 必须走**属性**通道。★负例：若 `EffectEngine.Gain` 没有 `case "护卫":`，
        /// 会落 `default` 变 `Keyword` ⇒ `GetAttribute("护卫")` 恒 0（护卫完全不生效）。
        /// </summary>
        public void TestGuard_属性通道可读()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var c = OnField(game, Probe("T_guard_gain"), 1, area);

            Assert.AreEqual(0, c.GetAttribute("护卫"), "前置：没有护卫");

            EffectEngine.Instance.ResolveEffect(new EffectData
            {
                EffectId = "T_guard_gain",
                Timing = EffectTiming.Continuous,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "护卫", "2" } },
                },
            }, c, null);

            Assert.AreEqual(2, c.GetAttribute("护卫"),
                "Gain 必须记进**属性**通道（落 default 变 Keyword 时这里会是 0）");
        }

        /// <summary>
        /// `PrereqKind.HasAttachedSub` 是**布尔**开关：有武器就 +3，**2 个武器仍是 3**。
        /// ★负例：若误用 `ScaleExpr = 计数:结附附属:武器:自身` 做线性缩放，会得 6。
        /// </summary>
        [Scenario("SCN-LC018-ADMISSION-4FB37A2865") ]
        public void TestPrereq_HasAttachedSub_布尔不叠加()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var host = OnField(game, Load("LC018_fangbaogouzhuangtijiu"), 1, area);

            Assert.AreEqual(0, host.GetAttribute("创伤"), "前置：没有武器附属 ⇒ 没有创伤");

            var w1 = Attach(game, Probe("T_weapon_1", CardCategory.Attachment, 1, -1, "装备", "武器"), 1, host);
            Assert.IsTrue(host.AttachedCards.Contains(w1), "前置：武器已登记为宿主的附属");
            Assert.AreEqual(3, host.GetAttribute("创伤"), "1 个武器 ⇒ 创伤 3");

            Attach(game, Probe("T_weapon_2", CardCategory.Attachment, 1, -1, "装备", "武器"), 1, host);
            Assert.AreEqual(3, host.GetAttribute("创伤"),
                "2 个武器**仍是 3**（布尔开关不随数量叠加；误用 ScaleExpr 会得 6）");

            game.ZoneManager.MoveToGraveyard(w1, 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.AreEqual(1, host.AttachedCards.Count, "前置：离场应从宿主附属列表移除（剩 1 个武器）");
            Assert.AreEqual(3, host.GetAttribute("创伤"), "仍有 1 个武器 ⇒ 创伤仍 3");
            game.ZoneManager.MoveToGraveyard(host.AttachedCards[0], 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.AreEqual(0, host.AttachedCards.Count, "前置：两个武器都离场");
            Assert.AreEqual(0, host.GetAttribute("创伤"), "武器降到 0 个 ⇒ 创伤回到 0（前提失去，授予撤销）");
        }

        /// <summary>
        /// `计数:结附附属:武器:自身` 按**子类别**筛。
        /// ★负例：挂一个**非武器**附属不得计数（无脑数 `AttachedCards.Count` 会红）。
        /// </summary>
        public void TestCountExpr_结附附属按子类别()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var host = OnField(game, Probe("T_count_host"), 1, area);

            Assert.AreEqual(0, ResolveCount(host), "前置：没有附属 ⇒ 0");

            Attach(game, Probe("T_cnt_weapon", CardCategory.Attachment, 1, -1, "装备", "武器"), 1, host);
            Assert.AreEqual(1, ResolveCount(host), "1 个武器隶属 ⇒ 1");

            Attach(game, Probe("T_cnt_bless", CardCategory.Attachment, 1, -1, "祝福"), 1, host);
            Assert.AreEqual(1, ResolveCount(host),
                "非武器附属**不计数**（★无脑数 AttachedCards.Count 会是 2）");

            Attach(game, Probe("T_cnt_weapon2", CardCategory.Attachment, 1, -1, "武器"), 1, host);
            Assert.AreEqual(2, ResolveCount(host), "第 2 个武器 ⇒ 2");
        }

        /// <summary>直接求值 `计数:结附附属:武器:自身`（走真实求值器，不另写一份计数）。</summary>
        private static int ResolveCount(CardInstance host)
        {
            var ctx = new EffectValueResolver.ValueContext { Source = host };
            var r = EffectValueResolver.Evaluate("计数:结附附属:武器:自身", in ctx, out int v, out string reason);
            Assert.IsTrue(r == EffectValueResolver.ValueEvalResult.Ok,
                "计数表达式应被登记（未登记会 fail-closed：" + reason + "）");
            return v;
        }

        /// <summary>LC025 端到端：结附后**宿主**获得黑刀（战力 +1）与创伤1。</summary>
        [Scenario("SCN-LC025-ADMISSION-E73380DD34") ]
        public void TestLC025_端到端_宿主获得黑刀战力与创伤()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var human = OnField(game, Probe("T_human", CardCategory.Character, 1, 3, "人类"), 1, area);

            int strBefore = human.GetAttribute("战斗");
            Assert.AreEqual(0, human.GetAttribute("创伤"), "前置：宿主无创伤");

            Attach(game, Load("LC025_baiyinbishou"), 1, human);

            Assert.AreEqual(strBefore + 1, human.GetAttribute("战斗"),
                "［黑刀］＝+1 战力（只写 Icon 通道的话这里不变）");
            Assert.AreEqual(1, human.GetAttribute("创伤"), "创伤1 授予宿主");
            Assert.IsTrue(human.HasIcon("黑刀"), "［黑刀］图标应存在（HasIcon 通道）");
        }

        /// <summary>LC030 端到端：每 1 个武器附属 ⇒ 战力 +1、防御 +1（线性）。</summary>
        [Scenario("SCN-LC030-ADMISSION-198E1714A3") ]
        public void TestLC030_端到端_每个武器加战力与防御()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var jr = OnField(game, Load("LC030_Jluobocihaidiao"), 1, area);

            int str0 = jr.GetAttribute("战斗");
            int def0 = jr.CurrentDefense;
            Assert.AreEqual(0, jr.GetAttribute("护卫") - 2, "前置：护卫恒为 2（不随武器变化）");

            Attach(game, Probe("T_lc030_w1", CardCategory.Attachment, 1, -1, "武器"), 1, jr);
            Assert.AreEqual(str0 + 1, jr.GetAttribute("战斗"), "1 个武器 ⇒ 战力 +1");
            Assert.AreEqual(def0 + 1, jr.CurrentDefense, "1 个武器 ⇒ 防御 +1");
            Assert.AreEqual(2, jr.GetAttribute("护卫"), "护卫2 不受武器影响");

            Attach(game, Probe("T_lc030_w2", CardCategory.Attachment, 1, -1, "武器"), 1, jr);
            Assert.AreEqual(str0 + 2, jr.GetAttribute("战斗"), "2 个武器 ⇒ 战力 +2（线性）");
            Assert.AreEqual(def0 + 2, jr.CurrentDefense, "2 个武器 ⇒ 防御 +2（线性）");
        }

        /// <summary>
        /// LC016 的检索去向 `墓地`：法术牌必须落在**墓地**。
        /// ★负例：`ApplySearchDestination` 未识别的去向会走 `default`（＝加入手牌），此处会红在"手牌"。
        /// </summary>
        [Scenario("SCN-LC016-ADMISSION-594DDD30D3") ]
        public void TestSearch_去向墓地()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var jy = OnField(game, Load("LC016_jiangyue"), 1, area);

            var spell = PutOnDeckTop(game, Probe("T_spell", CardCategory.Sorcery, 1, -1, "法术"), 1);
            var other = PutOnDeckTop(game, Probe("T_notspell", CardCategory.Character, 1, 1, "人类"), 1);

            var e = Find(jy.PlayerTemplate, "LC016_2_PrepareSearchToGraveyardThenPowerMark");
            // 只跑检索那一条动作（放势力标志需要地区目标，与"去向"无关，单独由结构用例覆盖）
            EffectEngine.Instance.ResolveEffect(new EffectData
            {
                EffectId = "T_search_to_grave",
                Timing = EffectTiming.OnTurnStarted,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search, Args = new Array<string> { "子类别:法术,阴", "墓地" } },
                },
            }, jy, null);

            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone,
                "检索到的法术牌必须在**墓地**（★去向回落 default 会在手牌）");
            Assert.AreEqual(CardZone.Deck, other.CurrentZone, "非目标筛选的牌留在牌库（证明筛选生效）");
            Assert.IsNotNull(e, "前置：LC016 的检索效果应存在");
        }

        // ==================== ③ 卡面数据一致 ====================

        /// <summary>LC018 的 `IsUnique` 必须在数据层（『唯一』是构筑限制，不是效果）。</summary>
        public void TestLC018_唯一是构筑限制不是效果()
        {
            var tmpl = Load("LC018_fangbaogouzhuangtijiu");
            Assert.IsTrue(tmpl.IsUnique, "『唯一』⇒ `IsUnique`（由 `DeckCopyLimit` 消费）");
            foreach (var e in tmpl.EffectDataList)
                Assert.IsFalse((e.CardText ?? "").Contains("唯一"),
                    "『唯一』不应被写成效果条目（它是构筑限制）：" + e.EffectId);
        }
    }
}
