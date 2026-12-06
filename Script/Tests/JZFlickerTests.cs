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
    /// 【闪烁·2026-11-10 用户裁定】`ActionVerb.Flicker` 的语义门禁。
    ///
    /// 用户口径（原话）：
    ///  ①「`SetCovert(true)` → `RevealCard` 串联即可，这个过程不是只有一次进程时机吗？
    ///     变为暗藏者是不会发进场广播的。闪烁也会触发现身，因为版本号刷新，附属需要离场，
    ///     指示物以及其他临时状态也都会刷新」；
    ///  ②「翻面是潜伏和现身的总和，翻面对于正面角色是潜伏，对于暗藏者是现身，并不冲突」。
    ///
    /// ⇒ 闪烁＝**潜伏 → 现身**，两步在同一个动作内**都真实发生**（不是"看起来没变化"的合成假动作）：
    ///  · 中间态该广播的**照常广播**（`OnLatent`；"变为暗藏者不发进场广播"＝`SetCovert(true)` 本来就不发）；
    ///  · 附属按通用规则被消灭离场（`AttachmentRule.EnforceOnCovertChange`）；
    ///  · 现身时 `ResetToBaseState(preserveTapped:true)` ⇒ 指示物/伤害/临时授予全部刷新，**横置保留**；
    ///  · 末尾照常广播"进场 + 现身"（`RevealCard` 的既有链路）。
    ///
    /// 负例（《测试规范》§10.3b：假绿唯一解法＝负例）见各用例注释的「负例」标记。
    /// </summary>
    public class JZFlickerTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string JzDir = "res://Cards/Data/PlayerCards/JZ/";

        // ==================== 搭台辅助 ====================

        private static PlayerCardData LoadJc(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var t = ResourceLoader.Load<PlayerCardData>(JcDir + uid + ".tres");
            Assert.IsNotNull(t, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        /// <summary>无效果探针（只当动作目标）。`_effectsInjected` 阻止 `EnsureEffects` 清空手写效果。</summary>
        private static PlayerCardData Probe(string uid, int defense = 2)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Strength = 1,
                Defense = defense,
            };
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static EffectData FlickerEffect(bool thenDestroy = false)
        {
            var actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Flicker } };
            if (thenDestroy)
                actions.Add(new EffectAction { Verb = ActionVerb.Destroy, ThenDependent = true });
            return new EffectData
            {
                EffectId = thenDestroy ? "T_flicker_then" : "T_flicker",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = false, IncludeCovert = true },
                Actions = actions,
            };
        }

        /// <summary>
        /// 把堆叠跑空。`Flicker` 内部广播的 `OnLatent` / `EnterTrigger` / `UncoverTrigger`
        /// 在无视图（headless）时按收集顺序**直接入栈**，但不会自己结算 ⇒ 由本方法反射驱动。
        /// </summary>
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
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid)?.Count ?? 0;

        // ==================== ① 净结果与状态刷新 ====================

        /// <summary>
        /// 正面角色闪烁 ⇒ **净结果正面**，且期间的状态变化是**真的**：
        /// 版本号刷新（两次翻面各 +1）、指示物清空、伤害清零、**横置保留**。
        ///
        /// 负例判别力：若把 `Flicker` 偷懒实现成"什么都不做"（净结果也是正面），
        /// 版本号/指示物/伤害三条断言全红。
        /// </summary>
        public void Test闪烁_净结果正面且刷新状态()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var role = OnField(game, Probe("FLK_A", defense: 5), 1, area);

            game.CardManager.AddCounter(role, "时间标志", 2);
            game.CardManager.DealDamageToInstance(role, 2);
            role.SetTapped(true);                                  // 横置态：现身应**保留**横置
            int v0 = role.VersionId;

            game.EffectEngine.ResolveEffect(FlickerEffect(), role, role, "");
            SettleAll(game);

            Assert.IsFalse(role.IsCovert, "闪烁净结果必须是正面（潜伏 → 现身）");
            Assert.AreNotEqual(v0, role.VersionId, "闪烁必然刷新版本号（两次翻面各 +1；若与初始相同说明一次都没翻）");
            // 【闪烁动画·2026-11-22】净朝向不变的"翻过两次"要靠累计计数才能被表现层看见：
            // 客户端按 `FaceFlipCount` 增量 ≥2 播「翻面再翻面」（`CardFlipAnim.FlickerPlays`）。
            // 只比 `IsCovert`/`FaceUp` 时前后完全一致 ⇒ `ShouldFlip` 判"没换面" ⇒ 玩家看不到任何动画。
            Assert.AreEqual(2, role.FaceFlipCount,
                "闪烁＝潜伏＋现身＝翻面 **两次**，`FaceFlipCount` 必须 +2（表现层据此播两段；"
                + "若为 0 说明有一步没真的调 `SetCovert`，动画就无从起播）");
            Assert.AreEqual(0, role.Counters.Count, "指示物应被刷新（现身＝重置到基础状态）");
            Assert.AreEqual(0, role.Damage, "伤害应被清零");
            Assert.IsTrue(role.IsTapped, "横置状态必须**保留**（`ResetToBaseState(preserveTapped:true)`）");
        }

        // ==================== ② 两个时机都真实发生 ====================

        /// <summary>
        /// 「潜伏」与「现身」**各触发一次**——这是"串联而非合成"的唯一可观测证据。
        ///
        /// 做法：目标卡自带两条探针效果 —— `OnLatent → 抓1`（**必须 CovertOnly**，否则被默认 FaceUp 拦掉）
        /// 与 `UncoverTrigger → 抓2`。闪烁一次后手牌应 +3：少一张说明某步被吞，多一张说明重复广播。
        ///
        /// 负例判别力：把 `Flicker` 改成只 `RevealCard`（正面卡上无操作）⇒ 手牌 +0，本用例红；
        /// 改成"合成一次、两个时机都不发"⇒ 手牌 +0，本用例红。
        /// </summary>
        public void Test闪烁_潜伏与现身各触发一次()
        {
            var game = NewGame();
            var area = FirstArea(game);

            var tmpl = Probe("FLK_B", defense: 5);
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "FLK_B_1_OnLatentDraw1",
                Timing = EffectTiming.OnLatent,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } } },
                // 「被潜伏」时卡**必然是暗藏者** ⇒ 必须 CovertOnly（同 JC054 的口径）。
                TriggerCovertMode = CovertTriggerMode.CovertOnly,
            });
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "FLK_B_2_UncoverDraw2",
                Timing = EffectTiming.UncoverTrigger,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "2" } } },
            });

            var role = OnField(game, tmpl, 1, area);
            int hand0 = HandCount(game, 1);

            game.EffectEngine.ResolveEffect(FlickerEffect(), role, role, "");
            SettleAll(game);

            Assert.AreEqual(hand0 + 3, HandCount(game, 1),
                "闪烁应触发『潜伏（抓1）』与『现身（抓2）』**各一次** ⇒ 手牌 +3；"
                + "偏少＝某一步被吞（例如把闪烁做成合成动作），偏多＝重复广播");
            Assert.IsFalse(role.IsCovert, "前置：净结果仍是正面");
        }

        // ==================== ③ 附属离场 ====================

        /// <summary>
        /// 宿主被闪烁 ⇒ 其上「结附于角色」的附属**离场**（通用规则：宿主翻面为暗藏者即消灭附属）。
        ///
        /// 用户原话点名的两条：「附属需要离场，指示物以及其他临时状态也都会刷新」。
        /// 负例判别力：若省掉 `SetCovert(true)`（只调 `RevealCard`）⇒ 宿主从未变成暗藏者 ⇒ 附属仍在场，本用例红。
        /// </summary>
        public void Test闪烁_附属离场()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var role = OnField(game, Probe("FLK_C", defense: 5), 1, area);

            var attTmpl = new PlayerCardData
            {
                UID = "FLK_C_att",
                CardName = "探针附属",
                Cost = 0,
                CategoryFlag = CardCategory.Attachment,
            };
            attTmpl._effectsInjected = true;
            var att = game.CardManager.CreateCardInstance(attTmpl, 1);
            att.AttachedTo = role;
            role.AttachedCards?.Add(att);
            game.ZoneManager.MoveToAttachedZone(att, area, 1);

            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "前置：附属已结附在宿主上");

            game.EffectEngine.ResolveEffect(FlickerEffect(), role, role, "");
            SettleAll(game);

            Assert.IsFalse(role.IsCovert, "前置：净结果正面");
            Assert.AreNotEqual(CardZone.AttachedZone, att.CurrentZone,
                "宿主翻面为暗藏者 ⇒ 其上附属必须离场（被消灭），不得仍挂在宿主上");
        }

        // ==================== ④ 负例：暗藏者不是「角色」 ====================

        /// <summary>
        /// 规则书 §17.1.0：「闪烁**只能对角色**生效……暗藏者本身也不再是"角色"，不重复闪烁」。
        /// ⇒ 目标是暗藏者时，本动作**无效**，并**阻断「然后」从属段**（`MarkActionIneffective`）。
        ///
        /// 用"然后消灭目标"当探针：若闪烁误判成功，目标会被消灭 ⇒ 本用例红。
        /// </summary>
        public void Test闪烁_暗藏者不能闪烁且阻断然后段()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var covert = OnField(game, Probe("FLK_D", defense: 5), 1, area);
            covert.SetCovert(true);
            Assert.IsTrue(covert.IsCovert, "前置：目标已是暗藏者");

            game.EffectEngine.ResolveEffect(FlickerEffect(thenDestroy: true), covert, covert, "");
            SettleAll(game);

            Assert.IsTrue(covert.IsCovert, "暗藏者不能被「闪烁」（闪烁只对角色生效）");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone,
                "动作无效 ⇒ 必须阻断『然后』从属段（后续 Destroy 不得执行）");
        }

        // ==================== ⑤ 负例：非角色不能闪烁 ====================

        /// <summary>「闪烁只能对角色生效」：附属／地区／秘社都不行。用附属当目标，动作应无效。</summary>
        public void Test闪烁_非角色不能闪烁()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var host = OnField(game, Probe("FLK_E_host", defense: 5), 1, area);

            var attTmpl = new PlayerCardData
            {
                UID = "FLK_E_att",
                CardName = "探针附属E",
                Cost = 0,
                CategoryFlag = CardCategory.Attachment,
            };
            attTmpl._effectsInjected = true;
            var att = game.CardManager.CreateCardInstance(attTmpl, 1);
            att.AttachedTo = host;
            host.AttachedCards?.Add(att);
            game.ZoneManager.MoveToAttachedZone(att, area, 1);
            int v0 = att.VersionId;

            game.EffectEngine.ResolveEffect(FlickerEffect(thenDestroy: true), att, att, "");
            SettleAll(game);

            Assert.AreEqual(v0, att.VersionId, "附属不是角色 ⇒ 不得被闪烁（版本号不应变动）");
            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "动作无效 ⇒ 阻断『然后』段，附属不得被消灭");
        }

        // ==================== ⑥ 负例：锁定标记不能翻面 ====================

        /// <summary>
        /// JC122「所有具有锁定标记的角色或暗藏者不能翻面」⇒ 闪烁含两次翻面，整条不可执行。
        /// 负例判别力：若省掉 `IsFlipBlocked` 守卫，角色会被翻成暗藏者再现身，本用例红。
        /// </summary>
        public void Test闪烁_锁定标记不能闪烁()
        {
            var game = NewGame();
            var area = FirstArea(game);

            OnField(game, LoadJc("JC122_hakeyadangsi"), 1, area);     // 静止规则来源在场
            var role = OnField(game, Probe("FLK_F", defense: 5), 2, area);
            game.CardManager.AddCounter(role, "锁定标记");
            int v0 = role.VersionId;

            game.EffectEngine.ResolveEffect(FlickerEffect(thenDestroy: true), role, role, "");
            SettleAll(game);

            Assert.AreEqual(v0, role.VersionId, "带锁定标记 + 来源在场 ⇒ 不能翻面，闪烁整体不执行");
            Assert.AreEqual(CardZone.AreaZone, role.CurrentZone, "动作无效 ⇒ 阻断『然后』段（不得被消灭）");

            // 对照：来源离场（静止规则注销）⇒ 同一张卡可以闪烁
            foreach (var c in new List<CardInstance>(game.CardManager.GetAreaInstancesBySlot(area)))
                if (c.PlayerTemplate?.UID == "JC122_hakeyadangsi")
                    game.CardManager.MoveCardToGraveyard(c);
            game.EffectEngine.ResolveEffect(FlickerEffect(), role, role, "");
            SettleAll(game);
            Assert.AreNotEqual(v0, role.VersionId, "对照：静止规则来源离场后，闪烁应正常执行");
        }

        // ==================== ⑦ 源码契约：两步都不许被"简化"掉 ====================

        /// <summary>
        /// 源码契约（意图护栏）：`Flicker` 分支**必须同时**出现 `SetCovert(true)` 与 `RevealCard`。
        ///
        /// 为什么单测看不出来：这两步的**净结果**都是"卡是正面"，把任一步删掉后，
        /// "净结果正面"的断言仍可能靠另一条路径蒙对（尤其是卡本来就正面时）。
        /// 上面 ①②③ 各钉住一个可观测差异，这里再钉住"意图"本身 ——
        /// 后续若有人"整理代码"把它合并成一句，本用例会先红，报错信息直接指向根因。
        /// </summary>
        public void Test源码契约_闪烁必须两步串联()
        {
            string root = ProjectSettings.GlobalizePath("res://");
            string path = System.IO.Path.Combine(root, "Script", "Manager", "EffectEngine.cs");
            string text;
            using (var f = System.IO.File.OpenText(path)) text = f.ReadToEnd();

            int at = text.IndexOf("case ActionVerb.Flicker:", System.StringComparison.Ordinal);
            Assert.IsTrue(at >= 0, "找不到 `case ActionVerb.Flicker:`（改名了就更新本用例）");

            // 取到该 case 的 break（本分支内不含嵌套 case）
            int end = text.IndexOf("case ActionVerb.", at + 10, System.StringComparison.Ordinal);
            if (end < 0) end = text.Length;
            string body = text.Substring(at, end - at);

            Assert.IsTrue(body.Contains("SetCovert(true)"),
                "闪烁必须**先潜伏**（`SetCovert(true)`）：少了它，宿主上的附属不会离场、`OnLatent` 不广播");
            Assert.IsTrue(body.Contains("RevealCard("),
                "闪烁必须**再现身**（`CardManager.RevealCard`）：少了它，指示物/伤害不会刷新、`UncoverTrigger` 不广播");
            Assert.IsTrue(body.IndexOf("SetCovert(true)", System.StringComparison.Ordinal)
                        < body.IndexOf("RevealCard(", System.StringComparison.Ordinal),
                "顺序必须是**先潜伏后现身**（反了＝对正面卡直接 RevealCard，`RevealCard` 内有 `if (!IsCovert) return` ⇒ 整个动作静默空转）");
        }

        // ==================== ⑧ 定义卡 JZ005「闪烁」接线 ====================

        /// <summary>
        /// 加载 JZ005 的真实 `.tres` 并跑 `EnsureEffects`（走工厂注入，不是手搭效果）。
        /// </summary>
        private static PlayerCardData LoadJz005()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var t = ResourceLoader.Load<PlayerCardData>(JzDir + "JZ005_shanshuo.tres");
            Assert.IsNotNull(t, "JZ005_shanshuo.tres 应可加载");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static EffectData FirstSorceryEffect(PlayerCardData t)
        {
            Assert.IsNotNull(t?.EffectDataList, "JZ005 应被工厂接上效果");
            foreach (var e in t.EffectDataList)
                if (e != null && e.Timing == EffectTiming.OnSorceryCast) return e;
            Assert.IsTrue(false, "JZ005 应有 OnSorceryCast 效果（事务卡打出结算）");
            return null;
        }

        /// <summary>
        /// 定义卡结构：卡文「快速行动：令目标本方角色闪烁」⇒
        /// `OnSorceryCast` ＋ `PlayTiming.Response` ＋ 目标为本方角色 ＋ 唯一动作 `Flicker`。
        ///
        /// 这是"机制定义句"和"原语"之间的接口契约：机制语义全在 `EffectEngine`，
        /// 卡侧只需要把**窗口**（快速行动）、**目标圈定**（本方角色）、**动词**（Flicker）三件事说对。
        /// 三者任一写错，卡都能"打出且不报错"，但效果要么不该能打、要么打到了敌方。
        /// </summary>
        public void TestJZ005_定义卡结构()
        {
            var t = LoadJz005();
            var e = FirstSorceryEffect(t);

            Assert.AreEqual(PlayTiming.Response, e.PlayTiming,
                "「快速行动」＝PlayTiming.Response（有优先权即可打出，含响应窗口）");
            Assert.AreEqual(TargetKind.Character, e.Target?.Kind, "「目标……角色」");
            Assert.IsTrue(e.Target != null && e.Target.NeedsSelection, "「目标」⇒ 需要选目标");
            Assert.IsTrue(e.Target != null && e.Target.Restrictions != null
                          && e.Target.Restrictions.Contains(TargetRestriction.Friendly),
                "「目标**本方**角色」⇒ 结算取目标须带 TargetRestriction.Friendly");
            Assert.IsTrue(e.Target != null && e.Target.CanTargetSelf,
                "卡文没写「另一个」⇒ CanTargetSelf 应为 true");

            Assert.AreEqual(1, e.Actions?.Count ?? 0,
                "「闪烁」是**一个**动作（潜伏→现身由原语内部串联），拆成两条会插进动作结算边界");
            Assert.AreEqual(ActionVerb.Flicker, e.Actions[0].Verb, "动词必须是 ActionVerb.Flicker");
            Assert.IsTrue((e.Actions[0].Args?.Count ?? 0) == 0, "Args 留空（缺省取效果目标）");

            // 打出阶段的合法性只认卡级 TargetRules（IsLegalPlayTarget 的前半段）⇒ 必须也写本方
            Assert.IsTrue(t.TargetRules != null && t.TargetRules.Count == 1,
                "卡级 TargetRules 应恰有一条（打出目标规则）");
            Assert.AreEqual(TargetKind.Character, t.TargetRules[0].Kind, "卡级打出目标＝角色");
            Assert.IsTrue(t.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly),
                "卡级打出目标也必须限本方（只写在效果里 ⇒ 敌方角色也能被拖上来打）");
        }

        /// <summary>
        /// 打出目标合法性：本方角色可打，敌方角色不可打。
        /// 负例判别力：把卡级 `TargetRules` 或效果 `Target.Restrictions` 里的 `Friendly` 去掉一条，
        /// 本用例对应的一半会红（两处都要写，正是 LC029 注释里记过的坑）。
        /// </summary>
        public void TestJZ005_只能选本方角色()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var mine = OnField(game, Probe("JZ005_mine", defense: 3), 1, area);
            var theirs = OnField(game, Probe("JZ005_theirs", defense: 3), 2, area);

            var sorcery = game.CardManager.CreateCardInstance(LoadJz005(), 1);
            sorcery.ControllerId = 1;
            sorcery.CurrentZone = CardZone.Hand;

            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(sorcery, mine), "本方角色应可被选为闪烁目标");
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(sorcery, theirs), "敌方角色不可被选为闪烁目标（卡文限本方）");
        }

        /// <summary>
        /// 端到端：从手牌打出 JZ005，经过堆叠结算，
        /// 目标为本方角色且带「被潜伏抓1 / 现身抓2」两条探针 ⇒ 手牌 +3、净结果正面、指示物清空。
        ///
        /// 与 ①②③ 的区别：那三条验证**原语**；本条验证**定义卡的效果数据真的驱动了原语**，
        /// 即 `JZ005_shanshuo` 的 `.tres` → `EnsureEffects` → 工厂 Build → `EffectEngine` 整条链没断。
        /// </summary>
        [Scenario("SCN-JZ005-REAL-PLAY-FLICKER")]
        public void TestJZ005_效果端到端接通原语()
        {
            var game = NewGame();
            var area = FirstArea(game);

            var tmpl = Probe("JZ005_tgt", defense: 4);
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ005_tgt_1_OnLatentDraw1",
                Timing = EffectTiming.OnLatent,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } } },
                TriggerCovertMode = CovertTriggerMode.CovertOnly,
            });
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ005_tgt_2_UncoverDraw2",
                Timing = EffectTiming.UncoverTrigger,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "2" } } },
            });

            var role = OnField(game, tmpl, 1, area);
            game.CardManager.AddCounter(role, "时间标志", 1);
            int hand0 = HandCount(game, 1);
            int v0 = role.VersionId;

            var spell = JzBatchMFixture.Hand(game, LoadJz005());
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, targetCardUid: role.UID));
            SettleAll(game);

            Assert.IsFalse(role.IsCovert, "JZ005 的净结果：目标仍是正面角色");
            Assert.AreNotEqual(v0, role.VersionId, "版本号必须刷新（说明真的走了两次翻面，不是空转）");
            Assert.AreEqual(0, role.Counters.Count, "现身时指示物应被重置");
            Assert.AreEqual(hand0 + 3, HandCount(game, 1),
                "JZ005 应触发目标的『潜伏（抓1）』与『现身（抓2）』各一次 ⇒ 手牌 +3");
        }
    }
}
