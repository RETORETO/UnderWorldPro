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
    /// 【XQ 卡效果·批 B】消灭 / 群体消灭族（2026-10-31）。
    /// 这一批的**同一组原语**＝"消灭"（`ActionVerb.Destroy`）+ 目标筛选 + 群体集合：
    ///   · XQ045 的封印条件在结算时判断；
    ///   · `EffectAction.Optional` —— **动作级可选**（"若…则**你可以**…"，XQ008）；
    ///   · 条件谓词 `LastActionCardSubCategory` —— "若**因此效果**消灭的角色是<子类别>"（XQ008）；
    ///   · `CardInstance.LastDeathAreaUid` + `PlaceToken` 的 `Args[3]` 落点 —— "在**其所在地区**"（XQ008）；
    ///   · `TargetSpec.AllAreas` + `MassMode.AllInArea` —— 跨全部争夺区的群体消灭（XQ027）。
    ///
    /// 覆盖：XQ008 银弹爆头、XQ027 定点清除行动、XQ045 破颅而出。
    ///
    /// ⚠ 三条纪律（同批 A，见 `XQCardTests` 头注释）：
    ///  ① 用**真实 `.tres`** 加载；② 先证明"应该发生的确实发生了"再证"不该发生的不发生"；
    ///  ③ 不拿 `PlayCard` 的返回值当"效果生效"的证据。
    ///
    /// ⚠ 本批额外两条（都是"假绿"同族）：
    ///  ④ **筛选类**必须构造"只有一个候选且它**不该**被选中"的场合 —— 场上只要还有合格候选，
    ///    自动选目标就会挑中它 ⇒ 把筛选关掉也测不出来（批 A 的 `UWPRO_NEG_DEFGATE` 第一次跑全绿就这么来的）；
    ///  ⑤ **可选动作**必须同时验"答是 → 执行"和"答否 → 不执行"——只验一边等于没验（另一边的实现可以整段缺失）。
    /// </summary>
    public class XQCardBatchBTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261102 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);   // 跨地区群体要 3 个地区才看得出"所有地区"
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

        /// <summary>造一张探针卡（只作被作用的对象，不用来验效果）。</summary>
        private static PlayerCardData Probe(string uid, int defense = 2, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = defense,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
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
                    UID = $"T_xqb_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                assetTpl.Colors.Add(color);
                assetTpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(assetTpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        private static void ResolveStack(GameInitializer game)
        {
            for (int guard = 0; guard < 8 && !game.StackManager.IsEmpty; guard++)
            {
                int before = game.StackManager.Entries.Count;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
                if (game.StackManager.Entries.Count == before && guard > 0) break;
            }
        }

        /// <summary>把一张牌装进手牌（事务卡待打出）。</summary>
        private static CardInstance SpellInHand(GameInitializer game, string uid, int pid)
        {
            var spell = game.CardManager.CreateCardInstance(Load(uid), pid);
            game.ZoneManager.MoveToHand(spell, pid);
            return spell;
        }

        /// <summary>把一张探针卡封印到宿主上（走业务收口，同时维护 `SealedBy` / `SealedCards`）。</summary>
        private static CardInstance SealOnto(GameInitializer game, string uid, int pid, CardInstance host)
        {
            var tpl = new PlayerCardData
            {
                UID = uid, CardName = "封印探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Attachment, Defense = -1,
            };
            tpl._effectsInjected = true;
            var seal = game.CardManager.CreateCardInstance(tpl, pid);
            Assert.IsTrue(game.TurnManager.SealCard(seal, host), $"前置：{uid} 应能封印到目标上");
            return seal;
        }

        // ==================== ① XQ027 定点清除行动（跨全部地区 · 只清暗藏者） ====================

        /// <summary>结构：群体（`AllInArea`）+ 跨全部地区（`AllAreas`）+ 大类＝暗藏者（**不是**"角色或暗藏者"）。</summary>
        public void TestXQ027_结构_跨地区群体只清暗藏者()
        {
            var tmpl = Load("XQ027_dingdianqingchuxingdong");
            var e = Find(tmpl, "XQ027_1_DestroyAllCoverts");
            Assert.IsNotNull(e, "XQ027 应有『消灭所有暗藏者』效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出即结算");
            Assert.AreEqual(MassMode.AllInArea, e.Target?.MassMode, "群体动作（不选单目标）");
            Assert.IsTrue(e.Target.AllAreas, "**FAQ：所有地区** —— 缺这一条只会清『本地区』");
            Assert.AreEqual(TargetKind.Covert, e.Target.Kind,
                "**只要暗藏者**；写成 Character+IncludeCovert 会把正面角色一起清掉");
            Assert.IsFalse(e.Target.NeedsSelection, "群体动作不选单目标");
            Assert.IsFalse(e.Target.Restrictions.Contains(TargetRestriction.Friendly)
                        || e.Target.Restrictions.Contains(TargetRestriction.Enemy),
                "**FAQ：敌我双方** ⇒ 不得加阵营筛选");
            Assert.AreEqual(1, e.Actions.Count, "只有一个动作：消灭");
            Assert.AreEqual(ActionVerb.Destroy, e.Actions[0].Verb, "动作＝消灭");
        }

        /// <summary>行为：三个地区、敌我双方各放暗藏者 + 一个正面角色 ⇒ 暗藏者全灭、正面角色不受影响。</summary>
        [Scenario("SCN-XQ027-ADMISSION-A8EB1B34DD")]
        public void TestXQ027_消灭所有地区的所有暗藏者()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Gray, 8);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);
            var a2 = Area(game, 2);

            // 暗藏者：本方 a0、敌方 a1、敌方 a2（证明"跨地区"+"敌我双方"两个变量）
            var cMine = OnField(game, Probe("T_xqb_q_mine"), 1, a0); cMine.SetCovert(true);
            var cEnemyA1 = OnField(game, Probe("T_xqb_q_e1"), 2, a1); cEnemyA1.SetCovert(true);
            var cEnemyA2 = OnField(game, Probe("T_xqb_q_e2"), 2, a2); cEnemyA2.SetCovert(true);
            // 正面角色 + 一张普通附属（证明"不误伤非暗藏者"）
            var faceUp = OnField(game, Probe("T_xqb_q_face", defense: 2), 2, a0);

            Assert.IsTrue(cMine.IsCovert && cEnemyA1.IsCovert && cEnemyA2.IsCovert, "前置：三个都已是暗藏者");

            var spell = SpellInHand(game, "XQ027_dingdianqingchuxingdong", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID), "前置：定点清除行动应能打出（费用 4/灰已备齐）");
            ResolveStack(game);

            Assert.IsTrue(cMine.CurrentZone == CardZone.Graveyard || cMine.IsDying, "**本方 a0 的暗藏者被消灭**");
            Assert.IsTrue(cEnemyA1.CurrentZone == CardZone.Graveyard || cEnemyA1.IsDying, "**敌方 a1 的暗藏者被消灭**（跨地区）");
            Assert.IsTrue(cEnemyA2.CurrentZone == CardZone.Graveyard || cEnemyA2.IsDying, "**敌方 a2 的暗藏者被消灭**（第三个地区）");
            Assert.AreEqual(CardZone.AreaZone, faceUp.CurrentZone, "**正面角色不受影响**（卡文只要暗藏者）");
            Assert.IsFalse(faceUp.IsDying, "正面角色不该死");
        }

        // ==================== ② XQ045 破颅而出（"有其他卡牌被封印在其上"） ====================

        public void TestXQ045_结构_选角色后结算检查封印()
        {
            var tmpl = Load("XQ045_poluerchu");
            var e = Find(tmpl, "XQ045_1_DestroyCharacterWithSeals");
            Assert.IsNotNull(e, "XQ045 应有『消灭有封印的目标角色』效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出即结算");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "**快速行动 ⇒ Response**");
            Assert.AreEqual(TargetKind.Character, e.Target?.Kind, "目标＝角色");
            Assert.IsTrue(e.Target.AllAreas, "卡文没写『本地区』⇒ 不限地区");
            Assert.IsFalse(e.Target.Restrictions?.Contains(TargetRestriction.HasSealedCards) == true, "选目标不预判封印");
            Assert.AreEqual("TargetHasSealedCards", e.Condition?.BranchPredicate, "结算时按目标当前封印判断");
            Assert.AreEqual(ActionVerb.Destroy, e.Actions[0].Verb, "动作＝消灭");
        }

        /// <summary>行为：角色身上有封印牌 ⇒ 被消灭。</summary>
        [Scenario("SCN-XQ045-ADMISSION-B566DFA085")]
        public void TestXQ045_消灭有封印的角色()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 4);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var host = OnField(game, Probe("T_xqb_045_host", defense: 3), 2, a0);
            SealOnto(game, "T_xqb_045_seal", 1, host);
            Assert.AreEqual(1, host.SealedCards.Count, "前置：宿主身上有 1 张封印牌");

            var spell = SpellInHand(game, "XQ045_poluerchu", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, host.UID),
                "前置：破颅而出应能打出（费用 1/紫已备齐、目标已传）");
            ResolveStack(game);

            Assert.IsTrue(host.CurrentZone == CardZone.Graveyard || host.IsDying, "**有封印的角色被消灭**");
        }

        [Scenario("SCN-XQ045-ADMISSION-805554B556")]
        public void TestXQ045_无封印角色可作目标但不消灭()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 4);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var bare = OnField(game, Probe("T_xqb_045_bare", defense: 3), 2, a0);
            Assert.AreEqual(0, bare.SealedCards.Count, "前置：它身上没有任何封印牌");

            var spell = SpellInHand(game, "XQ045_poluerchu", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, bare.UID), "无封印也能打出");
            Assert.IsFalse(game.StackManager.IsEmpty, "已入栈");
            ResolveStack(game);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务已完成结算");
            Assert.AreEqual(CardZone.AreaZone, bare.CurrentZone, "无封印则不消灭");
            Assert.IsFalse(bare.IsDying, "它不该死");
        }

        [Scenario("SCN-XQ045-RESOLUTION-SEAL")]
        public void TestXQ045_响应中增减封印按结算时判断()
        {
            foreach (bool initiallySealed in new[] { false, true })
            {
                var game = NewGame();
                PlayableFor(game, 1, CardColor.Purple, 4);
                TestGateway.Install(game, new AutoAnswerGateway());
                var host = OnField(game, Probe("T_xqb_045_changed"), 2, Area(game, 0));
                var seal = initiallySealed ? SealOnto(game, "T_xqb_045_before", 1, host) : null;
                var spell = SpellInHand(game, "XQ045_poluerchu", 1);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, host.UID), "指定目标并打出");
                if (initiallySealed) game.ZoneManager.MoveToHand(seal, 1);
                else SealOnto(game, "T_xqb_045_after", 1, host);
                Assert.AreEqual(initiallySealed ? 0 : 1, host.SealedCards.Count, "响应改变封印状态");
                ResolveStack(game);
                Assert.AreEqual(initiallySealed ? CardZone.AreaZone : CardZone.Graveyard, host.CurrentZone,
                    "结算时失去封印就跳过，新获得封印则消灭");
            }
        }

        // ==================== ③ XQ008 银弹爆头（非人类 · 因此效果消灭的吸血鬼 · 可选放标志） ====================

        /// <summary>结构：卡级"只能在行动阶段打出"；目标＝角色 + 非人类；两个动作（消灭 → 可选放标志）。</summary>
        public void TestXQ008_结构_非人类与可选放标志()
        {
            var tmpl = Load("XQ008_yindanbaotou");
            Assert.IsTrue(tmpl.LimitToActionPhaseOnly,
                "**『只能在行动阶段打出』＝卡级 B 档**（写成 PlayTiming.Response 会让它任意时机可打）");

            var e = Find(tmpl, "XQ008_1_DestroyNonHumanThenMaybeMarker");
            Assert.IsNotNull(e, "XQ008 应有『消灭非人类 → 可选放标志』效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出即结算");
            Assert.AreEqual(TargetKind.Character, e.Target?.Kind, "目标＝角色");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.NotCurrentSubCategory),
                "**『非人类』必须落成目标筛选**（且读**当前**子类别，见枚举注释）");
            Assert.AreEqual("人类", e.Target.Param, "筛选参数＝人类");
            Assert.IsTrue(e.Target.AllAreas, "卡文没写『本地区』⇒ 不限地区");

            Assert.AreEqual(2, e.Actions.Count, "两个动作：消灭 + 可选放标志");
            Assert.AreEqual(ActionVerb.Destroy, e.Actions[0].Verb, "① 消灭（强制）");
            var marker = e.Actions[1];
            Assert.AreEqual(ActionVerb.PlaceToken, marker.Verb, "② 放置本方势力标志");
            Assert.IsTrue(marker.Optional, "**『你可以』只作用于放标志这一步**（消灭本身是强制的）");
            Assert.AreEqual("LastActionCardSubCategory", marker.RequirePredicate, "条件读『上一条动作产出卡』的子类别");
            Assert.AreEqual("吸血鬼", marker.RequireParam, "条件是『是吸血鬼』");
            Assert.AreEqual("上一条动作卡所在地区", marker.Args[3], "落点＝**被消灭角色的死亡地**（事务卡自己没有地区）");
        }

        /// <summary>
        /// **决定性负例**：场上只有**人类**角色 ⇒ 无合法目标 ⇒ 它不能被消灭。
        /// 若 `NotCurrentSubCategory` 失效，它会被选中并消灭（本用例必红）。
        /// </summary>
        [Scenario("SCN-XQ008-ADMISSION-F48A887C42")]
        public void TestXQ008_人类角色不是合法目标()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Green, 8);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var human = OnField(game, Probe("T_xqb_008_human", defense: 2, "人类"), 2, a0);

            var spell = SpellInHand(game, "XQ008_yindanbaotou", 1);
            game.PlayerActionService.PlayCard(1, spell.UID, null, human.UID);
            ResolveStack(game);

            Assert.AreEqual(CardZone.AreaZone, human.CurrentZone,
                "**人类不是合法目标** ⇒ 不能被消灭（若被消灭说明『非人类』筛选被忽略）");
        }

        /// <summary>
        /// 行为（答"是"）：消灭吸血鬼 → **在它死亡时所在的地区**放下一个本方势力标志。
        /// 目标特意放在 a1，而打出者自己的地区布局无关 —— 证明落点跟着**被消灭的角色**走。
        /// </summary>
        [Scenario("SCN-XQ008-ADMISSION-879DD49396")]
        public void TestXQ008_消灭吸血鬼后在死亡地放标志()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Green, 8);
            TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = true });
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);

            var vamp = OnField(game, Probe("T_xqb_008_vamp", defense: 2, "吸血鬼"), 2, a1);
            int before = game.AreaManager.GetPowerMark(a1, 1);

            var spell = SpellInHand(game, "XQ008_yindanbaotou", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, vamp.UID),
                "前置：银弹爆头应能打出（费用 3/绿已备齐、目标已传）");
            ResolveStack(game);

            Assert.IsTrue(vamp.CurrentZone == CardZone.Graveyard || vamp.IsDying, "**吸血鬼被消灭**");
            Assert.AreEqual(before + 1, game.AreaManager.GetPowerMark(a1, 1),
                "**在它死亡时所在的地区 a1 放下一个本方势力标志**（落点不是来源卡的地区）");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(a0, 1),
                "不该放到别的地区（a0 是打出者自己的据点，用来排除『恒放本地区』）");
        }

        /// <summary>
        /// 行为（**答"否"**）：同一场景但玩家放弃可选动作 ⇒ 吸血鬼照死、**不放标志**。
        /// 只测"答是"测不出 `Optional` 有没有接线（实现可以整段缺失而全绿）。
        /// </summary>
        [Scenario("SCN-XQ008-ADMISSION-B5F2C8C196")]
        public void TestXQ008_放弃可选动作则不放标志()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Green, 8);
            var gw = TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = false });
            var a1 = Area(game, 1);

            var vamp = OnField(game, Probe("T_xqb_008_vamp2", defense: 2, "吸血鬼"), 2, a1);
            int before = game.AreaManager.GetPowerMark(a1, 1);

            var spell = SpellInHand(game, "XQ008_yindanbaotou", 1);
            game.PlayerActionService.PlayCard(1, spell.UID, null, vamp.UID);
            ResolveStack(game);

            Assert.IsTrue(vamp.CurrentZone == CardZone.Graveyard || vamp.IsDying, "**消灭是强制的** ⇒ 吸血鬼照样死");
            Assert.AreEqual(before, game.AreaManager.GetPowerMark(a1, 1),
                "**答『不执行』⇒ 不放标志**（可选动作必须真的可放弃）");
            Assert.IsTrue(gw.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice) >= 1,
                "应该真的问过玩家（没有请求说明 Optional 没接进决策通道）");
        }

        /// <summary>
        /// 行为（**非吸血鬼**）：条件谓词必须**真的在筛**，不能"只要消灭了就放标志"。
        /// 与非吸血鬼用例只差一个子类别变量。
        /// </summary>
        [Scenario("SCN-XQ008-ADMISSION-48DD9012B7")]
        public void TestXQ008_消灭非吸血鬼不放标志()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Green, 8);
            TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = true });
            var a1 = Area(game, 1);

            var beast = OnField(game, Probe("T_xqb_008_beast", defense: 2, "野兽"), 2, a1);
            int before = game.AreaManager.GetPowerMark(a1, 1);

            var spell = SpellInHand(game, "XQ008_yindanbaotou", 1);
            game.PlayerActionService.PlayCard(1, spell.UID, null, beast.UID);
            ResolveStack(game);

            Assert.IsTrue(beast.CurrentZone == CardZone.Graveyard || beast.IsDying, "非人类角色照样被消灭");
            Assert.AreEqual(before, game.AreaManager.GetPowerMark(a1, 1),
                "**不是吸血鬼 ⇒ 条件不满足 ⇒ 不放标志**（否则条件谓词等于没写）");
        }
    }
}
