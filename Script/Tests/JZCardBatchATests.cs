using System.Linq;
using Cards.Effects.PlayerCards.JZ;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【JZ 卡效果·批 A】2026-11-08 —— 间奏包（JZ）首批 10 张，全部**零新原语**。
    ///
    /// 选卡口径：先吃掉"只靠既有动词/关键词就能完整表达"的那批，把需要新机制的留给后面的批次。
    /// 本批刻意**不碰** JZ 的四个大件（闪烁 / 毁灭地区 / 秘社转变 / 不能被响应），
    /// 因为它们各自要先补原语，混在批 A 里会让"这 10 张到底对不对"无法单独回归。
    ///
    /// 覆盖：
    ///  · 结构：10 张全部能被 `CardEffectFactory` 接上，且每条效果的 EffectId 与动作动词符合卡文；
    ///  · 关键词：`HasKeyword`（**不是** `HasActiveKeyword`——后者含模版 `InherentKeyword` 会假绿）；
    ///  · 行为（端到端 3 条）：死亡触发放势力标志（JZ031）、死亡触发检索入手（JZ061）、
    ///    进场触发在另一个角色上放［黑刀］（JZ012）。
    ///  · 附带守门：JZ059 造成的是**创伤**（`DealDamage` 第二参数＝"创伤"），不是普通伤害。
    /// </summary>
    public class JZCardBatchATests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JZ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261108 };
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
            string cardName = "探针", int defense = 3, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName,
                Cost = 1,
                CategoryFlag = cat,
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

        /// <summary>把堆叠跑空（触发入堆栈后靠 Pass 推进）。</summary>
        private static void Drain(GameInitializer game)
        {
            for (int i = 0; i < 80 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① 结构与关键词 ====================

        /// <summary>10 张全部接上：每张至少一条效果，且 EffectId 以自身 UID 前缀开头（防拷串卡）。</summary>
        public void TestJZ_A_结构_十张全部注册()
        {
            string[] uids =
            {
                "JZ008_xingyunxinren", "JZ012_tiexinlvban", "JZ022_anyeyoulvezhe",
                "JZ031_pojianzhemijiaoxianren", "JZ047_leiniao", "JZ054_atamasifengxianyishi",
                "JZ058_emengcanxiang", "JZ059_hairenjibianti", "JZ061_anyefangke", "JZ074_yiwaishigu",
            };

            foreach (var uid in uids)
            {
                var tmpl = Load(uid);
                Assert.IsTrue(tmpl.EffectDataList.Count > 0, $"{uid} 应至少有一条效果（否则等于没接线）");
                string prefix = uid.Substring(0, 5);   // JZ0xx
                foreach (var e in tmpl.EffectDataList)
                {
                    Assert.IsNotNull(e, $"{uid} 不应有 null 效果");
                    Assert.IsTrue(e.EffectId != null && e.EffectId.StartsWith(prefix, System.StringComparison.Ordinal),
                        $"{uid} 的 EffectId『{e.EffectId}』应以 {prefix} 开头（防止从别的卡拷过来忘记改）");
                }
            }
        }

        /// <summary>JZ008 只有「屏障」：屏障是**关键词授予**，不是效果判定。</summary>
        public void TestJZ008_屏障关键词()
        {
            var tmpl = Load("JZ008_xingyunxinren");
            var game = NewGame();
            var c = OnField(game, tmpl, 1, FirstArea(game));
            Assert.IsTrue(c.HasKeyword("屏障"), "幸运新人应具有屏障（卡文唯一一条就是屏障）");
        }

        /// <summary>
        /// JZ047 五个前缀一个都不能少（公开/机动/屏障/非资产/不能被附属结附）。
        /// ⚠「公开」的生效区是**手牌**（`KeywordEffects.Public()` 的 `Scope=HandZone`），
        /// 卡在争夺区时**不应**有该关键词——所以这条要在手牌里断言；
        /// 「不能被附属结附」是 `StaticKind`（静止规则，落 `StaticFlags`），不是 Keyword。
        /// </summary>
        [Scenario("SCN-JZ047-KEYWORDS-DECLARED")]
        public void TestJZ047_五个关键词()
        {
            var tmpl = Load("JZ047_leiniao");
            var game = NewGame();
            var c = OnField(game, tmpl, 1, FirstArea(game));

            Assert.IsTrue(c.HasKeyword("屏障"), "「屏障」");
            Assert.IsTrue(c.StaticFlags.Contains(StaticKind.CannotBeAttached),
                "「不能被附属结附」＝静止规则（`StaticFlags`），不是关键词");

            // 「机动」不是关键词，而是**对抗阶段开始时的可选移动触发**（`ManeuverTrigger`）
            EffectData maneuverEffect = null;
            var seen = new System.Collections.Generic.List<string>();
            foreach (var e in tmpl.EffectDataList)
            {
                if (e == null) continue;
                seen.Add($"{e.EffectId}={e.Timing}");
                if (e.Timing == EffectTiming.ManeuverTrigger) maneuverEffect = e;
            }
            Assert.IsNotNull(maneuverEffect,
                "「机动」＝`ManeuverTrigger`，实际效果：" + string.Join(" | ", seen));
            Assert.IsTrue(maneuverEffect.Actions.Count > 0
                          && maneuverEffect.Actions[0].Verb == ActionVerb.Move,
                "「机动」的触发动作必须是**移动**（`ActionVerb.Move`）");

            // 「公开」「非资产」的生效区是**手牌**（`Scope=HandZone`），卡在场上时不授予关键词。
            // 正确判法是**模板层固有判定** `PlayerCardData.HasInherentKeyword`（只读 `EffectDataList`，
            // 与 `KeywordEffects.Public()` 注释里的既定口径一致）；`CardInstance.HasKeyword` 只反映
            // 当前时刻的**注册表**授予状态，手牌区不跑 `RegisterPersistent`，直接查实例会得到假阴性。
            Assert.IsTrue(tmpl.HasInherentKeyword("公开"),
                "「公开」应在模板层声明（手牌期生效：不能用于派遣暗藏）");
            Assert.IsTrue(tmpl.HasInherentKeyword("非资产"),
                "「非资产」应在模板层声明（不能用于建立资产）");
        }

        // ==================== ② 行为（端到端） ====================

        /// <summary>
        /// JZ031 死亡触发：本卡自己死 ⇒ 在**本地区**放一个本方势力标志。
        /// ★负例：把 `EventCardMustBeSelf` 去掉，别的角色死也会引爆它（本用例抓不到，但 `JZ059` 的
        /// 同款门禁由结构断言守；此处守"死了之后确实放标志"这条行为）。
        /// </summary>
        [Scenario("SCN-JZ031-LOCAL-DEATH-MARK")]
        public void TestJZ031_死亡触发放本方势力标志()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var c = OnField(game, Load("JZ031_pojianzhemijiaoxianren"), 1, area);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 1), "前置：该地区起初没有本方势力标志");

            game.CardManager.DestroyInstance(c);
            Drain(game);

            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 1),
                "死亡触发应在**本地区**放 1 个本方势力标志");
        }

        /// <summary>
        /// 【SCN-SYS01B-JZ059-DEATH-TRAUMA】JZ059 死亡触发：本卡自己死 ⇒ 对**本地区**的目标角色造成 1 点创伤。
        ///
        /// 断言四件事：
        ///  · 目标窗只列本地区角色（异地区不进候选，卡文写「本地区」）；
        ///  · 落地的是**创伤标志**（`CardInstance.Trauma`／`TraumaMarkCounter`，每个使防御上限 -1），
        ///    不是普通伤害——「防止伤害」类效果拦不住创伤，判据只能看标志键；
        ///  · 没被选中的角色一点不受影响；
        ///  · 防御 3 的角色吃 1 点创伤仍在场（创伤≠立即死亡）。
        /// 死亡事实（谁死、死在哪、控制者是谁）走 `EVENT.HISTORICAL_FACT` 的离场前快照。
        /// </summary>
        [Scenario("SCN-SYS01B-JZ059-DEATH-TRAUMA")]
        public void TestJZ059_自己死亡对本地区目标角色造成创伤()
        {
            var game = NewGame();
            string areaA = game.AreaManager.GetOrderedAreaUids()[0];
            string areaB = game.AreaManager.GetOrderedAreaUids()[1];

            var near = OnField(game, Probe("T_jz059_near", cardName: "近处敌人"), 2, areaA);
            var far = OnField(game, Probe("T_jz059_far", cardName: "远处敌人"), 2, areaB);
            var self = OnField(game, Load("JZ059_hairenjibianti"), 1, areaA);

            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.CardManager.DestroyInstance(self);

            for (int i = 0; i < 40 && gateway.PendingCount == 0 && !game.StackManager.IsEmpty; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");

            Assert.AreEqual(1, gateway.PendingCount, "死亡触发应开一次目标窗");
            var req = gateway.PendingRequestAt(0);
            Assert.IsTrue(req.OptionUids.Contains(near.UID), "本地区角色是合法候选");
            Assert.IsFalse(req.OptionUids.Contains(far.UID), "『**本地区**的目标角色』⇒ 异地区不进候选");

            gateway.AnswerAt(0, near.UID);
            JzWmFixture.Settle(game);

            Assert.AreEqual(1, near.Trauma, "造成 1 点**创伤**（创伤标志 +1，不是普通伤害）");
            Assert.AreEqual(0, far.Trauma, "未被选中的异地区角色不受影响");
            Assert.AreEqual(CardZone.AreaZone, near.CurrentZone, "防御 3 吃 1 点创伤仍在场");
        }

        /// <summary>
        /// JZ061 死亡触发：本卡自己死 ⇒ 从牌库找「**名为**噩梦残像」展示后入手，然后洗牌。
        /// 断言重点是**卡名完整相等**：牌库里同时放「噩梦残像」与「噩梦残像（残）」探针，
        /// 只有前者会进手（`卡名:` 是包含匹配，写错会把两张都当候选）。
        /// </summary>
        [Scenario("SCN-SYS01B-JZ061-DEATH-SEARCH")]
        public void TestJZ061_死亡触发精确检索入手()
        {
            var game = NewGame();

            var afterimageTpl = Load("JZ058_emengcanxiang");              // 真卡：噩梦残像
            var afterimage = game.CardManager.CreateCardInstance(afterimageTpl, 1);
            game.ZoneManager.MoveToDeckTop(afterimage, 1);

            // 干扰项：卡名包含「噩梦残像」但不是全等
            var decoyTpl = Probe("T_jz_a_decoy", cardName: "噩梦残像（残）");
            var decoy = game.CardManager.CreateCardInstance(decoyTpl, 1);
            game.ZoneManager.MoveToDeckTop(decoy, 1);

            string area = FirstArea(game);
            var c = OnField(game, Load("JZ061_anyefangke"), 1, area);
            game.CardManager.DestroyInstance(c);
            Drain(game);

            Assert.AreEqual(CardZone.Hand, afterimage.CurrentZone,
                "『名为噩梦残像』⇒ 应被检索并置入手中");
            Assert.AreEqual(CardZone.Deck, decoy.CurrentZone,
                "『名为』是**完整卡名相等**；名字含『噩梦残像』的干扰项不应被检索（写成 `卡名:` 就会误抓）");
        }

        /// <summary>JZ012 进场触发：在本地区的**另一个**角色上放一个［黑刀］能力图标标志。</summary>
        [Scenario("SCN-JZ012-ENTER-BLACK-BLADE")]
        public void TestJZ012_进场触发在黑刀放标志()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var other = OnField(game, Probe("T_jz_a_other"), 2, area);   // 另一个角色（敌方也合法：卡文未限敌我）

            var c = OnField(game, Load("JZ012_tiexinlvban"), 1, area);
            Drain(game);

            Assert.AreEqual(1, other.Counters.TryGetValue(JZ012_tiexinlvban_Effects.BlackBladeMarker, out var n) ? n : 0,
                "本地区的另一个角色上应放 1 个［黑刀］标志");
            Assert.IsFalse(c.Counters.ContainsKey(JZ012_tiexinlvban_Effects.BlackBladeMarker),
                "『**另一个**目标角色』⇒ 不能落在贴心旅伴自己身上");
        }

        // 立项门禁 `AREA_ARRIVAL_REVEAL`：JZ012 卡文的进入触发**未限定入场方式**（「当贴心旅伴进入一个地区时」），
        // 故必须由本用例逐条兑现各入场路径：正面进场（原地区结算一次）／跨地区移动（新地区结算一次）／原地移动不重复。
        [Scenario("SCN-JZ012-CROSS-AREA-BLACK-BLADE", "AREA_ARRIVAL_REVEAL")]
        public void TestJZ012_跨地区移动后只向新地区角色放一个黑刀标志()
        {
            var game = JzWmFixture.Game();
            var oldArea = JzWmFixture.Field(game, Probe("jz012-old-area"), 2, 0);
            var newArea = JzWmFixture.Field(game, Probe("jz012-new-area"), 2, 1);
            var source = JzWmFixture.Field(game, Load("JZ012_tiexinlvban"));
            JzWmFixture.Settle(game);
            string marker = JZ012_tiexinlvban_Effects.BlackBladeMarker;
            Assert.AreEqual(1, oldArea.Counters.TryGetValue(marker, out int count) ? count : 0,
                "正面进场只处理原地区合法目标一次");
            Assert.IsFalse(newArea.Counters.ContainsKey(marker));

            string destination = JzWmFixture.Area(game, 1);
            game.ZoneManager.MoveToArea(source, destination, 1);
            Assert.AreEqual(destination, source.ZoneDetailId, "生产区位迁移已完成");
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, newArea.Counters.TryGetValue(marker, out count) ? count : 0,
                "进入另一个地区时也应收集并结算一次");
            Assert.AreEqual(1, oldArea.Counters.TryGetValue(marker, out count) ? count : 0,
                "原地区不得重复获得标志");
            game.ZoneManager.MoveToArea(source, destination, 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, newArea.Counters[marker], "原地移动不能重复触发");
        }

        // ==================== ③ 结构与语义守门 ====================

        /// <summary>JZ059：死亡触发造成的是**创伤**（`DealDamage{1,创伤}`），不是普通伤害。</summary>
        public void TestJZ059_死亡触发造成创伤()
        {
            var tmpl = Load("JZ059_hairenjibianti");
            var e = Find(tmpl, "JZ059_1_TraumaOnDeath");
            Assert.IsNotNull(e, "应有『死亡触发：对本地区的目标角色造成1点创伤』");
            Assert.AreEqual(EffectTiming.OnCardDied, e.Timing, "死亡触发");
            Assert.IsTrue(e.EventCardMustBeSelf, "『死亡触发』＝本卡自己死，必须加自身门禁");
            Assert.IsTrue(e.Target.IsLocalZone, "『**本地区**的目标角色』");
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[0].Verb, "造成伤害/创伤");
            Assert.AreEqual("创伤", e.Actions[0].Args[1],
                "第二参数必须是『创伤』（写缺省就是普通伤害，会被『防止伤害』拦掉）");
        }

        /// <summary>
        /// JZ074：遏制1 与抓一张牌是**两条独立动作**（FAQ 明写"仅仅是为了抓一张牌"）。
        /// ★负例：给 `Draw` 加上 `ThenDependent`，遏制那段没做成时抓牌会被截断。
        /// </summary>
        public void TestJZ074_遏制与抓牌互不依赖()
        {
            var tmpl = Load("JZ074_yiwaishigu");
            var e = Find(tmpl, "JZ074_1_Curb1ThenDraw");
            Assert.IsNotNull(e, "应有『快速行动：遏制1。抓一张牌。』");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "「快速行动」＝可作为响应打出");
            Assert.AreEqual(2, e.Actions.Count, "两个动作");
            Assert.AreEqual(ActionVerb.Curb, e.Actions[0].Verb, "① 遏制");
            Assert.AreEqual("1", e.Actions[0].Args[0], "遏制 1");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[1].Verb, "② 抓一张牌");
            Assert.IsFalse(e.Actions[1].ThenDependent,
                "抓牌**不能**从属于遏制：对手无标志又无角色时，抓牌仍要发生（FAQ 原文）");
        }

        /// <summary>JZ054：目标玩家**自己**牺牲一个角色（不是由施术者挑）。</summary>
        public void TestJZ054_目标玩家自选牺牲()
        {
            var tmpl = Load("JZ054_atamasifengxianyishi");
            var e = Find(tmpl, "JZ054_1_TargetPlayerSacrificesCharacter");
            Assert.IsNotNull(e, "应有『快速行动：目标玩家牺牲一个角色』");
            Assert.AreEqual(TargetKind.Player, e.Target.Kind, "目标是**玩家**，不是角色");
            Assert.AreEqual(ActionVerb.SacrificeChoice, e.Actions[0].Verb, "牺牲必须由该玩家自选");
            Assert.AreEqual("目标玩家", e.Actions[0].Args[1],
                "『目标玩家牺牲』⇒ 决策窗推给被指定的那位玩家（写成『每位玩家』就变成全体了）");
        }

        /// <summary>JZ022：条件谓词必须是「敌方手牌≤3」的既有谓词，且无目标。</summary>
        public void TestJZ022_条件谓词与无目标()
        {
            var tmpl = Load("JZ022_anyeyoulvezhe");
            var e = Find(tmpl, "JZ022_1_PlaceMarkerIfEnemyHandLow");
            Assert.IsNotNull(e, "应有『进场触发：若有敌方玩家的手牌数量少于或等于三张…』");
            Assert.AreEqual("Always", e.Condition?.Predicate, "收集时只检查进场事件");
            Assert.AreEqual("OpponentHandLe3", e.Condition?.BranchPredicate, "结算时检查敌方手牌≤3");
            Assert.AreEqual(TargetKind.None, e.Target.Kind, "卡文没有目标 ⇒ 必须显式 None（A57 陷阱）");
            Assert.AreEqual(ActionVerb.PlaceToken, e.Actions[0].Verb, "放势力标志");
        }

        [Scenario("SCN-JZ-ORDINARY-TRIGGERS-CAN-DECLINE")]
        public void TestJZ_普通触发在排序窗口可统一放弃()
        {
            var game = JzWmFixture.Game();
            var gateway = TestGateway.Install(game, new AutoAnswerGateway { CancelAll = true });
            var effects = new[]
            {
                ("JZ003_xuexiaoxinshi", "JZ003_1_EnterPredict1"),
                ("JZ012_tiexinlvban", "JZ012_2_PlaceBlackBladeOnOtherInLocal"),
                ("JZ015_xianwangaobolong", "JZ015_2_WinterCourtFairyDeathDraw"),
                ("JZ022_anyeyoulvezhe", "JZ022_1_PlaceMarkerIfEnemyHandLow"),
                ("JZ031_pojianzhemijiaoxianren", "JZ031_1_PlaceMarkerOnDeath"),
                ("JZ034_zhujiyizipapaluote", "JZ034_1_EnterSacrificeOtherThenDestroyArea"),
                ("JZ034_zhujiyizipapaluote", "JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath"),
                ("JZ044_luoshanjixunjing", "JZ044_1_EnterLatentCriminalThenDraw"),
                ("JZ050_muxueshishigui", "JZ050_1_UncoverSearchDeathToGraveyard"),
                ("JZ053_shiwushulamizi", "JZ053_2_RaiseZombieWhenCharacterLeavesGrave"),
                ("JZ058_emengcanxiang", "JZ058_2_Curb1"),
                ("JZ059_hairenjibianti", "JZ059_1_TraumaOnDeath"),
                ("JZ060_shikongsuzhu", "JZ060_1_DeathSpawnNightmare"),
                ("JZ061_anyefangke", "JZ061_1_SearchAfterimageOnDeath"),
                // 【2026-11-25】旁观型触发补绑整批交付：这三条都是「你可以…」的可选触发
                ("JZ010_bolao", "JZ010_2_MoveAndLatentAfterStrike"),
                ("JZ023_xueyanzhaojiren", "JZ023_1_VampireUncover"),
                ("JZ029_ruichijinghuan", "JZ029_3_UncoverAllyVampireReturnSelfToHand"),
                // 【2026-11-25】被检视／被消灭／式神进场的旁观触发：同样只能占一个窗
                ("JZ068_qianxingfujizhe", "JZ068_3_Inspected"),
                ("JZ068_qianxingfujizhe", "JZ068_4_Destroyed"),
                ("JZ071_tuyumenzhenzhizi", "JZ071_2_SelfPredictAndSeal"),
                ("JZ071_tuyumenzhenzhizi", "JZ071_3_ShikigamiPredictAndSeal"),
            };
            var triggers = new System.Collections.Generic.List<StackEffectInstance>();
            foreach (var (card, effectId) in effects)
            {
                var template = Load(card);
                var source = game.CardManager.CreateCardInstance(template, 1);
                var effect = Find(template, effectId);
                Assert.IsNotNull(effect, effectId);
                triggers.Add(new StackEffectInstance { Source = source, ControllerId = 1, EffectDataRef = effect });
            }

            // 单独验证真实排序入口收到这些能力之后的放弃行为。
            gateway.Requests.Clear();
            var dispatch = typeof(TurnManager).GetMethod("RunTriggerPhaseDispatch",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            dispatch.Invoke(game.TurnManager, new object[] { triggers, null });
            var kind = Script.Net.ChoiceRequest.Kind.SelectTriggerOrder;
            Assert.AreEqual(1, gateway.CountOf(kind), "整批普通触发可一次放弃");
            var order = gateway.LastOf(kind);
            Assert.AreEqual(effects.Length, order.OptionForced.Count);
            Assert.IsFalse(order.ForceChoice);
            Assert.IsTrue(order.OptionForced.All(forced => !forced));
            Assert.IsTrue(game.StackManager.IsEmpty, "放弃的触发均不得入堆叠");

            Assert.IsTrue(Find(Load("JZ033_shirixingmo"), "JZ033_2_DamageDestroyedAreas").Forced);
            Assert.IsTrue(Find(Load("JZ065_gelitehehansaier"), "JZ065_1_TransformWhenThreeSealed").Forced);
            Assert.IsTrue(Find(Load("ZHJZ065_gelitehehansaier"), "ZHJZ065_2_PrepareTraumaNonSpirit").Forced);

            // 数据侧的"强制"标记单独核对：强制项由 EffectData.Forced 显式声明（缺省 false＝可选）
            foreach (var (card, effectId) in effects)
                Assert.IsNotNull(Find(Load(card), effectId), effectId);
        }

        [Scenario("SCN-JZ012-OPTIONAL-ARRIVAL")]
        public void TestJZ012_放弃进场触发不会放标志()
        {
            var game = JzWmFixture.Game();
            var other = JzWmFixture.Field(game, Probe("jz012-decline"));
            var gateway = TestGateway.Install(game, new AutoAnswerGateway { CancelAll = true });
            JzWmFixture.Field(game, Load("JZ012_tiexinlvban"));
            var order = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder);
            Assert.IsNotNull(order, "首次进场要打开触发排序");
            Assert.IsFalse(order.ForceChoice);
            Assert.IsTrue(game.StackManager.IsEmpty, "放弃时没有触发入堆叠");
            Assert.IsFalse(other.Counters.ContainsKey(JZ012_tiexinlvban_Effects.BlackBladeMarker));
        }

        [Scenario("SCN-JZ003-PAID-CROSS-AREA")]
        public void TestJZ003_仅敌方非人类移入时可选择支付并闪烁原身份()
        {
            var game = JzWmFixture.Game();
            var owl = JzWmFixture.Field(game, Load("JZ003_xuexiaoxinshi"));
            JzWmFixture.Settle(game);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            var gateway = TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = false });
            var kind = Script.Net.ChoiceRequest.Kind.ForceChoice;
            string home = owl.ZoneDetailId;
            string away = JzWmFixture.Area(game, 1);
            var enemy = JzWmFixture.Field(game, Probe("jz003-enemy"), 2, 1);
            var human = JzWmFixture.Field(game, Probe("jz003-human", subs: new[] { "人类" }), 2, 1);
            var ally = JzWmFixture.Field(game, Probe("jz003-ally"), 1, 1);
            int mana = game.PlayerManager.GetAvailableMana(1);
            game.ZoneManager.MoveToArea(human, home, 2);
            game.ZoneManager.MoveToArea(ally, home, 1);
            Assert.AreEqual(0, gateway.CountOf(kind), "敌方人类及本方非人类都不能触发");

            int version = owl.VersionId;
            game.ZoneManager.MoveToArea(enemy, home, 2);
            game.ZoneManager.MoveToArea(enemy, home, 2);
            Assert.AreEqual(1, gateway.CountOf(kind), "移入一次才询问支付，原地无需询问");
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.AreEqual(version, owl.VersionId);

            gateway.ForceChoiceFirst = true;
            game.ZoneManager.MoveToArea(enemy, away, 2);
            game.ZoneManager.MoveToArea(enemy, home, 2);
            Assert.AreEqual(2, gateway.CountOf(kind), "移出本地区不会触发");
            Assert.AreEqual(mana - 1, game.PlayerManager.GetAvailableMana(1));
            Assert.IsFalse(game.StackManager.IsEmpty, "支付后闪烁入栈");
            owl.BumpVersion();
            version = owl.VersionId;
            JzWmFixture.Settle(game);
            Assert.AreEqual(version, owl.VersionId, "旧触发不能闪烁变版后的雪鸮");

            game.ZoneManager.MoveToArea(enemy, away, 2);
            game.ZoneManager.MoveToArea(enemy, home, 2);
            JzWmFixture.Settle(game);
            Assert.AreNotEqual(version, owl.VersionId, "原身份仍在时正常闪烁");
        }

        /// <summary>
        /// 【2026-11-22·用户报障】「JC063 移动进入 JZ003 的地区，却触发了 JC063 的**进场触发**」——
        /// 说明闪烁（Flicker）打到了**移入的敌方角色**身上，而不是雪鸮自己。
        ///
        /// 根因在通用层（`TurnManager`）：触发条目的 `TargetCardUid` 首先是**触发上下文卡**
        /// （`OnMove` 时机＝刚移动的那张），旧实现结算时把它**无条件**当"结算目标"下发；
        /// 而 JZ003 的 `Flicker` **不取任何卡目标** ⇒ 缺省 `target ?? source` 于是打到事件卡。
        /// `Flicker` 让它"潜伏 → 现身"，`RevealCard` 重新广播 `EnterTrigger`
        /// ⇒ 它在**纯移动**的情况下把自己的进场触发又跑了一遍。
        ///
        /// 修法：`TurnManager.ResolveTriggerTargetCard` —— 只有效果自己声明了卡目标
        /// （`TargetIsEventCard` 或 `TargetFor(mode).Kind/KindAlt != None`）才把上下文卡当目标。
        ///
        /// 判据：移入者 `VersionId` 不变、仍是正面；它自带的那条进场触发**只跑一次**；
        /// 变的是雪鸮（`VersionId` 变，净朝向仍正面）。
        /// ★负例：把那一行改回 `GetInstance(entry.TargetCardUid)` ⇒ 三条核心断言同时红。
        /// </summary>
        [Scenario("SCN-JZ003-FLICKER-TARGETS-SELF")]
        public void TestJZ003_闪烁的是雪鸮而不是移入的敌方角色()
        {
            var game = JzWmFixture.Game();
            var owl = JzWmFixture.Field(game, Load("JZ003_xuexiaoxinshi"));
            JzWmFixture.Settle(game);
            game.PlayerManager.GrantTemporaryMana(1, 3);

            // 移入者自带「进场触发：本地区放 1 枚势力标志」——它就是用户看到的
            // "JC063 的进场触发"的探针：正常只该跑**一次**（最初进入旧地区）。
            var moverTpl = JzWmFixture.Probe("jz003-mover", "狗");
            moverTpl.EffectDataList.Add(new EffectData
            {
                EffectId = "jz003-mover-enter",
                Timing = EffectTiming.EnterTrigger,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1" } },
                },
            });

            string home = owl.ZoneDetailId;
            var mover = JzWmFixture.Field(game, moverTpl, 2, 1);
            int owlVer = owl.VersionId, moverVer = mover.VersionId;
            string originalArea = mover.ZoneDetailId;
            int originalMarks = game.AreaManager.GetPowerMark(originalArea, 2);
            int homeMarks = game.AreaManager.GetPowerMark(home, 2);

            var gateway = TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = true });
            game.ZoneManager.MoveToArea(mover, home, 2);
            Assert.AreEqual(1, gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice),
                "前置：敌方非人类角色移入应询问『是否支付 1 让雪鸮闪烁』");
            JzWmFixture.Settle(game);

            Assert.AreEqual(originalMarks + 1, game.AreaManager.GetPowerMark(originalArea, 2),
                "进场触发在旧地区收集，按其快照放置一枚");
            Assert.AreEqual(homeMarks, game.AreaManager.GetPowerMark(home, 2),
                "纯移区触发雪鸮，移入者在新地区不会重新收集进场");
            Assert.AreEqual(moverVer, mover.VersionId,
                "★移入者必须一动不动（旧实现把它潜伏＋现身＝换版一次，界面表现为『移动却触发了进场触发』）");
            Assert.IsFalse(mover.IsCovert, "★移入者不得被翻成暗藏");

            Assert.AreNotEqual(owlVer, owl.VersionId, "★真正被闪烁的是雪鸮自己");
            Assert.IsFalse(owl.IsCovert, "闪烁＝潜伏→立刻现身，净结果仍是正面");
            Assert.AreEqual(home, owl.ZoneDetailId, "闪烁不换地区");
        }

        [Scenario("SCN-JZ047-ATTACHMENT-BAN")]
        public void TestJZ047_打出和效果结附按牌种拦截()
        {
            var game = JzWmFixture.Game();
            var bird = JzWmFixture.Field(game, Load("JZ047_leiniao"));
            var owl = JzWmFixture.Field(game, Load("JZ003_xuexiaoxinshi"));
            JzWmFixture.Settle(game);
            var charmTemplate = Probe("jz047-charm", CardCategory.Attachment);
            charmTemplate.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Character) };
            var charm = game.CardManager.CreateCardInstance(charmTemplate, 1);
            game.ZoneManager.MoveToHand(charm, 1);
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(charm, bird), "同方普通附属也受禁令");
            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(charm, owl), "雪鸮只禁止装备");
            game.ZoneManager.AttachAndRegister(charm, bird);
            Assert.AreEqual(CardZone.Hand, charm.CurrentZone, "直接结附入口也不能落地");
            game.ZoneManager.AttachAndRegister(charm, owl);
            Assert.AreEqual(owl, charm.AttachedTo, "普通附属可以结附到雪鸮");
            var relocate = new EffectData { Actions = new Array<EffectAction>
                { new EffectAction { Verb = ActionVerb.Attach } } };
            game.EffectEngine.ResolveEffect(relocate, charm, bird);
            Assert.AreEqual(owl, charm.AttachedTo, "非法重新结附应保留原宿主");
            Assert.IsTrue(owl.AttachedCards.Contains(charm));

            var gearTemplate = Probe("jz047-gear", CardCategory.Attachment, subs: new[] { "装备" });
            gearTemplate.TargetRules = charmTemplate.TargetRules;
            var gear = game.CardManager.CreateCardInstance(gearTemplate, 1);
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(gear, bird));
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(gear, owl));
            var sorceryTemplate = Probe("jz047-spell", CardCategory.Sorcery);
            sorceryTemplate.TargetRules = charmTemplate.TargetRules;
            var sorcery = game.CardManager.CreateCardInstance(sorceryTemplate, 1);
            Assert.IsFalse(EffectEngine.IsAttachmentBlocked(sorcery, bird), "结附禁令不拦普通效果");

            var queued = game.CardManager.CreateCardInstance(charmTemplate, 1);
            game.ZoneManager.MoveToHand(queued, 1);
            game.PlayerManager.GrantTemporaryMana(1, 2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(game.TurnManager.PlayCard(1, queued.UID, targetCardUid: bird.UID));
            Assert.AreEqual(CardZone.Hand, queued.CurrentZone, "非法打出退回宣布前状态");
            Assert.IsTrue(game.TurnManager.PlayCard(1, queued.UID, targetCardUid: owl.UID));
            Assert.IsTrue(owl.ApplyTransform(bird.PlayerTemplate));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, queued.CurrentZone, "结算时宿主新增禁令，待落地附属进墓地");
            Assert.IsNull(queued.AttachedTo);
        }

        [Scenario("SCN-JZ064-SELF-AND-ALLY-SEAL")]
        public void TestJZ064_响应封印自己和本方灵体且封印区休眠()
        {
            var game = JzWmFixture.Game();
            var whale = JzWmFixture.Field(game, Load("JZ064_youlingjing"));
            var host = JzWmFixture.Field(game, Probe("jz064-host"));
            var otherHost = JzWmFixture.Field(game, Probe("jz064-host2"));
            var opposingSpirit = JzWmFixture.Field(game, Probe("jz064-enemy"), 2);
            var alliedSpirit = JzWmFixture.Field(game, Probe("jz064-ally"));
            opposingSpirit.Grant("Keyword", "灵体");
            alliedSpirit.Grant("Keyword", "灵体");
            JzWmFixture.Settle(game);
            var bottom = game.CardManager.CreateCardInstance(Probe("jz064-bottom"), 1);
            game.ZoneManager.MoveToDeckBottom(bottom, 1);
            Assert.IsTrue(game.TurnManager.SealCard(opposingSpirit, host));
            Assert.IsTrue(game.StackManager.IsEmpty, "敌方灵体不触发");
            Assert.IsTrue(game.TurnManager.SealCard(alliedSpirit, host));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, bottom.CurrentZone, "临时获得灵体的本方牌被封印也成立");

            var nextBottom = game.CardManager.CreateCardInstance(Probe("jz064-next"), 1);
            game.ZoneManager.MoveToDeckBottom(nextBottom, 1);
            Assert.IsTrue(game.TurnManager.SealCard(whale, host));
            // 【2026-11-26 用户裁定】卡文要求的是"**其他**卡被封印"：幽灵鲸自己被封印**不触发**。
            // 旧用例这一条写的正是"封印它本身也成立"，与现口径相反（当时靠 `ObserveSelfSealOnField` 放行自封）。
            Assert.IsTrue(game.StackManager.IsEmpty, "★自己被封印不触发（要求「其他」卡被封印）");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Deck, nextBottom.CurrentZone, "★自封不得把牌库底那张拿走");
            Assert.IsTrue(game.TurnManager.SealCard(whale, otherHost));
            Assert.IsTrue(game.StackManager.IsEmpty, "已在封印区的幽灵鲸改封不触发");
            var lastSpirit = JzWmFixture.Field(game, Probe("jz064-last"));
            lastSpirit.Grant("Keyword", "灵体");
            Assert.IsTrue(game.TurnManager.SealCard(lastSpirit, otherHost));
            Assert.IsTrue(game.StackManager.IsEmpty, "已封印的幽灵鲸不旁观其它牌被封印");
        }

        [Scenario("SCN-JZ029-SOURCE-IDENTITY")]
        public void TestJZ029_只将触发入栈时的原身份移回手牌()
        {
            var game = JzWmFixture.Game();
            var collar = game.CardManager.CreateCardInstance(Load("JZ029_ruichijinghuan"), 1);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).First();
            game.ZoneManager.AttachAndRegister(collar, council);
            JzWmFixture.Settle(game);
            var vampire = JzWmFixture.Field(game, Probe("jz029-vampire", subs: new[] { "吸血鬼" }));
            JzWmFixture.Settle(game);
            vampire.SetCovert(true);
            game.CardManager.RevealCard(vampire);
            Assert.AreEqual("JZ029_3_UncoverAllyVampireReturnSelfToHand", game.StackManager.Top?.EffectDataEffect?.EffectId,
                "本方吸血鬼现身应收集项圈触发");
            collar.BumpVersion();
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, collar.CurrentZone, "不能把变版的项圈移回手牌");

            vampire.SetCovert(true);
            game.CardManager.RevealCard(vampire);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, collar.CurrentZone, "版本一致时返回拥有者手牌");
        }
    }
}
