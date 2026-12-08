using System.Collections.Generic;
using System.IO;
using Script.Data.Cards;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【6-1·2026-11-08】赢取地区后「区内卡归牌库底」的**顺序由拥有者决定**。
    ///
    /// 规则依据：`文档/需求与规则/赢取地区流程.txt` 第 3 步原文——
    /// "将所有原本位于该地区的角色和附属牌置于其所属玩家的牌库底（**这些牌的顺序由其拥有者决定**）"。
    /// 此前实现按"场上顺序"直接归底（`AreaManager` 里的 `TODO UI`），本套件锁住补齐后的语义。
    ///
    /// 锁的六件事：
    ///  ① 顺序按回包落地，且**左→右 ＝ 底组内从顶到底**（先处理的更靠近牌库顶）；
    ///  ② 双方各收**自己**那一包候选（对手的卡一张都不下发）；
    ///  ③ 带「撤回」的卡回 OWNER 手牌、**不进候选**；
    ///  ④ 某方只有 0/1 张 ⇒ 不弹窗、不发请求（服务端直接按原序）；
    ///  ⑤ 超时/取消/非法回包 ⇒ **按场上原序**（fail-open，不能丢牌）；
    ///  ⑥ 源码契约：`EnterAreaWonMode` 的 body **不得跨 await**（跨了就==等待期间所有移动都按"回库底"处理）。
    /// </summary>
    public class DeckBottomOrderTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer NewGame(int areas = 3)
        {
            var game = new GameInitializer { DebugSeed = 631 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static string FirstArea(GameInitializer game) => game.AreaManager.GetOrderedAreaUids()[0];

        private static PlayerCardData Probe(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 1,
                CategoryFlag = CardCategory.Character,
                Defense = 2,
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

        /// <summary>门内"能被排序"的探针（角色）。</summary>
        private static CardInstance Field(GameInitializer game, string uid, int playerId, string area)
            => OnField(game, Probe(uid), playerId, area);

        /// <summary>牌库列表末尾（＝牌库底）倒数第 k 张（k=1 是最底）。</summary>
        private static CardInstance DeckBottom(GameInitializer game, int playerId, int kFromBottom)
        {
            var deck = game.ZoneManager.GetZoneCards(CardZone.Deck, playerId);
            int idx = deck.Count - kFromBottom;
            return idx >= 0 && idx < deck.Count ? deck[idx] : null;
        }

        /// <summary>录制并按用例作答的假网关（同步回包 ⇒ 整条挂起流程在调用点就已完成）。</summary>
        private sealed class RecordingGateway : Script.Net.IInputGateway
        {
            public readonly List<Script.Net.ChoiceRequest> Requests = new();
            public System.Action<Script.Net.ChoiceRequest, Script.Net.ChoiceResult> Answer;

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(
                int playerId, Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                Answer?.Invoke(req, r);
                return System.Threading.Tasks.Task.FromResult(r);
            }

            public Script.Net.ChoiceRequest RequestOf(int playerId)
            {
                foreach (var r in Requests) if (r.PlayerId == playerId) return r;
                return null;
            }
        }

        // ==================== ① 顺序按回包落地 ====================

        /// <summary>
        /// 三张同属 P1 的卡，玩家排成 c→a→b：**最左边的 c 应最靠近牌库顶**（底组内第一张），
        /// b 落到最底（下一次最晚摸到）。这条是 6-1 的**核心语义**，反了就等于玩家排的完全无效。
        /// </summary>
        public void Test顺序按回包落地且左到右即顶到底()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var a = Field(game, "DBO_seq_a", 1, area);
            var b = Field(game, "DBO_seq_b", 1, area);
            var c = Field(game, "DBO_seq_c", 1, area);

            var gw = TestGateway.InstallAny(game, new RecordingGateway());
            gw.Answer = (req, r) =>
            {
                if (req.PlayerId != 1) { r.Cancelled = true; return; }
                r.SelectedUids.Add(c.UID);
                r.SelectedUids.Add(a.UID);
                r.SelectedUids.Add(b.UID);
            };

            bool deferred = game.AreaManager.TryDeferResolveAreaWonForOrdering(area, 1, null);
            Assert.IsTrue(deferred, "3 张同属一方 ⇒ 必须询问（返回 true ＝ 已挂起）");

            Assert.AreEqual(c.UID, DeckBottom(game, 1, 3)?.UID, "最左边（c）应是底组第一张 ⇒ 更靠近牌库顶");
            Assert.AreEqual(a.UID, DeckBottom(game, 1, 2)?.UID, "中间（a）应在 c 之下");
            Assert.AreEqual(b.UID, DeckBottom(game, 1, 1)?.UID, "最右边（b）在最底 ⇒ 最晚摸到");

            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, area).Count,
                "三张都必须离开争夺区（顺序问题不能变成'卡还留在场上'）");
        }

        // ==================== ② 双方隔离 ====================

        /// <summary>
        /// P1 两张、P2 两张 ⇒ 下发**两包**，每包只含各自拥有的卡。
        /// 违反后的症状：玩家的排序窗里出现对手的卡（信息泄露），或对手那张被按本方顺序塞进本方牌库。
        /// </summary>
        public void Test双方各收自己那一包()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var p1a = Field(game, "DBO_iso_p1a", 1, area);
            var p1b = Field(game, "DBO_iso_p1b", 1, area);
            var p2a = Field(game, "DBO_iso_p2a", 2, area);
            var p2b = Field(game, "DBO_iso_p2b", 2, area);

            var gw = TestGateway.InstallAny(game, new RecordingGateway());
            gw.Answer = (req, r) =>
            {
                // 谁问就按服务端给的默认顺序原样回（等价"玩家没改动就点确定"）
                if (req.OptionUids != null) foreach (var u in req.OptionUids) r.SelectedUids.Add(u);
            };

            bool deferred = game.AreaManager.TryDeferResolveAreaWonForOrdering(area, 1, null);
            Assert.IsTrue(deferred, "双方各 ≥2 张 ⇒ 必须询问");

            var r1 = gw.RequestOf(1);
            var r2 = gw.RequestOf(2);
            Assert.IsNotNull(r1, "P1 必须收到自己的那一包");
            Assert.IsNotNull(r2, "P2 必须收到自己的那一包");

            Assert.AreEqual(2, r1.OptionUids.Count, "P1 的候选只能是他的 2 张");
            Assert.IsTrue(r1.OptionUids.Contains(p1a.UID) && r1.OptionUids.Contains(p1b.UID),
                "P1 的候选必须含 p1a/p1b");
            Assert.IsFalse(r1.OptionUids.Contains(p2a.UID) || r1.OptionUids.Contains(p2b.UID),
                "🔴 P1 的候选**不得**出现对手的卡（信息隔离）");

            Assert.AreEqual(2, r2.OptionUids.Count, "P2 的候选只能是他的 2 张");
            Assert.IsFalse(r2.OptionUids.Contains(p1a.UID) || r2.OptionUids.Contains(p1b.UID),
                "🔴 P2 的候选**不得**出现对手的卡");

            Assert.AreEqual("dbo_" + area, r1.OrderContextId?.Substring(0, 4 + area.Length),
                "双方两包共用同一个 OrderContextId（客户端据此归到同一次地区赢取）");
        }

        // ==================== ③ 撤回卡不入序 ====================

        /// <summary>带「撤回」的卡回 OWNER 手牌、**不进候选**（规则：回手牌而不是回卡组）。</summary>
        [Scenario("SCN-WM002-BOUNDARY-2743A8D60D")]
        public void Test撤回卡回手牌且不进候选()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var w1 = Field(game, "DBO_wd_1", 1, area);
            var w2 = Field(game, "DBO_wd_2", 1, area);
            var wd = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM002_lianhuiguanchayuan"), 1);
            game.ZoneManager.MoveToArea(wd, area, 1);
            JzWmFixture.Settle(game);
            Assert.IsTrue(wd.HasActiveKeyword("撤回"), "前置：撤回关键字必须生效（否则本用例测的是别的东西）");

            var gw = TestGateway.InstallAny(game, new RecordingGateway());
            gw.Answer = (req, r) =>
            {
                if (req.OptionUids != null) foreach (var u in req.OptionUids) r.SelectedUids.Add(u);
            };

            bool deferred = game.AreaManager.TryDeferResolveAreaWonForOrdering(area, 1, null);
            Assert.IsTrue(deferred, "w1/w2 两张 ⇒ 要问");

            var req1 = gw.RequestOf(1);
            Assert.IsFalse(req1.OptionUids.Contains(wd.UID), "🔴 带撤回的卡不得进排序候选");
            Assert.AreEqual(2, req1.OptionUids.Count, "候选只应有 w1/w2");

            Assert.AreEqual(CardZone.Hand, wd.CurrentZone, "带撤回 ⇒ 回 OWNER 手牌");
            Assert.AreEqual(1, wd.OwnerId, "回的是 OWNER（不是控制者）");
        }

        // ==================== ④ 0/1 张不询问 ====================

        /// <summary>某方只有 1 张 ⇒ 不弹窗（"选顺序"对单张没有意义，弹窗只会白等 60 秒超时）。</summary>
        public void Test单张不弹窗也不发请求()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var only = Field(game, "DBO_one_1", 1, area);

            var gw = TestGateway.InstallAny(game, new RecordingGateway());
            gw.Answer = (req, r) => r.Cancelled = true;

            bool deferred = game.AreaManager.TryDeferResolveAreaWonForOrdering(area, 1, null);
            Assert.IsFalse(deferred, "只有 1 张 ⇒ 不得挂起（返回 false，调用方同步结算）");
            Assert.AreEqual(0, gw.Requests.Count, "1 张时一个请求都不该发出去");

            // 返回 false 只代表"不问"；此时**调用方**（`TurnManager.ResolveEntry`）照旧同步跑 ResolveAreaWon
            game.AreaManager.ResolveAreaWon(area, 1);
            Assert.AreEqual(only.UID, DeckBottom(game, 1, 1)?.UID, "同步路径也必须把它归到牌库底");
        }

        /// <summary>区内空 ⇒ 同样不询问、不炸。</summary>
        public void Test空区不询问()
        {
            var game = NewGame();
            var area = FirstArea(game);

            var gw = TestGateway.InstallAny(game, new RecordingGateway());
            bool deferred = game.AreaManager.TryDeferResolveAreaWonForOrdering(area, 1, null);
            Assert.IsFalse(deferred, "空区不得挂起");
            Assert.AreEqual(0, gw.Requests.Count, "空区不得发请求");
        }

        // ==================== ⑤ 取消/非法回包 ====================

        /// <summary>
        /// 玩家点「按原顺序」/超时 ⇒ 按**场上原序**归底。
        /// 且不能丢牌：三张必须都在牌库底（漏一张就是"结算吃牌"）。
        /// </summary>
        public void Test取消时按场上原序且不丢牌()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var a = Field(game, "DBO_cn_a", 1, area);
            var b = Field(game, "DBO_cn_b", 1, area);
            var c = Field(game, "DBO_cn_c", 1, area);

            var gw = TestGateway.InstallAny(game, new RecordingGateway());
            gw.Answer = (req, r) => r.Cancelled = true;   // 取消/超时

            bool deferred = game.AreaManager.TryDeferResolveAreaWonForOrdering(area, 1, null);
            Assert.IsTrue(deferred, "3 张 ⇒ 要问（问了但玩家取消）");

            Assert.AreEqual(a.UID, DeckBottom(game, 1, 3)?.UID, "取消 ⇒ 按场上原序：a 仍是最靠顶的那张");
            Assert.AreEqual(b.UID, DeckBottom(game, 1, 2)?.UID, "取消 ⇒ b 第二");
            Assert.AreEqual(c.UID, DeckBottom(game, 1, 1)?.UID, "取消 ⇒ c 在最底");
        }

        /// <summary>
        /// 回包里混进**不属于本组**的 UID（越权/过期）：一律忽略，剩下按原序补齐 —— 不能因为一条脏数据就少放一张。
        /// </summary>
        public void Test回包含非法UID时忽略并按原序补齐()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var a = Field(game, "DBO_bad_a", 1, area);
            var b = Field(game, "DBO_bad_b", 1, area);

            var gw = TestGateway.InstallAny(game, new RecordingGateway());
            gw.Answer = (req, r) =>
            {
                r.SelectedUids.Add("不存在的UID");
                r.SelectedUids.Add(b.UID);   // 合法：把 b 提到最前
            };

            bool deferred = game.AreaManager.TryDeferResolveAreaWonForOrdering(area, 1, null);
            Assert.IsTrue(deferred, "2 张 ⇒ 要问");

            Assert.AreEqual(b.UID, DeckBottom(game, 1, 2)?.UID, "合法的 b 按回包排到前面");
            Assert.AreEqual(a.UID, DeckBottom(game, 1, 1)?.UID, "未回包的 a 必须被补齐到末尾（不能丢）");
        }

        // ==================== ⑥ 源码契约 ====================

        private static readonly string[] CommentPrefixes = { "//", "/*", "*", "*/" };

        /// <summary>剔除整行注释（`Contains("await")` 会命中注释，把代码注释掉就假绿）。</summary>
        private static string StripCommentLines(string[] lines, int from, int to)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = from; i < to && i < lines.Length; i++)
            {
                string t = lines[i].TrimStart();
                bool comment = false;
                foreach (var p in CommentPrefixes)
                    if (t.StartsWith(p, System.StringComparison.Ordinal)) { comment = true; break; }
                if (!comment) sb.AppendLine(lines[i]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 按签名片段取方法体（到**同级缩进**的 `}` 为止），已剔整行注释。找不到返回空串。
        /// 缩进量按签名行自动推断：`ArenaOl` 的方法在 8 空格、`AreaManager` 在 4 空格。
        /// </summary>
        private static string MethodBody(string relPath, string signatureFragment)
        {
            string src = ReadSource(relPath);
            if (src == null) return string.Empty;
            var lines = src.Replace("\r\n", "\n").Split('\n');
            int start = -1;
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Contains(signatureFragment, System.StringComparison.Ordinal)) { start = i; break; }
            if (start < 0) return string.Empty;

            int indent = 0;
            while (indent < lines[start].Length && lines[start][indent] == ' ') indent++;
            string close = new string(' ', indent) + "}";
            int end = lines.Length;
            for (int i = start + 1; i < lines.Length; i++)
                if (lines[i] == close) { end = i; break; }
            return StripCommentLines(lines, start, end);
        }

        private static string ReadSource(string relPath)
        {
            string abs = global::Godot.ProjectSettings.GlobalizePath("res://" + relPath);
            try
            {
                return File.Exists(abs) ? File.ReadAllText(abs) : null;
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 🔴 **6-1 最关键的一条**：`SendAreaCardsAway` 的 body 在 `EnterAreaWonMode` 的 `try/finally` 里，
        /// `DetachMode` 是**跨卡操作的全局开关**。一旦 body 里出现 `await`，等待玩家选顺序的几十秒内
        /// 任何别的移动（弃牌/封印/伤害致死）都会按"回牌库底"处理 —— 附属会整批错进牌库底而不是墓地。
        /// 所以顺序**必须先问好再进 body**（`TryDeferResolveAreaWonForOrdering` 只负责问）。
        /// </summary>
        public void Test源码契约_归位body内不得出现await()
        {
            string src = ReadSource("Script/Manager/AreaManager.cs");
            Assert.IsNotNull(src, "读不到 AreaManager.cs（路径变了就更新本用例）");

            var lines = src.Replace("\r\n", "\n").Split('\n');
            int start = -1;
            for (int i = 0; i < lines.Length; i++)
                // 只认方法名 + 参数（**不写死 `private void`**：改成 `async Task` 时还要能定位到，
                // 否则"改成异步"会让本用例红在"找不到方法"，而不是红在真正的 await 上）
                if (lines[i].Contains("SendAreaCardsAway(string areaUid", System.StringComparison.Ordinal)) { start = i; break; }
            Assert.IsTrue(start >= 0, "找不到 SendAreaCardsAway 方法（改名了就更新本用例）");

            // 方法体到下一个同级 "    }" 为止（该方法是 private void，缩进固定 4 空格）
            int end = start;
            for (int i = start + 1; i < lines.Length; i++)
            {
                if (lines[i] == "    }") { end = i; break; }
            }
            Assert.IsTrue(end > start, "截取 SendAreaCardsAway 方法体失败");

            string body = StripCommentLines(lines, start, end);
            Assert.IsFalse(body.Contains("await", System.StringComparison.Ordinal),
                "🔴 SendAreaCardsAway 的方法体里出现了 await：await 会跨 EnterAreaWonMode 的 try/finally，"
                + "等待期间的任何移动都会按『回牌库底』处理（附属整批错进牌库底而不是墓地）");
            Assert.IsTrue(body.Contains("EnterAreaWonMode", System.StringComparison.Ordinal),
                "前置：该方法必须仍然走 EnterAreaWonMode（否则本用例的前提变了）");
        }

        /// <summary>
        /// 源码契约：服务端**只按 owner 分组**下发候选 —— 归属必须读 `OwnerId`，
        /// 不能读 `ControllerId`（夺控只改控制者；用错会按控制者分组，对手的卡被塞进本方牌库）。
        /// </summary>
        public void Test源码契约_候选按OwnerId分组()
        {
            string src = ReadSource("Script/Manager/AreaManager.cs");
            Assert.IsNotNull(src, "读不到 AreaManager.cs");

            var lines = src.Replace("\r\n", "\n").Split('\n');
            int start = -1;
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Contains("CollectAwayUnits(string areaUid", System.StringComparison.Ordinal)) { start = i; break; }
            Assert.IsTrue(start >= 0, "找不到 CollectAwayUnits（改名了就更新本用例）");

            int end = start;
            for (int i = start + 1; i < lines.Length; i++)
                if (lines[i] == "    }") { end = i; break; }
            Assert.IsTrue(end > start, "截取 CollectAwayUnits 失败");

            string body = StripCommentLines(lines, start, end);
            Assert.IsTrue(body.Contains("Owner = card.OwnerId", System.StringComparison.Ordinal),
                "🔴 顶层卡必须按 OwnerId 分组（`Owner = card.OwnerId`）");
            Assert.IsTrue(body.Contains("Owner = att.OwnerId", System.StringComparison.Ordinal),
                "🔴 挂地区的附属必须按 OwnerId 分组（`Owner = att.OwnerId`）");
            Assert.IsFalse(body.Contains("Owner = card.ControllerId", System.StringComparison.Ordinal),
                "🔴 不得按 ControllerId 分组：夺控只改控制者，按它分组会把对手的卡塞进本方牌库");
        }

        // ==================== ⑦ 2026-11-08 真机故障：选完顺序后整局不推进 ====================

        private static int CountAreaWon(GameInitializer game)
        {
            int n = 0;
            var entries = game.StackManager?.Entries;
            if (entries != null)
                foreach (var e in entries)
                    if (e != null && e.Kind == ResolveKind.AreaWon) n++;
            return n;
        }

        /// <summary>把堆叠推空（双方连续让过 ⇒ 逐条结算）。</summary>
        private static void Drain(GameInitializer game, int max = 24)
        {
            for (int i = 0; i < max && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>
        /// 🔴 **2026-11-08 真机故障守门**：双方各自在归位顺序窗里选完 → 游戏完全没有推进
        /// （进程存活、倒计时还在走、两个窗都关了）。
        ///
        /// 根因链：`ResolveEntry` 的 `AreaWon` 分支挂起后只是 `return`（返回 void），
        /// `ResolveStackTop` 无从知道"收尾权已交给异步续算"，于是继续往下跑：
        ///   ① `ResolveAreaWon` **还没执行** ⇒ 该地区势力标记没清零 ⇒ `CheckWinableAreas` 仍判它可赢；
        ///   ② `TryStartAreaWin` 于是**再入一个重复的 AreaWon 条目**，并二次广播 `OnAreaWon` 触发；
        ///   ③ `ResolveStackTop` 已跑到底，没有人再结算 ⇒ 重复条目永远躺在堆叠里 ⇒ 整局卡死。
        ///
        /// 修复：`ResolveEntry` 挂起时置 `_resolveDeferred`，`ResolveStackTop` 读到就提前 return。
        /// 本用例锁死"挂起瞬间堆叠里不得出现第二个 AreaWon"。
        /// </summary>
        public void Test挂起等待顺序时不得再入重复的赢取条目()
        {
            var game = NewGame();
            var area = FirstArea(game);
            Field(game, "DBO_dfd_p1a", 1, area);
            Field(game, "DBO_dfd_p1b", 1, area);
            Field(game, "DBO_dfd_p2a", 2, area);
            Field(game, "DBO_dfd_p2b", 2, area);

            // 挂起型网关：`DeckBottomOrder` 不在自动应答白名单里 ⇒ 返回**未完成**的 Task（＝真实联机等待）
            var gw = TestGateway.InstallAny(game, new PendingGateway());

            game.AreaManager.AddPowerMark(area, 1, 30);       // 达标
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Assert.AreEqual(1, CountAreaWon(game), "前置：应先入**一个**赢取地区条目");

            // 让过推进结算，直到挂起（顺序请求未回包）
            for (int i = 0; i < 8 && gw.PendingCount == 0; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.IsTrue(gw.PendingCount >= 1, "前置：归位顺序请求已下发且**未回包**（真挂起，不是同步完成）");
            Assert.AreEqual(0, CountAreaWon(game),
                "🔴 挂起后堆叠里不得再出现 AreaWon：出现即说明 `ResolveStackTop` 在挂起后又跑了一遍 "
                + "`TryStartAreaWin`（标记还没清零）⇒ 重复条目永远没人结算 ⇒ 整局卡死（2026-11-08 真机故障）");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked,
                "等待玩家选顺序期间必须持原子锁（对手不能出牌/让过，区内卡也不会被别的结算挪走）");
        }

        /// <summary>
        /// 同步回包路径（网关同步返回 / 双方瞬间确认）也必须**完整结算并解锁**：
        /// 挂起-续算链跑完后堆叠清空、区内卡归底、原子锁放开 —— 一条都不能漏。
        /// 漏解锁＝整局卡死；漏归底＝吃牌。
        /// </summary>
        public void Test同步回包路径_地区正常结算且锁放开()
        {
            var game = NewGame();
            var area = FirstArea(game);
            Field(game, "DBO_sync_p1a", 1, area);
            Field(game, "DBO_sync_p1b", 1, area);
            Field(game, "DBO_sync_p2a", 2, area);
            Field(game, "DBO_sync_p2b", 2, area);

            var gw = TestGateway.InstallAny(game, new RecordingGateway());
            gw.Answer = (req, r) =>
            {
                if (req?.OptionUids != null) foreach (var u in req.OptionUids) r.SelectedUids.Add(u);
            };

            game.AreaManager.AddPowerMark(area, 1, 30);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsTrue(game.StackManager.IsEmpty, "🔴 结算后堆叠必须清空（挂起-续算不能留下残余条目）");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "🔴 结算完成必须解原子锁（不放锁＝整局卡死）");
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, area).Count,
                "步骤3：区内卡必须全部归底（吃牌＝结算没跑完）");
            Assert.IsTrue(gw.Requests.Count >= 2, "双方都应被问到顺序（各 2 张）");
        }

        /// <summary>
        /// 源码契约：`ResolveStackTop` 在 `ResolveEntry(entry)` 之后**必须**读 `_resolveDeferred` 并提前 return。
        /// （剥整行注释后匹配，避免"注释里写了但代码没写"或"代码被注释掉"两种假绿。）
        /// </summary>
        public void Test源码契约_ResolveStackTop在挂起时必须提前return()
        {
            string src = ReadSource("Script/Manager/TurnManager.cs");
            Assert.IsNotNull(src, "读不到 TurnManager.cs（路径变了就更新本用例）");

            var lines = src.Replace("\r\n", "\n").Split('\n');
            int start = -1;
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Contains("private void ResolveStackTop()", System.StringComparison.Ordinal)) { start = i; break; }
            Assert.IsTrue(start >= 0, "找不到 ResolveStackTop（改名了就更新本用例）");

            int end = start;
            for (int i = start + 1; i < lines.Length; i++)
                if (lines[i] == "    }") { end = i; break; }
            Assert.IsTrue(end > start, "截取 ResolveStackTop 方法体失败");

            string body = StripCommentLines(lines, start, end);
            int at = body.IndexOf("ResolveEntry(entry)", System.StringComparison.Ordinal);
            Assert.IsTrue(at >= 0, "前置：ResolveStackTop 必须调用 ResolveEntry(entry)");
            int chk = body.IndexOf("_resolveDeferred", at + 1, System.StringComparison.Ordinal);
            Assert.IsTrue(chk > at,
                "🔴 ResolveStackTop 在 ResolveEntry 之后没有检查 `_resolveDeferred`："
                + "挂起（赢取地区等玩家选归位顺序）时会继续跑 TryStartAreaWin，"
                + "把同一个地区再入一个重复的 AreaWon 条目 ⇒ 没人结算 ⇒ 整局卡死");
            Assert.IsTrue(body.IndexOf("return", chk, System.StringComparison.Ordinal) > chk,
                "🔴 检查到 `_resolveDeferred` 之后必须 return（否则照样往下跑收尾）");
        }

        // ==================== ⑧ 2026-11-08 第二批真机问题 ====================

        /// <summary>
        /// 源码契约：**热座下两个归位窗必须串行**。
        ///
        /// 真机日志实证（`uwpro.log`）：
        /// `归位顺序窗口已打开（座位 P1，3 张）` → `决策「DeckBottomOrder」答者 P2 ≠ 当前视角 P1：
        /// 窗里的人不是答者本人（本地热座下即为 BUG）` → `归位顺序窗口已打开（座位 P2，3 张）`。
        /// 两个 `Window` 叠在一起，上面那个挡住下面那个 ⇒ 玩家只答一个，另一个只能等超时
        /// （用户看到的就是"没选顺序，它自己按原序回底了"）。
        ///
        /// 修法：开窗前先判"是否已有活着的窗"，有就**入队**；真正 `AddChild` 只允许出现在
        /// `ShowDeckBottomOrderWindow` 里，并且只有队列 flush 才会调它。
        /// </summary>
        public void Test源码契约_归位窗必须热座串行()
        {
            string src = ReadSource("Script/UI/ArenaOl.cs");
            Assert.IsNotNull(src, "读不到 ArenaOl.cs（路径变了就更新本用例）");

            var lines = src.Replace("\r\n", "\n").Split('\n');
            int start = -1;
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Contains("bool OpenOnlineDeckBottomOrderWindow(", System.StringComparison.Ordinal)) { start = i; break; }
            Assert.IsTrue(start >= 0, "找不到 OpenOnlineDeckBottomOrderWindow（改名了就更新本用例）");

            int end = start;
            for (int i = start + 1; i < lines.Length; i++)
                if (lines[i] == "        }") { end = i; break; }
            Assert.IsTrue(end > start, "截取 OpenOnlineDeckBottomOrderWindow 方法体失败");

            string body = StripCommentLines(lines, start, end);
            Assert.IsTrue(body.Contains("HasLiveDeckBottomOrderWindow", System.StringComparison.Ordinal),
                "🔴 开窗前必须判『是否已有活着的归位窗』，否则热座两包会各开一个窗");
            Assert.IsTrue(body.Contains("_deckBottomOrderQueue.Enqueue", System.StringComparison.Ordinal),
                "🔴 已有窗时必须把这包**排队**（`_deckBottomOrderQueue.Enqueue`），不能照旧直接开");
            Assert.IsFalse(body.Contains("AddChild(", System.StringComparison.Ordinal),
                "🔴 `AddChild(win)` 只能出现在 `ShowDeckBottomOrderWindow` 里："
                + "留在本方法就等于可以同时开两个窗（热座下必漏答一个）");
            Assert.IsTrue(body.Contains("ShowDeckBottomOrderWindow", System.StringComparison.Ordinal),
                "前置：本方法必须委派给 ShowDeckBottomOrderWindow");
        }

        /// <summary>
        /// 【用户口径 2026-11-08】归位顺序**不做在线超时兜底**：
        /// "一直不选顺序存在返回卡组顺序自动选择的情况，暂时不需要这个兜底。"
        /// 超时值必须 ≥ `NoTimeoutSeconds`（网关见到该哨兵就不起定时器）。
        /// </summary>
        public void Test归位顺序不设在线超时兜底()
        {
            int sec = Script.Net.NetworkInputGateway.TimeoutSecondsFor(
                Script.Net.ChoiceRequest.Kind.DeckBottomOrder);
            Assert.IsTrue(sec >= Script.Net.NetworkInputGateway.NoTimeoutSeconds,
                $"🔴 归位顺序不得有在线超时（实际 {sec}s）：到点自动按原序回包＝玩家没选也被结算，"
                + "用户明确不需要这个兜底");
        }

        /// <summary>
        /// 源码契约：挂起路径的收尾 `OnEngineChainSettled()` 必须在 `finally` 里。
        /// `CollectAndDispatchAreaWinTriggers` 会走触发管线（可能抛异常）；一旦它抛而没收尾，
        /// 原子锁永不释放 ⇒ 整局卡死（而且日志上只剩"顺序已就绪"，看不出错）。
        /// </summary>
        public void Test源码契约_赢取触发抛异常也必须收尾()
        {
            string src = ReadSource("Script/Manager/TurnManager.cs");
            Assert.IsNotNull(src, "读不到 TurnManager.cs");

            var lines = src.Replace("\r\n", "\n").Split('\n');
            int start = -1;
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Contains("private void ResolveEntry(StackEntry entry)", System.StringComparison.Ordinal)) { start = i; break; }
            Assert.IsTrue(start >= 0, "找不到 ResolveEntry（改名了就更新本用例）");

            int end = start;
            for (int i = start + 1; i < lines.Length; i++)
                if (lines[i] == "    }") { end = i; break; }
            Assert.IsTrue(end > start, "截取 ResolveEntry 方法体失败");

            string body = StripCommentLines(lines, start, end);
            int at = body.IndexOf("CollectAndDispatchAreaWinTriggers(entry)", System.StringComparison.Ordinal);
            Assert.IsTrue(at >= 0, "前置：ResolveEntry 必须调 CollectAndDispatchAreaWinTriggers");

            int fin = body.IndexOf("finally", at, System.StringComparison.Ordinal);
            Assert.IsTrue(fin > at, "🔴 挂起路径的 CollectAndDispatchAreaWinTriggers 必须包在 try 里、并配 finally");
            int settled = body.IndexOf("OnEngineChainSettled()", fin, System.StringComparison.Ordinal);
            Assert.IsTrue(settled > fin,
                "🔴 `OnEngineChainSettled()` 必须在 `finally` 之后（收尾不能因为触发派发抛异常而被跳过 ⇒ 锁泄漏＝整局卡死）");
        }

        /// <summary>结算一个**未注册**的地区不得抛异常（同地区被结算两遍 / 已被换掉）。</summary>
        public void Test结算未注册地区只是跳过不抛异常()
        {
            var game = NewGame();
            bool threw = false;
            try { game.AreaManager.ResolveAreaWon("area_does_not_exist", 1); }
            catch (System.Exception) { threw = true; }
            Assert.IsFalse(threw, "结算未注册地区必须安静跳过（不能让异常冒到结算链上）");
        }

        // ==================== ⑨ 2026-11-08 第三轮真机问题：回包投错座位 ⇒ 请求永不完成 ====================
        //
        // 现象：双方都选了顺序、都点了确定，**整局不推进、倒计时不走**。
        // 根因：`_pendingChoiceSeat` 是**单值**，后到的请求把它覆盖成另一座位；先前那包的窗回包时
        // 就投到了**别人的会话** ⇒ 服务端判 `SeatMismatch` 并且**刻意不移除挂起**（继续等合法玩家）
        // ⇒ 那条 `Task` 永不完成 ⇒ `Task.WhenAll` 卡住 ⇒ `HoldDecisionAsync` 的原子锁不放 ⇒ 卡死。
        // 真机日志实证：每次回包之后紧跟一条「决策回包归属不符（不是本机操作）」。

        private static Script.Net.ChoiceResult Req(string requestId)
            => new Script.Net.ChoiceResult { RequestId = requestId, Cancelled = false };

        /// <summary>🔴 核心守门：两条并行请求，回包必须各归各座位（不能吃单值覆盖）。</summary>
        public void Test两条并行请求的回包各归各座位()
        {
            var seatOf = new Dictionary<string, int>();
            var counts = new Dictionary<int, int>();
            Script.UI.ArenaOl.TrackChoiceSeatCore(seatOf, counts, "req_p1", 1);
            Script.UI.ArenaOl.TrackChoiceSeatCore(seatOf, counts, "req_p2", 2);

            // 后到的 P2 请求把单值字段覆盖成 2（这正是真机上发生的事）
            Assert.AreEqual(1, Script.UI.ArenaOl.ResolveReplySeatCore(Req("req_p1"), seatOf, 2, 2),
                "🔴 P1 那包在 `_pendingChoiceSeat` 已被覆盖成 P2 之后，仍必须投回 P1 的会话"
                + "（否则服务端 SeatMismatch 且不移除挂起 ⇒ 该请求永不完成 ⇒ 整局卡死）");
            Assert.AreEqual(2, Script.UI.ArenaOl.ResolveReplySeatCore(Req("req_p2"), seatOf, 2, 2),
                "P2 那包投 P2");
            // 未登记的请求退回旧口径（容错，不丢包）
            Assert.AreEqual(2, Script.UI.ArenaOl.ResolveReplySeatCore(Req("req_unknown"), seatOf, 2, 1),
                "未登记的请求按单值退回，不能抛也不能投到座位 0");
        }

        /// <summary>某座位还有请求没答完时，"待答座位"不得被清掉（否则安全阀失效、视角被抢走）。</summary>
        public void Test同座位多条请求必须全部结清才算答完()
        {
            var seatOf = new Dictionary<string, int>();
            var counts = new Dictionary<int, int>();
            Script.UI.ArenaOl.TrackChoiceSeatCore(seatOf, counts, "req_a", 1);
            Script.UI.ArenaOl.TrackChoiceSeatCore(seatOf, counts, "req_b", 1);
            Script.UI.ArenaOl.TrackChoiceSeatCore(seatOf, counts, "req_c", 2);

            Assert.IsFalse(Script.UI.ArenaOl.SettleChoiceSeatCore(seatOf, counts, "req_a", 1),
                "P1 还有 req_b 没答 ⇒ 不得判定 P1 已答完");
            Assert.IsTrue(Script.UI.ArenaOl.SettleChoiceSeatCore(seatOf, counts, "req_b", 1),
                "P1 两条都答完 ⇒ 才可判定答完");
            Assert.AreEqual(1, counts.ContainsKey(2) ? counts[2] : 0,
                "结清 P1 不得动到 P2 的未回包计数");
            Assert.IsFalse(seatOf.ContainsKey("req_a") && seatOf.ContainsKey("req_b"),
                "已回包的请求必须从登记表移除");
        }

        /// <summary>同一条请求被重复呈现（切视角补帧）时不得重复计数，否则计数永远清不到 0。</summary>
        public void Test同请求重复登记不重复计数()
        {
            var seatOf = new Dictionary<string, int>();
            var counts = new Dictionary<int, int>();
            Script.UI.ArenaOl.TrackChoiceSeatCore(seatOf, counts, "req_x", 1);
            Script.UI.ArenaOl.TrackChoiceSeatCore(seatOf, counts, "req_x", 1);
            Assert.AreEqual(1, counts[1], "重复登记同一请求必须幂等");
            Assert.IsTrue(Script.UI.ArenaOl.SettleChoiceSeatCore(seatOf, counts, "req_x", 1),
                "一条请求答完就该结清（计数没有被重复累加）");
        }

        /// <summary>源码契约：`ReplyChoice` 的座位必须来自按请求解析，不得退回"直接用单值字段当座位"。</summary>
        public void Test源码契约_ReplyChoice按请求解析座位()
        {
            string body = MethodBody("Script/UI/ArenaOl.cs", "private void ReplyChoice(");
            Assert.IsTrue(body.Length > 0, "找不到 ReplyChoice 方法（改名了就更新本用例）");
            Assert.IsTrue(body.Contains("ResolveReplySeat(", System.StringComparison.Ordinal),
                "🔴 `ReplyChoice` 必须用 `ResolveReplySeat(result)` 解析座位（按 `RequestId` 查登记）");
            Assert.IsFalse(body.Contains("int seat = _pendingChoiceSeat", System.StringComparison.Ordinal),
                "🔴 不得再用单值 `_pendingChoiceSeat` 直接当回包座位：热座两包并行时它会指向后到的那一位");
            Assert.IsTrue(body.Contains("SettleChoiceAnswer(", System.StringComparison.Ordinal),
                "回包后必须结清登记（清映射 + 计数 -1），否则安全阀与菜单禁用永远不恢复");
        }

        /// <summary>源码契约：请求入队后，在呈现窗口之前登记回包座位。</summary>
        public void Test源码契约_请求开窗之前登记座位()
        {
            const string path = "Script/UI/ArenaOl.cs";
            string arrival = MethodBody(path, "private void OnClientChoiceRequest(");
            string dispatch = MethodBody(path, "private void TickSnapshotAndChoices(");
            string body = MethodBody(path, "private void OpenClientChoiceRequest(");
            Assert.IsTrue(arrival.Contains("_choicesAwaitingPresentation.Enqueue(request)"));
            Assert.IsTrue(dispatch.Contains("OpenClientChoiceRequest(request)"));
            Assert.IsTrue(body.Contains("TrackChoiceAnsweredSeat(request)", System.StringComparison.Ordinal),
                "🔴 请求到达时必须登记 `RequestId`→座位，回包才能按请求寻址");
            int track = body.IndexOf("TrackChoiceAnsweredSeat(request)", System.StringComparison.Ordinal);
            int open = body.IndexOf("TryOpenOnlineDecisionWindow(request)", System.StringComparison.Ordinal);
            Assert.IsTrue(track >= 0 && open > track,
                "登记必须发生在开窗之前（窗里立刻点确定也必须能查到座位）");
        }

        // ==================== ⑩ 2026-11-08 第四轮：归位顺序挂起路径下"赢取触发"必须照常发动 ====================
        //
        // 真机现象：「能正确推进了，但所有触发效果都不触发了」。
        // 现有 `P3AreaWinTriggerEffectsTests` 全部走**同步 View 路径**（`PushAllTriggerView`），
        // 从不进入 `HoldDecisionAsync` 的持锁段 ⇒ 6-1 把「结算 + 收尾」挪进持锁内之后，
        // 「挂起路径下的触发派发」这一格**没有任何用例覆盖**，全量绿也发现不了。
        // 本段补上：地区带赢取触发 + 双方各 2 张（必然走归位询问）+ 网关路径，断言触发照常落地。

        private const string Dq007Tres = "res://Cards/Data/AreaCards/DQ007_qieernuobeili.tres";

        private static AreaCardData LoadAreaData(string tresPath)
        {
            global::Cards.Effects.AllEffects.RegisterAll();
            global::Cards.Effects.AreaEffects.RegisterAll();
            var data = Godot.ResourceLoader.Load<AreaCardData>(tresPath);
            Assert.IsNotNull(data, "地区模板应可加载: " + tresPath);
            Script.Data.Effects.AreaEffectFactory.EnsureEffects(data);
            return data;
        }

        /// <summary>把槽位 0 的地区换成指定地区卡，返回其 UID。</summary>
        private static string PlantAreaAtSlot0(GameInitializer game, AreaCardData data, int controllerId)
        {
            var old = game.AreaManager.GetOrderedAreaInstances()[0];
            game.AreaManager.UnregisterArea(old.UID);
            var inst = game.CardManager.CreateCardInstance(data, controllerId);
            inst.OwnerId = controllerId;
            inst.ControllerId = controllerId;
            game.AreaManager.RegisterArea(inst.UID, 1, inst);
            return inst.UID;
        }

        /// <summary>
        /// 🔴 挂起路径（归位顺序）下，被赢地区的**赢取触发**必须照常收集并结算。
        ///
        /// 判据用"伤害真的落地"而不是"有没有弹窗"：`CollectAndDispatchAreaWinTriggers` 只要被调用过一次
        /// 就会打印 `⚑ [AreaWin]`，但**打印不等于结算**。伤害是最终事实。
        /// </summary>
        public void Test挂起路径下赢取触发仍须发动()
        {
            var game = NewGame();
            var data = LoadAreaData(Dq007Tres);
            string area = PlantAreaAtSlot0(game, data, 1);
            string otherArea = game.AreaManager.GetOrderedAreaUids()[1];

            // 伤害目标放在**另一个**地区：归位顺序会把被赢地区的卡先送回牌库底，
            // 若目标放在被赢地区，结算时它们已不在场上（那是另一条语义，不属本用例要锁的东西）。
            var p1 = Field(game, "DBO_trig_p1", 1, otherArea);
            var p2 = Field(game, "DBO_trig_p2", 2, otherArea);

            // 被赢地区：双方各 2 张 ⇒ 必然触发归位顺序询问（挂起路径）
            Field(game, "DBO_trig_o1", 1, area);
            Field(game, "DBO_trig_o2", 1, area);
            Field(game, "DBO_trig_o3", 2, area);
            Field(game, "DBO_trig_o4", 2, area);

            var gw = TestGateway.InstallAny(game, new RecordingGateway());
            gw.Answer = (req, r) =>
            {
                // 归位顺序 / 触发排序：一律按原序全选（触发排序里"选中"＝同意发动）
                if (req.OptionUids != null)
                    foreach (var u in req.OptionUids) r.SelectedUids.Add(u);
            };

            game.AreaManager.AddPowerMark(area, 1, 30);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game, 40);

            Assert.AreEqual(1, p1.Damage,
                "🔴 挂起路径下赢取触发必须结算：DQ007「赢取本地区时全场角色各 1 伤」的伤害没落地 ⇒ "
                + "触发被收集了却没派发/没结算（`CollectAndDispatchAreaWinTriggers` 被挪进持锁内是首要嫌疑）");
            Assert.AreEqual(1, p2.Damage, "同上（对方角色）");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "流程走完必须解锁（否则整局卡死）");
        }

        /// <summary>
        /// 🔴 **真机形态**：归位顺序**真挂起**（异步回包，玩家真的点）+ 被赢地区带赢取触发。
        ///
        /// 与上一条的差别只在"回包是异步的"：`HoldDecisionAsync` 的 `await flow()` 会**真的让出**，
        /// 收尾（`CollectAndDispatchAreaWinTriggers` / `OnEngineChainSettled`）改在**续算线程**里跑，
        /// 且此时**原子锁仍被外层持有**（`EndDecisionHold` 还没轮到执行）。
        /// 「能推进了，但所有触发效果都不触发」的现场就是这个形态 —— 同步用例覆盖不到。
        /// </summary>
        public void Test异步回包后赢取触发仍须发动()
        {
            var game = NewGame();
            var data = LoadAreaData(Dq007Tres);
            string area = PlantAreaAtSlot0(game, data, 1);
            string otherArea = game.AreaManager.GetOrderedAreaUids()[1];

            var p1 = Field(game, "DBO_async_p1", 1, otherArea);
            var p2 = Field(game, "DBO_async_p2", 2, otherArea);

            Field(game, "DBO_async_o1", 1, area);
            Field(game, "DBO_async_o2", 1, area);
            Field(game, "DBO_async_o3", 2, area);
            Field(game, "DBO_async_o4", 2, area);

            var gw = TestGateway.InstallAny(game, new PendingGateway());
            game.AreaManager.AddPowerMark(area, 1, 30);
            game.AreaManager.TryStartAreaWin(game.StackManager);

            // 让过推进，直到归位顺序请求真的挂起
            for (int i = 0; i < 12 && gw.PendingCount == 0; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            Assert.IsTrue(gw.PendingCount > 0, "前置：归位顺序请求必须真挂起（否则本用例测不到异步续算）");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "前置：等待作答期间必须持原子锁");

            // 逐条回包：归位顺序 ×2、可能的触发排序 —— 一律全选（＝发动）
            for (int guard = 0; guard < 30; guard++)
            {
                if (gw.PendingCount > 0)
                {
                    var req = gw.PendingRequestAt(0);
                    var uids = new List<string>();
                    if (req?.OptionUids != null) uids.AddRange(req.OptionUids);
                    gw.AnswerManyAt(0, uids.ToArray());
                    continue;
                }
                if (game.StackManager.IsEmpty) break;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            }
            Drain(game, 40);

            Assert.AreEqual(1, p1.Damage,
                "🔴 异步续算路径下赢取触发必须结算：DQ007「全场角色各 1 伤」没落地 ⇒ "
                + "收尾（`CollectAndDispatchAreaWinTriggers`）在原子锁仍被持有时被调用，触发阶段没能真正派发");
            Assert.AreEqual(1, p2.Damage, "同上（对方角色）");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "流程走完必须解锁");
        }

        [Scenario("SCN-CONTRACT-AREA-WIN-ORDER-RESUME-AFTER-SETTLED")]
        public void Test前一条效果已收尾_地区归位仍解锁并派发一次赢取触发()
            => AssertAreaOrderAfterCompletedSettlement(startAnotherMatch: false);

        public void Test另一局覆盖全局引擎_地区归位仍通过原对局完成()
            => AssertAreaOrderAfterCompletedSettlement(startAnotherMatch: true);

        private static void AssertAreaOrderAfterCompletedSettlement(bool startAnotherMatch)
        {
            var game = NewGame();
            string area = PlantAreaAtSlot0(game, LoadAreaData(Dq007Tres), 1);
            string otherArea = game.AreaManager.GetOrderedAreaUids()[1];
            var p1 = Field(game, "DBO_previous_p1", 1, otherArea);
            var p2 = Field(game, "DBO_previous_p2", 2, otherArea);
            var cardsToReturn = new[]
            {
                Field(game, "DBO_previous_o1", 1, area), Field(game, "DBO_previous_o2", 1, area),
                Field(game, "DBO_previous_o3", 2, area), Field(game, "DBO_previous_o4", 2, area),
            };

            JzWmFixture.Asset(game, 1, CardColor.Red);
            JzWmFixture.Asset(game, 1, CardColor.Red);
            BtFixture.Action(game);
            var source = OnField(game, JzWmFixture.Load("CQ", "CQ005_huanshenglingmakeximu"), 1, otherArea);
            var copy = BtFixture.Effect(source, "CQ005_2_BecomeCopyOfTargetCharacter");
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, copy, p2), "用真实行动能力开启前一条结算");
            Drain(game);
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.AreEqual(p2.CurrentDefense, source.CurrentDefense, "前一条能力已产生实际结果");
            var previousSession = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(previousSession, "前一条能力确实创建了结算会话");
            Assert.AreEqual(SettlementState.Completed, previousSession.State, "旧会话必须已达终态");

            PendingGateway otherGateway = null;
            if (startAnotherMatch)
            {
                var otherGame = NewGame();
                otherGateway = TestGateway.InstallAny(otherGame, new PendingGateway());
                Assert.IsTrue(ReferenceEquals(otherGame.EffectEngine, EffectEngine.Instance), "第二局覆盖了旧的静态入口");
                Assert.IsFalse(ReferenceEquals(game.EffectEngine, EffectEngine.Instance), "首局仍持有自己的引擎");
            }

            int areaSettlements = 0;
            game.AreaManager.OnAreaWonResolved += (uid, _, _) => { if (uid == area) areaSettlements++; };
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.AreaManager.AddPowerMark(area, 1, 30);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);
            Assert.AreEqual(2, gateway.PendingCount, "两席归位顺序同时挂起");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked, "等待两席作答时仍须持锁");
            var areaSession = game.EffectEngine.CurrentSettlement;
            Assert.IsFalse(ReferenceEquals(previousSession, areaSession), "地区条目使用自己的结算会话");
            Assert.AreEqual(SettlementState.AwaitingInput, areaSession.State);

            var first = gateway.PendingRequestAt(0);
            var second = gateway.PendingRequestAt(1);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.DeckBottomOrder, first.RequestKind);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.DeckBottomOrder, second.RequestKind);
            Assert.IsTrue(first.PlayerId != second.PlayerId, "两个请求分别属于两席");
            gateway.AnswerManyAt(0, first.OptionUids.ToArray());
            Assert.AreEqual(0, areaSettlements, "一席作答后不能提前结算");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked);
            Assert.AreEqual(0, areaSession.ResumeCount, "第一席作答时结算尚未续算");
            gateway.AnswerManyAt(0, second.OptionUids.ToArray());

            Assert.AreEqual(1, areaSettlements, "两个回包共同完成同一次地区赢取");
            foreach (var card in cardsToReturn)
                Assert.AreEqual(CardZone.Deck, card.CurrentZone, "归位后区内卡回到牌库");
            Assert.AreEqual(0, gateway.PendingCount, "归位与后续排序均无未答请求");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "新条目的归位收尾必须关闭自己的原子段");
            Assert.AreEqual(0, game.TurnManager.AtomicSectionDepth);
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth);
            Assert.AreEqual(1, areaSession.ResumeCount, "两个回包共同恢复一次结算");
            Assert.AreEqual(1, areaSession.TailRuns, "地区结算仅收尾一次");
            Assert.AreEqual(SettlementState.Completed, areaSession.State);
            if (otherGateway != null)
                Assert.AreEqual(0, otherGateway.Requests.Count, "地区归位与触发均未向第二局下发请求");
            Drain(game);
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.AreEqual(1, p1.Damage, "缓冲的 DQ007 赢取触发必须恰好结算一次");
            Assert.AreEqual(1, p2.Damage, "另一席角色也恰好受到 1 点伤害");
        }
    }
}
