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
    /// 【JZ 批 J·2026-11-11】两张**零新机制**的卡（全部用既有原语，只为把 JZ 台账里的 ⬜ 推掉）：
    ///  · JZ007③ 咒法古卷「行动1，横置：预测1」——`AttachmentActivated` ＋ `Cost` ＋
    ///    `ActivateCondition="横置本角色"` ＋ `ActionVerb.Predict`；
    ///  · JZ010① “伯劳”「创伤袭击1」——`KeywordEffects.TraumaStrike(1)`（与 `Strike` 同构，
    ///    唯一差别是 `DealDamage` 第二参数＝`"创伤"`）。
    ///
    /// 这两条的价值不在"新原语"，而在**守住组装方式**：同样的卡文有几种写错法，
    /// 写错了不会报错、只会静默少做事（比如把附属的 `Timing` 写成 `CharacterActivated`）。
    /// </summary>
    public class JZCardBatchJTests : TestRunner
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

        // ==================== JZ007③ 行动1，横置：预测1 ====================

        /// <summary>
        /// JZ007 咒法古卷（附属）「行动1，横置：预测1」。
        ///
        /// 判别点：
        ///  · `Timing = AttachmentActivated`（附属专属通道）——写成 `CharacterActivated` 时，
        ///    "谁能发动"的候选枚举按角色卡找，附属永远进不了候选（能点、点完没反应）；
        ///  · `ActivateCondition` 含「横置本角色」⇒ 发动后本附属真的横置；
        ///  · `Cost = 1` ⇒ 法力不够时**拒绝发动**，够时扣 1。
        ///
        /// 负例：把 `Timing` 改成 `CharacterActivated` ⇒ 断言"附属激活通道"红；
        /// 把 `Cost` 改成 0 ⇒ 「法力不足时拒绝发动」那条红。
        /// </summary>
        public void TestJZ007_附属行动横置预测1()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ007_zhoufagujuan");

            var e = FindEffect(tmpl, "JZ007_3_ActivatePredict1");
            Assert.IsNotNull(e, "应有『行动1，横置：预测1』");
            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing,
                "附属的激活必须走 `AttachmentActivated`（角色那条候选枚举找不到附属）");
            Assert.AreEqual(1, e.Cost, "卡文『行动**1**』");
            Assert.IsTrue(e.ActivateCondition.Contains("横置本角色"), "代价＝横置本附属自身");
            Assert.AreEqual(ActionVerb.Predict, e.Actions[0].Verb, "动作＝预测");
            Assert.AreEqual("1", e.Actions[0].Args[0], "预测 1 张");

            // 收藏行动只在本方秘社上可用；旧夹具结附到地区不符合卡文。
            var scroll = game.CardManager.CreateCardInstance(tmpl, 1);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            game.ZoneManager.AttachAndRegister(scroll, council);
            Assert.AreEqual(CardZone.AttachedZone, scroll.CurrentZone, "前置：附属已在结附区");

            // ① 法力不足 ⇒ 拒绝发动（代价付不起时不许入堆叠）
            Assert.IsFalse(game.EffectEngine.ActivateAbility(scroll, e, null, -1, null),
                "法力 0 时『行动1』必须被拒绝（否则等于免付费发动）");
            Assert.IsFalse(scroll.IsTapped, "被拒绝的发动不许横置自己");

            // ② 给足法力 ⇒ 发得动，且横置自己、扣 1 费
            game.PlayerManager.GrantTemporaryMana(1, 3);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(scroll, e, null, -1, null), "法力充足 ⇒ 发动被接受");
            Assert.IsTrue(scroll.IsTapped, "『横置』＝发动代价，入堆叠前已付");
            Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "『行动1』扣 1 点法力");
        }

        // ==================== JZ010① 创伤袭击1 ====================

        /// <summary>
        /// JZ010 “伯劳”「创伤袭击1」。
        ///
        /// 判别点（口径来自用户 2026-11-07 原话："**创伤袭击1 代表这是一个造成创伤而不是普通伤害的袭击1**"）：
        ///  · 这是**一个**效果、不是"袭击1 ＋ 额外1创伤"两段：`IsStrike=true` ＋ `StrikeAmount=1`；
        ///  · 造成的是**创伤**（`DealDamage` 第二参数 `"创伤"`）⇒ 目标 `Trauma` +1 且 `Damage` 不变；
        ///  · 触发时机是**现身**（`UncoverTrigger`），不是进场。
        ///
        /// 负例：把 `TraumaStrike(1)` 换成 `Strike(1)` ⇒ 伤害落进 `Damage`、`Trauma` 仍 0，断言红。
        /// </summary>
        [Scenario("SCN-JZ010-TRAUMA-STRIKE")]
        public void TestJZ010_创伤袭击1()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ010_bolao");

            var e = FindEffect(tmpl, "JZ010_1_TraumaStrike1");
            Assert.IsNotNull(e, "应有『创伤袭击1』");
            Assert.IsTrue(e.IsStrike, "必须标记 `IsStrike`（收集阶段按来源逐条独立收集）");
            Assert.AreEqual(1, e.StrikeAmount, "袭击 1");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing, "袭击的时机是**现身**");
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[0].Verb);
            Assert.AreEqual("创伤", e.Actions[0].Args[1],
                "第二参数必须是『创伤』（用户口径：**一个**造成创伤的袭击1，不是两段伤害）");

            // 端到端：伯劳以暗藏者身份进场，再现身 ⇒ 触发 → 选目标 → 造成 1 点创伤
            var victim = OnField(game, Probe("victim", CardCategory.Character, 3), 2, area);
            var hawk = game.CardManager.CreateCardInstance(tmpl, 1);
            hawk.SetCovert(true);
            game.ZoneManager.MoveToArea(hawk, area, 1);
            Assert.IsTrue(hawk.IsCovert, "前置：伯劳以暗藏者进场");

            game.CardManager.RevealCard(hawk);
            SettleAll(game);

            Assert.IsFalse(hawk.IsCovert, "前置：伯劳已现身");
            Assert.AreEqual(1, victim.Trauma, "创伤袭击1 ⇒ 目标得到 1 点**创伤**");
            Assert.AreEqual(0, victim.Damage, "创伤不是伤害 ⇒ 伤害栏必须仍是 0");
        }
    }
}
