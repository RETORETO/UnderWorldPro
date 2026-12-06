using System.Collections.Generic;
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
    /// 【JZ 批 H·2026-11-11】**⑯ 动态防御力 ＋ 转变后重注册新面**（用户裁定"可以改，转变目前并没有经过任何测试"）。
    ///
    /// 本批新增/首次使用：
    ///  · **`StaticKind.DefenseSetByDynamic`**（`Param` ＝取值表达式）：卡文「防御力**等于**某动态值」
    ///    —— `EffectGrant{Attribute:防御}` 是 ±N 修正且 `Amount` 只有常量，既表达不了"等于"，
    ///    也表达不了"数量每时每刻在变"。求值写 `CardInstance.DynamicDefenseOverride`（基准覆盖），
    ///    由 `RebuildAttributeFields` **优先于** `PrintedDefenseOverride` 采用。
    ///  · **`CardManager.RefreshPersistentAfterTransform`**：换面后按"注销旧面 → 清 StaticFlags → 按新面重注册"
    ///    三步补齐。旧实现只换模板，旧面授予/静止规则残留、新面效果**一条都没登记**。
    ///  · **`CardTemplateLookup.LoadByPath` 补做 `EnsureEffects`**：`ZH…` 转变面不进卡索引，
    ///    它的 `EffectDataList` 从来是空的。
    ///  · **`计数:区域:…:子类别`** 第 6 段（JZ018「本方仙灵角色数量」需要"角色 ∩ 仙灵"）。
    ///
    /// 每条用例注释里标了「负例」＝把哪个守卫改掉会让它变红（《测试规范》§10.3b：假绿唯一解法＝负例）。
    /// </summary>
    public class JZCardBatchHTests : TestRunner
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

        /// <summary>给 <paramref name="host"/> 封印 <paramref name="n"/> 张探针牌（顺序不敏感，来源＝玩家1）。</summary>
        private static void SealN(GameInitializer game, CardInstance host, int n, string areaUid)
        {
            for (int i = 0; i < n; i++)
            {
                var tmp = Probe($"seal_fodder_{i}", CardCategory.Character, 1);
                var fodder = game.CardManager.CreateCardInstance(tmp, 1);
                game.ZoneManager.MoveToArea(fodder, areaUid, 1);
                Assert.IsTrue(game.TurnManager.SealCard(fodder, host), $"第 {i + 1} 张封印应成功");
            }
        }

        // ==================== ① 结构：三条卡的效果清单 ====================

        /// <summary>
        /// 结构断言：ZHJZ065 的两条效果必须**存在**（这是"转变面模板也得注入效果"的第一道门）。
        ///
        /// 负例：去掉 `CardTemplateLookup.LoadByPath` 里的 `EnsureEffects` ⇒ 本用例连同 ②③ 一起红
        /// （`EffectDataList` 空 ⇒ 找不到任何 EffectId）。
        /// </summary>
        public void TestZHJZ065_转变面模板必须有两条效果()
        {
            Cards.Effects.AllEffects.RegisterAll();
            // 直接按 UID 走 CardTemplateLookup（模拟"转变时加载另一面"的路径，**不**经过卡索引）
            var back = Script.IO.CardTemplateLookup.ResolveByUid("ZHJZ065_gelitehehansaier");
            Assert.IsNotNull(back, "ZHJZ065 模板应可按 UID 解析");
            var pcd = back as PlayerCardData;
            Assert.IsNotNull(pcd, "ZHJZ065 应是 PlayerCardData");
            Assert.AreEqual(2, pcd.EffectDataList.Count,
                "转变面必须有两条效果（持续防御力 ＋ 准备步骤创伤）；为 0 说明 EnsureEffects 没跑到");

            var def = FindEffect(pcd, "ZHJZ065_1_DefenseEqualsSealedCount");
            Assert.IsNotNull(def, "应有「防御力等于其上封印牌数」");
            Assert.AreEqual(EffectTiming.Static, def.Timing,
                "静止规则必须挂 Static（RegisterPersistent 只在 Static 分支读 StaticEffects；写 Continuous 会静默失效）");
            Assert.AreEqual(1, def.StaticEffects.Count);
            Assert.AreEqual(StaticKind.DefenseSetByDynamic, def.StaticEffects[0].Kind);
            Assert.AreEqual("计数:封印牌:自身", def.StaticEffects[0].Param, "取值表达式＝其上封印牌数");

            var trauma = FindEffect(pcd, "ZHJZ065_2_PrepareTraumaNonSpirit");
            Assert.IsNotNull(trauma, "应有「准备步骤：对本地区所有非灵体角色造成1点创伤」");
            Assert.AreEqual(EffectTiming.OnTurnStarted, trauma.Timing, "「准备步骤」＝回合开始广播");
            Assert.IsTrue(trauma.Forced, "卡文写「**强制**触发」");
            Assert.AreEqual(MassMode.AllInArea, trauma.Target.MassMode, "「所有…角色」＝群体，不选单目标");
            Assert.IsFalse(trauma.Target.NeedsSelection, "群体动作不取单目标");
            Assert.IsTrue(trauma.Target.Restrictions.Contains(TargetRestriction.NotHasKeyword),
                "「**非**灵体」");
            Assert.AreEqual("灵体", trauma.Target.Param);
        }

        // ==================== ② 转变：封印满三张 → 换面，且新面防御力＝封印数 ====================

        /// <summary>
        /// JZ065「强制触发：当葛丽特和汉塞尔封印着三张或更多牌时，转变。」
        /// ＋ ZHJZ065「持续：其防御力等于葛丽特和汉塞尔上封印着的牌的数量。」
        ///
        /// 判别点（三件事必须一起成立，少一件这张卡就"能用但静默出错"）：
        ///  · 状态触发真的把卡**换面**了（`IsTransformed`）；
        ///  · 换面后 `StaticFlags` 里**有**新面的 `DefenseSetByDynamic`（说明重注册跑了）；
        ///  · 防御力**等于封印数**而不是印刷值 0（说明动态求值跑到了 `RebuildAttributeFields`）。
        ///
        /// 负例：① 去掉 `RefreshPersistentAfterTransform` ⇒ 防御力停在 0（旧实现实测就是"当场满足 0 ≥ 0
        /// 的死亡判据而暴毙"）；② 去掉 `RefreshAfterTemplateChange` 里的 `RebuildAttributeFields`
        /// ⇒ 防御力回到裸模板值 0；③ 去掉 `DynamicDefenseOverride` 分支 ⇒ 同上。
        /// </summary>
        public void TestJZ065_封印三张后转变且防御力等于封印数()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ065_gelitehehansaier");
            var hero = OnField(game, tmpl, 1, area);

            // 前置：印刷防御 1，未转变
            Assert.AreEqual(1, hero.CurrentDefense, "前置：印刷防御 1");
            Assert.IsFalse(hero.IsTransformed, "前置：还没转变");

            // 封印两张 ⇒ 不该触发
            SealN(game, hero, 2, area);
            game.TurnManager.TryEvaluateStateTriggers();
            SettleAll(game);
            Assert.IsFalse(hero.IsTransformed, "只有 2 张时**不**该转变（门槛是 3）");

            // 第三张 ⇒ 转变
            SealN(game, hero, 1, area);
            game.TurnManager.TryEvaluateStateTriggers();
            SettleAll(game);
            Assert.IsTrue(hero.IsTransformed, "封印满 3 张必须强制转变");

            Assert.IsTrue(hero.HasStaticFlag(StaticKind.DefenseSetByDynamic),
                "新面的静止规则必须已登记（换面后要重新 RegisterPersistent）");
            Assert.AreEqual(3, hero.CurrentDefense,
                "防御力**等于**其上封印牌数 3（印刷值是 0；停在 0 说明动态防御没生效）");
        }

        /// <summary>
        /// 转变面还有「准备步骤强制触发：对本地区的所有非灵体角色造成1点创伤」，
        /// 且**已转变**的卡不能被"转变后重注册"把动态防御弄丢（同一实例连触发两轮不变）。
        ///
        /// 负例：把 `RefreshDynamicDefense` 从 `ReevaluatePrereqs` 里**挪到**早退之后
        /// ⇒ 场上没有带前提的持续卡时早退，防御力停在旧值（本用例在"再封印一张"后断言失败）。
        /// </summary>
        [Scenario("SCN-ZHJZ065-DEFENSE-EQUALS-SEALED")]
        public void TestZHJZ065_封印数变化后防御力实时跟随()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ065_gelitehehansaier");
            var hero = OnField(game, tmpl, 1, area);
            SealN(game, hero, 3, area);
            game.TurnManager.TryEvaluateStateTriggers();
            SettleAll(game);
            Assert.IsTrue(hero.IsTransformed);
            Assert.AreEqual(3, hero.CurrentDefense);

            // 再封印一张 ⇒ 4
            SealN(game, hero, 1, area);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(4, hero.CurrentDefense, "封印数 3 → 4，防御力必须跟着走（不能停在旧值）");
        }

        /// <summary>
        /// 换面时**旧面的静止规则不得残留**（这是"只换模板"的第二个副作用）。
        /// 造一张双面探针：正面带 `CannotMoveWhileUnattached`，背面不带。
        ///
        /// 负例：去掉 `card.ClearStaticFlagsForTransform()` ⇒ 转变后仍 `HasStaticFlag`，本用例红。
        /// </summary>
        public void Test转变_旧面静止规则不残留()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);

            var front = Probe("tr_front", CardCategory.Character, 2);
            front.EffectDataList.Add(new EffectData
            {
                EffectId = "TR_FRONT_STATIC",
                Timing = EffectTiming.Static,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.CannotBeAttached, Param = "" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
            });
            var back = Probe("tr_back", CardCategory.Character, 2);
            back.EffectDataList.Add(new EffectData
            {
                EffectId = "TR_BACK_NONE",
                Timing = EffectTiming.Static,
                StaticEffects = new Array<StaticEffect>(),
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
            });

            var card = game.CardManager.CreateCardInstance(front, 1);
            game.ZoneManager.MoveToArea(card, area, 1);
            Assert.IsTrue(card.HasStaticFlag(StaticKind.CannotBeAttached), "前置：正面静止规则已登记");

            game.CardManager.TransformCard(card, back);
            Assert.IsTrue(card.IsTransformed, "应已换面");
            Assert.IsFalse(card.HasStaticFlag(StaticKind.CannotBeAttached),
                "旧面的静止规则必须随换面清掉（否则新面白拿了旧面的限制）");
        }

        // ==================== ③ JZ018 冬将军：动态防御力 ＋ 每仙灵黑刀黑星 ====================

        /// <summary>
        /// JZ018「持续：冬将军的防御力等于本方仙灵角色数量。你每操控一个仙灵角色，
        /// 冬将军就获得［黑刀］［黑星］。」
        ///
        /// 判别点：
        ///  · 「仙灵角色数量」不是"所有角色数"，也不是"所有仙灵（含敌方）" ⇒ 用
        ///    `计数:区域:争夺区:角色:自己:仙灵`（第 6 段子类别过滤是本批新增）；
        ///  · 敌方仙灵、本方非仙灵都**不能**算进来；
        ///  · 黑刀＝`Attribute:战斗`、黑星＝`Attribute:势力`（只写 `Icon` 数值恒 0，JC045 实测踩过）。
        ///
        /// 负例：① 去掉 `CountZone` 的子类别过滤 ⇒ 本方非仙灵也算进来（2→3）红；
        /// ② 去掉 `RefreshDynamicDefense` 里的 `SetDynamicDefenseOverride` ⇒ 防御停在 0 红；
        /// ③ 去掉 `ContinuousGrants` 的 `Attribute` 项 ⇒ 战力/势力断言红。
        /// </summary>
        [Scenario("SCN-JZ018-FAIRY-SCALING")]
        public void TestJZ018_防御力等于本方仙灵数且每仙灵给黑刀黑星()
        {
            var game = NewGame(areas: 2);
            var areaA = AreaAt(game, 0);
            var areaB = AreaAt(game, 1);
            var tmpl = Load("JZ018_dongjiangjun");
            var summer = ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02");
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, summer));
            Assert.IsTrue(game.CardManager.TransformCard(CouncilMarks.GetCouncil(game.ZoneManager, 1)));

            // 结构：两条持续效果
            // 【2026-11-27】取值表达式改**七段**并显式写范围 `全部`：卡文「本方仙灵**角色**」不含暗藏者，
            // 而六段 `计数:区域:争夺区:角色:自己:仙灵` 走 `CountZone`、只用 `IsHidden` 过滤 ⇒ 暗藏者被算成角色
            // （实测「1 正面 + 1 暗藏 + 1 外地区」得 3）。范围写 `全部` 是因为卡文没有「本地区」。
            var defE = FindEffect(tmpl, "JZ018_5a_DefenseEqualsFairyCount");
            Assert.IsNotNull(defE, "应有「防御力等于本方仙灵角色数量」");
            Assert.AreEqual("计数:区域:争夺区:角色:自己:仙灵:全部", defE.StaticEffects[0].Param,
                "取值表达式＝本方仙灵角色数（第 6 段子类别过滤 + 第 7 段范围；六段会把暗藏者算进来）");
            var bladeE = FindEffect(tmpl, "JZ018_5b_BladeAndStarPerFairy");
            Assert.IsNotNull(bladeE, "应有「每操控一个仙灵角色获得黑刀黑星」");
            Assert.AreEqual("计数:区域:争夺区:角色:自己:仙灵:全部", bladeE.PrereqSpec.ScaleExpr);
            Assert.AreEqual(4, bladeE.ContinuousGrants.Count, "黑刀/黑星各两条通道（Icon ＋ Attribute）");

            // 先放本方两个仙灵（一个在别的地区也算——卡文没说"本地区"）。
            // ⚠ 顺序是硬要求：**防御力 = 0 进场即死**（规则 13.2.1），所以不能先把冬将军放上去再数仙灵。
            OnField(game, Probe("fairy_own_1", CardCategory.Character, 2, "仙灵"), 1, areaA);
            var departingFairy = OnField(game, Probe("fairy_own_2", CardCategory.Character, 2, "仙灵"), 1, areaB);

            var hero = OnField(game, tmpl, 1, areaA);
            Assert.AreEqual(-1, tmpl.Defense, "前置：印刷无防御（-1 哨兵）");
            Assert.AreEqual(2, hero.CurrentDefense, "防御力＝本方仙灵角色数 2");
            // ⚠ 不要在这里取"授予前的基准值"：`OnField` 返回时 `RegisterPersistent` 已经跑完，
            // `CurrentStrength/Power` 里**已经含**这两把黑刀黑星的授予（印刷值是 0/0）。
            // 按"基准 + N"写就会把同一份授予算两遍（实测：期望 4、实际 2）。
            Assert.AreEqual(0, tmpl.Strength, "前置：印刷战力 0（所以战力数值直接＝黑刀数）");
            Assert.AreEqual(0, tmpl.Power, "前置：印刷势力 0（所以势力数值直接＝黑星数）");

            // 敌方仙灵 + 本方非仙灵 ⇒ 都不该算
            OnField(game, Probe("fairy_enemy", CardCategory.Character, 2, "仙灵"), 2, areaA);
            OnField(game, Probe("human_friendly", CardCategory.Character, 2, "人类"), 1, areaA);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(2, hero.CurrentDefense,
                "敌方仙灵、本方非仙灵**都不算** ⇒ 仍是 2（把它们算进来会变成 4）");
            Assert.AreEqual(2, hero.CurrentStrength, "黑刀＝战力 +2（2 个仙灵 ⇒ 两把黑刀）");
            Assert.AreEqual(2, hero.CurrentPower, "黑星＝势力 +2（2 个仙灵 ⇒ 两颗黑星）");
            Assert.AreEqual(2, hero.GetAttribute("战斗"), "数值通道：`战斗`属性 +2（图标通道之外必须另有账）");
            Assert.AreEqual(2, hero.GetAttribute("势力"), "数值通道：`势力`属性 +2");
            Assert.IsTrue(hero.HasIcon("黑刀"), "图标通道：黑刀");
            Assert.IsTrue(hero.HasIcon("黑星"), "图标通道：黑星");
            game.ZoneManager.MoveToHand(departingFairy, 1);
            Assert.AreEqual(1, hero.CurrentDefense);
            Assert.AreEqual(1, hero.CurrentStrength);
            Assert.AreEqual(1, hero.CurrentPower);
        }

        // ==================== ④ JZ073 道祖神：防御力＝所结附地区本方标志数 ====================

        /// <summary>
        /// JZ073「行动：道祖神的防御力等于其**所结附地区**上的**本方**势力标志数量。」
        ///
        /// 判别点：
        ///  · 附属卡的 `ZoneDetailId` 就是其结附地区的 UID ⇒ `计数:地区标志:自己:本地区` 天然指"所结附的地区"；
        ///  · 只数**本方**标志：敌方标志不计；
        ///  · 标志增减后实时重算。
        ///
        /// 负例：把 `Param` 换成 `计数:地区标志:对手:本地区` ⇒ 敌方放 2 枚后防御变 2（期望 0）红。
        /// </summary>
        [Scenario("SCN-JZ073-DEF-BY-AREA-MARKS")]
        public void TestJZ073_防御力等于所结附地区本方标志数()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ073_daozushen");

            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules?[0].Kind, "「结附于目标**地区**」");
            var defE = FindEffect(tmpl, "JZ073_2_DefenseEqualsAreaMarks");
            Assert.IsNotNull(defE, "应有「防御力等于所结附地区本方势力标志数量」");
            Assert.AreEqual("计数:地区标志:自己:本地区", defE.StaticEffects[0].Param, "只数**本方**标志");

            var att = game.CardManager.CreateCardInstance(tmpl, 1);
            // ⚠ 顺序是硬要求：**防御力 = 0 即死**（规则 13.2.1）⇒ 先铺一枚本方标志，再结附，
            // 否则结附那一刻防御 0、当场进墓地（这不是 bug，是"防御力等于X"类卡共同的生存约束）。
            game.AreaManager.AddPowerMark(area, 1, 1);
            game.ZoneManager.AttachAndRegister(att, null, area);   // 结附地区（host=null）
            Assert.AreEqual(1, att.CurrentDefense, "前置：本方 1 枚 ⇒ 防御 1");

            // 敌方 2 枚 ⇒ 不算
            //
            // ⚠ **不能用 `AddPowerMark` 造这个局面**：该方法的规则是"本方新增量**优先抵扣对方已有标志**"
            // （见 `AreaManager.AddPowerMark`：本方 1 枚加到敌方 2 枚的地区 ⇒ 敌方 2→1、本方仍 0）。
            // 所以**同一地区双方标志在实机里永远不可能共存**，走正常途径根本观测不到"只数本方"。
            // 这里用反射直接写 `_marks` 造出共存态，纯粹为守住取值表达式 `…:自己:…` 的口径：
            // 若把它误写成 `…:双方:…`，防御会变成 3（1 本方 + 2 敌方）而本断言红。
            var marksField = typeof(AreaManager).GetField("_marks", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(marksField, "AreaManager._marks 改名了，更新本用例");
            var marks = (System.Collections.IDictionary)marksField.GetValue(game.AreaManager);
            marks[area] = (object)(1, 2);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(1, att.CurrentDefense, "**敌方**标志不算（写成『双方』会变成 3）");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 1), "前提：本方标志仍是 1");
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(area, 2), "前提：敌方标志 2 枚确实在地区上");

            // 本方再加 1 枚 ⇒ 2（敌方仍 2 枚在场，仍然不算）
            marks[area] = (object)(2, 2);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(2, att.CurrentDefense, "本方 2 枚 ⇒ 防御 2（实时跟随，敌方 2 枚仍不计）");
        }

        // ==================== ⑤ 负向：表达式写错时 fail-closed，不按 0 ====================

        /// <summary>
        /// 动态防御力表达式**求值失败**时不许按 0 处理：应回落印刷值并打错误日志。
        /// 理由："算不出来"与"数量确实是 0"如果同值，拼错表达式就会把角色防御静默打成 0 并暴毙
        /// （ZHJZ065 正是这么死的）。
        ///
        /// 负例：把 `RefreshDynamicDefense` 的失败分支从 `SetDynamicDefenseOverride(-1)`
        /// 改成 `SetDynamicDefenseOverride(0)` ⇒ 断言期望 2 实际 0 红。
        /// </summary>
        public void Test动态防御_表达式无效时回落印刷值不按零()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);

            var bad = Probe("bad_expr", CardCategory.Character, 2);
            bad.EffectDataList.Add(new EffectData
            {
                EffectId = "BAD_EXPR_1",
                Timing = EffectTiming.Static,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.DefenseSetByDynamic, Param = "计数:不存在的维度:XX" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
            });
            var card = OnField(game, bad, 1, area);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(2, card.CurrentDefense,
                "表达式求值失败 ⇒ 回落**印刷**防御 2（按 0 处理会把这张卡直接判死）");
        }

        [Scenario("SCN-ZHJZ065-CURRENT-SPIRIT-KEYWORD")]
        public void TestZHJZ065_准备步骤只排除当前有效灵体()
        {
            var game = NewGame();
            string area = AreaAt(game, 0);
            var hero = OnField(game, Load("JZ065_gelitehehansaier"), 1, area);
            SealN(game, hero, 4, area);
            game.TurnManager.TryEvaluateStateTriggers();
            SettleAll(game);
            Assert.IsTrue(hero.IsTransformed);
            var printedSpirit = OnField(game, Load("JZ064_youlingjing"), 2, area);
            var grantedSpirit = OnField(game, Probe("jz065-granted", defense: 5), 2, area);
            var namedSubtype = OnField(game, Probe("jz065-subtype", CardCategory.Character, 5, "灵体"), 1, area);
            var far = OnField(game, Probe("jz065-far", defense: 5), 2, AreaAt(game, 1));
            grantedSpirit.Grant("Keyword", "灵体");
            JzWmFixture.Invoke(game, "DoPrepare");
            SettleAll(game);
            Assert.AreEqual(0, printedSpirit.Trauma);
            Assert.AreEqual(0, grantedSpirit.Trauma);
            Assert.AreEqual(1, namedSubtype.Trauma);
            Assert.AreEqual(0, far.Trauma);
            Assert.AreEqual(1, hero.Trauma, "群体范围包含非灵体的来源本身");

            printedSpirit.SuppressKeyword("灵体", true);
            JzWmFixture.Invoke(game, "DoPrepare");
            SettleAll(game);
            Assert.AreEqual(1, printedSpirit.Trauma, "灵体受压制时失去豁免");
            printedSpirit.SuppressKeyword("灵体", false);
            JzWmFixture.Invoke(game, "DoPrepare");
            SettleAll(game);
            Assert.AreEqual(1, printedSpirit.Trauma, "恢复关键词后重新豁免");
        }
    }
}
