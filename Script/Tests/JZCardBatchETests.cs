using System.Collections.Generic;
using System.Linq;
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
    /// 【JZ 批 E·2026-11-11】结附地区的机动族（JZ004）＋ 牺牲自身换收益（JZ011/JZ040）。
    ///
    /// 本批新增/首次使用：
    ///  · **`DestroyArea{"目标所在地区"}`** ＋ 谓词 **`目标所在地区标志至少`**：
    ///    「然后若**该地区**有四个或更多时间标志，则毁灭该地区」里的「该地区」＝**目标卡所在地区**
    ///    （不是来源卡所在地区——结附在 A 地区的头骨可以给 B 地区的角色放标志）；
    ///  · **`AttachHostUidAtDeath` 快照**（`CardInstance` ＋ `CardManager.ResolveDeath`）＋
    ///    `ResolveAttachHost` 的死亡兜底：附属「牺牲**本卡**：受此结附的角色获得…」的代价
    ///    在**入堆叠之前**支付，结算时 `AttachedTo` 已被 D49 清空 ⇒ 没有兜底则收益**静默丢失**
    ///    （实测表现：屏障加到了附属自己身上，日志之外没有任何报错）。
    ///
    /// JZ065 不在本批：它的另一面 ZHJZ065 需要"动态防御力"与"转变后重注册新面持续效果"，
    /// 两条都要动已测原语 ⇒ 已记 `原语需求-JZ.md` ⑯，等用户裁定。
    ///
    /// 每条用例注释里标了「负例」＝把哪个守卫改掉会让它变红（《测试规范》§10.3b：假绿唯一解法＝负例）。
    /// </summary>
    public class JZCardBatchETests : TestRunner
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

        // ==================== ① JZ004 结附地区 → 把本地区本方角色移到另一个地区 ==============

        /// <summary>
        /// JZ004 传送门「结附于目标地区 行动，横置：选择**本地区**的目标本方角色或本方暗藏者，
        /// 将其移动到**另一个地区**。」
        ///
        /// 判别点：
        ///  · "角色**或**暗藏者"必须用 `KindAlt`（暗藏者在 `MapInstanceToTargetKind` 里被映射成 `Covert`，
        ///    只写 `Kind=Character` 会把本方暗藏者整批挡在候选外）；
        ///  · "本地区"＝`LocalZone`、"另一个地区"＝`NeedsAreaTarget` + `AreaTargetExcludesCardArea`；
        ///  · 行为：横置本附属（代价）→ 角色移动 `targetAreaId`，**敌方**同地区角色不动。
        ///
        /// 负例：去掉 `KindAlt` ⇒ 第一条断言红；去掉 `LocalZone` ⇒ 结构断言红；
        /// 去掉 `AreaTargetExcludesCardArea` ⇒ 结构断言红（"不能原地移动"）。
        /// </summary>
        public void TestJZ004_结附地区横置移动本地区角色()
        {
            var game = NewGame(areas: 2);
            var areaA = AreaAt(game, 0);
            var areaB = AreaAt(game, 1);
            var tmpl = Load("JZ004_chuansongmen");

            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules?[0].Kind, "「结附于目标**地区**」");

            var e = FindEffect(tmpl, "JZ004_1_MoveLocalFriendlyToAnotherArea");
            Assert.IsNotNull(e, "应有『行动，横置：移动本地区本方角色』");
            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing, "附属的激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "卡文「**行动**，横置」");
            Assert.AreEqual("横置本角色", e.ActivateCondition, "横置本附属是代价");
            Assert.AreEqual(0, e.Cost, "卡文没有「行动N」⇒ 不收费用");
            Assert.AreEqual(TargetKind.Character, e.Target?.Kind, "目标是角色");
            Assert.AreEqual(TargetKind.Covert, e.Target?.KindAlt, "「角色**或**暗藏者」＝KindAlt（大类 OR）");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.Friendly), "「**本方**」");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.LocalZone), "「**本地区**」");
            Assert.IsTrue(e.NeedsAreaTarget, "卡文「移动到**另一个地区**」⇒ 需另选目标地区");
            Assert.IsTrue(e.AreaTargetExcludesCardArea, "「**另一个**地区」⇒ 不能原地移动");
            Assert.AreEqual(ActionVerb.Move, e.Actions[0].Verb, "机动");

            // 行为：真跑一次（本附属结附在 A，角色在 A，落点选 B）
            var portal = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(portal, null, areaA);
            var hero = OnField(game, Probe("JZ004_hero"), 1, areaA);
            var enemy = OnField(game, Probe("JZ004_enemy"), 2, areaA);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(portal, e, hero, -1, null, areaB),
                "发动应被接受（目标＝本地区的本方角色，目标地区＝B）");
            SettleAll(game);

            Assert.AreEqual(areaB, hero.ZoneDetailId, "本方角色被移动到另一个地区");
            Assert.AreEqual(areaA, enemy.ZoneDetailId, "**敌方**角色不受影响（「本方」限制）");
            Assert.IsTrue(portal.IsTapped, "本附属被横置（代价）");
        }

        // ==================== ② JZ011 牺牲本卡 → 宿主获得屏障 ====================

        /// <summary>
        /// JZ011 幸运兔脚「结附于目标本方角色 **快速行动，牺牲幸运兔脚**：受此结附的角色获得屏障
        /// 直到本回合结束。预测1。」
        ///
        /// 三个判别点：
        ///  · `ActivateWindow` 必须是 `"快速"`：`EffectEngine` 的窗口门禁判 `Contains("行动")`，
        ///    写 `"快速行动"` 会被降格成普通行动（快速效果失效）——这一条只能靠字面量断言钉住；
        ///  · 代价＝`ActivateCondition="牺牲本卡"`（入堆叠前牺牲本附属）；
        ///  · 入栈条目记录支付代价前的宿主，原宿主结算时获得屏障。
        ///
        /// 负例：`ActivateWindow` 写 `"快速行动"` ⇒ 第一条红；把 `Gain` 的第三参从 `"结附宿主"` 改成 `"自身"`
        /// ⇒ 宿主不会获得屏障；取消付费前锁定则条目缺少宿主 UID。
        /// </summary>
        [Scenario("SCN-JZ011-COST-HOST-BARRIER")]
        public void TestJZ011_牺牲自身后宿主获得屏障()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ011_xingyuntujiao");

            Assert.AreEqual(TargetKind.Character, tmpl.TargetRules?[0].Kind, "「结附于目标…角色」");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "「**本方**角色」");

            var e = FindEffect(tmpl, "JZ011_1_SacrificeForBarrierAndPredict");
            Assert.IsNotNull(e, "应有『牺牲本卡：宿主获得屏障 + 预测1』");
            Assert.AreEqual("快速", e.ActivateWindow,
                "「**快速**行动」⇒ 窗口必须写『快速』（写『快速行动』含『行动』会被降格，见断言二的负例）");
            Assert.IsFalse(e.ActivateWindow.Contains("行动"),
                "窗口串里**不能**出现『行动』二字：引擎门禁判 `Contains(\"行动\")`");
            Assert.AreEqual("牺牲本卡", e.ActivateCondition, "「牺牲幸运兔脚」＝本附属自己");
            Assert.AreEqual(ActionVerb.Gain, e.Actions[0].Verb, "先给宿主屏障");
            Assert.AreEqual("屏障", e.Actions[0].Args[0], "获得的是**屏障**");
            Assert.AreEqual("结附宿主", e.Actions[0].Args[2], "落点＝受此结附的角色（不是本卡）");
            Assert.AreEqual(ActionVerb.Predict, e.Actions[1].Verb, "然后预测");
            Assert.AreEqual("1", e.Actions[1].Args[0], "预测 1");
            Assert.IsTrue((e.Duration ?? "").Contains("回合结束"),
                "屏障「直到本回合结束」⇒ Duration 必须含『回合结束』（否则屏障永久留着）");

            // 行为：宿主在场上、附属结附其上 → 发动（牺牲本卡）→ 宿主获得屏障
            var host = OnField(game, Probe("JZ011_host"), 1, area);
            var charm = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(charm, host, area);
            Assert.IsFalse(host.HasGuard, "前置：宿主还没有屏障");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(charm, e, null), "牺牲本卡作为代价应可发动");
            Assert.AreEqual(host.UID, game.StackManager.Top?.AttachHostLock?.Uid, "入栈携带付费前宿主");
            SettleAll(game);

            Assert.AreEqual(CardZone.Graveyard, charm.CurrentZone, "代价：本附属进墓地");
            Assert.IsTrue(host.HasGuard,
                "付费前锁定的宿主获得屏障");
        }

        // ==================== ③ JZ040 目标所在地区满四个时间标志 → 毁灭 ====================

        /// <summary>
        /// JZ040 蚀刻头骨「结附于目标地区 行动，牺牲蚀刻头骨：在目标角色或附属上放置一个时间标志，
        /// 然后**若该地区有四个或更多时间标志**，则毁灭该地区。」
        ///
        /// 判别点（本批新增原语的核心）：
        ///  · 「**该地区**」＝**目标卡所在地区**，不是来源卡所在地区 —— 头骨结附在 A，目标却在 B；
        ///  · 谓词 `目标所在地区标志至少` 与 `DestroyArea{"目标所在地区"}` 必须同解（共用 `AreaUidOfTarget`）；
        ///  · 边界：3 个不毁、第 4 个（刚放下的那个）落地即毁；标志全在**来源地区**时**不得**误毁目标地区。
        ///
        /// 负例：谓词改回 `AreaMarkerAtLeast`（读来源地区）⇒ 第二条断言红；
        /// 去掉 `RequirePredicate` ⇒ 第一条（3 个就毁）红；`DestroyArea` 写回默认 `"目标"`（targetAreaId）⇒ 第一条红。
        /// </summary>
        [Scenario("SCN-JZ040-TARGET-AREA")]
        public void TestJZ040_目标所在地区满四个标志才毁灭()
        {
            var game = NewGame(areas: 2);
            var areaA = AreaAt(game, 0);   // 头骨结附在这里
            var areaB = AreaAt(game, 1);   // 目标在这里（含刚放下的标志）
            var tmpl = Load("JZ040_shiketougu");

            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules?[0].Kind, "「结附于目标**地区**」");
            var e = FindEffect(tmpl, "JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea");
            Assert.IsNotNull(e, "应有『放时间标志，然后若该地区满 4 个则毁灭』");
            Assert.AreEqual(TargetKind.Character, e.Target?.Kind, "目标是角色");
            Assert.AreEqual(TargetKind.Attachment, e.Target?.KindAlt, "「角色**或**附属」＝KindAlt");
            Assert.AreEqual("牺牲本卡", e.ActivateCondition, "代价＝牺牲蚀刻头骨");
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Actions[0].Verb, "先放时间标志");
            Assert.AreEqual("时间标志", e.Actions[0].Args[0], "标志名");
            Assert.IsTrue(e.Actions[1].ThenDependent, "卡文「**然后**」⇒ 从属段");
            Assert.AreEqual(ActionVerb.DestroyArea, e.Actions[1].Verb, "毁灭地区");
            Assert.AreEqual("目标所在地区", e.Actions[1].Args[0], "落点＝**目标**所在地区（不是来源所在地区）");
            Assert.AreEqual("目标所在地区标志至少", e.Actions[1].RequirePredicate, "「若**该地区**有四个或更多时间标志」");
            Assert.AreEqual("时间标志,4", e.Actions[1].RequireParam, "阈值 4");

            var skull = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(skull, null, areaA);
            var target = OnField(game, Probe("JZ040_target"), 2, areaB);

            // 边界①：目标所在地区 3 个 → 不满足
            for (int i = 0; i < 3; i++) game.CardManager.AddCounter(target, "时间标志", 1);
            var ee = game.EffectEngine;
            Assert.IsFalse(ee.EvaluateCondition("目标所在地区标志至少", skull, target, null, -1, null, "时间标志,4"),
                "目标地区 3 个时间标志 < 4 ⇒ 不满足");

            // 边界②：把 4 个标志放在**来源地区**（A）上 → 仍然不满足（这一条守"读来源地区"的假绿）
            var inA = OnField(game, Probe("JZ040_inA"), 2, areaA);
            for (int i = 0; i < 4; i++) game.CardManager.AddCounter(inA, "时间标志", 1);
            Assert.IsFalse(ee.EvaluateCondition("目标所在地区标志至少", skull, target, null, -1, null, "时间标志,4"),
                "标志全在**来源地区** ⇒ 目标地区仍未达标（判据必须是目标所在地区）");
            Assert.IsTrue(ee.EvaluateCondition("AreaMarkerAtLeast", skull, target, null, -1, null, "时间标志,4"),
                "对照：旧谓词读**来源**地区 ⇒ 它给的是 true，正好说明两条不能互换（用它可以写错但测试仍绿）");

            // 行为：真跑一次（第 4 个标志落地即毁 B 区，A 区不受影响）
            Assert.IsTrue(ee.ActivateAbility(skull, e, target));
            Assert.AreEqual(CardZone.Graveyard, skull.CurrentZone, "头骨在入栈前作为费用牺牲");
            SettleAll(game);

            Assert.AreEqual(4, target.Counters.TryGetValue("时间标志", out int onTarget) ? onTarget : 0,
                "目标身上多了第 4 个时间标志");
            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(areaB), "目标地区满 4 个 ⇒ 毁灭");
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(areaA), "来源地区（头骨所在）不受影响");
        }

        /// <summary>
        /// JZ040 指定结附于角色的附属时，按附属所在地区合计标志。
        /// </summary>
        [Scenario("SCN-JZ040-TARGET-AREA")]
        public void TestJZ040_指定附属时也按目标地区合计四个标志()
        {
            foreach (int markersOnHost in new[] { 2, 3 })
            {
                var game = NewGame(areas: 2);
                var areaA = AreaAt(game, 0);
                var areaB = AreaAt(game, 1);
                var tmpl = Load("JZ040_shiketougu");
                var e = FindEffect(tmpl, "JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea");
                var skull = game.CardManager.CreateCardInstance(tmpl, 1);
                game.ZoneManager.AttachAndRegister(skull, null, areaA);
                var host = OnField(game, Probe("JZ040_host"), 2, areaB);
                var target = game.CardManager.CreateCardInstance(Probe("JZ040_att", CardCategory.Attachment), 2);
                game.ZoneManager.AttachAndRegister(target, host);
                game.CardManager.AddCounter(host, "时间标志", markersOnHost);
                var other = OnField(game, Probe("JZ040_other_region"), 1, areaA);
                game.CardManager.AddCounter(other, "时间标志", 4);

                Assert.IsTrue(game.EffectEngine.ActivateAbility(skull, e, target));
                SettleAll(game);

                Assert.AreEqual(1, target.Counters.TryGetValue("时间标志", out int n) ? n : 0);
                Assert.AreEqual(markersOnHost == 3, game.AreaManager.IsAreaDestroyed(areaB),
                    "目标地区合计三个时保留，合计四个时毁灭");
                Assert.IsFalse(game.AreaManager.IsAreaDestroyed(areaA), "来源地区始终保留");
            }
        }

        // ==================== ⑤ JZ045 公开 + 机动 + 城市打出 + 「选择一项」 ====================

        /// <summary>
        /// JZ045 警用直升机「公开 机动 只能打出在城市地区。进场触发：选择一项：
        /// ·在本地区的目标角色或暗藏者上放置一个锁定标志。·消灭位于本地区，且其上有锁定标记的角色或暗藏者。」
        ///
        /// 判别点：
        ///  · 「公开」「机动」是**关键词**（`KeywordEffects` 两条模板），不是效果动作；
        ///  · 「只能打出在城市地区」是**打出合法性**（`PlayAreaSubCategory`），不参与结算；
        ///  · 「选择一项」是**模式分支**（`Modes`，两个模式各带目标与动作）；
        ///  · 模式②的候选筛「其上有锁定标记」＝`HasCounter` ＋ `Param="锁定标志"`
        ///    （卡面同一概念两种写法，落库必须与模式①放下的名字**字面一致**，否则候选恒空）。
        ///
        /// 负例：把模式②的 `Param` 写成 `"锁定标记"` ⇒ 第三条断言红（`HasCounter` 不做别名）；
        /// 去掉 `PlayAreaSubCategory` ⇒ 第一条红；把 `Maneuver()` 删掉 ⇒ 第一条红。
        /// </summary>
        [Scenario("SCN-JZ045-PRINTED-PUBLIC-MANEUVER")]
        public void TestJZ045_公开机动城市打出与模式分支()
        {
            var tmpl = Load("JZ045_jingyongzhishengji");

            Assert.IsTrue(tmpl.HasInherentKeyword("公开"), "「公开」是卡面固有词条（`KeywordEffects.Public()` 的持续授予）");
            // 「机动」不是"关键字授予"，它的实现是 **`ManeuverTrigger` 效果**（`KeywordEffects.Maneuver()`）：
            // `HasInherentKeyword` 只扫 `Continuous＋Keyword` 授予，用它判机动会**恒 false**。
            bool hasManeuver = false;
            foreach (var eff in tmpl.EffectDataList)
                if (eff != null && eff.Timing == EffectTiming.ManeuverTrigger) { hasManeuver = true; break; }
            Assert.IsTrue(hasManeuver, "「机动」＝`ManeuverTrigger` 效果（不是关键字授予）");

            var e = FindEffect(tmpl, "JZ045_1_EnterChooseOne");
            Assert.IsNotNull(e, "应有进场触发（选择一项）");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "「**进场**触发」");
            Assert.AreEqual("城市", e.PlayAreaSubCategory, "「只能打出在**城市**地区」");
            Assert.AreEqual(2, e.Modes?.Count ?? 0, "「选择一项」⇒ 两个模式");

            var m0 = e.Modes[0];
            Assert.AreEqual(TargetKind.Character, m0.Target?.Kind, "模式①目标是角色");
            Assert.IsTrue(m0.Target.IncludeCovert, "「角色**或**暗藏者」");
            Assert.IsTrue(m0.Target.Restrictions.Contains(TargetRestriction.LocalZone), "「**本地区**的」");
            Assert.AreEqual(ActionVerb.PlaceCounter, m0.Actions[0].Verb, "放置锁定标志");
            Assert.AreEqual("锁定标志", m0.Actions[0].Args[0], "标志名");

            var m1 = e.Modes[1];
            Assert.AreEqual(ActionVerb.Destroy, m1.Actions[0].Verb, "模式②消灭");
            Assert.IsTrue(m1.Target.Restrictions.Contains(TargetRestriction.HasCounter), "「其上有锁定标志」");
            Assert.AreEqual("锁定标志", m1.Target.Param,
                "筛选标志名必须与模式①放下的**字面一致**（`HasCounter` 不做「标记/标志」别名）");

            // 行为：模式②对"带锁定标志的本地区暗藏者"有效，对"不带的"无候选
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var fromHand = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(fromHand, 1);
            Assert.IsFalse(game.TurnManager.CanDeployCovert(fromHand));
            var locked = OnField(game, Probe("JZ045_locked"), 2, area);
            locked.SetCovert(true);
            game.CardManager.AddCounter(locked, "锁定标志", 1);
            var plain = OnField(game, Probe("JZ045_plain"), 2, area);
            plain.SetCovert(true);

            var copter = OnField(game, tmpl, 1, area);

            // 候选侧判据：同一 `HasCounter` 精筛必须把"没带锁定标志"的暗藏者挡在外面。
            // ⚠ 只断言**候选判据里与标志相关的那一条**（`TargetValidity.CheckRestrictions`，取目标与结算复检共用的唯一实现）：
            //    `LocalZone` 这类位置判据需要来源上下文，本断言不覆盖；`ResolveEffect` 是测试直调入口，
            //    显式给定的 target **不会**再走模式目标校验（真实对局里目标来自候选池，选不到就是选不到）。
            var counterOnly = new Array<TargetRestriction> { TargetRestriction.HasCounter };
            int copterController = copter.ControllerId;
            Assert.IsTrue(Script.Manager.TargetValidity.CheckRestrictions(
                    counterOnly, "锁定标志", locked, copterController),
                "带有锁定标志的暗藏者是合法候选");
            Assert.IsFalse(Script.Manager.TargetValidity.CheckRestrictions(
                    counterOnly, "锁定标志", plain, copterController),
                "模式②的候选判据必须排除「没带锁定标志」的暗藏者");

            // 只按模式②（index 1）结算：模式分支的选定发生在打出/入堆时，这里显式指定
            game.EffectEngine.ResolveEffect(e, copter, locked, area, -1, -1, -1, null, 1);
            SettleAll(game);
            Assert.AreEqual(CardZone.Graveyard, locked.CurrentZone, "模式②：带锁定标志的暗藏者被消灭");
            Assert.AreNotEqual(CardZone.Graveyard, plain.CurrentZone, "同地区的另一名暗藏者不受影响");
        }

        [Scenario("SCN-JZ045-ACTUAL-MANEUVER")]
        public void TestJZ045_对抗前触发机动并移动到另一地区()
        {
            var game = NewGame(areas: 2);
            var start = AreaAt(game, 0);
            var destination = AreaAt(game, 1);
            var source = OnField(game, Load("JZ045_jingyongzhishengji"), 1, start);
            JzWmFixture.Settle(game);
            JzWmFixture.Invoke(game, "DoPreCombat");
            Assert.AreEqual("JZ045_K_Maneuver", game.StackManager.Top?.EffectDataEffect?.EffectId);
            Assert.AreEqual(destination, game.StackManager.Top?.TargetAreaId);
            JzWmFixture.Settle(game);
            Assert.AreEqual(destination, source.ZoneDetailId);
        }

        // ==================== ⑥ JZ046 检视本地区暗藏者，正面是罪犯才横置＋锁定 ==============

        /// <summary>
        /// JZ046 狴犴铜雕「结附于目标地区 行动，横置：**检视**本地区的目标暗藏者，
        /// **若该暗藏者的正面是罪犯类别**，则将其横置，并在其上放置一个锁定标志。」
        ///
        /// 判别点：
        ///  · 目标必须写 `TargetKind.Covert`（暗藏者先于角色判定），且限 `LocalZone`；
        ///  · 「检视」= `Inspect`，**无条件**执行（写成效果门禁会让条件不成立时连检视都没了）；
        ///  · 「若…则…」= **动作级** `RequirePredicate`（`目标正面印刷类别` ＋ `罪犯`），只约束横置与放标志；
        ///  · 行为：罪犯暗藏者 ⇒ 横置＋锁定标志；非罪犯暗藏者 ⇒ 两者都不发生。
        ///
        /// 负例：把两条 `RequirePredicate` 删掉 ⇒ 非罪犯那条断言红（谁都横置）；
        /// 把 `Predicate` 搬到效果门禁 `Condition` 上 ⇒ 非罪犯暗藏者连检视都收不到（同一条断言红）。
        /// </summary>
        [Scenario("SCN-JZ046-INSPECT-CROOK")]
        public void TestJZ046_检视暗藏者按正面类别决定()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ046_biantongdiao");

            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules?[0].Kind, "「结附于目标**地区**」");
            var e = FindEffect(tmpl, "JZ046_1_InspectCovertThenMaybeTapAndLock");
            Assert.IsNotNull(e, "应有『检视 → 若罪犯则横置＋锁定』");
            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing, "附属的激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "卡文「**行动**，横置」");
            Assert.AreEqual(TargetKind.Covert, e.Target?.Kind, "目标必须是**暗藏者**");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.LocalZone), "「**本地区**的」");
            Assert.AreEqual(ActionVerb.Inspect, e.Actions[0].Verb, "先检视");
            Assert.AreEqual(ActionVerb.Tap, e.Actions[1].Verb, "然后横置");
            Assert.AreEqual("目标正面印刷类别", e.Actions[1].RequirePredicate, "「**若**…**则**」＝动作级条件");
            Assert.AreEqual("罪犯", e.Actions[1].RequireParam, "判的是「罪犯」类别");

            // 行为：罪犯暗藏者 ⇒ 横置 + 锁定标志
            var statue = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(statue, null, area);

            var crook = OnField(game, Probe("JZ046_crook", CardCategory.Character, 2, "人类", "罪犯"), 2, area);
            crook.SetCovert(true);
            game.EffectEngine.ResolveEffect(e, statue, crook, area);
            SettleAll(game);
            Assert.IsTrue(crook.IsTapped, "正面是「罪犯」⇒ 被横置");
            Assert.AreEqual(1, crook.Counters.TryGetValue("锁定标志", out int locked) ? locked : 0, "并放一个锁定标志");

            // 非罪犯暗藏者 ⇒ 既不横置也不放标志
            var innocent = OnField(game, Probe("JZ046_innocent", CardCategory.Character, 2, "人类"), 2, area);
            innocent.SetCovert(true);
            innocent.Grant("SubCategory", "罪犯");
            Assert.IsTrue(innocent.HasSubCategory("罪犯"), "运行期确实具有罪犯类别");
            game.EffectEngine.ResolveEffect(e, statue, innocent, area);
            SettleAll(game);
            Assert.IsFalse(innocent.IsTapped, "正面不是「罪犯」⇒ 不横置");
            Assert.IsFalse(innocent.Counters.TryGetValue("锁定标志", out int none) && none > 0,
                "正面不是「罪犯」⇒ 不放锁定标志");
        }

        // ==================== ⑦ JZ030 死亡触发按「卡上时间标志数」预测X ====================

        /// <summary>
        /// JZ030 末世论者「公开 时间标志1 死亡触发：预测X，X 等于末世论者上的时间标志数量。」
        ///
        /// 判别点：
        ///  · 「时间标志1」＝进场时给自己放 1 个（`KeywordEffects.Marker`）；
        ///  · 「死亡触发」＝`OnCardDied` ＋ **`EventCardMustBeSelf`**（不写会变成"任何角色死亡都触发"）；
        ///  · X 的取值写法 `Predict{"卡上标志:时间标志"}` — **死亡后计数器已被 `ResetToBaseState` 清空**，
        ///    必须走 `CountersAtDeath` 快照，否则 X 恒 0（不报错）。
        ///
        /// 负例：删掉死亡事件的标志快照 ⇒ 无法校验预测窗口张数；
        /// 去掉 `EventCardMustBeSelf` ⇒ 第一条断言红。
        /// </summary>
        /// <summary>
        /// 【SCN-JZ030-PUBLIC-KEYWORD】「公开」是**模板层固有词条**（手牌区持续，不可用于派遣暗藏）。
        /// 判据读 `HasInherentKeyword`——手牌区不跑 `RegisterPersistent`，只看实例会得到假阴性。
        /// 这条同时钉住"它有了独立 `EffectId`"（否则导出成 `Effects/&lt;无ID&gt;#n`，无法按节点验收）。
        /// </summary>
        [Scenario("SCN-JZ030-PUBLIC-KEYWORD")]
        public void TestJZ030_公开是模板固有词条()
        {
            var tmpl = Load("JZ030_moshilunzhe");
            Assert.IsTrue(tmpl.HasInherentKeyword("公开"), "「公开」由 `KeywordEffects.Public` 在模板层声明");

            var pub = FindEffect(tmpl, "JZ030_2_PublicKeyword");
            Assert.IsNotNull(pub, "公开应有独立 EffectId");
            Assert.AreEqual(EffectTiming.Continuous, pub.Timing, "持续型");
            Assert.AreEqual(ZoneScope.HandZone, pub.Scope, "生效区＝手牌");
        }

        /// <summary>
        /// 【SCN-JZ030-ENTER-TIME-MARKER】「时间标志1」＝**进场强制触发**：自己进场后给自己放 1 个时间标志。
        /// 这是预测 X 的取值来源之一，必须真实落地（结构断言只能证明声明在）。
        /// </summary>
        [Scenario("SCN-JZ030-ENTER-TIME-MARKER")]
        public void TestJZ030_进场强制给自己放一个时间标志()
        {
            var game = NewGame(areas: 2);
            var card = OnField(game, Load("JZ030_moshilunzhe"), 1, AreaAt(game, 0));
            SettleAll(game);

            int n = card.Counters != null && card.Counters.TryGetValue("时间标志", out var v) ? v : 0;
            Assert.AreEqual(1, n, "进场强制触发：本卡上应有 1 个时间标志");
        }

        [Scenario("SCN-SYS01B-JZ030-DEATH-PREDICT-MARKERS")]
        public void TestJZ030_死亡触发按卡上时间标志预测()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ030_moshilunzhe");

            Assert.IsTrue(tmpl.HasInherentKeyword("公开"), "「公开」是卡面固有词条");
            bool hasTimeMarkerOnEnter = false;
            foreach (var eff in tmpl.EffectDataList)
            {
                if (eff?.Actions == null) continue;
                if (eff.Timing != EffectTiming.EnterTrigger) continue;
                foreach (var a in eff.Actions)
                    if (a.Verb == ActionVerb.PlaceCounter && a.Args[0] == "时间标志" && a.Args[1] == "1")
                        hasTimeMarkerOnEnter = true;
            }
            Assert.IsTrue(hasTimeMarkerOnEnter, "「时间标志1」＝进场时给自己放 1 个时间标志");

            var e = FindEffect(tmpl, "JZ030_1_DeathPredictByTimeMarkers");
            Assert.IsNotNull(e, "应有死亡触发");
            Assert.AreEqual(EffectTiming.OnCardDied, e.Timing, "「**死亡**触发」");
            Assert.IsTrue(e.EventCardMustBeSelf, "「死亡触发：」＝**本卡自己**死（否则任何角色死亡都会触发）");
            Assert.AreEqual(ActionVerb.Predict, e.Actions[0].Verb, "预测");
            Assert.AreEqual("卡上标志:时间标志", e.Actions[0].Args[0], "X＝本卡身上的时间标志数");

            var card = OnField(game, tmpl, 1, area);
            for (int i = 0; i < 3; i++) game.CardManager.AddCounter(card, "时间标志", 1);

            // 【SCN-SYS01B-JZ030-DEATH-PREDICT-MARKERS】真实死亡 → 预测窗：X 必须等于**死亡瞬间**的标志数。
            // 进墓地会 `ResetToBaseState()` 清空计数器，所以这条断言实际守的是 `CountersAtDeath` 快照
            // 有没有被 `Predict` 读到（只读实时值 ⇒ 这里会是 0 或 1，绝不可能是 3）。
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.CardManager.ResolveDeath(card, CardManager.DeathCause.Damage);
            for (int i = 0; i < 40 && gateway.PendingCount == 0 && !game.StackManager.IsEmpty; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");

            Assert.AreEqual(1, gateway.PendingCount, "死亡触发的预测应开一次窗");
            var preq = gateway.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.Prediction, preq.RequestKind, "预测窗");
            Assert.AreEqual(3, preq.Amount, "X＝死亡瞬间的时间标志数（走死亡快照，不是死后的 0）");
            gateway.AnswerLast();
            SettleAll(game);
        }

        [Scenario("SCN-JZ030-DEATH-PREDICT-ZERO-AND-REENTRY")]
        public void TestJZ030_预测零不打开窗口且同一实例两次死亡各读本次标志()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var card = OnField(game, Load("JZ030_moshilunzhe"), 1, area);
            SettleAll(game);
            Assert.AreEqual(1, card.Counters["时间标志"]);
            game.CardManager.RemoveCounter(card, "时间标志");
            var originalOrder = game.TurnManager.GetDeckOf(1).ToArray();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.CardManager.ResolveDeath(card, CardManager.DeathCause.Sacrifice);

            // 第一次死亡仍在栈底；同 UID 再进场时先结算「时间标志1」。
            game.ZoneManager.MoveToArea(card, area, 1);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(1, card.Counters["时间标志"]);
            game.CardManager.AddCounter(card, "时间标志", 2);
            game.CardManager.ResolveDeath(card, CardManager.DeathCause.Sacrifice);
            game.ZoneManager.MoveToArea(card, area, 1);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(1, card.Counters["时间标志"], "新进场的实时标志也不能覆盖前两次死亡事实");
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var prediction = gateway.PendingRequestAt(0);
            Assert.AreEqual(3, prediction?.Amount);
            gateway.AnswerManyAt(0, prediction.OptionUids.ToArray());

            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(0, gateway.PendingCount, "第一次死亡的 X=0，不能沿用第二次的3");
            Assert.IsTrue(originalOrder.SequenceEqual(game.TurnManager.GetDeckOf(1)));
            Assert.IsTrue(game.StackManager.IsEmpty);
        }

        [Scenario("SCN-JZ011-COST-HOST-IDENTITY")]
        public void TestJZ011_宿主变版后仍独立预测()
        {
            var game = NewGame(areas: 2);
            var host = OnField(game, Probe("JZ011_host_changed"), 1, AreaAt(game, 0));
            var template = Load("JZ011_xingyuntujiao");
            var charm = game.CardManager.CreateCardInstance(template, 1);
            game.ZoneManager.AttachAndRegister(charm, host);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var effect = FindEffect(template, "JZ011_1_SacrificeForBarrierAndPredict");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(charm, effect, null));
            Assert.AreEqual(CardZone.Graveyard, charm.CurrentZone, "解栈之前已支付牺牲");
            host.BumpVersion();
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.IsFalse(host.HasGuard, "屏障不得授予新身份");
            Assert.AreEqual(1, gateway.PendingCount);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.Prediction, gateway.PendingRequestAt(0).RequestKind);
            Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0, "预测回包之前保持结算");
            gateway.AnswerLast();
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth);
            Assert.IsFalse(host.HasGuard, "预测续算同样不得给新身份屏障");
        }

        [Scenario("SCN-JZ045-MODE-SELF-TARGET")]
        public void TestJZ045_第一模式允许指定自身但排除外区()
        {
            var game = JzWmFixture.Game();
            var far = JzWmFixture.Field(game, Probe("JZ045_far"), 1, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
            var helicopter = JzWmFixture.Field(game, Load("JZ045_jingyongzhishengji"));
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectEffectMode, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerModeAt(0, 0);
            var targets = gateway.PendingRequestAt(0);
            Assert.IsNotNull(targets, "第一模式必须取目标");
            Assert.IsTrue(targets.OptionUids.Contains(helicopter.UID));
            Assert.IsFalse(targets.OptionUids.Contains(far.UID));
            gateway.AnswerAt(0, helicopter.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, helicopter.Counters["锁定标志"]);
        }

        [Scenario("SCN-JZ045-LOCKED-TARGET")]
        public void TestJZ045_第二模式只消灭选中的本地锁定目标()
        {
            var game = JzWmFixture.Game();
            var locked = JzWmFixture.Field(game, Probe("JZ045_locked_character"), 2);
            var covert = JzWmFixture.Field(game, Probe("JZ045_locked_covert"), 2);
            covert.SetCovert(true);
            var far = JzWmFixture.Field(game, Probe("JZ045_locked_remote"), 2, 1);
            var plain = JzWmFixture.Field(game, Probe("JZ045_unlocked"), 2);
            foreach (var card in new[] { locked, covert, far })
                game.CardManager.AddCounter(card, "锁定标志", 1);

            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
            var helicopter = JzWmFixture.Field(game, Load("JZ045_jingyongzhishengji"));
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectEffectMode, gateway.PendingRequestAt(0)?.RequestKind);
            game.CardManager.AddCounter(helicopter, "锁定标志", 1);
            gateway.AnswerModeAt(0, 1);
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
            Assert.IsTrue(new HashSet<string>(request.OptionUids).SetEquals(new[] { locked.UID, covert.UID, helicopter.UID }),
                $"候选 {string.Join(",", request.OptionUids)}，预期 {locked.UID},{covert.UID},{helicopter.UID}");
            gateway.AnswerAt(0, covert.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone);
            foreach (var card in new[] { locked, far, plain, helicopter })
                Assert.AreEqual(CardZone.AreaZone, card.CurrentZone);
        }
    }
}
