using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【P3·K20：**持续型"失去图标"** → JC123 饮魂者朱迪②】
    /// 卡文：持续：只要饮魂者朱迪在场，所有具有锁定标记的角色或暗藏者失去所有［黑星］和［白星］能力图标。
    ///
    /// 交付：`EffectData.IconSuppression`（`IconSuppressionSpec{Icons, RequireCounters}`）
    ///  · 应用/还原＝`EffectEngine.ReapplyIconSuppressions()` **统一重算**：先按记录**精确还原**上一次抑制，
    ///    再按当前局面重算受影响集合（幂等、可反复调用）；
    ///  · 抑制量＝该图标的**当前有效贡献**（`势力` 取 `CurrentPower`；`先手势力` 取授予的『先手势力』）；
    ///  · 触点点（来源增减 / 受影响卡增减标志 / 进出场）都已接线 → **标志消失、来源离场即恢复**；
    ///  · 卡库里"锁定标记/锁定标志"是同一概念的两种写法 → 两种都登记（等效）。
  /// </summary>
    public class P3IconSuppressionTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 1153 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new AbandonTriggerView());
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData Probe(string uid, int power = 0, int firstStrikePower = 0)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 5,
                Power = power, FirstStrikePower = firstStrikePower,
            };
            tmpl.SubCategories.Add("人类");
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            return card;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static int PowerOf(GameInitializer game, string area, int playerId)
            => AreaStatsCalculator.SumPlayerValue(game.ZoneManager, game.PlayerManager, area, playerId,
                CombatManager.CombatType.Power);

        private sealed class AbandonTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
                => onDone?.Invoke();

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        // ==================== ① 结构 ====================

        public void TestSuppress_JC123结构()
        {
            var tmpl = Load("JC123_yinhunzhezhudi");
            Assert.IsNotNull(tmpl, "JC123 模板应可加载");
            var e = FindEffect(tmpl, "JC123_2_LockedLoseStarIcons");
            Assert.IsNotNull(e, "JC123 应有『具锁定标记者失去黑星白星』持续效果");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续效果");
            Assert.IsNotNull(e.IconSuppression, "声明了持续失去图标");
            Assert.AreEqual(2, e.IconSuppression.Icons.Count, "失去黑星 + 白星");
            Assert.AreEqual(2, e.IconSuppression.RequireCounters.Count, "锁定标记/锁定标志两种写法都认");
        }

        // ==================== ② 具标志者失去黑星（印刷势力被抹掉） ====================

        public void TestSuppress_具标志者失去黑星()
        {
            var game = NewGame();
            var areas = Areas(game);
            OnField(game, Load("JC123_yinhunzhezhudi"), 1, areas[0]);
            var marked = OnField(game, Probe("TS_is_marked", power: 2), 2, areas[0]);
            var plain = OnField(game, Probe("TS_is_plain", power: 2), 2, areas[0]);

            game.CardManager.AddCounter(marked, "锁定标记");   // 加标志 → 自动重算

            Assert.AreEqual(0, marked.CurrentPower, "具锁定标记者失去黑星（势力 → 0）");
            Assert.AreEqual(2, plain.CurrentPower, "无标记者不受影响");
        }

        // ==================== ③ 白星（先手势力，含授予）同样失去 ====================

        public void TestSuppress_白星同样失去()
        {
            var game = NewGame();
            var areas = Areas(game);
            OnField(game, Load("JC123_yinhunzhezhudi"), 1, areas[0]);
            var marked = OnField(game, Probe("TS_is_white", power: 1, firstStrikePower: 2), 2, areas[0]);
            marked.Grant("Attribute", "先手势力", 1);

            game.CardManager.AddCounter(marked, "锁定标志");   // 另一种写法，同样应命中

            Assert.AreEqual(0, marked.CurrentPower, "黑星（含先手时的印刷白星）被抹掉");
            // 【2026-11-19·裁定 R12】旧断言读的是 `GetAttribute`——那是**内部带符号**的账本增量
            // （印刷 2 时失去层给出 −3，印刷＋增量＝0，符合"内部保留负值"）。对外应查**当前最终数量**，
            // 与卡面/筛选/对抗同一真相源（`IconCountRule`）。两者都为 0 才算真失去，印刷仍保留。
            Assert.AreEqual(0, Script.Manager.IconCountRule.CountOnCard(marked, "白星"),
                "授予的白星也被抹掉：当前先手势力图标数为 0");
            Assert.AreEqual(2, Script.Manager.IconCountRule.CountPrintedOnCard(marked,
                    new System.Collections.Generic.List<string> { "白星" }),
                "失去不是改印刷：印刷先手势力仍为 2");
            Assert.AreEqual(0, PowerOf(game, areas[0], 2), "该玩家在本地区的势力合计 = 0");
        }

        // ==================== ④ 标志被移除 → 恢复 ====================

        public void TestSuppress_标志移除后恢复()
        {
            var game = NewGame();
            var areas = Areas(game);
            OnField(game, Load("JC123_yinhunzhezhudi"), 1, areas[0]);
            var marked = OnField(game, Probe("TS_is_recover", power: 2), 2, areas[0]);
            game.CardManager.AddCounter(marked, "锁定标记");
            Assert.AreEqual(0, marked.CurrentPower, "前置：被抑制");

            game.CardManager.RemoveCounter(marked, "锁定标记");

            Assert.AreEqual(2, marked.CurrentPower, "标志移除 → 黑星恢复（重算已接线）");
        }

        // ==================== ⑤ 来源离场 → 恢复 ====================

        public void TestSuppress_来源离场后恢复()
        {
            var game = NewGame();
            var areas = Areas(game);
            var judy = OnField(game, Load("JC123_yinhunzhezhudi"), 1, areas[0]);
            var marked = OnField(game, Probe("TS_is_leave", power: 3), 2, areas[0]);
            game.CardManager.AddCounter(marked, "锁定标记");
            Assert.AreEqual(0, marked.CurrentPower, "前置：被抑制");

            game.ZoneManager.MoveToHand(judy, 1);   // 来源离场 → 注销并重算

            Assert.AreEqual(3, marked.CurrentPower, "来源离场 → 黑星恢复");
        }

        // ==================== ⑥ 重算幂等：反复调用不会越抹越多 ====================

        public void TestSuppress_重算幂等()
        {
            var game = NewGame();
            var areas = Areas(game);
            OnField(game, Load("JC123_yinhunzhezhudi"), 1, areas[0]);
            var marked = OnField(game, Probe("TS_is_idem", power: 4), 2, areas[0]);
            game.CardManager.AddCounter(marked, "锁定标记");

            EffectEngine.Instance.ReapplyIconSuppressions();
            EffectEngine.Instance.ReapplyIconSuppressions();

            Assert.AreEqual(0, marked.CurrentPower, "反复重算仍是 0（不会重复扣成负数）");

            game.CardManager.RemoveCounter(marked, "锁定标记");
            EffectEngine.Instance.ReapplyIconSuppressions();

            Assert.AreEqual(4, marked.CurrentPower, "还原也精确（回到 4，不多不少）");
        }

        // ==================== ⑦ 【B-JC123-1】暗藏者同样失去那 1 点势力 ====================

        /// <summary>卡文写的是"角色**或暗藏者**"；暗藏者的势力＝**规则给的 1 点**（不走 `CurrentPower` 账本）
        /// ⇒ 属性减法的抑制抹不到它（2026-10-30 用户实测："被放置了锁定标记的暗藏者没有失去 1 点势力"）。
        /// 现由 `CardInstance.CovertPowerSuppressed` 归零，`AreaStatsCalculator` 读它。</summary>
        public void TestSuppress_暗藏者失去规则势力()
        {
            var game = NewGame();
            var areas = Areas(game);
            OnField(game, Load("JC123_yinhunzhezhudi"), 1, areas[0]);

            var covert = game.CardManager.CreateCardInstance(Probe("TS_is_covert"), 2);
            game.ZoneManager.MoveToArea(covert, areas[0], 2);
            covert.SetCovert(true);

            Assert.AreEqual(1, PowerOf(game, areas[0], 2), "前置：暗藏者按规则提供 1 点势力");
            Assert.AreEqual(1, AreaStatsCalculator.ValueOf(covert, CombatManager.CombatType.Power, game.PlayerManager),
                "前置：单卡口径同样是 1");

            game.CardManager.AddCounter(covert, "锁定标记");   // 加标志 → 自动重算

            Assert.AreEqual(0, PowerOf(game, areas[0], 2), "具锁定标记的暗藏者失去那 1 点势力（地区合计）");
            Assert.AreEqual(0, AreaStatsCalculator.ValueOf(covert, CombatManager.CombatType.Power, game.PlayerManager),
                "单卡口径同为 0");
            Assert.IsTrue(covert.CovertPowerSuppressed, "抑制标记已置位（随快照下发，客户端同解）");

            // 幂等：反复重算不会把标记/数值越抹越乱
            EffectEngine.Instance.ReapplyIconSuppressions();
            EffectEngine.Instance.ReapplyIconSuppressions();
            Assert.AreEqual(0, PowerOf(game, areas[0], 2), "反复重算仍是 0");

            game.CardManager.RemoveCounter(covert, "锁定标记");
            Assert.AreEqual(1, PowerOf(game, areas[0], 2), "标志移除 → 1 点势力恢复");
            Assert.IsFalse(covert.CovertPowerSuppressed, "抑制标记已还原");
        }

        /// <summary>翻面后抑制不再作用于"暗藏者那一档"，改由属性账本按正面角色重算（不残留、也不漏抹）。</summary>
        public void TestSuppress_暗藏者翻面后按正面角色重算()
        {
            var game = NewGame();
            var areas = Areas(game);
            OnField(game, Load("JC123_yinhunzhezhudi"), 1, areas[0]);

            var card = game.CardManager.CreateCardInstance(Probe("TS_is_flip", power: 2), 2);
            game.ZoneManager.MoveToArea(card, areas[0], 2);
            card.SetCovert(true);
            game.CardManager.AddCounter(card, "锁定标记");
            Assert.AreEqual(0, PowerOf(game, areas[0], 2), "前置：暗藏者被抑制（0）");

            card.SetCovert(false);   // 现身
            // 【2026-11-22 用户口径】「所有指示物从场上离开/**翻面**直接消失……」⇒ 上面那枚锁定标记
            // 在翻面那一刻已经没了（`CardInstance.SetCovert` 清 `Counters`）。
            // 本用例要验的是"由暗藏者档切到正面角色档的**重算**"，不是"标志跨面存活"
            // ⇒ 现身后**重新放一枚**，让 `IconSuppressionSpec.RequireCounters` 在两档下都成立，
            // 否则测的就不是重算、而是"标志没了当然不抑制"（那已被 `CounterLifetimeTests` 锁住）。
            game.CardManager.AddCounter(card, "锁定标记");
            EffectEngine.Instance.ReapplyIconSuppressions();   // 翻面后重算（Latent/Uncover 已接线）

            Assert.IsFalse(card.CovertPowerSuppressed, "翻面后不再使用『暗藏者规则势力』那一档的抑制");
            Assert.AreEqual(0, card.CurrentPower, "正面角色的黑星同样被抹掉（走属性账本）");
        }
    }
}
