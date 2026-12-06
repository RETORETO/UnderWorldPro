using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【LC 卡效果·批 B5】2026-11-08：「受到伤害 / 受到创伤时」两个新时机。
    ///
    /// 用户 2026-11-07 口径（B5 天生安全的论证）：「所有分配伤害逻辑都包裹在原子锁内部
    /// （战斗伤害分配、卡片伤害效果处理），即使触发了效果，也会在效果原子锁解除再推送」。
    /// 实现按此收口：`CardManager.DealDamageToInstance`（伤害唯一收口）在**单张卡伤害写完之后立刻**
    /// 广播；群体分配本来就有 `BeginTriggerBatch` ⇒ 收集合批、批末只开一窗，不会中途弹窗。
    ///
    /// 两条硬判据：
    ///  ① 创伤 ≠ 伤害（规则书 §13.1）⇒ 两个事件互斥，反弹出去的创伤不会再触发受伤（防自我循环）。
    ///  ② 「等量」必须来自事件数量（`ExtraInt`），不能写死数值 ⇒ 用例分别打 1 点和 3 点，各验一次。
    /// </summary>
    public class LCCardBatchB5Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/LC/";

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

        /// <summary>把真实卡的一条效果挂到高防御探针上：隔离"受伤致死"对触发结算的干扰。</summary>
        private static PlayerCardData ProbeWith(string uid, string effectId, string name = "B5探针", int defense = 8)
        {
            var src = Find(Load(uid), effectId);
            Assert.IsNotNull(src, $"★{uid} 必须有 {effectId}");
            var t = new PlayerCardData
            {
                UID = "T_b5_" + effectId,
                CardName = name,
                Cost = 1,
                CategoryFlag = CardCategory.Character,
                Strength = 0,
                Defense = defense,
            };
            t.EffectDataList.Add(src);
            t._effectsInjected = true;
            return t;
        }

        private static PlayerCardData Plain(string uid, string name = "路人")
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name,
                Cost = 1,
                CategoryFlag = CardCategory.Character,
                Strength = 0,
                Defense = 8,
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

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid)?.Count ?? 0;

        /// <summary>把堆叠跑空（触发入堆叠后靠 Pass 推进）。</summary>
        private static void Drain(GameInitializer game)
        {
            for (int i = 0; i < 80 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① 结构 ====================

        /// <summary>★负例：把 Timing 改成 OnDamaged / 去掉 Forced / 改抓牌数 ⇒ 本例红。</summary>
        public void TestB5_结构_LC006_受创伤抓两张()
        {
            var e = Find(Load("LC006_waerdexiushi"), "LC006_1_DrawTwoOnTrauma");
            Assert.IsNotNull(e);
            Assert.AreEqual(EffectTiming.OnTrauma, e.Timing, "★「受到创伤」＝ OnTrauma，不是普通受伤");
            Assert.IsFalse(e.Forced, "卡文只写『触发：』、无『强制』⇒ 可放弃（十问 §三-3）");
            Assert.AreEqual(TargetKind.None, e.Target.Kind);
            Assert.AreEqual(1, e.Actions.Count);
            Assert.AreEqual(ActionVerb.Draw, e.Actions[0].Verb);
            Assert.AreEqual("2", e.Actions[0].Args[0]);
        }

        /// <summary>★负例：去掉 ValueExpr / 改 $X / 改「创伤」/ 放开自身目标 / 去掉本地区 ⇒ 本例红。</summary>
        public void TestB5_结构_LC007_受伤反弹等量创伤()
        {
            var e = Find(Load("LC007_xianrenhunpo"), "LC007_3_ReflectDamageAsTrauma");
            Assert.IsNotNull(e);
            Assert.AreEqual(EffectTiming.OnDamaged, e.Timing, "★「受到伤害」＝ OnDamaged（创伤不广播本时机）");
            Assert.IsFalse(e.Forced, "卡文只写『触发：』、无『强制』⇒ 可放弃（十问 §三-3）");
            Assert.AreEqual("事件数量", e.ValueExpr, "★『等量』必须引用本次伤害点数，不能写死");
            Assert.AreEqual(1, e.Actions.Count);
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[0].Verb);
            Assert.AreEqual("$X", e.Actions[0].Args[0], "★伤害点数由 $X 代入");
            Assert.AreEqual("创伤", e.Actions[0].Args[1], "★反弹的是创伤（isTrauma:true）");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind);
            Assert.IsTrue(e.Target.NeedsSelection);
            Assert.IsTrue(e.Target.IsLocalZone, "★『本地区』");
            Assert.IsFalse(e.Target.CanTargetSelf, "★『另一个』目标角色");
        }

        // ==================== ② 事件/判据 ====================

        /// <summary>
        /// 创伤与伤害**互斥**：普通伤害不触发受创伤；治疗/空笔不触发；别人的卡受创伤不触发本卡。
        /// ★负例：去掉 CardManager 的 Emit / 把两个事件合并 / 去掉 selfOnlyTiming ⇒ 对应断言红。
        /// </summary>
        [Scenario("SCN-LC006-ADMISSION-1F16276C93") ]
        public void TestB5_行为_受创伤触发的边界()
        {
            // —— 普通伤害不触发 ——
            {
                var game = NewGame();
                var card = OnField(game, ProbeWith("LC006_waerdexiushi", "LC006_1_DrawTwoOnTrauma", "瓦尔德探针"), 1, FirstArea(game));
                int before = HandCount(game, 1);
                game.CardManager.DealDamageToInstance(card, 1, isTrauma: false);
                Drain(game);
                Assert.AreEqual(before, HandCount(game, 1), "★普通伤害不触发『受创伤』（两个事件互斥）");
            }
            // —— 创伤才触发，且抓两张 ——
            {
                var game = NewGame();
                var card = OnField(game, ProbeWith("LC006_waerdexiushi", "LC006_1_DrawTwoOnTrauma", "瓦尔德探针2"), 1, FirstArea(game));
                int before = HandCount(game, 1);
                game.CardManager.DealDamageToInstance(card, 1, isTrauma: true);
                Drain(game);
                Assert.AreEqual(before + 2, HandCount(game, 1), "★受到创伤 ⇒ 抓两张牌");
            }
            // —— 空笔/治疗不触发 ——
            {
                var game = NewGame();
                var card = OnField(game, ProbeWith("LC006_waerdexiushi", "LC006_1_DrawTwoOnTrauma", "瓦尔德探针3"), 1, FirstArea(game));
                int before = HandCount(game, 1);
                game.CardManager.DealDamageToInstance(card, 0, isTrauma: true);
                game.CardManager.DealDamageToInstance(card, -2, isTrauma: true);
                Drain(game);
                Assert.AreEqual(before, HandCount(game, 1), "★amount<=0（空笔/治疗）不广播");
            }
            // —— 自身语义：别人的卡受创伤不触发本卡 ——
            {
                var game = NewGame();
                string area = FirstArea(game);
                OnField(game, ProbeWith("LC006_waerdexiushi", "LC006_1_DrawTwoOnTrauma", "瓦尔德探针4"), 1, area);
                var other = OnField(game, Plain("T_b5_other_hurt", "别人"), 1, area);
                int before = HandCount(game, 1);
                game.CardManager.DealDamageToInstance(other, 1, isTrauma: true);
                Drain(game);
                Assert.AreEqual(before, HandCount(game, 1), "★受伤事件是自身语义：只有受伤那张卡的效果成立");
            }
        }

        /// <summary>
        /// LC007：受到 N 点伤害 ⇒ 本地区另一个角色受到 **N 点创伤**（N=1 与 N=3 各验一次，
        /// 守 X=0／写死数值的假绿）；别的地区角色不进候选。
        /// ★负例：去掉 Emit / 把 ExtraInt 写成 0 / 把 Args 写死 / 去掉 IsLocalZone ⇒ 对应断言红。
        /// </summary>
        [Scenario("SCN-LC007-ADMISSION-CF858133FC") ]
        public void TestB5_行为_LC007_反弹等量创伤()
        {
            foreach (int dmg in new[] { 1, 3 })
            {
                var game = NewGame();
                var areas = game.AreaManager.GetOrderedAreaUids();
                var self = OnField(game, ProbeWith("LC007_xianrenhunpo", "LC007_3_ReflectDamageAsTrauma", "魂魄探针" + dmg),
                    1, areas[0]);
                var victim = OnField(game, Plain("T_b5_victim_" + dmg, "同地区邻居"), 2, areas[0]);
                var faraway = OnField(game, Plain("T_b5_far_" + dmg, "外地区邻居"), 2, areas[1]);

                game.CardManager.DealDamageToInstance(self, dmg, isTrauma: false);
                Drain(game);

                Assert.AreEqual(dmg, victim.Trauma,
                    $"★受到 {dmg} 点伤害 ⇒ 本地区另一个角色受到等量（{dmg}）创伤（写死数值这里会红）");
                Assert.AreEqual(0, faraway.Trauma, "★外地区角色不在『本地区』候选内");
                Assert.AreEqual(0, self.Trauma, "★『另一个』⇒ 不能反弹给自己");
                Assert.AreEqual(dmg, self.Damage, "前置：本次伤害确实落地在被打的那张卡上");
            }
        }

        /// <summary>
        /// 反弹出去的是**创伤**，不广播 OnDamaged ⇒ 不会自激循环；且被伤害防止挡下的那笔不触发。
        /// ★负例：把 `isTrauma` 改成 false（发成 OnDamaged）⇒ 本例红。
        /// </summary>
        [Scenario("SCN-LC007-ADMISSION-EFD8BDC1E3") ]
        public void TestB5_行为_创伤不再触发受伤()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            // 同地区放两张带受伤触发的卡：A 挨打 ⇒ 反弹创伤给 B；B 不应因此再反弹回 A。
            var a = OnField(game, ProbeWith("LC007_xianrenhunpo", "LC007_3_ReflectDamageAsTrauma", "魂魄A"), 1, areas[0]);
            var b = OnField(game, ProbeWith("LC007_xianrenhunpo", "LC007_3_ReflectDamageAsTrauma", "魂魄B"), 2, areas[0]);

            game.CardManager.DealDamageToInstance(a, 1, isTrauma: false);
            Drain(game);

            Assert.AreEqual(0, a.Trauma, "★反弹的创伤落到别人身上，不是自己");
            Assert.AreEqual(1, b.Trauma, "★B 受到 1 点创伤");
            Assert.AreEqual(0, b.Damage, "★创伤不是伤害：B 的伤害标记不变，也不再触发 OnDamaged（无自激链）");
        }
    }
}
