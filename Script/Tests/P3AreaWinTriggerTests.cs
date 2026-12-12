using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【P3·赢取地区触发（用户口径 2026-10-21）】
    /// 时序：赢取地区触发在**流程第1步**广播（先手获行动权/双方可快速行动）→ 触发入堆叠在赢取条目之上 →
    /// 触发结算 → 第2步 计分 → 第3步 区内卡归位 → 第4步 换新地区。
    ///
    /// 交付（本套件锁定的形态，用户口径 2026-10-21）：
    ///  · 广播点是**赢取地区流程第1步**（"先手玩家获得行动权，双方玩家可以在具有行动权时发动快速行动"）：
    ///    `AreaManager.TryStartAreaWin` 先把 `StackEntry{Kind=AreaWon}` 入栈（其优先权窗口即第1步），
    ///    **随即**广播 `OnAreaWon`；
    ///  · 收集到的"当你赢取本地区时…"触发入堆叠在该条目**之上**（触发需求：赢取地区效果永远在堆叠底部）
    ///    ⇒ **触发先结算**，第1步结算完才进第2步（计分）→ 第3步（卡归位）→ 第4步（换新地区）；
    ///  · 覆盖卡：**JC079 圣婴**（`MoveToZone{自身 → 计分区}`）、**JC120 庄严圣像**（`MoveToZone{自身 → 资产区}`）。
    ///    **没有"兜底去处替代（K3）"**——用户裁定"删掉"，落地只靠触发本身（结算时卡还在场上）。
    /// </summary>
    public class P3AreaWinTriggerTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2, Script.Interfaces.ITriggerView view = null)
        {
            var game = new GameInitializer { DebugSeed = 631 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(view ?? new AbandonTriggerView());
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

        private static PlayerCardData Probe(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 2,
            };
            tmpl.SubCategories.Add("人类");
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>带【势力】的角色探针（用于把某方势力推到"必定赢下势力对抗"）。</summary>
        private static PlayerCardData PowerProbe(string uid, int power)
        {
            var tmpl = Probe(uid);
            tmpl.Power = power;
            return tmpl;
        }

        /// <summary>双方连续让过直到进入目标阶段（与既有套件同款推进方式）。</summary>
        private static void AdvanceTo(GameInitializer game, global::TurnManager.TurnPhase target, int maxPasses = 200)
        {
            for (int i = 0; i < maxPasses && game.TurnManager.CurrentPhase != target; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            return card;
        }

        /// <summary>第 idx 个地区的**地区卡本身**的分值（赢取时该实例也会进计分区，故断言需把它单独扣除）。</summary>
        private static int AreaCardScore(GameInitializer game, int areaIndex)
        {
            var instances = game.AreaManager.GetOrderedAreaInstances();
            return (areaIndex >= 0 && areaIndex < instances.Count) ? (instances[areaIndex]?.Template?.Score ?? 0) : 0;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>给指定玩家把某地区顶到"可赢取"（标记值取足够大，避免依赖地区 RequiredPower 具体值）。</summary>
        private static void MakeWinable(GameInitializer game, string area, int winnerId)
            => game.AreaManager.AddPowerMark(area, winnerId, 30);

        /// <summary>把堆叠推空（双方连续让过 ⇒ 逐条结算）。</summary>
        private static void Drain(GameInitializer game, int max = 24)
        {
            for (int i = 0; i < max && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static int CountAreaWonEntries(GameInitializer game)
        {
            int n = 0;
            foreach (var e in game.StackManager.Entries)
                if (e != null && e.Kind == ResolveKind.AreaWon) n++;
            return n;
        }

        private static int CountTriggerEntries(GameInitializer game)
        {
            int n = 0;
            foreach (var e in game.StackManager.Entries)
                if (e != null && e.Kind == ResolveKind.Trigger) n++;
            return n;
        }

        // ==================== 触发排序视图桩 ====================

        /// <summary>放弃全部触发（一条都不入堆叠）：用于"触发流程同步结束 ⇒ 赢取条目立刻补入栈"。</summary>
        private sealed class AbandonTriggerView : Script.Interfaces.ITriggerView
        {
            public int Opened;
            public int Collected;

            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                Opened++;
                Collected = triggers?.Count ?? 0;
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
        }

        /// <summary>"玩家点『全部入堆叠』并关窗"：触发全部入栈（随后由让过逐条结算）。</summary>
        private sealed class PushAllTriggerView : Script.Interfaces.ITriggerView
        {
            public int Opened;
            public int Collected;

            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                Opened++;
                Collected = triggers?.Count ?? 0;
                onEnterStack?.Invoke(new List<StackEffectInstance>(triggers ?? new List<StackEffectInstance>()));
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
        }

        /// <summary>"玩家还在看排序窗"：**既不推入堆叠、也不关窗** —— 用来观察"赢取条目已挂起、窗口已弹出"的中间态。</summary>
        private sealed class HoldTriggerView : Script.Interfaces.ITriggerView
        {
            public int Opened;
            public int Collected => Pending?.Count ?? _collected;
            private int _collected;
            public List<StackEffectInstance> Pending;
            private System.Action<List<StackEffectInstance>> _onEnterStack;
            private System.Action _onDone;

            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                Opened++;
                _collected = triggers?.Count ?? 0;
                Pending = new List<StackEffectInstance>(triggers ?? new List<StackEffectInstance>());
                _onEnterStack = onEnterStack;
                _onDone = onDone;
            }

            /// <summary>模拟玩家点「全部入堆叠」并关窗。</summary>
            public void Complete()
            {
                var all = Pending == null ? new List<StackEffectInstance>() : new List<StackEffectInstance>(Pending);
                Pending = null;
                _onEnterStack?.Invoke(all);
                _onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
        }

        // ==================== ① 结构：两张卡都是"赢取地区触发"，且落地动作齐全 ====================

        public void TestAreaWinTrigger_结构()
        {
            // 「兜底去处替代（K3）」整体删除（用户口径："现在JC079 / JC120采用了兜底进入分数区的流程，删掉"）
            Assert.IsNull(typeof(EffectData).GetProperty("WinAreaDestination"),
                "`EffectData.WinAreaDestination`（兜底去处替代）必须已删除");
            Assert.IsNull(typeof(EffectEngine).GetMethod("ResolveWinAreaDestination"),
                "`EffectEngine.ResolveWinAreaDestination`（兜底查询入口）必须已删除");

            var cases = new (string file, string id, string verbDest)[]
            {
                ("JC079_shengying", "JC079_A_WinAreaToScorePile", "计分区"),
                ("JC120_zhuangyanshengxiang", "JC120_A_WinAreaToAsset", "资产区"),
            };
            foreach (var (file, id, dest) in cases)
            {
                var tmpl = Load(file);
                Assert.IsNotNull(tmpl, file + " 模板应可加载");
                var e = FindEffect(tmpl, id);
                Assert.IsNotNull(e, file + " 应有赢取地区触发效果 " + id);
                Assert.AreEqual(EffectTiming.OnAreaWon, e.Timing, id + " 时机＝赢取地区触发");
                Assert.IsTrue(e.RequireSourceVersionUnchanged, id + " 结算前须校验来源卡版本号");
                Assert.AreEqual("WinnerIsSelfInSameArea", e.Condition?.Predicate, id + " 条件＝本方赢取本卡所在地区");
                Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[0].Verb, id + " 落地动作＝MoveToZone");
                Assert.AreEqual("自身", e.Actions[0].Args[0], id + " 落地对象＝自身");
                Assert.AreEqual(dest, e.Actions[0].Args[1], id + " 落地目的区＝" + dest);
            }
            Assert.AreEqual(1, Load("JC079_shengying").Score, "卡文『1分值』→ Score=1（数据修正）");
        }

        // ==================== ② 时序：第1步就弹窗，触发在赢取条目之上先结算 ====================

        /// <summary>
        /// 用户口径（2026-10-21）："广播就是在第一步（先手玩家获得行动权，双方玩家可以在具有行动权时发动
        /// 快速行动）这个时候，并且第一步结算完才会进入第二步。"
        /// ⇒ 赢取条目先入栈（**堆叠底部**），随即广播赢取触发；触发入堆叠在该条目**之上** ⇒ 触发先结算，
        ///   之后才走步骤2 计分 / 步骤3 卡归位 / 步骤4 换新地区。
        /// 本用例用"玩家还停在排序窗"的桩视图观察中间态。
        /// </summary>
        public void TestAreaWinTrigger_第1步就弹窗_触发排在赢取条目之上()
        {
            var view = new HoldTriggerView();
            var game = NewGame(view: view);
            string area = Areas(game)[0];
            var baby = OnField(game, Load("JC079_shengying"), 1, area);
            MakeWinable(game, area, 1);
            int scoreBefore = game.PlayerManager.GetScoreTotal(1);
            int areaScore = AreaCardScore(game, 0);   // ⚠ 必须在赢取前取：地区会被换新，槽位0 的分值随之改变

            game.AreaManager.TryStartAreaWin(game.StackManager);   // 真实入口：入栈（第1步）＋ 广播触发

            Assert.AreEqual(1, view.Opened, "『赢取地区触发』窗口应在**第1步**就弹出（不是计分/卡归位之后）");
            Assert.AreEqual(1, view.Collected, "圣婴的赢取触发应被收集（进排序窗）");
            Assert.AreEqual(1, CountAreaWonEntries(game), "『赢取地区』条目已入栈（它就是第1步的优先权窗口）");
            Assert.AreEqual(0, CountTriggerEntries(game), "触发还停在排序窗里，尚未入堆叠");
            Assert.AreEqual(CardZone.AreaZone, baby.CurrentZone, "圣婴仍在争夺区（步骤3 归位还没跑）");
            Assert.AreEqual(scoreBefore, game.PlayerManager.GetScoreTotal(1), "尚未计分（步骤2 还没跑）");
            Assert.AreEqual(area, Areas(game)[0], "地区仍是原地区（步骤4 还没跑）");

            // 玩家点「全部入堆叠」→ 触发入堆叠，排在赢取条目**之上**
            view.Complete();
            Assert.AreEqual(2, game.StackManager.Entries.Count, "堆叠＝『赢取地区』条目 + 触发");
            Assert.AreEqual(ResolveKind.AreaWon, game.StackManager.Entries[0].Kind,
                "『赢取地区』在**堆叠底部**（最先入、最后结算）");
            Assert.AreEqual(1, CountTriggerEntries(game), "触发在赢取条目之上 ⇒ 会先结算");

            // 让过 → 触发先结算（圣婴落地计分区）→ 赢取条目随后结算步骤2~4
            Drain(game);

            Assert.AreEqual(CardZone.ScoreZone, baby.CurrentZone, "触发结算把圣婴置入计分区（此时卡还在场上）");
            Assert.AreEqual(scoreBefore + areaScore + 1, game.PlayerManager.GetScoreTotal(1),
                "触发结算完后赢取流程照常计分（地区卡分 + 圣婴 1 分）");
            Assert.AreEqual(0, CountAreaWonEntries(game), "赢取条目已结算完（无残留）");
        }

        // ==================== ③ 端到端：本方赢取 → 圣婴进计分区、对照卡回库底 ====================

        [Scenario("SCN-JC-ADMIT-079-SCORE")]
        public void TestAreaWinTrigger_本方赢取进计分区()
        {
            var game = NewGame(view: new PushAllTriggerView());
            string area = Areas(game)[0];
            var baby = OnField(game, Load("JC079_shengying"), 1, area);
            var other = OnField(game, Probe("TS_aw_other"), 1, area);
            int scoreBefore = game.PlayerManager.GetScoreTotal(1);
            int deckBefore = game.TurnManager.GetDeckOf(1).Count;
            int areaScore = AreaCardScore(game, 0);

            MakeWinable(game, area, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.ScoreZone, baby.CurrentZone, "圣婴进入计分区（而非牌库底）");
            Assert.AreEqual(scoreBefore + areaScore + 1, game.PlayerManager.GetScoreTotal(1),
                "计分区总分 = 地区卡分 + 圣婴 1 分");
            Assert.AreEqual(CardZone.Deck, other.CurrentZone, "对照：普通角色照常回拥有者牌库底");
            Assert.AreEqual(deckBefore + 1, game.TurnManager.GetDeckOf(1).Count, "对照卡确实进了牌库");
        }

        // ==================== ③-b【2026-10-30 用户实测】JC120 走**真实打出**结附后仍必须触发 ====================
        // 既有用例都是"手工 AttachAndRegister"，绕过了打出链路（ResolveKind.Attachment 的"结附于地区"分支）。
        // 用户实测"JC120 修改后无法触发"，必须先排除"打出路径没把卡正确落到附属区/ZoneDetailId"。

        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var tmpl = new PlayerCardData
                {
                    UID = $"TS_aw_asset_{playerId}_{i}", CardName = $"资产探针{i}", Cost = 0,
                    CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                tmpl.Colors.Add((CardColor)5);
                tmpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(tmpl, playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static void AdvanceToMyActionStep(GameInitializer game, int playerId = 1, int maxPasses = 160)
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

        [Scenario("SCN-JC120-ASSET")]
        public void TestAreaWinTrigger_JC120真实打出结附后本方赢取必须触发()
        {
            var game = NewGame(view: new AbandonTriggerView());
            string area = Areas(game)[0];
            game.TurnManager.PriorityPlayerId = 1;
            GiveAssets(game, 1, 6);

            var statue = game.CardManager.CreateCardInstance(Load("JC120_zhuangyanshengxiang"), 1);
            game.ZoneManager.MoveToHand(statue, 1);

            AdvanceToMyActionStep(game);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, statue.UID, area, null),
                $"打出庄严圣像（结附于地区）：阶段={game.TurnManager.CurrentPhase} 优先权={game.TurnManager.PriorityPlayerId}");
            Drain(game);

            Assert.AreEqual(CardZone.AttachedZone, statue.CurrentZone,
                "打出结算后必须落在**附属区**（否则默认生效区判定不命中 ⇒ 触发永远收集不到）");
            Assert.AreEqual(area, statue.ZoneDetailId, "附属的 ZoneDetailId ＝ 目标地区（条件 WinnerIsSelfInSameArea 的地基）");
            Assert.IsTrue(statue.IsAttached, "必须标记为已结附");

            var view = new HoldTriggerView();
            game.TurnManager.SetTriggerView(view);
            MakeWinable(game, area, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);

            Assert.AreEqual(1, view.Opened, "『赢取地区触发』窗口应弹出");
            Assert.AreEqual(1, view.Collected, "JC120 的赢取触发应被收集（与 JC079 同口径）");

            view.Complete();
            Drain(game);
            Assert.AreEqual(CardZone.AssetZone, statue.CurrentZone, "触发结算把庄严圣像置入资产区");
            Assert.AreEqual(1, statue.ControllerId, "归赢取者（玩家1）");
            Assert.IsFalse(statue.IsCovert, "正面置入");
        }

        // ==================== ③b 用户实测路径：调试命令把附属放到地区上（2026-10-30） ====================

        /// <summary>
        /// 【用户实测复现路径】用 GM 命令 `move 1 &lt;庄严圣像&gt; 1` 把它放到地区上，然后赢取该地区。
        /// 【B-JC120-3】
        ///
        /// 实测日志（`uwpro2026-10-30T12.15.25.log`）里失败的正是这条路径：
        /// <code>
        /// [ArenaOl] 上行 DebugCommand: move 1 inst_95 1
        /// ✅ 庄严圣像（实例UID=inst_95）移动到玩家1的争夺区1 (inst_127)      ← 落到 AreaZone，且**没有**结附关系
        /// [Trigger] ⚠ 庄严圣像 跳过效果 JC120_A_WinAreaToAsset：生效区不匹配
        ///           （声明 Scope=Specified，卡当前区=AreaZone，触发时区=—）  ← 被丢弃，卡随后被归位送回牌库底
        /// </code>
        /// 两处都要守住（缺一不可）：
        ///  · **① 调试命令必须产生合法状态** —— "附属卡移到地区"＝**结附于该地区**（AttachedZone + 地区归属 + IsAttached），
        ///    而不是"一张卡躺在争夺区"。调试命令造出非法状态，会让后续所有判定按非法状态走，排查方向被带偏。
        ///  · **② 生效区判定必须认这条形态**（`IsEffectActiveInZone` 的 `IsAreaAttachmentInArea` 分支）：
        ///    结附于地区的附属即便以 AreaZone 呈现（形态角色/被效果挪动），其 `AttachTarget` 生效区也必须成立。
        /// </summary>
        public void TestAreaWinTrigger_调试命令把附属放到地区后赢取必须触发()
        {
            var game = NewGame(view: new AbandonTriggerView());
            string area = Areas(game)[0];
            game.TurnManager.PriorityPlayerId = 1;

            var statue = game.CardManager.CreateCardInstance(Load("JC120_zhuangyanshengxiang"), 1);
            game.ZoneManager.MoveToHand(statue, 1);

            bool ok = game.PMCommandManager.TryExecuteCommand($"move 1 {statue.UID} 1", out string error);
            Assert.IsTrue(ok, $"调试命令 move 应执行成功：{error}");
            Assert.AreEqual(CardZone.AttachedZone, statue.CurrentZone,
                "附属卡移到地区＝**结附**（AttachedZone），不是普通放置到争夺区");
            Assert.AreEqual(area, statue.ZoneDetailId, "必须记住所结附的地区（条件 WinnerIsSelfInSameArea 的地基）");
            Assert.IsTrue(statue.IsAttached, "必须标记为已结附（否则 `[Z1] 附属卡…不在附属区` 会跳过持续效果注册）");

            var view = new HoldTriggerView();
            game.TurnManager.SetTriggerView(view);
            MakeWinable(game, area, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);

            Assert.AreEqual(1, view.Opened, "『赢取地区触发』窗口应弹出");
            Assert.AreEqual(1, view.Collected, "JC120 的赢取触发必须被收集（用户实测失败点就是这里＝0）");

            view.Complete();
            Drain(game);
            Assert.AreEqual(CardZone.AssetZone, statue.CurrentZone, "触发结算把庄严圣像置入资产区");
            Assert.AreEqual(1, statue.ControllerId, "归赢取者（玩家1）");
        }

        // ==================== ③c 生效区判定：结附地区 ≠ 被随手丢在争夺区 ====================

        /// <summary>
        /// 【纯函数判据】`IsEffectActiveInZone` 对"结附于地区的附属"必须认三种形态，且**不能**放宽成
        /// "只要带地区归属就算结附"——后者会让"未结附却被留在争夺区的附属"白得生效区。
        ///
        /// 三种形态（本项目里都真实存在）：
        ///  ① **正常结附**：`AttachedZone` + `ZoneDetailId=地区`（`AttachAndRegister(card, null, areaUid)` 的产物）；
        ///  ② **形态角色 / 被效果挪进争夺区**：`AreaZone` 但 `IsAttached=true`（`IsFormCharacterInArea`，JC027 那条）；
        ///  ③ **不许生效**：`AreaZone` + 带 `ZoneDetailId` 但 `IsAttached=false`
        ///     —— 这正是用户实测那次调试命令 `move` 造出来的非法状态（`JC020Tests.TestJC020_T3` 也钉着同一条）。
        ///
        /// 为什么要单独立这条：上一条用例走完整链路，红了不容易分辨是"命令没结附"还是"判定放宽错了"。
        /// 2026-10-30 曾把 ③ 判成生效（想让 debug 出的状态也能触发），被 `JC020_T3` 当场拦下 ⇒ 收回，
        /// 改在命令侧修（附属卡移到地区＝结附）。这条把三态一起钉住，防止有人再把 ③ 放宽回去。
        /// </summary>
        public void TestAreaWinTrigger_结附地区的附属只有真的还在结附态才生效()
        {
            var tmpl = Load("JC120_zhuangyanshengxiang");
            Assert.IsNotNull(tmpl, "JC120 应可加载");
            var e = tmpl.EffectDataList[0];
            var inst = new CardInstance(tmpl, "TS_jc120_zone");
            inst.OwnerId = 1;
            inst.ControllerId = 1;
            inst.ZoneDetailId = "area_x";

            inst.CurrentZone = CardZone.AttachedZone;
            inst.IsAttached = true;
            Assert.IsTrue(EffectEngine.IsEffectActiveInZone(e, inst), "① 正常结附（AttachedZone）必须生效");

            inst.CurrentZone = CardZone.AreaZone;   // 形态角色 / 被效果挪进争夺区
            Assert.IsTrue(EffectEngine.IsEffectActiveInZone(e, inst),
                "② 已结附却以争夺区形态存在时，结附类效果必须继续生效（否则变形后连自己的效果都用不了）");

            inst.IsAttached = false;                // 用户实测那次 `move` 造出来的状态
            Assert.IsFalse(EffectEngine.IsEffectActiveInZone(e, inst),
                "③ 未结附的附属被留在争夺区 ⇒ 不生效（Z1/Z4 严格口径；调试命令必须自己建结附关系）");
        }

        // ==================== ④ 对照：敌方赢取该地区 → 圣婴回其拥有者牌库底 ====================

        [Scenario("SCN-JC-ADMIT-079-SCORE")]
        public void TestAreaWinTrigger_敌方赢取时回库底()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var baby = OnField(game, Load("JC079_shengying"), 1, area);
            int scoreBefore = game.PlayerManager.GetScoreTotal(2);
            int areaScore = AreaCardScore(game, 0);

            MakeWinable(game, area, 2);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.Deck, baby.CurrentZone, "敌方赢取 → 圣婴回拥有者牌库底（条件不成立，不结算）");
            Assert.AreEqual(scoreBefore + areaScore, game.PlayerManager.GetScoreTotal(2),
                "P2 计分区只多了地区卡本身的分，没有圣婴那 1 分");
        }

        // ==================== ⑤ 圣婴不在该地区 → 不参与该次赢取 ====================

        public void TestAreaWinTrigger_不在该地区则不参与()
        {
            var game = NewGame();
            var areas = Areas(game);
            var baby = OnField(game, Load("JC079_shengying"), 1, areas[1]);   // 圣婴在地区2
            int scoreBefore = game.PlayerManager.GetScoreTotal(1);
            int areaScore = AreaCardScore(game, 0);

            MakeWinable(game, areas[0], 1);   // 赢取地区1
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.AreaZone, baby.CurrentZone, "圣婴仍在地区2，未被打扰");
            Assert.AreEqual(scoreBefore + areaScore, game.PlayerManager.GetScoreTotal(1),
                "地区1 的赢取未带动圣婴计分（只有地区卡的分）");
        }

        // ==================== ⑥ 结算前版本号已变 → 不结算（`RequireSourceVersionUnchanged`） ====================
        [Scenario("SCN-JC-ADMIT-079-SCORE")]
        public void TestAreaWinTrigger_版本号变化则不结算()
        {
            var view = new HoldTriggerView();
            var game = NewGame(view: view);
            string area = Areas(game)[0];
            var baby = OnField(game, Load("JC079_shengying"), 1, area);
            MakeWinable(game, area, 1);
            int scoreBefore = game.PlayerManager.GetScoreTotal(1);
            int areaScore = AreaCardScore(game, 0);   // 赢取前快照（地区会被换新）

            game.AreaManager.TryStartAreaWin(game.StackManager);
            view.Complete();                       // 触发入栈（尚未结算）

            // 入栈后、结算前，来源卡状态变化（离场 → 版本号 +1）
            game.ZoneManager.MoveToHand(baby, 1);
            int versionNow = baby.VersionId;

            Drain(game);

            Assert.AreEqual(CardZone.Hand, baby.CurrentZone,
                "来源卡版本号已变 ⇒ 触发**跳过结算**（未被拉进计分区）");
            Assert.AreEqual(versionNow, baby.VersionId, "跳过结算 ⇒ 卡状态不再被触发改写");
            Assert.AreEqual(scoreBefore + areaScore, game.PlayerManager.GetScoreTotal(1),
                "未结算 ⇒ 没有圣婴那 1 分（只有地区卡的分）");
        }

        // ==================== ⑦ 真实生产路径：势力对抗达标（堆叠为空）→ 广播赢取触发 ====================

        /// <summary>
        /// 用户口径（2026-10-21）："堆叠为空的时候一方玩家势力超过赢取地区所需势力 → 赢取触发流程；
        /// 也就是说堆叠为空并且势力超过赢取地区所需势力就可以广播效果可以触发了，和赢取地区的广播时机是一致的。"
        /// 本用例**不直接调 `TryStartAreaWin`**，而是走真实链路：
        /// 阶段推进到该地区的势力步骤 → 结算势力对抗（加势力标志）→ 收尾检查（堆叠为空 ∧ 达标）→
        /// 赢取条目入栈 ＋ 立刻广播 `OnAreaWon` → 触发窗 → 触发先结算 → 才走计分/卡归位。
        /// </summary>
        public void TestAreaWinTrigger_真实势力对抗路径()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);
            string area = Areas(game)[0];
            var baby = OnField(game, Load("JC079_shengying"), 1, area);
            OnField(game, PowerProbe("TS_real_power", 9), 1, area);   // 势力 9 ⇒ 势力对抗必胜且远超所需

            // 推进到"地区1 势力对抗"：进入该步骤时即结算势力对抗 → 加标记 → 收尾检查
            AdvanceTo(game, global::TurnManager.TurnPhase.CombatPower);

            Assert.AreEqual(1, view.Opened,
                "势力超越所需且堆叠为空 ⇒ 应立刻广播赢取触发（与赢取地区同一时机），不是计分/归位之后");
            Assert.AreEqual(1, view.Collected, "圣婴的赢取触发应被收集");
            Assert.AreEqual(CardZone.AreaZone, baby.CurrentZone, "触发结算前圣婴仍在争夺区（还没走赢取流程）");

            // 触发入堆叠 → 让过结算：触发先落地，再走赢取条目（计分/卡归位/换新地区）
            Drain(game);

            Assert.AreEqual(CardZone.ScoreZone, baby.CurrentZone,
                "真实路径：触发先结算把圣婴置入计分区（而非被卡归位送回牌库底）");
        }

        // ==================== ⑧ 用户给的复现口径：PM 命令 `power 1 1 4` ====================

        /// <summary>
        /// 用户口径："可以用 power 1 1 4 的 PM 命令"。`ExecutePower` 的顺序＝
        /// `AddPowerMark`（标记达标）→ `AreaManager.TryStartAreaWin`（堆叠为空 ⇒ 赢取条目入栈 ＋ 广播赢取触发）。
        /// 本用例直接走这条命令，锁定"标记一达标就广播触发、触发先结算"。
        /// </summary>
        public void TestAreaWinTrigger_PM命令power达标即广播触发()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);
            string area = Areas(game)[0];
            var baby = OnField(game, Load("JC079_shengying"), 1, area);

            // 达标值必须读**本地区自己**的 `RequiredPower`：地区牌堆按 DebugSeed 洗牌，
            // 不同地区要求的势力值不同（写死 4 在种子扫描里会因抽到高门槛地区而不达标 ⇒ 假红）。
            int req = game.AreaManager.GetAreaInstance(area)?.AreaTemplate?.RequiredPower ?? 3;
            game.PMCommandManager.ExecuteCommand($"power 1 1 {req}");   // 玩家1 / 地区1 / 恰好达标

            Assert.AreEqual(1, view.Opened, "`power` 标记达标（堆叠为空）⇒ 立刻广播赢取触发并弹排序窗");
            Assert.AreEqual(1, view.Collected, "圣婴的赢取触发被收集");

            Drain(game);
            Assert.AreEqual(CardZone.ScoreZone, baby.CurrentZone,
                "`power` 达标后的赢取流程：触发先结算 → 圣婴进计分区");
        }

        // ==================== ⑨ JC120：结附于地区时的"控制者"归属 ====================

        /// <summary>
        /// JC120 是**结附于地区**的附属：卡文的"你的资产区"＝**它的控制者**的资产区（不是"获胜者"、也不是
        /// "拥有者"、更不是写死的玩家1）。本用例确认控制者在"结附于地区"这种没有宿主的情况下仍然有效，
        /// 且落地目标是**控制者**的资产区。
        /// </summary>
        /// 【B-JC120-1】用户报障「变持续了」——必须走 `OnAreaWon` 触发（不是持续效果）的回归锚点。
        /// 【B-JC120-2】同一条问题在云文档里登记了两行，编号只增不改，故两个编号都挂在这里。
        public void TestAreaWinTrigger_JC120结附地区后落地到控制者资产区()
        {
            var game = NewGame(view: new PushAllTriggerView());
            string area = Areas(game)[0];

            // P2 打出的庄严圣像结附到该地区（真实入口：ZoneManager.AttachAndRegister，与打出结算同一处）
            var statue = game.CardManager.CreateCardInstance(Load("JC120_zhuangyanshengxiang"), 2);
            game.ZoneManager.AttachAndRegister(statue, null, area);
            Assert.AreEqual(CardZone.AttachedZone, statue.CurrentZone, "前置：附属在场（附属区）");
            Assert.AreEqual(2, statue.ControllerId, "结附于地区后控制者仍是打出它的玩家2（不能退化成 0/1）");
            Assert.AreEqual(2, statue.OwnerId, "拥有者＝打出它的玩家2");

            MakeWinable(game, area, 2);            // P2 赢取本地区 ⇒ 满足"你赢取本地区"
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.AssetZone, statue.CurrentZone, "触发落地 → 资产区");
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.AssetZone, 2).Contains(statue),
                "必须进入**控制者（玩家2）**的资产区");
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count,
                "不能进入另一方（玩家1）的资产区");
            Assert.AreEqual(2, statue.OwnerId, "拥有者不变（仍是玩家2）");
        }

        /// <summary>敌方（非控制者）赢取该地区 → 条件不成立 → 庄严圣像照常回拥有者牌库底。</summary>
        [Scenario("SCN-JC120-ASSET")]
        public void TestAreaWinTrigger_JC120敌方赢取不落地()
        {
            var game = NewGame(view: new PushAllTriggerView());
            string area = Areas(game)[0];

            var statue = game.CardManager.CreateCardInstance(Load("JC120_zhuangyanshengxiang"), 1);
            game.ZoneManager.AttachAndRegister(statue, null, area);
            Assert.AreEqual(1, statue.ControllerId, "前置：控制者＝玩家1");

            MakeWinable(game, area, 2);            // 由玩家2 赢取
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.Deck, statue.CurrentZone, "非控制者赢取 ⇒ 触发不成立，庄严圣像回拥有者牌库底");
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count, "玩家1 资产区没有它");
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.AssetZone, 2).Count, "玩家2 资产区也没有它");
        }

        // ==================== ⑩ 控制者缺省（ControllerId==0）时不得被改写/落错一方 ====================

        /// <summary>
        /// 【用户实测·JC120 落进错误资产区】根因＝`ZoneManager.AttachAndRegister` 里
        /// `att.ControllerId == 0 ? 1 : att.ControllerId`：把"控制者缺省"硬编码成**玩家1** ⇒
        /// 玩家2 的庄严圣像被改成玩家1的附属，之后"你的资产区"就落到了**玩家1**的资产区。
        /// 修法＝结附时统一用 `EffectiveControllerId`（控制者 → 拥有者）。
        /// </summary>
        public void TestAreaWinTrigger_控制者缺省时结附不改写控制者()
        {
            var game = NewGame(view: new PushAllTriggerView());
            string area = Areas(game)[0];

            var statue = game.CardManager.CreateCardInstance(Load("JC120_zhuangyanshengxiang"), 2);
            statue.ControllerId = 0;                       // 模拟"控制者缺省"的实例（如由牌库/墓地被结附）
            Assert.AreEqual(2, statue.EffectiveControllerId, "有效控制者回落到拥有者（玩家2）");

            game.ZoneManager.AttachAndRegister(statue, null, area);
            Assert.AreEqual(2, statue.ControllerId,
                "结附**不得**把控制者改写成玩家1（旧实现 `? 1` 的锅）");

            MakeWinable(game, area, 2);                    // P2 赢取
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.AssetZone, statue.CurrentZone, "触发落地 → 资产区");
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.AssetZone, 2).Contains(statue),
                "进入**拥有者/控制者（玩家2）**的资产区，而不是玩家1的");
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count,
                "玩家1 资产区不得出现它");
        }

        /// <summary>控制者缺省时谓词仍按"有效控制者"判定：本方赢取成立、敌方赢取不成立。</summary>
        public void TestAreaWinTrigger_控制者缺省时谓词按拥有者判定()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var statue = game.CardManager.CreateCardInstance(Load("JC120_zhuangyanshengxiang"), 2);
            statue.ControllerId = 0;
            game.ZoneManager.AttachAndRegister(statue, null, area);

            Assert.IsTrue(EffectEngine.Instance.EvaluateCondition("WinnerIsSelfInSameArea", statue, statue, statue,
                triggeringPlayerId: 2, triggeringAreaId: area), "拥有者2 赢取 → 条件成立");
            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition("WinnerIsSelfInSameArea", statue, statue, statue,
                triggeringPlayerId: 1, triggeringAreaId: area), "玩家1 赢取 → 条件不成立");
        }
    }
}
