using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using static Script.Tests.XqLcFixRig;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-10·XQLC 十问体检·批 1】三条引擎级/数据级缺陷的回归守门。
    ///
    /// 背景：用户实测 6 张就撞上 3 张违规，逐卡体检后定位到 4 类可确定缺陷
    /// （E2 窗口分类 / E1 屏障×群体 / C1 附属死牌 / E3 打出侧无选玩家窗）。
    /// 本文件只放**能反向变红**的判据：把修复撤掉，对应用例必须失败。
    ///
    /// 反向验证记录（每次改这三处都必须手跑一遍）：
    ///   · E2：把 `ActivateEligibility.NeedsActionWindow` 换回 `window.Contains("行动")` ⇒ `TestE2_*` 全红；
    ///   · E1：把 `MassTargetPool.Collect` 的 `isTargeting:false` 去掉 ⇒ `TestE1_*` 红；
    ///   · C1：删掉 XQ025 的 `TargetRules` ⇒ `TestC1_*` 红（卡打不出去）；
    ///   · E3：`PlayCard` 忽略 `targetPlayerId` 形参 ⇒ `TestE3_*` 红（洗错玩家的墓地）。
    /// </summary>
    public class XQLCQuickActionWindowTests : TestRunner
    {
        /// <summary>
        /// E2 分类矩阵：`ActivateWindow` 的四种真实写法必须分对档。
        /// 「快速行动」含"行动"三个字，是本次缺陷的全部原因——它必须落在**快速档**。
        /// </summary>
        public void TestE2_WindowClassificationMatrix()
        {
            Assert.IsFalse(ActivateEligibility.NeedsActionWindow("快速行动"), "「快速行动」属快速档，不能被锁进行动窗口");
            Assert.IsFalse(ActivateEligibility.NeedsActionWindow("快速"), "「快速」属快速档");
            Assert.IsTrue(ActivateEligibility.NeedsActionWindow("行动"), "「行动」必须受行动窗口门禁");
            Assert.IsFalse(ActivateEligibility.NeedsActionWindow("准备"), "「准备」不是行动窗口（走 PhaseGateRule）");
            Assert.IsFalse(ActivateEligibility.NeedsActionWindow(""), "未声明且 emptyMeansAction=false ⇒ 不受限");
            Assert.IsTrue(ActivateEligibility.NeedsActionWindow("", emptyMeansAction: true),
                "地区行动能力未声明窗口时按历史语义＝行动窗口");
            Assert.IsTrue(ActivateEligibility.IsQuickActionWindow("快速行动"), "「快速行动」应被识别为快速档");
            Assert.IsFalse(ActivateEligibility.IsQuickActionWindow("行动"), "「行动」不是快速档");
        }

        /// <summary>
        /// E2 端到端：同一张角色卡、同一条激活能力，只改 `ActivateWindow`：
        /// 在**非自己行动步骤**（StartDraw）下，快速档必须可发动、行动档必须被拒。
        /// 这是"写「快速行动」= 完全失去响应能力"的直接复现。
        /// </summary>
        public void TestE2_QuickActionActivatesOutsideActionStep()
        {
            var (tm, pm, cm, card) = NewActivationRig(activateWindow: "快速行动");
            bool quick = ActivateEligibility.CheckActivateEffect(card, card.PlayerTemplate.EffectDataList[0], tm, pm, cm,
                out string quickReason);
            Assert.IsTrue(quick, $"「快速行动」在自己行动步骤之外也应可发动（实际原因：{quickReason}）");

            var (tm2, pm2, cm2, card2) = NewActivationRig(activateWindow: "行动");
            bool slow = ActivateEligibility.CheckActivateEffect(card2, card2.PlayerTemplate.EffectDataList[0], tm2, pm2,
                cm2, out string slowReason);
            Assert.IsFalse(slow, "「行动」在行动步骤之外必须被拒（门禁本身不能被放松）");
            Assert.IsTrue((slowReason ?? "").Contains("行动步骤", System.StringComparison.Ordinal),
                $"拒绝原因应指向行动窗口，实际：{slowReason}");
        }

        /// <summary>
        /// E2 数据侧：真实卡库里所有 `ActivateWindow` 写法都必须分类正确（含未来新增的卡）。
        /// 反面：任何一张卡把"快速行动"写进行动档，这里立刻红。
        /// </summary>
        public void TestE2_RealCardWindowsClassified()
        {
            var windows = new Dictionary<string, int>();
            foreach (var dir in new[] { "res://Cards/Effects/PlayerCards/XQ", "res://Cards/Effects/PlayerCards/LC" })
            {
                using var d = DirAccess.Open(dir);
                if (d == null) { Assert.IsTrue(false, $"打不开目录 {dir}"); continue; }
                foreach (var file in d.GetFiles())
                {
                    if (!file.EndsWith(".cs", System.StringComparison.Ordinal)) continue;
                    string src = StripCommentLines(Read($"{dir}/{file}"));
                    foreach (var w in ExtractWindows(src))
                    {
                        windows.TryGetValue(w, out int n);
                        windows[w] = n + 1;
                        if (w.Contains("快速", System.StringComparison.Ordinal))
                            Assert.IsFalse(ActivateEligibility.NeedsActionWindow(w),
                                $"{file} 的窗口『{w}』属快速档，不能被当成行动窗口");
                        else if (w == "行动")
                            Assert.IsTrue(ActivateEligibility.NeedsActionWindow(w), $"{file} 的『行动』必须受门禁");
                    }
                }
            }
            Assert.IsTrue(windows.ContainsKey("快速行动"),
                "XQ/LC 应至少有一张卡写「快速行动」（XQ007/XQ030/XQ039）——否则本用例失去意义");
            GD.Print($"[E2] XQ/LC 的 ActivateWindow 取值：{DebugText(windows)}");
        }

        /// <summary>
        /// E2 源码契约：引擎里**不得**再出现 `ActivateWindow.Contains("行动")` 这种朴素判定
        /// （它必然吞掉「快速行动」）。新增判定点必须走 `ActivateEligibility.NeedsActionWindow`。
        /// </summary>
        public void TestE2_NoRawContainsActionInEngine()
        {
            foreach (var f in new[] { "res://Script/Manager/ActivateEligibility.cs", "res://Script/Manager/EffectEngine.cs" })
            {
                string src = StripCommentLines(Read(f));
                Assert.IsFalse(src.Contains("ActivateWindow.Contains(\"行动\")", System.StringComparison.Ordinal),
                    $"{f}：不得直接用 `ActivateWindow.Contains(\"行动\")` 判窗口（会误吞「快速行动」）→ 用 `ActivateEligibility.NeedsActionWindow`");
            }
        }

        // ---------- 夹具 ----------

        /// <summary>
        /// 造一张"争夺区角色 + 单条角色激活能力"的最小棋盘：
        /// 优先权在 P1（能力门禁要求控制者持优先权），但阶段是 StartDraw（**不是任何人的行动步骤**）。
        /// </summary>
        private (TurnManager tm, PlayerManager pm, CardManager cm, CardInstance card) NewActivationRig(
            string activateWindow)
        {
            var tm = OwnFixture(new TurnManager());
            tm.SetStackManager(NewEmptyStack());
            tm.Initialize(null, NewPlayerManagerWithMana(4), null);
            SetMember(tm, "FirstPlayerId", 1);
            SetMember(tm, "PriorityPlayerId", 1);
            SetMember(tm, "CurrentPhase", global::TurnManager.TurnPhase.StartDraw);

            var pm = tm.PlayerManagerRef;
            var cm = OwnFixture(new CardManager());

            var tmpl = new PlayerCardData
            {
                UID = "TS_e2_" + activateWindow,
                CardName = "E2探针",
                CategoryFlag = CardCategory.Character,
                Defense = 2,
            };
            tmpl.SubCategories.Add("人类");
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "TS_e2_ability",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = activateWindow,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
            });
            tmpl._effectsInjected = true;

            var card = cm.CreateCardInstance(tmpl, 1);
            card.CurrentZone = CardZone.AreaZone;
            return (tm, pm, cm, card);
        }

        private StackManager NewEmptyStack() => OwnFixture(new StackManager());

        /// <summary>给 P1 若干可用费用（横置资产＝可用费用），保证"费用不足"不会挡住窗口门禁的判定。</summary>
        private PlayerManager NewPlayerManagerWithMana(int mana)
        {
            var pm = OwnFixture(new PlayerManager());          // 构造即 InitPlayers（1/2 号玩家，与真实对局同口径）
            var zm = OwnFixture(new ZoneManager());
            zm.Initialize(null, null);
            var assetDict = (System.Collections.Generic.Dictionary<int, List<CardInstance>>)GetField(zm, "_asset");
            var list = new List<CardInstance>();
            for (int i = 0; i < mana; i++)
            {
                var inst = new CardInstance(new PlayerCardData
                {
                    UID = $"TS_e2_asset_{i}",
                    CardName = "E2资产",
                    CategoryFlag = CardCategory.Attachment,
                    Defense = -1,
                }, $"asset_{i}")
                { OwnerId = 1, ControllerId = 1, IsTapped = false };
                list.Add(inst);
            }
            assetDict[1] = list;
            pm.SetZoneManager(zm);
            return pm;
        }

        private static IEnumerable<string> ExtractWindows(string src)
        {
            const string token = "ActivateWindow = \"";
            int at = 0;
            while (true)
            {
                int hit = src.IndexOf(token, at, System.StringComparison.Ordinal);
                if (hit < 0) yield break;
                int start = hit + token.Length;
                int end = src.IndexOf('"', start);
                if (end < 0) yield break;
                yield return src.Substring(start, end - start);
                at = end + 1;
            }
        }

        private static string DebugText(Dictionary<string, int> d)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in d) sb.Append(kv.Key).Append('×').Append(kv.Value).Append("  ");
            return sb.ToString();
        }

        private static string Read(string resRelative)
        {
            using var f = FileAccess.Open(resRelative, FileAccess.ModeFlags.Read);
            return f == null ? "" : f.GetAsText();
        }

        private static string StripCommentLines(string src)
        {
            var sb = new System.Text.StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 【E1】屏障只拦"**被指定为目标**"，不拦群体/不取对象效果。
    /// 旧实现把屏障判定写在 `CheckRestrictions` 开头且无条件执行，`MassTargetPool.Collect` 也走同一条
    /// ⇒ "消灭所有角色"打不到敌方屏障角色（用户实测 XQ007 圣水）。
    /// </summary>
    public class XQLCBarrierMassTests : TestRunner
    {
        /// <summary>群体集合必须包含敌方屏障角色；单目标取目标仍必须被屏障拦住（两个方向都要守）。</summary>
        public void TestE1_MassIncludesBarrierCharacter()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            string area = areas[0];

            // 来源**不能**是集合里的角色：`Collect` 默认排除来源自身（卡文"其他角色"语义），
            // 用己方角色当 source 会让"己方角色在集合里"这条断言变成夹具错误。这里用附属作来源。
            var sourceTmpl = Probe("TS_e1_source", defense: -1, category: CardCategory.Attachment);
            var source = game.CardManager.CreateCardInstance(sourceTmpl, 1);
            game.ZoneManager.MoveToArea(source, area, 1);

            var mine = OnField(game, Probe("TS_e1_mine", magicDomain: true), 1, area);
            var guarded = OnField(game, Probe("TS_e1_guarded", magicDomain: true), 2, area);
            guarded.SetGuard(true);

            var spec = new TargetSpec
            {
                Kind = TargetKind.Character,
                MassMode = MassMode.AllInArea,
                Restrictions = new Godot.Collections.Array<TargetRestriction> { TargetRestriction.HasMagicDomainIcon },
            };
            var data = new EffectData { EffectId = "TS_e1_mass", Target = spec };

            var mass = MassTargetPool.Collect(data, source, area, game.ZoneManager, game.CardManager, game.PlayerManager);
            Assert.IsTrue(mass.Contains(mine), "群体集合应包含己方角色");
            Assert.IsTrue(mass.Contains(guarded),
                "群体集合（\"所有角色\"）必须包含**敌方屏障角色**——屏障只拦\"被指定为目标\"，不拦群体扫场");

            // 反向：单目标取目标时屏障仍必须生效（否则等于把屏障机制整条废掉）。
            bool singleOk = TargetValidity.CheckRestrictions(spec.Restrictions, "", guarded, 1, game.PlayerManager);
            Assert.IsFalse(singleOk, "单目标取目标时，敌方屏障角色必须被判为不合法");

            // 己方来源不受屏障限制（规则原文"不能被**敌方**指定"）。
            bool friendlyOk = TargetValidity.CheckRestrictions(spec.Restrictions, "", guarded, 2, game.PlayerManager);
            Assert.IsTrue(friendlyOk, "己方来源指定己方屏障角色不受限");
        }

        /// <summary>
        /// 真实卡路径：XQ007 圣水的群体效果（"所有位于本地区且具有魔法领域图标的角色"）
        /// 必须真的把敌方屏障角色的印刷防御力改成 1。走 `MassTargetPool.Collect` + 真实卡模板，
        /// 保证"卡数据 → 群体池 → 屏障"这条链是通的。
        /// </summary>
        public void TestE1_RealCardXQ007HitsBarrierCharacter()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var enemy = OnField(game, Probe("TS_e1_real_enemy", magicDomain: true), 2, area);
            enemy.SetGuard(true);

            var tmpl = Load("XQ007_shengshui");
            var source = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(source, area, 1);

            var eff = tmpl.EffectDataList[0];
            var mass = MassTargetPool.Collect(eff, source, area, game.ZoneManager, game.CardManager,
                game.PlayerManager);
            Assert.IsTrue(mass.Contains(enemy), "XQ007 的群体集合必须包含敌方屏障角色（有魔法领域图标）");
        }
    }

    /// <summary>
    /// 【C1】附属缺 `TargetRules` ⇒ 死牌；【E3】事务卡"目标玩家"无选择窗。
    /// </summary>
    public class XQLCPlayPathTests : TestRunner
    {
        /// <summary>
        /// C1：XQ025 监控探头必须**真的能从手牌打出并结附到地区**。
        /// 旧状态：`GetRequiresTarget()` 对附属恒 true，而 `TargetRules` 为空 ⇒ `IsLegalPlayTarget` 恒 false
        /// ⇒ 手里永远拖不出去（连选地区窗都不会弹）。
        /// </summary>
        public void TestC1_XQ025HostOnlyAreaAndAttaches()
        {
            var game = NewGame();
            GiveAssets(game, 1, 2);
            string area = game.AreaManager.GetOrderedAreaUids()[0];

            var tmpl = Load("XQ025_jiankongtantou");
            // 卡文只写「结附于目标地区」⇒ 可打出的宿主**只能**是地区。
            // 缺 `TargetRules` 时 `GetAllowedTargets()` 走**类别默认推导**（角色/附属/秘社/地区/暗藏者全给），
            // 而服务端 `IsLegalPlayTarget` 对空规则一律 false ⇒ "能点、点了打不出"（XQ与JC同款体验缺陷）。
            var allowed = tmpl.GetAllowedTargets();
            Assert.AreEqual(1, allowed.Count,
                $"XQ025 的可选宿主应只有「地区」，实际 {allowed.Count} 种（{string.Join(",", allowed)}）");
            Assert.AreEqual(TargetKind.Area, allowed[0], "XQ025 的可选宿主必须是地区");

            var inst = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(inst, 1);
            AdvanceToMyActionStep(game);

            bool played = game.PlayerActionService.PlayCard(1, inst.UID, area, null);
            Assert.IsTrue(played,
                $"XQ025 应能打出并结附到地区（阶段={game.TurnManager.CurrentPhase} 优先权={game.TurnManager.PriorityPlayerId}）");
            Drain(game);   // 附属入堆叠后才在结算时落地（打出去的瞬间仍在 Stack）
            Assert.AreEqual(CardZone.AttachedZone, inst.CurrentZone, "附属打出后应在附属区");
            Assert.AreEqual(area, inst.ZoneDetailId, "附属应结附到所选地区（加价按 ZoneDetailId 匹配）");
            Assert.IsNull(inst.AttachedTo, "结附于**地区**的附属不应有卡宿主");
        }

        /// <summary>
        /// E3：XQ002 轮回秘仪打出时，**玩家选定的目标玩家**必须被采纳（旧实现恒按候选首位＝对手）。
        /// 判据用"洗了谁的墓地"：选自己 ⇒ 只清自己的墓地，对手墓地原样。
        /// </summary>
        [Scenario("SCN-XQ002-ADMISSION-D46C1B951D")]
        public void TestE3_XQ002HonorsChosenPlayer()
        {
            var game = NewGame();
            GiveAssets(game, 1, 3);
            GiveAssets(game, 2, 3);

            var mine = new List<CardInstance>();
            for (int i = 0; i < 2; i++)
            {
                var c = game.CardManager.CreateCardInstance(Probe($"TS_e3_mine_{i}"), 1);
                game.ZoneManager.MoveToGraveyard(c, 1);
                mine.Add(c);
            }
            var theirs = new List<CardInstance>();
            for (int i = 0; i < 3; i++)
            {
                var c = game.CardManager.CreateCardInstance(Probe($"TS_e3_theirs_{i}"), 2);
                game.ZoneManager.MoveToGraveyard(c, 2);
                theirs.Add(c);
            }

            var tmpl = Load("XQ002_lunhuimiyi");
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(spell, 1);
            AdvanceToMyActionStep(game);

            // 候选＝2 个玩家（对手在前、自己在后）⇒ "需要弹窗"这条前提本身也要有证据。
            var cands = game.TurnManager.GetPlayPlayerTargetCandidates(1, spell, out string effectId);
            Assert.IsNotNull(cands, "XQ002 应被识别为「打出需选目标玩家」");
            Assert.AreEqual(2, cands.Count, "2 人局「目标玩家（含自己）」应有 2 个候选 → 必须弹窗让玩家选");
            Assert.AreEqual(2, cands[0], "候选顺序：对手优先，自己在最后");
            Assert.IsFalse(string.IsNullOrEmpty(effectId), "应带回来源 EffectId（网关请求要自报来源）");

            // 玩家选自己（P1）——旧实现会按首位选 P2（对手），这条用例就是在钉这个行为。
            bool played = game.TurnManager.PlayCard(1, spell.UID, null, null, null, -1, null, null,
                freePlay: false, asIfQuick: false, playFaceDown: false, targetPlayerId: 1);
            Assert.IsTrue(played, "XQ002 应能打出（目标玩家已由玩家选定）");
            Drain(game);

            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                "选定自己 ⇒ 自己的墓地必须被洗空");
            Assert.AreEqual(3, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count,
                "选定自己 ⇒ 对手墓地必须原样不动（旧实现会错误地洗对手）");
        }

        /// <summary>
        /// E3 联机链路：服务端必须**接管**"玩家目标"卡的打出并下发 `SelectPlayer`，
        /// 玩家点自己后按该选择结算（而不是直接走同步 `PlayCard` 替玩家选）。
        /// 这条守的是"窗真的会弹"，上一条守的是"选了真的生效"——两者缺一不可。
        /// </summary>
        [Scenario("SCN-XQ002-ADMISSION-CF8FE7F88C")]
        public void TestE3_OnlineFlowAsksSelectPlayer()
        {
            var game = NewGame();
            GiveAssets(game, 1, 3);
            var mine = game.CardManager.CreateCardInstance(Probe("TS_e3_flow_grave"), 1);
            game.ZoneManager.MoveToGraveyard(mine, 1);

            var probe = new ChoiceProbe(null, game.EffectEngine) { Answer = AnswerSelf };
            game.SetInputGateway(probe);

            var tmpl = Load("XQ002_lunhuimiyi");
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(spell, 1);
            AdvanceToMyActionStep(game);

            bool taken = game.PlayerActionService.TryBeginPlayerTargetPlayOnline(1, spell.UID);
            Assert.IsTrue(taken, "有网关 + 2 个候选 ⇒ 必须由服务端接管（否则等于没有选玩家窗）");

            bool asked = false;
            foreach (var r in probe.Records)
                if (r.Kind == ChoiceRequest.Kind.SelectPlayer) asked = true;
            Assert.IsTrue(asked, "接管后必须下发 `SelectPlayer` 请求（客户端 ChoicePromptPanel.BuildPlayerTarget 已有该窗）");

            Drain(game);
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                "玩家点在请求里选了自己 ⇒ 自己的墓地应被洗空");
        }

        private static ChoiceResult AnswerSelf(ChoiceRequest req)
        {
            var res = new ChoiceResult { RequestId = req.RequestId };
            if (req.RequestKind == ChoiceRequest.Kind.SelectPlayer)
                res.SelectedPlayerId = 1;    // 选自己（对手是 2）
            else if (req.OptionUids != null && req.OptionUids.Count > 0) res.SelectedUid = req.OptionUids[0];
            else res.Cancelled = true;
            return res;
        }

        /// <summary>E3 负例：指定的目标玩家不在候选里 ⇒ 整张拒绝打出（不得静默改选）。</summary>
        [Scenario("SCN-XQ002-ADMISSION-40E3646323")]
        public void TestE3_XQ002RejectsIllegalPlayer()
        {
            var game = NewGame();
            GiveAssets(game, 1, 3);
            var tmpl = Load("XQ002_lunhuimiyi");
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(spell, 1);
            AdvanceToMyActionStep(game);

            bool played = game.TurnManager.PlayCard(1, spell.UID, null, null, null, -1, null, null,
                freePlay: false, asIfQuick: false, playFaceDown: false, targetPlayerId: 9);
            Assert.IsFalse(played, "目标玩家 P9 不存在于候选 ⇒ 必须拒绝打出（fail-closed，不静默改选）");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "被拒后卡应留在手牌");
        }
    }

    /// <summary>
    /// 【C4/C5·XQ008 银弹爆头】用户实测两条：①非人类筛选失效（能消灭人类）②非吸血鬼也会弹"放标志"。
    /// 这里用**真实卡 + 正式打出路径**复现，避免"源码看着对"就当结论。
    /// </summary>
    public class XQ008ShotTests : TestRunner
    {
        private sealed class Rig
        {
            public GameInitializer Game;
            public ChoiceProbe Probe;
            public string Area;
        }

        private static Rig NewRig()
        {
            var game = NewGame();
            GiveAssets(game, 1, 3);
            var rig = new Rig { Game = game, Area = game.AreaManager.GetOrderedAreaUids()[0] };
            rig.Probe = new ChoiceProbe(null, game.EffectEngine) { Answer = AnswerNo };
            game.SetInputGateway(rig.Probe);
            return rig;
        }

        /// <summary>可选动作一律"不执行"（放标志这一步不执行），保证只观察状态不污染棋盘。</summary>
        private static ChoiceResult AnswerNo(ChoiceRequest req)
        {
            var res = new ChoiceResult { RequestId = req.RequestId };
            if (req.RequestKind == ChoiceRequest.Kind.ForceChoice && req.OptionUids != null && req.OptionUids.Count > 1)
                res.SelectedUid = req.OptionUids[1];    // 第二个按钮＝「不执行」
            else if (req.OptionUids != null && req.OptionUids.Count > 0) res.SelectedUid = req.OptionUids[0];
            else res.Cancelled = true;
            return res;
        }

        private static CardInstance PutCharacter(Rig rig, string uid, int controller, params string[] subCategories)
        {
            var tmpl = Probe(uid);
            tmpl.SubCategories.Clear();
            foreach (var s in subCategories) tmpl.SubCategories.Add(s);
            return OnField(rig.Game, tmpl, controller, rig.Area);
        }

        private static (CardInstance spell, bool played) Cast(Rig rig, CardInstance target)
        {
            var (spell, ok) = CastNoDrain(rig, target);
            if (ok) Drain(rig.Game);
            return (spell, ok);
        }

        /// <summary>
        /// 打出但**不推进结算**：给"入栈之后、结算之前"要改动目标的用例用。
        /// 事务卡打出只入堆叠（`TurnManager` 仅在双方让过时 `ResolveStackTop`），
        /// 所以这里返回时卡还在 `CardZone.Stack`，可以安全地在中间插入状态改动。
        /// </summary>
        private static (CardInstance spell, bool played) CastNoDrain(Rig rig, CardInstance target)
        {
            var tmpl = Load("XQ008_yindanbaotou");
            var spell = rig.Game.CardManager.CreateCardInstance(tmpl, 1);
            rig.Game.ZoneManager.MoveToHand(spell, 1);
            AdvanceToMyActionStep(rig.Game);
            bool ok = rig.Game.PlayerActionService.PlayCard(1, spell.UID, null, target?.UID);
            return (spell, ok);
        }

        /// <summary>
        /// 【2026-11-11·用户口径「事务卡**执行期间的判据就是结算快照**」】
        ///
        /// 目标在**入栈之后、结算之前**被改写成人类（JC036 初拥那类改写）。子类别授予/撤销
        /// **不调 `BumpVersion`**（`CardInstance` 两处注释明写、2026-08-15 JC030 定案），
        /// 所以它**永远走不到** `IsTargetLost` 的第②段版本号比对，只能由第③段
        /// `TargetValidity.Check` 按**结算那一刻**的有效子类别接住。
        ///
        /// 期望：判 `NotCurrentSubCategory("人类")` 不满足 ⇒ 按丢失跳过 ⇒ 目标不死、事务卡进墓地。
        /// 反向验证：摘掉 `IsTargetLost` 的第③段 ⇒ 本例立刻红（目标被错杀）。
        /// </summary>
        [Scenario("SCN-XQ008-ADMISSION-110A493A9C")]
        public void TestC4_入栈后被改写为人类_结算必须判不合法()
        {
            var rig = NewRig();
            var mage = PutCharacter(rig, "TS_xq008_rewrite", 2, "法师");
            Assert.IsTrue(mage.HasSubCategory("法师") && !mage.HasSubCategory("人类"),
                "前置：出厂是「法师」且不含「人类」（＝非人类，合法目标）");

            var (spell, played) = CastNoDrain(rig, mage);
            Assert.IsTrue(played, "前置：非人类角色可被指定并打出");
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone, "前置：事务卡已入堆叠、尚未结算");

            int v = mage.VersionId;
            mage.CurrentSubCategories.Add("人类");   // 结算前改写：法师 → 法师＋人类
            Assert.AreEqual(v, mage.VersionId,
                "前提：改写子类别**不刷版本号**——否则本用例测到的是第②段，而不是要守的第③段");

            Drain(rig.Game);

            Assert.AreEqual(CardZone.AreaZone, mage.CurrentZone,
                "结算期复检：目标已变成人类 ⇒ 不满足「非人类」⇒ 不得被消灭（以结算快照为判据）");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone,
                "目标丢失 ⇒ 事务卡不结算、直接进墓地");
        }

        /// <summary>
        /// 【2026-11-11·用户口径「目标结算前离场不是按丢失目标处理吗」】—— 是，本用例把它钉住。
        ///
        /// XQ008 指着**吸血鬼**（本来消灭后必须问"是否放势力标志"），但目标在结算前离场（回手）：
        ///   ⇒ `IsTargetLost` 第②段（区域移动 ⇒ 版本号变）判丢失；
        ///   ⇒ 事务卡按丢失处置（**只跳过结算**，卡进墓地、目标留在新区域）；
        ///   ⇒ 消灭动作从未执行 ⇒ `RecordActionOutcome` 不登记 `_lastActionCard`
        ///   ⇒ "若消灭的是吸血鬼"这个从属动作连条件都不成立 ⇒ **不得弹标志**。
        ///
        /// ⚠️ 这条守的是**丢失处置**（卡进墓地、不追溯执行），**不是**"结算被拦下"——
        /// `Destroy` 对不在争夺区的卡本来就无效，所以它挡不住"跳过判定失效"这类回归。
        /// "结算被拦下"那一半见下一条（目标仍在争夺区）。
        /// </summary>
        [Scenario("SCN-XQ008-ADMISSION-396C056DD4")]
        public void TestLostTarget_目标结算前离场_按丢失跳过且不弹标志()
        {
            var rig = NewRig();
            var vamp = PutCharacter(rig, "TS_xq008_lostvamp", 2, "吸血鬼");

            var (spell, played) = CastNoDrain(rig, vamp);
            Assert.IsTrue(played, "前置：吸血鬼（非人类）可被指定并打出");

            rig.Game.ZoneManager.MoveToHand(vamp, 2);   // 结算前离场（活着，只是换区）
            Drain(rig.Game);

            Assert.AreEqual(CardZone.Hand, vamp.CurrentZone,
                "目标已离场 ⇒ 按丢失处理，不得被消灭（丢失只跳过结算，不追溯执行）");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone,
                "目标丢失 ⇒ 事务卡直接进墓地（不是回手、也不是留在堆叠）");
            Assert.IsFalse(HasMarkerPrompt(rig.Probe),
                "消灭动作没有执行 ⇒ 上一条动作没有产出卡 ⇒「若为吸血鬼」条件不成立，不得弹标志");
        }

        /// <summary>
        /// 【丢失目标·结算必须被拦下】目标在结算前**翻面**（正面 → 暗藏）：`SetCovert` 必调 `BumpVersion`
        /// （规则③"翻面即丢失"，正↔反双向），且卡**仍在争夺区**——理论上 `Destroy` 会真的把它杀掉。
        ///
        /// 🔴 **为什么这条不做"摘一层就变红"的反向验证**（已实测，写下来免得下一个人重复踩）：
        /// 同一语义在链路上有**三层守卫**，任一层单独存在就够了——
        ///   ① `TurnManager.IsTargetLost` 第③段 → `TargetValidity.CheckZoneAndFace` 的 `!includeCovert &amp;&amp; IsCovert`；
        ///   ② `EffectEngine.ValidateTargetAtResolve` 的 `target.VersionId != targetVersionId`；
        ///   ③ 同方法末尾的**大类复检**（`MapInstanceToTargetKind(暗藏者)=Covert ≠ Character` ⇒ Lost）。
        /// 实测：摘 ① 的消费点 ⇒ 仍绿；再摘 ② ⇒ 仍绿（③ 接住了）。这是**纵深防御**，不是缺口。
        /// 所以本用例的定位是**最终行为门禁**：将来若有人把这三层整体换掉，这里会红；
        /// 要单独反向验证它，必须三层同时摘。
        /// </summary>
        [Scenario("SCN-XQ008-ADMISSION-81592C3186")]
        public void TestLostTarget_目标结算前翻面_必须拦下结算()
        {
            var rig = NewRig();
            var vamp = PutCharacter(rig, "TS_xq008_flipvamp", 2, "吸血鬼");

            var (spell, played) = CastNoDrain(rig, vamp);
            Assert.IsTrue(played, "前置：吸血鬼（非人类）可被指定并打出");

            vamp.SetCovert(true);   // 结算前翻面：仍留在争夺区，只让版本号失效
            Drain(rig.Game);

            Assert.AreEqual(CardZone.AreaZone, vamp.CurrentZone,
                "翻面即丢失 ⇒ 结算不得执行 ⇒ 角色必须原地留在争夺区（丢链失效的话这里会进墓地）");
            Assert.IsTrue(vamp.IsCovert, "前置：确实是翻成了暗藏（而不是被别的东西改了形态）");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "目标丢失 ⇒ 事务卡直接进墓地");
            Assert.IsFalse(HasMarkerPrompt(rig.Probe), "消灭没有执行 ⇒ 不得弹「是否放置势力标志」");
        }

        /// <summary>C4：目标为**人类**角色时，XQ008 必须打不出（卡文「消灭目标非人类角色」）。</summary>
        [Scenario("SCN-XQ008-ADMISSION-9B37B4B02C")]
        public void TestC4_HumanTargetRejected()
        {
            var rig = NewRig();
            var human = PutCharacter(rig, "TS_xq008_human", 2, "人类", "法师");

            var legal = rig.Game.CardManager.IsLegalPlayTarget(
                rig.Game.CardManager.CreateCardInstance(Load("XQ008_yindanbaotou"), 1), human);
            Assert.IsFalse(legal, "「非人类」筛选：人类角色不可能是合法目标（取目标阶段）");

            var (_, played) = Cast(rig, human);
            Assert.IsFalse(played, "对人类角色打出 XQ008 必须被拒绝（服务端权威复检）");
            Assert.AreEqual(CardZone.AreaZone, human.CurrentZone, "人类角色不应被消灭/移出争夺区");
        }

        /// <summary>C4 正例：非人类角色可被消灭（否则"拒绝人类"可能只是因为整条效果坏了）。</summary>
        [Scenario("SCN-XQ008-ADMISSION-68F4CC4691")]
        public void TestC4_NonHumanDestroyed()
        {
            var rig = NewRig();
            var mage = PutCharacter(rig, "TS_xq008_mage", 2, "法师");   // 不含「人类」＝非人类

            var (_, played) = Cast(rig, mage);
            Assert.IsTrue(played, "非人类角色应能被 XQ008 指定并打出");
            Assert.AreNotEqual(CardZone.AreaZone, mage.CurrentZone, "非人类角色应被消灭（离开争夺区）");
        }

        /// <summary>C5：消灭的**不是**吸血鬼 ⇒ 不得询问"是否放势力标志"。</summary>
        public void TestC5_NoMarkerPromptForNonVampire()
        {
            var rig = NewRig();
            var mage = PutCharacter(rig, "TS_xq008_mage2", 2, "法师");

            var (_, played) = Cast(rig, mage);
            Assert.IsTrue(played, "非人类角色应能被消灭（本用例验证后半段不误触发）");
            Assert.IsFalse(HasMarkerPrompt(rig.Probe), "被消灭的不是吸血鬼 ⇒ 不应弹「是否放置势力标志」");
        }

        /// <summary>C5 正例：消灭**吸血鬼** ⇒ 必须询问"是否放势力标志"（否则负例可能只是整段都不问）。</summary>
        public void TestC5_MarkerPromptForVampire()
        {
            var rig = NewRig();
            var vamp = PutCharacter(rig, "TS_xq008_vamp", 2, "吸血鬼");

            var (_, played) = Cast(rig, vamp);
            Assert.IsTrue(played, "吸血鬼（非人类）应能被消灭");
            Assert.IsTrue(HasMarkerPrompt(rig.Probe), "被消灭的是吸血鬼 ⇒ 必须弹「是否放置势力标志」");
        }

        /// <summary>
        /// C5·残留场景（最贴近用户描述）：**同一局连打两发**——第一发灭吸血鬼（会问放标志），
        /// 第二发灭普通非人类角色（**不得**再问）。`LastActionCardSubCategory` 读的是"上一条动作"的
        /// 死亡快照，如果跨效果残留就会在这里露出来（"非吸血鬼也弹放标志"）。
        /// </summary>
        public void TestC5_SecondShotNoMarkerForNonVampire()
        {
            var rig = NewRig();
            var vamp = PutCharacter(rig, "TS_xq008_vamp2", 2, "吸血鬼");
            var mage = PutCharacter(rig, "TS_xq008_mage3", 2, "法师");

            Assert.IsTrue(Cast(rig, vamp).played, "第一发：吸血鬼应能被消灭");
            Assert.IsTrue(HasMarkerPrompt(rig.Probe), "第一发（吸血鬼）必须问放标志——否则本用例的第二发没有对照意义");

            rig.Probe.Reset();   // 只观察第二发的询问

            Assert.IsTrue(Cast(rig, mage).played, "第二发：非人类角色应能被消灭");
            Assert.IsFalse(HasMarkerPrompt(rig.Probe),
                "第二发消灭的不是吸血鬼 ⇒ 不得弹「是否放置势力标志」（上一条动作的死亡快照不得残留）");
        }

        /// <summary>
        /// C5·残留场景**反向顺序**（教训：状态残留类缺陷只能用**序列**测，单次调用天然打不到）：
        /// 第一发灭普通非人类（**不问**）→ 第二发灭吸血鬼（**必须问**）。
        ///
        /// 与 `TestC5_SecondShotNoMarkerForNonVampire`（吸血鬼→法师）合成一对：
        /// 那条抓"上一次的吸血鬼状态残留到这一次"，这条抓"问过一次之后就不再问 / 判定被首次结果缓存"。
        /// 只测单向序列时，其中一类缺陷永远看不见。
        /// </summary>
        public void TestC5_ReverseOrder_MarkerAppearsOnSecondShot()
        {
            var rig = NewRig();
            var mage = PutCharacter(rig, "TS_xq008_mage4", 2, "法师");
            var vamp = PutCharacter(rig, "TS_xq008_vamp3", 2, "吸血鬼");

            Assert.IsTrue(Cast(rig, mage).played, "第一发：普通非人类应能被消灭");
            Assert.IsFalse(HasMarkerPrompt(rig.Probe), "第一发（法师）不得弹「是否放置势力标志」");

            rig.Probe.Reset();   // 只观察第二发

            Assert.IsTrue(Cast(rig, vamp).played, "第二发：吸血鬼应能被消灭");
            Assert.IsTrue(HasMarkerPrompt(rig.Probe),
                "第二发消灭的是吸血鬼 ⇒ 必须弹「是否放置势力标志」（不得因第一发问过而被缓存掉）");
        }

        private static bool HasMarkerPrompt(ChoiceProbe probe)
        {
            foreach (var r in probe.Records)
                if (r.Kind == ChoiceRequest.Kind.ForceChoice
                    && (r.Prompt ?? "").Contains("PlaceToken", System.StringComparison.Ordinal))
                    return true;
            return false;
        }
    }

    /// <summary>三条缺陷套件共用的装配工具（口径抄 `JCRealCardTableTests.NewRig`，去掉与本批无关的靶子）。</summary>
    internal static class XqLcFixRig
    {
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";

        public static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new DirectStackTriggerView());
            return game;
        }

        public static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(XqDir + fileName + ".tres");
            Assert.IsNotNull(tmpl, $"应能加载真实卡模板 {fileName}");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        public static PlayerCardData Probe(string uid, bool magicDomain = false, int defense = 2,
            CardCategory category = CardCategory.Character, int cost = 0)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = category,
                Defense = defense,
            };
            tmpl.SubCategories.Add("人类");
            if (magicDomain) tmpl.MagicDomains.Add(0);   // `HasMagicDomainIcon` 的判据（印刷 -1 才算没有）
            tmpl._effectsInjected = true;
            return tmpl;
        }

        public static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var inst = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(inst, area, playerId);
            return inst;
        }

        public static void GiveAssets(GameInitializer game, int playerId, int perColor)
        {
            int n = 0;
            foreach (CardColor color in System.Enum.GetValues<CardColor>())
            {
                for (int i = 0; i < perColor; i++)
                {
                    var tmpl = Probe($"TS_xqlc_asset_{playerId}_{n++}", defense: -1, category: CardCategory.Attachment);
                    tmpl.Colors.Add(color);
                    var asset = game.CardManager.CreateCardInstance(tmpl, playerId);
                    game.ZoneManager.MoveToAsset(asset, playerId);
                }
            }
        }

        public static void AdvanceToMyActionStep(GameInitializer game, int playerId = 1, int maxPasses = 160)
        {
            for (int i = 0; i < maxPasses; i++)
            {
                bool ready = (game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionFirst
                              || game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionSecond)
                             && game.TurnManager.PriorityPlayerId == playerId
                             && game.StackManager.IsEmpty;
                if (ready) return;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            }
        }

        public static void Drain(GameInitializer game)
        {
            for (int i = 0; i < 80 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        public sealed class DirectStackTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId, List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                onEnterStack?.Invoke(triggers);
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked) => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<StackEffectInstance> entries) { }
        }

        // ---------- 反射辅助（TurnManager 的回合字段没有公开 setter） ----------

        public static void SetMember(object obj, string name, object value)
        {
            var t = obj.GetType();
            var prop = t.GetProperty(name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance);
            var setter = prop?.GetSetMethod(true);
            if (setter != null) { setter.Invoke(obj, new[] { value }); return; }
            var fld = t.GetField(name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance);
            if (fld != null) { fld.SetValue(obj, value); return; }
            string lower = "_" + char.ToLowerInvariant(name[0]) + name.Substring(1);
            foreach (var cand in new[] { "_" + name, lower, "<" + name + ">k__BackingField" })
            {
                var f2 = t.GetField(cand,
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance);
                if (f2 != null) { f2.SetValue(obj, value); return; }
            }
            throw new System.Exception($"找不到成员 {name} @ {t.Name}");
        }

        public static object GetField(object obj, string name)
        {
            var fld = obj.GetType().GetField(name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance);
            if (fld == null) throw new System.Exception($"找不到字段 {name} @ {obj.GetType().Name}");
            return fld.GetValue(obj);
        }
    }
}
