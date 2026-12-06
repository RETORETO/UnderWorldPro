using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【NP70·2026-11-19】B 档卡（可做部分）：CQ010 / CQ008。CQ004 依赖 A3 裁定，本批不做。
    ///
    /// <para>本套件与 NP68 同性质：**原语边界**测试（直调 `ResolveEffect` / 反射调条件谓词），
    /// 两张卡**未**登记进 `规则/受管范围.json`，门禁接入留到 NP69 批次（编号已让位）。
    /// 不写成"看起来完整"的空壳。</para>
    ///
    /// <para>本批新增/使用的原语：
    ///  · `EffectData.RepeatExpr`（整段动作序列重复 N 遍，N 由 `EffectValueResolver` 求出）
    ///  · 条件谓词 `手牌多于所有其他玩家` / `操控同名角色`（含 helper `ControlsNamedCharacterAtLeast`）</para>
    ///
    /// <para>每张卡至少一条**注入缺陷能转红**的用例，标 ★。</para>
    /// </summary>
    public class CqNp70Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261119 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            Assert.IsTrue(false, $"卡 {tmpl.UID} 上找不到效果 {effectId}");
            return null;
        }

        /// <summary>摆一张**卡名**指定的探针秘社（本套件的两条卡都只判标志/数量，不看秘社具体是哪张）。</summary>
        private static void PutProbeCouncil(GameInitializer game)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                game.ZoneManager.ClearCouncilZone(pid);
                var probe = new CouncilCardData { CardName = "NP70探针秘社", UID = "T70_council_" + pid };
                game.ZoneManager.MoveToCouncil(game.CardManager.CreateCardInstance(probe, pid), pid);
            }
        }

        /// <summary>按玩家把牌库补到「至少 n 张」（检索用例需要牌库里有货）。</summary>
        private static void EnsureDeckAtLeast(GameInitializer game, int pid, int n)
        {
            var probe = new PlayerCardData
            {
                UID = "T70_filler", CardName = "NP70垫牌", Cost = 1,
                CategoryFlag = CardCategory.Character,
                Strength = 0, Defense = 1,
                Colors = new Array<CardColor> { CardColor.Brown },
                SubCategories = new Array<string>(),
                _effectsInjected = true,
            };
            while (game.ZoneManager.GetZoneCards(CardZone.Deck, pid).Count < n)
                game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(probe, pid), pid);
        }

        /// <summary>直调条件谓词（`EvaluateCondition` 本身是 public 入口；本套件只借它验证参数解析＋分支）。</summary>
        private static bool EvalCondition(CardInstance source, string predicate, string param)
            => EffectEngine.Instance.EvaluateCondition(predicate, source, null, null, -1, "", param);

        // ==================== CQ010 朱苏德拉·纳匹什提姆 ====================

        /// <summary>形态：三条＝【暴露】领袖／进场抓+弃（带重复表达式）／准备步骤放标志。</summary>
        public void TestNP70_CQ010_三效果形态()
        {
            var data = LoadCq("CQ010_zhusudelanapishentimu");

            var leader = Find(data, "CQ010_1_LeaderIfExposed");
            Assert.AreEqual(EffectTiming.Continuous, leader.Timing, "领袖是持续效果");
            Assert.IsNotNull(leader.PrereqSpec, "★【暴露】领袖＝带前提的持续授予（A11：前缀只管紧邻词条）");
            Assert.AreEqual(PrereqKind.CouncilMark, leader.PrereqSpec.Kind);
            Assert.AreEqual(CouncilMarks.Exposed, leader.PrereqSpec.Param, "★前提是【暴露】，不是【隐秘】");
            Assert.AreEqual(1, leader.ContinuousGrants.Count);
            Assert.AreEqual("领袖", leader.ContinuousGrants[0].Value);

            var enter = Find(data, "CQ010_2_EnterDrawDiscardRepeatPerSecret");
            Assert.AreEqual(EffectTiming.EnterTrigger, enter.Timing, "进场触发");
            Assert.IsFalse(enter.Forced, "卡文无「强制触发」⇒ 可选（§8.3.3）");
            Assert.AreEqual(TargetKind.Player, enter.Target.Kind, "「目标玩家」是玩家目标");
            Assert.IsTrue(enter.Target.NeedsSelection, "要选一位玩家");
            Assert.AreEqual(2, enter.Actions.Count, "抓一张 ＋ 弃一张");
            Assert.AreEqual(ActionVerb.Draw, enter.Actions[0].Verb);
            Assert.AreEqual(ActionVerb.Discard, enter.Actions[1].Verb);
            Assert.IsFalse(string.IsNullOrWhiteSpace(enter.RepeatExpr), "★「每有一个【隐秘】重复一次」必须有重复表达式");

            var prepare = Find(data, "CQ010_3_PrepareStepTokenIfMostCardsInHand");
            Assert.AreEqual(EffectTiming.OnTurnStarted, prepare.Timing, "准备步骤（OnTurnStarted）");
            Assert.IsFalse(prepare.Forced, "卡文无「强制触发」⇒ 可选");
            Assert.AreEqual("手牌多于所有其他玩家", prepare.Condition.Predicate);
            Assert.AreEqual(TargetKind.Area, prepare.Target.Kind, "在**目标地区**放标志");
            Assert.AreEqual(ActionVerb.PlaceToken, prepare.Actions[0].Verb);
        }

        /// <summary>
        /// ★ ① 【暴露】领袖随标志成立（两层：词条层 `HasActiveKeyword` ＋ 规则层 `LeaderRule.IsLeader`）。
        /// 无【暴露】⇒ 都不是领袖；放 1 个【暴露】⇒ 都成立；移除 ⇒ 立刻失效。
        /// 注入缺陷（把 PrereqSpec 的 Param 改成【隐秘】）⇒ 第一条断言红。
        /// </summary>
        [Scenario("SCN-CQ010-EXPOSED-LEADER")]
        public void TestNP70_CQ010_领袖随暴露标志成立()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutProbeCouncil(game);
            var src = OnField(game, LoadCq("CQ010_zhusudelanapishentimu"), 1, areas[0]);

            Assert.IsFalse(src.HasActiveKeyword("领袖"), "★无【暴露】⇒ 不是领袖（词条层）");
            Assert.IsFalse(LeaderRule.IsLeader(src), "★无【暴露】⇒ 不是领袖（规则层：不占名额、不触发唯一性牺牲）");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsTrue(src.HasActiveKeyword("领袖"), "有【暴露】⇒ 领袖成立（词条层）");
            Assert.IsTrue(LeaderRule.IsLeader(src), "有【暴露】⇒ 领袖成立（规则层）");

            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsFalse(LeaderRule.IsLeader(src), "标志移除 ⇒ 立刻失去领袖");
        }

        /// <summary>
        /// ★ ② 重复次数＝秘社【隐秘】数：2 个【隐秘】⇒ 整段（抓+弃）共跑 **3 遍**。
        /// 注入缺陷（把 RepeatExpr 改成 `计数:秘社标志:暴露:自己`，或关掉展开）⇒ 抓/弃数量落到 1，本用例红。
        /// </summary>
        [Scenario("SCN-CQ010-DRAW-DISCARD-REPEAT")]
        public void TestNP70_CQ010_重复次数等于隐秘数()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutProbeCouncil(game);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 2);
            EnsureDeckAtLeast(game, 1, 6);
            EnsureDeckAtLeast(game, 2, 6);

            var tmpl = LoadCq("CQ010_zhusudelanapishentimu");
            var src = OnField(game, tmpl, 1, areas[0]);
            var e = Find(tmpl, "CQ010_2_EnterDrawDiscardRepeatPerSecret");

            int myHandBefore = game.CardManager.GetHandCardsByOwner(1).Count;
            int foeHandBefore = game.CardManager.GetHandCardsByOwner(2).Count;

            // 目标玩家＝2（「目标玩家」由入堆叠时锁定，直调时由最后一位参数给定）
            game.EffectEngine.ResolveEffect(e, src, null, areas[0], -1, -1, -1, null, -1, 2);

            Assert.AreEqual(myHandBefore + 3, game.CardManager.GetHandCardsByOwner(1).Count,
                "★2 个【隐秘】⇒ 抓 1 张重复 2 次 ＝ 3 张（整段重复，不是只重复弃牌）");
            Assert.AreEqual(foeHandBefore - 3, game.CardManager.GetHandCardsByOwner(2).Count,
                "★目标玩家也要弃 3 张");
        }

        /// <summary>
        /// ② 没有【隐秘】⇒ 只跑一遍（0 是**合法业务值**，不是"条件不成立"）。
        /// 这一条与上一条构成配对门禁：若把 `RepeatExpr` 写成"求值失败/0 就整条不发动"，本用例会红。
        /// </summary>
        [Scenario("SCN-CQ010-DRAW-DISCARD-NO-SECRET")]
        public void TestNP70_CQ010_无隐秘只做一遍()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutProbeCouncil(game);
            EnsureDeckAtLeast(game, 1, 6);
            EnsureDeckAtLeast(game, 2, 6);

            var tmpl = LoadCq("CQ010_zhusudelanapishentimu");
            var src = OnField(game, tmpl, 1, areas[0]);
            var e = Find(tmpl, "CQ010_2_EnterDrawDiscardRepeatPerSecret");

            int myHandBefore = game.CardManager.GetHandCardsByOwner(1).Count;
            int foeHandBefore = game.CardManager.GetHandCardsByOwner(2).Count;

            game.EffectEngine.ResolveEffect(e, src, null, areas[0], -1, -1, -1, null, -1, 2);

            Assert.AreEqual(myHandBefore + 1, game.CardManager.GetHandCardsByOwner(1).Count,
                "无【隐秘】⇒ 不重复：抓 1 张");
            Assert.AreEqual(foeHandBefore - 1, game.CardManager.GetHandCardsByOwner(2).Count,
                "无【隐秘】⇒ 不重复：弃 1 张");
        }

        /// <summary>
        /// ★ ③ 「手牌比所有其他玩家都多」＋放标志：多于 ⇒ 目标地区 +1；持平 ⇒ 不放。
        /// 注入缺陷（把谓词写成 `>=`，或只比自己那一家）⇒ "持平"那半段红。
        /// </summary>
        [Scenario("SCN-CQ010-MOST-HAND-MARK")]
        public void TestNP70_CQ010_手牌最多才放势力标志()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ010_zhusudelanapishentimu");
            var src = OnField(game, tmpl, 1, areas[0]);
            var e = Find(tmpl, "CQ010_3_PrepareStepTokenIfMostCardsInHand");

            int myHand = game.CardManager.GetHandCardsByOwner(1).Count;
            int foeHand = game.CardManager.GetHandCardsByOwner(2).Count;
            Assert.AreEqual(myHand, foeHand, "前置：开局双方手牌相等（若不等，本用例的「持平」分支就摆不出来）");

            // 持平 ⇒ 不满足（严格多于）
            Assert.IsFalse(EvalCondition(src, "手牌多于所有其他玩家", ""), "★持平不算「比所有其他玩家都多」");

            int before = game.AreaManager.GetPowerMark(areas[1], 1);
            game.EffectEngine.ResolveEffect(e, src, null, areas[1], -1, -1, -1, null, -1, -1);
            Assert.AreEqual(before, game.AreaManager.GetPowerMark(areas[1], 1), "★条件不满足 ⇒ 不放标志");

            // 我方多一张 ⇒ 满足 ⇒ 放 1 个
            var probe = new PlayerCardData
            {
                UID = "T70_extra_hand", CardName = "NP70多余手牌", Cost = 1,
                CategoryFlag = CardCategory.Character, Strength = 0, Defense = 1,
                Colors = new Array<CardColor> { CardColor.Brown },
                SubCategories = new Array<string>(),
                _effectsInjected = true,
            };
            game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(probe, 1), 1);

            Assert.IsTrue(EvalCondition(src, "手牌多于所有其他玩家", ""), "★我方多一张 ⇒ 满足");
            game.EffectEngine.ResolveEffect(e, src, null, areas[1], -1, -1, -1, null, -1, -1);
            Assert.AreEqual(before + 1, game.AreaManager.GetPowerMark(areas[1], 1),
                "★满足 ⇒ 在**目标地区**（不是本地区）放一个本方势力标志");
        }

        /// <summary>
        /// ③ 落点在**目标地区**而不是本地区：来源在本地区 A，目标地区给 B ⇒ B 上 +1、A 上不动。
        /// 注入缺陷（`Args[3]` 写成「本地区」）⇒ 本用例红。
        /// </summary>
        public void TestNP70_CQ010_标志落在目标地区()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ010_zhusudelanapishentimu");
            var src = OnField(game, tmpl, 1, areas[0]);          // 本地区 = areas[0]
            var e = Find(tmpl, "CQ010_3_PrepareStepTokenIfMostCardsInHand");

            var probe = new PlayerCardData
            {
                UID = "T70_extra_hand2", CardName = "NP70多余手牌2", Cost = 1,
                CategoryFlag = CardCategory.Character, Strength = 0, Defense = 1,
                Colors = new Array<CardColor> { CardColor.Brown },
                SubCategories = new Array<string>(),
                _effectsInjected = true,
            };
            game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(probe, 1), 1);

            int homeBefore = game.AreaManager.GetPowerMark(areas[0], 1);
            int tgtBefore = game.AreaManager.GetPowerMark(areas[2], 1);
            game.EffectEngine.ResolveEffect(e, src, null, areas[2], -1, -1, -1, null, -1, -1);

            Assert.AreEqual(tgtBefore + 1, game.AreaManager.GetPowerMark(areas[2], 1), "★目标地区 +1");
            Assert.AreEqual(homeBefore, game.AreaManager.GetPowerMark(areas[0], 1),
                "★本地区不动（卡文是「在**目标地区**上」，不是「本地区」）");
        }

        // ==================== CQ008 诡异三姐妹 ====================

        /// <summary>形态：现身触发（暗藏进场＋展示）／准备步骤触发（同名 3 个 ＋ 独有吸血鬼 ＋ 每回合一次）。</summary>
        public void TestNP70_CQ008_两效果形态()
        {
            var data = LoadCq("CQ008_guiyisanjiemei");

            var uncover = Find(data, "CQ008_1_UncoverSearchSisterCovert");
            Assert.AreEqual(EffectTiming.UncoverTrigger, uncover.Timing, "现身触发");
            Assert.IsFalse(uncover.Forced, "卡文无「强制触发」⇒ 可选（§8.3.3）");
            Assert.AreEqual(TargetKind.None, uncover.Target.Kind,
                "★「本地区」不是玩家选地区：绝不能声明地区目标（那会变成「自己挑一个地区」）");
            var act = uncover.Actions[0];
            Assert.AreEqual(ActionVerb.Search, act.Verb);
            Assert.AreEqual("卡名:诡异三姐妹", act.Args[0], "找的是**同名牌**");
            Assert.AreEqual("暗藏进场", act.Args[1], "★以暗藏者状态进场（先翻面再进场）");
            Assert.IsTrue(act.Args[2].Contains("展示"), "★「展示后」＝附加含「展示」");

            var prepare = Find(data, "CQ008_2_PrepareStepSearchUniqueVampire");
            Assert.AreEqual(EffectTiming.OnTurnStarted, prepare.Timing, "准备步骤（OnTurnStarted）");
            Assert.IsFalse(prepare.Forced, "「你可以」⇒ 可选");
            // ⚠ 这条只钉**数据形态**：`MaxUsesPerTurn` 在引擎侧按**实例**计次（`CardInstance._abilityUsesThisTurn`），
            // 而卡文要求「同名…每回合只能触发一次」是**跨实例共享** ⇒ 三张同名会各触发一次（单张时正确）。
            // 缺口登记为 NP71，实现前本条卡在台账里是 ⛔，不是 ✅。
            Assert.AreEqual(1, prepare.MaxUsesPerTurn, "「该能力每回合只能触发一次」的数据位（作用域缺口见 NP71）");
            Assert.AreEqual("操控同名角色", prepare.Condition.Predicate);
            Assert.AreEqual("诡异三姐妹,3", prepare.Condition.Param, "★三个同名牌");
            Assert.AreEqual(TargetKind.Area, prepare.Target.Kind, "「位于**目标地区**」＝要选地区");
            var s2 = prepare.Actions[0];
            Assert.AreEqual("独有;类别:角色;子类别:吸血鬼", s2.Args[0], "★独有 ＋ 吸血鬼 ＋ 角色（`;`＝AND）");
            Assert.AreEqual("进场", s2.Args[1], "放置**进场**（正面，不是暗藏）");
            Assert.AreEqual("可以", s2.Args[5], "★「你可以…寻找」⇒ A53 的「可以」位");
        }

        /// <summary>
        /// ★ ① 结算：从牌库找出的同名牌必须是**暗藏者**、且落在**本地区**（不是玩家另选的地区）。
        /// 注入缺陷（`Args[1]` 改成 `进场`）⇒ 暗藏断言红；落点改成别处 ⇒ 地区断言红。
        /// </summary>
        [Scenario("SCN-CQ008-1-LANDING-IS-SOURCE-AREA")]
        public void TestNP70_CQ008_检索同名牌以暗藏者置于本地区()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ008_guiyisanjiemei");
            var src = OnField(game, tmpl, 1, areas[0]);
            var e = Find(tmpl, "CQ008_1_UncoverSearchSisterCovert");

            // 牌库里放一张同名牌（整库只有它匹配）
            var sister = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToDeckTop(sister, 1);

            int before = CountSistersInArea(game, areas[0], 1);
            game.EffectEngine.ResolveEffect(e, src, null, areas[0], -1, -1, -1, null, -1, -1);

            Assert.AreEqual(before + 1, CountSistersInArea(game, areas[0], 1),
                "★找到的同名牌要落在**本地区**");
            Assert.IsTrue(sister.IsCovert, "★必须是**暗藏者**状态（`暗藏进场` 会先翻面再进场）");
            Assert.AreEqual(areas[0], sister.ZoneDetailId, "★落点是来源所在地区");
        }

        /// <summary>
        /// ★ ② 条件：三个**正面**同名牌才满足；两张正面 + 一张暗藏 ⇒ 不满足。
        /// 注入缺陷（`ControlsNamedCharacterAtLeast` 里去掉 `IsCovert` 判断）⇒ 第二条断言红。
        /// </summary>
        [Scenario("SCN-CQ008-2-THREE-FACEUP-NAMES")]
        public void TestNP70_CQ008_三个正面同名牌才满足()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ008_guiyisanjiemei");

            var a = OnField(game, tmpl, 1, areas[0]);
            var b = OnField(game, tmpl, 1, areas[1]);
            var c = OnField(game, tmpl, 1, areas[2]);

            Assert.IsTrue(EvalCondition(a, "操控同名角色", "诡异三姐妹,3"),
                "三个正面同名牌（跨地区）⇒ 满足");

            // 把第三个翻成暗藏者 ⇒ 只剩两个正面角色
            c.SetCovert(true);
            Assert.IsFalse(EvalCondition(a, "操控同名角色", "诡异三姐妹,3"),
                "★暗藏者**不算角色**：两个正面 ＋ 一个暗藏 ⇒ 不满足");

            // 恢复后仍满足（确认上一条不是因为别的原因失败）
            c.SetCovert(false);
            Assert.IsTrue(EvalCondition(a, "操控同名角色", "诡异三姐妹,3"), "翻回正面 ⇒ 又满足");
        }

        /// <summary>
        /// ② 条件只数**自己的**同名牌：对手场上摆三个不算。
        /// </summary>
        public void TestNP70_CQ008_对手的同名牌不算()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ008_guiyisanjiemei");

            var mine = OnField(game, tmpl, 1, areas[0]);
            OnField(game, tmpl, 2, areas[1]);
            OnField(game, tmpl, 2, areas[2]);
            OnField(game, tmpl, 2, areas[0]);

            Assert.IsFalse(EvalCondition(mine, "操控同名角色", "诡异三姐妹,3"),
                "★「**你**操控」：对手的三个同名牌不算");
        }

        // ---------- 小工具 ----------

        /// <summary>某地区某玩家控制的「诡异三姐妹」张数（不看朝向）。</summary>
        private static int CountSistersInArea(GameInitializer game, string area, int owner)
        {
            int n = 0;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.AreaZone, owner))
                if (c != null && c.CurrentZone == CardZone.AreaZone && c.ZoneDetailId == area
                    && c.PlayerTemplate?.CardName == "诡异三姐妹") n++;
            return n;
        }
    }
}
