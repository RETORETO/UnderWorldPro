using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【P3·F·按计数缩放的持续授予】按卡文实现并锁定：
    ///  · N 由 `ContinuousPrereqSpec.ScaleExpr`（复用 `EffectValueResolver` 的计数表达式）求出，
    ///    **授予量＝每条 `ContinuousGrant.Amount × N`**，且 **N&gt;0 才算前提成立**（N=0 时不授予）；
    ///  · 计数变化即时重判：暗藏者进出/翻面（`ZoneManager.OnPostMove` / `CovertChanged`）、
    ///    卡上标志增减（`CardManager.AddCounter/RemoveCounter`）、封印落地（`TurnManager.SealCard`）。
    /// 覆盖卡：**JC037 克里斯蒂娜·爱弗罗德**（每操控一个暗藏者 → 一个黑眼）、
    ///        **JC045 钟摆祭司**（其上每有一个时间标志 → 一个黑星）、
    ///        **JC109 沉沦的巴德勒**（其上每有一张封印牌 → 一个黑刀）。
    /// </summary>
    public class P3ScaledGrantTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 151 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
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

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        // ==================== ① 结构 ====================

        public void TestScaled_结构三卡()
        {
            var e37 = FindEffect(Load("JC037_kelisidinaaifuluode"), "JC037_B_BlackEyePerCovert");
            Assert.IsNotNull(e37, "JC037 应有『每操控一个暗藏者 → 黑眼』持续效果");
            Assert.AreEqual("计数:区域:争夺区:暗藏者:自己", e37.PrereqSpec.ScaleExpr, "缩放表达式＝本方争夺区暗藏者数");
            Assert.AreEqual("黑眼", e37.ContinuousGrants[0].Value, "授予黑眼");
            Assert.AreEqual("Attribute", e37.ContinuousGrants[1].Kind, "数值必须走属性通道（A65）");
            Assert.AreEqual("调查", e37.ContinuousGrants[1].Value, "黑眼=调查（图标→属性映射）");

            var e45 = FindEffect(Load("JC045_zhongbaijisi"), "JC045_2_BlackStarPerTimeMarker");
            Assert.IsNotNull(e45, "JC045 应有『每有一个时间标志 → 黑星』持续效果");
            Assert.AreEqual("计数:卡上标志:时间标志:自身", e45.PrereqSpec.ScaleExpr, "缩放表达式＝卡上时间标志数");
            Assert.AreEqual("黑星", e45.ContinuousGrants[0].Value, "授予黑星");
            // 【2026-09 修复·A65】"获得一个［黑星］"＝**数值**（黑星=势力）：只写 `Icon` 时数值恒 0
            // （用户实测："JC045 的增加势力效果没有生效"）⇒ 必须补属性通道。
            Assert.AreEqual("Attribute", e45.ContinuousGrants[1].Kind, "数值必须走属性通道（黑星=势力）");
            Assert.AreEqual("势力", e45.ContinuousGrants[1].Value, "黑星=势力");

            var e045death = FindEffect(Load("JC045_zhongbaijisi"), "JC045_1_DeathPlaceTimeMarker");
            Assert.IsNotNull(e045death, "JC045 应有『每当一个角色死亡时放时间标志』触发");
            // 【B-JC045-1】报障原话：「写成强制了」——卡文「每当一个角色死亡时…」不含"必须/强制"
            // ⇒ Forced=false（用户可在触发排序窗放弃）。
            Assert.IsFalse(e045death.Forced, "JC045 放时间标志不是强制触发（用户实测报障）");

            var e109 = FindEffect(Load("JC109_chenlundebadelei"), "JC109_2_BlackBladePerSealed");
            Assert.IsNotNull(e109, "JC109 应有『每有一张封印牌 → 黑刀』持续效果");
            Assert.AreEqual("计数:封印牌:自身", e109.PrereqSpec.ScaleExpr, "缩放表达式＝其上封印牌数");
            Assert.AreEqual("黑刀", e109.ContinuousGrants[0].Value, "授予黑刀");
        }

        [Scenario("SCN-R187-COVERT-COUNT")]
        public void TestScaled_JC037统计两区暗藏者且不泄露正面类别()
        {
            var game = NewGame();
            var source = JzWmFixture.Field(game, Load("JC037_kelisidinaaifuluode"));
            var ordinary = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC031"));
            ordinary.SetCovert(true);
            var local = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 1);
            game.ZoneManager.AttachAndRegister(local, null, JzWmFixture.Area(game));
            var enemy = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 2);
            game.ZoneManager.AttachAndRegister(enemy, null, JzWmFixture.Area(game, 1));
            enemy.SetCovert(true);
            Assert.AreEqual(1, source.GetAttribute("调查"), "正面附属和敌方暗藏者不计入");
            int Count(string expr) => JzWmFixture.Count(game, source, expr);
            Assert.AreEqual(1, Count("计数:操控:自己:式神"));
            Assert.AreEqual(1, Count("计数:区域:附属区:附属:自己:式神"));
            local.SetCovert(true);
            Assert.AreEqual(CardZone.AttachedZone, local.CurrentZone);
            Assert.AreEqual(2, source.GetAttribute("调查"), "本方两种暗藏者各提供一个黑眼");
            Assert.AreEqual(3, Count("计数:区域:争夺区:暗藏者:双方::全部"));
            Assert.AreEqual(2, Count("计数:区域:争夺区:暗藏者:双方::本地区"));
            Assert.AreEqual(0, Count("计数:操控:双方:式神"));
            Assert.AreEqual(0, Count("计数:区域:附属区:附属:双方"));
            Assert.AreEqual(0, Count("计数:区域:附属区:任意:双方:式神"));
            Assert.AreEqual(0, Count("计数:区域:附属区:任意:双方:式神:全部"));
            Assert.AreEqual(0, Count("计数:区域:争夺区:角色:自己:法师"));
            Assert.AreEqual(0, Count("计数:区域:争夺区:任意:自己:法师"));
            Assert.AreEqual(0, Count("计数:区域:争夺区:暗藏者:自己:式神"));
            Assert.IsTrue(game.CardManager.RevealCard(local));
            Assert.AreEqual(1, source.GetAttribute("调查"), "附属现身后撤回一个黑眼");
            Assert.AreEqual(1, Count("计数:操控:自己:式神"));
        }

        // ==================== ② JC037：暗藏者数量缩放（并按翻面/离场实时重算） ====================

        /// 【B-JC037-1】报障原话：「上场后派遣暗藏，没有获得黑眼」——只写 `Icon` 通道时图标有、`调查` 数值恒 0。
        [Scenario("SCN-JC-ADMIT-037-EYE")]
        public void TestScaled_JC037按暗藏者数缩放()
        {
            var game = NewGame();
            var areas = Areas(game);
            string a1 = areas[0], a2 = areas[1];

            var kristina = game.CardManager.CreateCardInstance(Load("JC037_kelisidinaaifuluode"), 1);
            game.ZoneManager.MoveToArea(kristina, a1, 1);
            EffectEngine.Instance.RegisterPersistent(kristina);

            Assert.AreEqual(0, kristina.GetAttribute("调查"), "尚无暗藏者 → 黑眼数 0（N=0 前提不成立）");
            Assert.IsFalse(kristina.HasIcon("黑眼"), "尚无暗藏者 → 没有黑眼");

            // 两个本方暗藏者（一个在别的地区也算"你操控"）
            var c1 = game.CardManager.CreateCardInstance(Probe("TS_sg_c1"), 1);
            c1.SetCovert(true);
            game.ZoneManager.MoveToArea(c1, a1, 1);
            // 【2026-09 修复·A65】"获得一个［黑眼］"＝**数值**（黑眼=调查）：必须走 `Attribute:调查`
            // 通道。此前只写 `Icon:黑眼` ⇒ 图标存在但数值恒 0（用户实测："己方派遣暗藏者没有增加黑眼数量"）。
            Assert.AreEqual(1, kristina.GetAttribute("调查"), "1 个暗藏者 → 黑眼 1 个（调查 +1）");
            var c2 = game.CardManager.CreateCardInstance(Probe("TS_sg_c2"), 1);
            c2.SetCovert(true);
            game.ZoneManager.MoveToArea(c2, a2, 1);
            Assert.AreEqual(2, kristina.GetAttribute("调查"), "2 个暗藏者 → 黑眼 2 个（调查 +2）");
            Assert.IsTrue(kristina.HasIcon("黑眼"), "有暗藏者 → 获得黑眼");
            Assert.IsTrue(kristina.HasIcon("黑眼"), "N=2 → 仍有黑眼（图标授予不折进调查属性；属性由 Attribute 通道独立承担）");

            // 一个暗藏者翻面 → N 减到 1
            game.CardManager.RevealCard(c1);
            Assert.IsTrue(kristina.HasIcon("黑眼"), "暗藏者翻面 → N=1 → 黑眼仍生效");
            Assert.AreEqual(1, kristina.GetAttribute("调查"), "N=1 → 调查 +1（缩放量随暗藏者数重算）");

            // 另一个离场 → N=0（前提不成立，黑眼清空）
            game.ZoneManager.MoveToHand(c2, 1);
            Assert.AreEqual(0, kristina.GetAttribute("调查"), "暗藏者离场 → N=0（授予被精确撤销，调查回 0）");
            Assert.IsFalse(kristina.HasIcon("黑眼"), "N=0 时不再有黑眼");
        }

        // ==================== ③ JC045：时间标志数缩放 ====================

        /// 【B-JC045-2】报障原话：「没生效」——只写 `Icon:黑星` 时图标有、`势力` 数值恒 0。
        [Scenario("SCN-JC045-2-SCALES-WITH-MARKERS")]
        [Scenario("SCN-JC045-2-MARKER-REMOVED-REVERTS")]
        public void TestScaled_JC045按时间标志缩放()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var priest = game.CardManager.CreateCardInstance(Load("JC045_zhongbaijisi"), 1);
            game.ZoneManager.MoveToArea(priest, area, 1);
            EffectEngine.Instance.RegisterPersistent(priest);

            Assert.IsFalse(priest.HasIcon("黑星"), "前置：无时间标志 → 无黑星");
            Assert.AreEqual(0, priest.GetAttribute("势力"), "前置：无时间标志 → 势力 +0");

            game.CardManager.AddCounter(priest, "时间标志", 1);
            Assert.IsTrue(priest.HasIcon("黑星"), "有 1 个时间标志 → 获得黑星");
            Assert.AreEqual(1, priest.GetAttribute("势力"), "1 个时间标志 → 势力 +1（A65：数值走属性通道）");

            game.CardManager.AddCounter(priest, "时间标志", 2);
            Assert.IsTrue(priest.HasIcon("黑星"), "N=3 → 黑星仍生效（缩放倍数经授予量体现，图标为集合语义）");
            Assert.AreEqual(3, priest.GetAttribute("势力"), "3 个时间标志 → 势力 +3");

            game.CardManager.RemoveCounter(priest, "时间标志", 2);
            Assert.IsTrue(priest.HasIcon("黑星"), "移除 2 个（剩 1）→ N=1 → 黑星仍生效");
            Assert.AreEqual(1, priest.GetAttribute("势力"), "N 降回 1 也必须重算（A75）→ 势力 +1");

            game.CardManager.RemoveCounter(priest, "时间标志", 1);
            Assert.IsFalse(priest.HasIcon("黑星"), "标志清空 → N=0 → 黑星被撤销");
            Assert.AreEqual(0, priest.GetAttribute("势力"), "标志清空 → 势力归 0");
        }

        // ==================== ④ JC109：其上封印牌数缩放 ====================

        [Scenario("SCN-JC109-BLADES")]
        public void TestScaled_JC109按封印牌缩放()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var badler = game.CardManager.CreateCardInstance(Load("JC109_chenlundebadelei"), 1);
            game.ZoneManager.MoveToArea(badler, area, 1);
            EffectEngine.Instance.RegisterPersistent(badler);

            Assert.IsFalse(badler.HasIcon("黑刀"), "前置：其上无封印牌 → 无黑刀");

            // 封印两张牌在其上（走唯一出口）
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            game.SetInputGateway(new EnterAllGateway());
            for (int i = 0; i < 2; i++)
            {
                var seal = game.CardManager.CreateCardInstance(Probe($"TS_sg_seal{i}"), 1);
                game.ZoneManager.MoveToHand(seal, 1);
                game.TurnManager.SealCard(seal, badler);
            }

            Assert.IsTrue(badler.HasIcon("黑刀"), "有封印牌 → 获得黑刀（N=2）");
        }

        // ==================== ⑤ 表达式未登记 → fail-closed（不授予，不静默当 0 之外的行为） ====================

        public void TestScaled_表达式未登记则不授予()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var tmpl = Probe("TS_sg_bad");
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "TS_sg_bad_e",
                Timing = EffectTiming.Continuous,
                PrereqSpec = new ContinuousPrereqSpec { ScaleExpr = "计数:不存在的写法" },
                ContinuousEffect = "未登记表达式探针",
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Icon", Value = "黑星" } },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
            });
            tmpl._effectsInjected = true;

            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(card, area, 1);
            EffectEngine.Instance.RegisterPersistent(card);

            Assert.IsFalse(card.HasIcon("黑星"), "未登记的缩放表达式 → 求值失败 → 不授予（fail-closed）");
        }

        // ==================== 桩件 ====================

        private sealed class EnterAllGateway : Script.Net.IInputGateway
        {
            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId, Script.Net.ChoiceRequest req)
            {
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                for (int i = 0; i < (req?.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                if (req?.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        private sealed class EnterAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId, List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone) { }
            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);
            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }
    }
}
