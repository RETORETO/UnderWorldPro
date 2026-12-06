using System.Reflection;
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
    /// 【JZ 批 F·2026-11-11】**缺口补齐批**（用户 2026-11-11 裁定「这些语义可以制作」后开工）。
    ///
    /// 本套件第一批：**旁观者监听"他人现身"**。
    ///
    /// 诊断纠偏（用户指出，已核实）：卡住这里的**不是**"现身没发广播"。
    /// `CardManager.RevealCard` 第 468 行 `_triggerEmitPoints?.UncoverTrigger(instance, ...)` 早就
    /// `Emit(GameEvent.UncoverTrigger, ctx)` 且 `ctx.SourceCard` ＝**现身的那张卡**，任何卡都收得到。
    /// 真正挡住旁观者的是 `TriggerRegistry` **收集侧**的自身语义门禁（规则 1.6：
    /// `selfOnlyTiming` 含 `UncoverTrigger` ⇒ `card != ctx.SourceCard ⇒ continue`）。
    /// 故补齐方式与 `EnterTriggerOther` 完全同构：新增 `EffectTiming.UncoverTriggerOther`，
    /// **共用同一个总线事件、广播侧一个字节不动**，只在"每个事件可接受的时机集合"里放行新值。
    ///
    /// 负例（《测试规范》§10.3b：假绿唯一解法＝负例）：
    ///  · 把观察者探针的 `Timing` 换回 `UncoverTrigger` ⇒ 第 2 条用例红（旁观者收不到＝本条改动的存在理由）；
    ///  · 去掉 `EventCardRelation="本方"` ⇒ 敌方吸血鬼那条红；
    ///  · 去掉 `EventCardFilter="子类别:吸血鬼"` ⇒ 非吸血鬼那条红。
    /// </summary>
    public class JZCardGapFillTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JZ/";

        // ==================== 夹具 ====================

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            Assert.IsNotNull(tmpl, $"{fileName}.tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261111 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static string AreaAt(GameInitializer game, int i)
            => game.AreaManager.GetOrderedAreaUids()[i];

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            int defense = 2, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = cat,
                Strength = 1,
                Defense = defense,
            };
            foreach (var s in subs ?? System.Array.Empty<string>()) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static void SettleAll(GameInitializer game)
        {
            var m = typeof(TurnManager).GetMethod("ResolveStackTop", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(m, "找不到 ResolveStackTop（改名了就更新本用例）");
            for (int guard = 0; guard < 40; guard++)
            {
                if (game.TurnManager.StackManagerRef == null || game.TurnManager.StackManagerRef.IsEmpty) return;
                m.Invoke(game.TurnManager, null);
            }
            Assert.IsTrue(false, "堆叠 40 轮仍未跑空（疑似触发死循环）");
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        // ==================== ① JZ029-3 结构：旁观现身的三个字段 ====================

        /// <summary>
        /// JZ029 锐齿颈环「触发：当一个**本方吸血鬼角色**现身时，你可以将锐齿颈环移回其拥有者手中。」
        ///
        /// 判别点：
        ///  · `Timing` 必须是 `UncoverTriggerOther`（不是 `UncoverTrigger`——后者只能收到**自己**现身）；
        ///  · "本方 / 吸血鬼"写成**收集层**事件卡门禁（写进 `Condition` 会在结算时按选定目标重判 ⇒ 被吞）；
        ///  · "你可以" ⇒ `Forced=false`；
        ///  · 去向是**拥有者**手牌：`MoveToZone{"自身","手牌"}` 经 `MoveCardToHand` → `MoveToHand(inst, inst.OwnerId)`。
        ///
        /// 负例：`Timing` 换成 `UncoverTrigger` ⇒ 第一条断言红；`Forced` 换成 true ⇒ 第三条红。
        /// </summary>
        public void TestJZ029_3_旁观现身结构()
        {
            var t = Load("JZ029_ruichijinghuan");
            var e = FindEffect(t, "JZ029_3_UncoverAllyVampireReturnSelfToHand");
            Assert.IsNotNull(e, "应有『当一个本方吸血鬼角色现身时』这条触发");

            Assert.AreEqual(EffectTiming.UncoverTriggerOther, e.Timing,
                "旁观现身：必须是与 `EnterTriggerOther` 同构的**旁观**时机，不是自身 `UncoverTrigger`");
            Assert.AreEqual("子类别:吸血鬼;类别:角色", e.EventCardFilter, "事件卡须为吸血鬼角色");
            Assert.IsFalse(e.Target.NeedsSelection, "回手处理项圈自身，无需指定目标");
            Assert.AreEqual("本方", e.EventCardRelation, "「**本方**吸血鬼角色」＝与来源卡同控制者");
            Assert.IsFalse(e.EventCardExcludeSelf, "卡文没写「另一个」（本卡是附属、不会自己现身）");
            Assert.IsFalse(e.Forced, "「你可以」⇒ 可选");

            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[0].Verb, "移回手中");
            Assert.AreEqual("自身", e.Actions[0].Args[0], "移动的是**本卡**（不是某个目标）");
            Assert.AreEqual("手牌", e.Actions[0].Args[1], "去手牌");
        }

        // ==================== ② 端到端：旁观者真的收到"别人现身" ====================

        /// <summary>
        /// 探针观察者（P0，场上）挂一条 `UncoverTriggerOther`＋`子类别:吸血鬼`＋`本方` 的效果（抓一张牌），
        /// 然后让三种卡分别现身，看它抓不抓：
        ///  · P0 的吸血鬼角色 ⇒ **抓**（本方 + 吸血鬼，两个门禁都命中）；
        ///  · P0 的非吸血鬼角色 ⇒ 不抓（子类别门禁）；
        ///  · P1 的吸血鬼角色 ⇒ 不抓（阵营门禁）。
        ///
        /// 为什么用探针而不是直接跑 JZ029：JZ029 是附属、要真结附到秘社卡上（`Scope=AttachTarget`
        /// 要求 `CurrentZone==AttachedZone`），会把这条用例耦合到开局秘社状态上；而这里要验的是
        /// **收集侧放行**这件事本身，探针把这个变量隔离掉。JZ029 自己的字段由用例①锁。
        ///
        /// 负例：把探针 `Timing` 换成 `UncoverTrigger` ⇒ 第一次抓牌断言红（收不到，这正是本条改动的存在理由）。
        /// </summary>
        public void Test旁观现身_只收本方吸血鬼()
        {
            var game = NewGame(areas: 2);
            var a0 = AreaAt(game, 0);
            var a1 = AreaAt(game, 1);

            // 观察者：P0 的普通角色，效果＝旁观现身就抓一张牌
            var watcherTmpl = Probe("gap_watch");
            watcherTmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "GAP_WATCH_1",
                Timing = EffectTiming.UncoverTriggerOther,
                Forced = true,
                EventCardFilter = "子类别:吸血鬼",
                EventCardRelation = "本方",
                // ⚠ `EffectData.Target` 缺省是 `new TargetSpec()`，而 `NeedsSelection` 缺省 **true**
                // ⇒ 不显式关掉会被判成"需要选目标"、候选为 0 ⇒ 触发在入栈前就被当成"无合法目标"丢掉
                // （实测症状：收集日志有、手牌不增，`[Trigger] … 无合法目标，跳过入栈`）。
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
            });
            OnField(game, watcherTmpl, 0, a0);

            // ① 本方吸血鬼现身 ⇒ 抓一张
            int before = HandCount(game, 0);
            var vamp = OnField(game, Probe("gap_vamp", CardCategory.Character, 2, "吸血鬼"), 0, a1);
            vamp.SetCovert(true);
            game.CardManager.RevealCard(vamp);
            SettleAll(game);
            Assert.AreEqual(before + 1, HandCount(game, 0),
                "「一个**本方吸血鬼**角色现身」⇒ 旁观者应抓到一张牌（换回 `UncoverTrigger` 这条就红）");

            // ② 本方非吸血鬼现身 ⇒ 不抓
            int after1 = HandCount(game, 0);
            var plain = OnField(game, Probe("gap_plain", CardCategory.Character, 2, "人类"), 0, a1);
            plain.SetCovert(true);
            game.CardManager.RevealCard(plain);
            SettleAll(game);
            Assert.AreEqual(after1, HandCount(game, 0),
                "非吸血鬼现身不该触发（`EventCardFilter` 门禁）");

            // ③ 敌方吸血鬼现身 ⇒ 不抓
            int after2 = HandCount(game, 0);
            var enemyVamp = OnField(game, Probe("gap_enemy_vamp", CardCategory.Character, 2, "吸血鬼"), 1, a1);
            enemyVamp.SetCovert(true);
            game.CardManager.RevealCard(enemyVamp);
            SettleAll(game);
            Assert.AreEqual(after2, HandCount(game, 0),
                "**敌方**吸血鬼现身不该触发（`EventCardRelation=\"本方\"` 门禁）");
        }

        // ==================== ③ 反面：自身语义**没有**被顺手放开 ==============

        /// <summary>
        /// 防"把 `UncoverTrigger` 也一并放开"这类图省事的改法（那正是当初 `selfOnlyTiming` 要堵的东西：
        /// n 张同名卡会被别人现身重复触发）：
        ///  · 观察者 W（P0）挂一条**自身语义** `UncoverTrigger`（抓一张）；
        ///  · 别的本方吸血鬼角色现身 ⇒ W **不**抓（自身语义只认"我自己现身"）；
        ///  · W 自己现身 ⇒ W 抓一张（原行为逐字不变）。
        ///
        /// 判据就是 `selfOnlyTiming` 里 `UncoverTrigger` 那一项：把它删掉 ⇒ 第二条断言红。
        /// </summary>
        public void Test旁观现身_自身语义未被放开()
        {
            var game = NewGame(areas: 2);
            var a0 = AreaAt(game, 0);
            var a1 = AreaAt(game, 1);

            var wTmpl = Probe("gap_self_watch");
            wTmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "GAP_SELFWATCH_1",
                Timing = EffectTiming.UncoverTrigger,   // 自身语义（旧行为）
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
            });
            var watcher = OnField(game, wTmpl, 0, a0);

            // 别人现身 ⇒ 自身语义不该收
            int before = HandCount(game, 0);
            var other = OnField(game, Probe("gap_other_vamp", CardCategory.Character, 2, "吸血鬼"), 0, a1);
            other.SetCovert(true);
            game.CardManager.RevealCard(other);
            SettleAll(game);
            Assert.AreEqual(before, HandCount(game, 0),
                "自身语义 `UncoverTrigger` 只认**自己**现身；别人现身不该抓（删掉 `selfOnlyTiming` 里那一项就红）");

            // 自己现身 ⇒ 照常收
            int before2 = HandCount(game, 0);
            watcher.SetCovert(true);
            game.CardManager.RevealCard(watcher);
            SettleAll(game);
            Assert.AreEqual(before2 + 1, HandCount(game, 0),
                "自己现身 ⇒ 自身那条照常触发（旧行为逐字不变）");
        }
    }
}
