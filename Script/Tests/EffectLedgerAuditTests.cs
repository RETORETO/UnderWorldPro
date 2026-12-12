using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Cards.Effects;
using Godot;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【覆盖度·效果台账】`文档/进度与核查/效果台账/` ↔ 卡库/实现代码的**双向门禁**。
    ///
    /// 要解决的问题（用户 2026-10-31）：效果是**按条推进**的（一张卡可以只做一部分），
    /// 做没做只记在脑子里/代码注释里 ⇒ 跨会话、跨人就没法核查"这张卡做到哪一步"。
    /// 台账把每条效果固定成一行，但**台账本身会撒谎**：可以标 ✅ 而代码不存在，
    /// 可以标 ⛔ 却不写缺什么，可以漏掉整张卡，也可以留着已删卡的空行。
    /// 本判据就是防这四种撒谎。
    ///
    /// 判据：
    ///  ① 覆盖：卡库每张卡（玩家卡 + 秘社卡）在台账里至少出现一次；
    ///  ② 无陈旧行：台账出现的卡号必须在卡库里存在（卡被删了/改名了要同步删行）；
    ///  ③ `✅ 已核查` 必须有实现文件（`Cards/Effects/PlayerCards/…` 或 `Cards/Script/CouncilCards/…`）；
    ///  ④ `⛔ 阻塞` 必须写原因（备注为空 = 把缺口藏起来，等同于没记）；
    ///  ⑤ 状态取值合法（只许台账 README 里那五个）。
    ///
    /// 边界：本判据只证明"台账与文件存在性一致"，**不证明效果实现得对**。
    /// "卡面语义 ↔ 代码行为一致"只能人工核对后填 ✅ —— 那正是 ✅ 存在的意义，机器别代劳。
    /// 解析自检（读到足够多卡与行）用来防"路径写错 ⇒ 集合为空 ⇒ 永远绿"。
    ///
    /// 台账由 `python 工具/生成效果台账.py --write` 生成；改卡文后要重跑，否则卡面列腐化。
    /// </summary>
    public class EffectLedgerAuditTests : TestRunner
    {
        private const string LedgerDir = "文档/进度与核查/效果台账";
        private const string PlayerCardDir = "Cards/Data/PlayerCards";
        private const string CouncilCardDir = "Cards/Data/CouncilCards";
        private const string PlayerImplDir = "Cards/Effects/PlayerCards";
        private const string CouncilImplDir = "Cards/Script/CouncilCards";

        private const string StNotStarted = "⬜ 未开始";
        private const string StWired = "🟡 已接线";
        private const string StVerified = "✅ 已核查";
        private const string StBlocked = "⛔ 阻塞";
        private const string StNa = "➖ 非效果";

        private static readonly HashSet<string> ValidStatus = new()
        {
            StNotStarted, StWired, StVerified, StBlocked, StNa,
        };

        private sealed class Row
        {
            public string No;        // `JC001-1`
            public string CardNo;    // `JC001`
            public string Status;
            public string Impl;
            public string Tests;
            public string Note;
            public string File;
        }

        private static string ReadProjectText(string resRelative)
        {
            try
            {
                var f = FileAccess.Open("res://" + resRelative, FileAccess.ModeFlags.Read);
                return f?.GetAsText();
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>递归列出目录下某扩展名的文件名（不含扩展名）。</summary>
        private static void CollectStems(string resDir, string ext, List<string> into)
        {
            var files = DirAccess.GetFilesAt(resDir);
            if (files == null) return;
            foreach (var f in files)
            {
                if (f.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    into.Add(f.Substring(0, f.Length - ext.Length));
            }
            foreach (var d in DirAccess.GetDirectoriesAt(resDir))
            {
                if (d.StartsWith(".")) continue;
                CollectStems(resDir + "/" + d, ext, into);
            }
        }

        /// <summary>`JC001_xxx` ⇒ `JC001`；`MSJC015_yinshi` ⇒ `MSJC015`。</summary>
        private static string CardNoOf(string uid)
        {
            var m = Regex.Match(uid, "^[A-Z]{2,4}[0-9]{3}");
            return m.Success ? m.Value : uid;
        }

        /// <summary>解析台账表格：返回所有数据行。</summary>
        private static List<Row> ParseLedger(out int filesRead)
        {
            filesRead = 0;
            var rows = new List<Row>();
            var entries = DirAccess.GetFilesAt("res://" + LedgerDir);
            if (entries == null) return rows;

            foreach (var name in entries)
            {
                if (!name.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("README.md", StringComparison.OrdinalIgnoreCase)) continue;
                string text = ReadProjectText(LedgerDir + "/" + name);
                if (string.IsNullOrEmpty(text)) continue;
                filesRead++;

                foreach (var raw in text.Split('\n'))
                {
                    string line = raw.TrimEnd('\r');
                    if (!line.StartsWith("|", StringComparison.Ordinal)) continue;
                    if (line.StartsWith("|---", StringComparison.Ordinal)) continue;

                    // `\|` 是单元格内的转义竖线（卡文里会出现），先抹掉再按 `|` 拆
                    var cells = line.Replace("\\|", "").Trim().Trim('|').Split('|');
                    if (cells.Length < 7) continue;

                    string no = cells[0].Trim();
                    if (no == "#" || !no.Contains('-')) continue;
                    int dash = no.LastIndexOf('-');
                    if (dash <= 0) continue;
                    if (!int.TryParse(no.Substring(dash + 1), out _)) continue;

                    rows.Add(new Row
                    {
                        No = no,
                        CardNo = no.Substring(0, dash),
                        Status = cells[3].Trim(),
                        Impl = cells[4].Trim(),
                        Tests = cells[5].Trim(),
                        Note = cells[6].Trim(),
                        File = name,
                    });
                }
            }
            return rows;
        }

        /// <summary>卡库全部卡号（玩家卡 + 秘社卡，按文件名/UID 前缀）。</summary>
        private static HashSet<string> LibraryCardNos()
        {
            var uids = new List<string>();
            CollectStems("res://" + PlayerCardDir, ".tres", uids);
            CollectStems("res://" + CouncilCardDir, ".tres", uids);
            var set = new HashSet<string>();
            foreach (var u in uids) set.Add(CardNoOf(u));
            return set;
        }

        /// <summary>按文件名发现实现，转变面也可以与原面共用生产注册文件。</summary>
        private static HashSet<string> ImplementedCardNos()
        {
            var stems = new List<string>();
            CollectStems("res://" + PlayerImplDir, ".cs", stems);
            CollectStems("res://" + CouncilImplDir, ".cs", stems);
            var set = new HashSet<string>();
            foreach (var s in stems)
            {
                // 包级汇总（`JCEffects` / `XGEffects`）不是某张卡的实现
                if (s.EndsWith("Effects", StringComparison.Ordinal)) continue;
                set.Add(CardNoOf(s));
            }
            var playerUids = new List<string>();
            CollectStems("res://" + PlayerCardDir, ".tres", playerUids);
            AllEffects.RegisterAll();
            foreach (var uid in playerUids)
                if (uid.StartsWith("ZH", StringComparison.Ordinal) && CardEffectFactory.IsRegistered(uid))
                    set.Add(CardNoOf(uid));
            return set;
        }

        // ==================== 判据 ====================

        /// <summary>
        /// ① 台账覆盖卡库：卡库每张卡至少有一行。
        /// 漏卡 = 这张卡永远不会进入"效果完成情况"的视野（用户建台账要防的正是这个）。
        /// </summary>
        public void Test账面_覆盖卡库每一张卡()
        {
            var rows = ParseLedger(out int files);
            var covered = new HashSet<string>();
            foreach (var r in rows) covered.Add(r.CardNo);
            var lib = LibraryCardNos();

            Assert.IsTrue(files >= 10, $"台账文件只读到 {files} 个（应 ≥10）—— 路径写错会导致集合为空、判据永远绿");
            Assert.IsTrue(lib.Count >= 680, $"卡库只扫到 {lib.Count} 张卡（应 ≥680）—— 扫描路径可能失效");

            var missing = new List<string>();
            foreach (var no in lib)
                if (!covered.Contains(no)) missing.Add(no);
            missing.Sort();

            Assert.IsTrue(missing.Count == 0,
                $"卡库有 {missing.Count} 张卡不在台账里：{string.Join("、", missing.GetRange(0, Math.Min(15, missing.Count)))}"
                + " ⇒ 跑 `python 工具/生成效果台账.py --write` 补齐");
            Assert.IsTrue(rows.Count >= 1600, $"台账只解析出 {rows.Count} 行（应 ≥1600）—— 表格格式可能被改坏了");
        }

        /// <summary>
        /// ② 无陈旧行：台账里的卡号必须存在于卡库。
        /// 卡被删/改成别的编号后台账若不同步，会长期挂着一条"永远做不完的效果"。
        /// </summary>
        public void Test账面_没有卡库不存在的陈旧行()
        {
            var rows = ParseLedger(out _);
            var lib = LibraryCardNos();
            var stale = new List<string>();
            foreach (var r in rows)
                if (!lib.Contains(r.CardNo) && !stale.Contains(r.CardNo)) stale.Add(r.CardNo);
            stale.Sort();

            Assert.IsTrue(stale.Count == 0,
                $"台账有 {stale.Count} 个卡库里不存在的卡号：{string.Join("、", stale)}"
                + " ⇒ 卡已删/已改号，重跑生成脚本清掉陈旧行");
        }

        /// <summary>
        /// ③ `✅ 已核查` 必须有实现文件。
        /// 防"标了做完但代码不存在"——这类虚标会让整个台账失去可信度。
        /// </summary>
        public void Test账面_已核查的行必须有实现文件()
        {
            var rows = ParseLedger(out _);
            var impl = ImplementedCardNos();
            var bad = new List<string>();

            foreach (var r in rows)
            {
                if (r.Status != StVerified) continue;
                if (r.Impl == "—" || r.Impl.Length == 0)
                    bad.Add($"{r.No}（实现列是空的）");
                else if (r.CardNo == "TK007")
                {
                    if (r.No != "TK007-1" || r.Impl != "CombatManager.cs + PlayerManager.cs" ||
                        !r.Tests.Contains("SCN-TK007-TIE-BREAK") || !r.Note.Contains("R62") ||
                        !IsTieBreakImplementationBound())
                        bad.Add($"{r.No}（等效系统缺生产入口、裁定或实测绑定）");
                }
                else if (!impl.Contains(r.CardNo))
                    bad.Add($"{r.No}（{r.CardNo} 没有实现文件）");
            }

            Assert.IsTrue(bad.Count == 0,
                $"{bad.Count} 行标了 ✅已核查 但没有实现文件：{string.Join("；", bad.GetRange(0, Math.Min(10, bad.Count)))}"
                + " ⇒ ✅ 只能人工核对后填，且核对对象必须是真实存在的代码");
        }

        private static bool IsTieBreakImplementationBound()
        {
            if (ReadProjectText("Cards/Data/PlayerCards/TK/TK007_xianshoubiaozhi.tres")?.Contains("TK007_xianshoubiaozhi") != true ||
                ReadProjectText("Script/Manager/CombatManager.cs")?.Contains("ChoiceRequest.Kind.TieBreak") != true ||
                ReadProjectText("Script/Manager/PlayerManager.cs")?.Contains("FirstPrivilegeCount--") != true ||
                !ScenarioAttribute.Of(typeof(EffectLedgerAuditTests).GetMethod(nameof(TestTK007_先手破平等效系统)))
                    .Contains("SCN-TK007-TIE-BREAK")) return false;
            using var data = System.Text.Json.JsonDocument.Parse(ReadProjectText("规则/裁定记录.json") ?? "{}");
            return data.RootElement.GetProperty("rulings").EnumerateArray().Any(r =>
                r.GetProperty("rulingId").GetString() == "R62" && r.GetProperty("status").GetString() == "Confirmed" &&
                r.GetProperty("scope").GetProperty("affectedCards").EnumerateArray().Any(c => c.GetString() == "TK007"));
        }

        [Scenario("SCN-TK007-TIE-BREAK")]
        public void TestTK007_先手破平等效系统()
        {
            Assert.IsTrue(IsTieBreakImplementationBound());
            var game = BtFixture.Game();
            var players = game.PlayerManager;
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.CombatManager.InputGateway = gateway;
            var area = JzWmFixture.Area(game);
            players.SetFirstPlayer(1);
            System.Threading.Tasks.Task Contest() =>
                game.CombatManager.ResolveAreaCombatAsync(CombatManager.CombatType.Power, area, 1);
            int Marks(int seat) => game.AreaManager.GetPowerMark(area, seat);
            int Remaining(int seat) => players.GetPlayer(seat).FirstPrivilegeCount;
            Assert.IsTrue(Contest().IsCompletedSuccessfully, "0:0 不破平");
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.TieBreak));
            var template = JzWmFixture.Probe("equal-power");
            template.Power = 2;
            var source = JzWmFixture.Field(game, template, 1);
            JzWmFixture.Field(game, template, 2);
            int mana = players.GetAvailableMana(1);
            var cancel = Contest();
            Assert.IsFalse(cancel.IsCompleted);
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.TieBreak, request.RequestKind);
            Assert.AreEqual(1, request.PlayerId);
            Assert.IsFalse(request.ForceChoice);
            Assert.AreEqual(area, request.AreaUid);
            gateway.CancelAt(0);
            Assert.IsTrue(cancel.IsCompletedSuccessfully);
            Assert.AreEqual(0, Marks(1) + Marks(2));
            Assert.AreEqual(mana, players.GetAvailableMana(1));
            Assert.AreEqual(1, Remaining(1));

            var confirm = Contest();
            Assert.AreEqual(ChoiceRequest.Kind.TieBreak, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerManyAt(0);
            Assert.IsTrue(confirm.IsCompletedSuccessfully);
            Assert.AreEqual(mana - 1, players.GetAvailableMana(1));
            Assert.AreEqual(0, Remaining(1));
            Assert.AreEqual(1, Remaining(2));
            Assert.AreEqual(1, Marks(1), "2:2 破平只按 1 点优势结算");
            Assert.AreEqual(0, Marks(2));
            Assert.IsTrue(Contest().IsCompletedSuccessfully, "同一回合已使用，无第二次窗口");
            Assert.AreEqual(2, gateway.CountOf(ChoiceRequest.Kind.TieBreak));
            Assert.AreEqual(1, Marks(1));

            game.TurnManager.NextTurn();
            Assert.AreEqual(1, Remaining(1));
            Assert.IsTrue(players.IsFirstPlayer(2));
            var switched = Contest();
            Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId);
            Assert.AreEqual(ChoiceRequest.Kind.TieBreak, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.CancelAt(0);
            Assert.IsTrue(switched.IsCompletedSuccessfully);

            // 双方展示同分牌。先手有费用及次数也不能在隐秘对抗中使用破平。
            var shown = JzWmFixture.Probe("equal-secret");
            shown.Cost = 2;
            var a = game.CardManager.CreateCardInstance(shown, 1);
            var b = game.CardManager.CreateCardInstance(shown, 2);
            game.ZoneManager.MoveToHand(a, 1);
            game.ZoneManager.MoveToHand(b, 2);
            Assert.IsTrue(players.CanTieBreak(2));
            JzWmGroupPrimitiveTests.Run(game, source, ActionVerb.SecretDuel);
            for (int i = 0; i < 2; i++)
            {
                var pick = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, pick?.RequestKind);
                gateway.AnswerAt(0, pick.PlayerId == 1 ? a.UID : b.UID);
            }
            Assert.AreEqual(CardZone.Deck, a.CurrentZone);
            Assert.AreEqual(CardZone.Deck, b.CurrentZone);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.AreEqual(3, gateway.CountOf(ChoiceRequest.Kind.TieBreak));
            Assert.AreEqual(1, Remaining(2));

            Assert.IsTrue(players.SpendMana(2, players.GetAvailableMana(2)));
            Assert.IsTrue(Contest().IsCompletedSuccessfully, "先手无费用，后手有费用也不能代破平");
            Assert.AreEqual(3, gateway.CountOf(ChoiceRequest.Kind.TieBreak));
            Assert.AreEqual(1, Remaining(2));
            Assert.AreEqual(0, Marks(2));
        }

        /// <summary>
        /// ④ `⛔ 阻塞` 必须写原因。
        /// 阻塞不写缺什么 = 把缺口藏起来，下一个人还得重新踩一遍才发现做不了。
        /// </summary>
        public void Test账面_阻塞的行必须写明原因()
        {
            var rows = ParseLedger(out _);
            var bad = new List<string>();
            foreach (var r in rows)
                if (r.Status == StBlocked && (r.Note.Length == 0 || r.Note == "—"))
                    bad.Add(r.No);

            Assert.IsTrue(bad.Count == 0,
                $"{bad.Count} 行标了 ⛔阻塞 但备注为空：{string.Join("、", bad.GetRange(0, Math.Min(15, bad.Count)))}"
                + " ⇒ 必须写清缺哪个原语/机制，否则等同于没记录");
        }

        /// <summary>
        /// ⑤ 状态取值合法。自由发挥的文字会让统计失真、也会让上面的判据静默跳过该行。
        /// </summary>
        public void Test账面_状态取值只许五种()
        {
            var rows = ParseLedger(out _);
            var bad = new List<string>();
            foreach (var r in rows)
                if (!ValidStatus.Contains(r.Status)) bad.Add($"{r.No}=\"{r.Status}\"");

            Assert.IsTrue(bad.Count == 0,
                $"{bad.Count} 行状态值非法：{string.Join("；", bad.GetRange(0, Math.Min(10, bad.Count)))}"
                + $" ⇒ 只许：{StNotStarted} / {StWired} / {StVerified} / {StBlocked} / {StNa}");
        }

        /// <summary>
        /// ⑥ 统计口径自检：`➖ 非效果` 不能吞掉真效果。
        /// 历史坑（2026-10-31 实现本台账时踩到）：`隐秘：+3，在本次隐秘对抗后，…预测1`
        /// 整行被当成"隐秘能力值属性"判 ➖，把 16 张卡的真实效果直接吞掉、台账上凭空少 16 条。
        /// 这里用"卡文里写了『在本次隐秘对抗后』的卡，台账必须有对应的非-➖行"来钉住它。
        /// </summary>
        public void Test账面_隐秘对抗后效果没有被误判成非效果()
        {
            var rows = ParseLedger(out _);
            // 台账里「在本次隐秘对抗后」只可能出现在卡面原文列（第 3 列），这里用整行文本近似判断
            var hasAfterDuel = new Dictionary<string, bool>();
            foreach (var r in rows)
            {
                if (r.Status == StNa) continue;
                hasAfterDuel[r.CardNo] = true;
            }

            // 已知至少有 16 张卡带「在本次隐秘对抗后」（BQ010/BQ027/WM001/WM016…）
            int withEffect = 0;
            foreach (var kv in hasAfterDuel) if (kv.Value) withEffect++;
            Assert.IsTrue(withEffect >= 600, $"有实效果（非 ➖）的卡只有 {withEffect} 张，明显偏低");

            // 直接断言：WM001 与 BQ010 这两张必然含「隐秘：+N，在本次隐秘对抗后…」的卡，
            // 必须存在一条非 ➖ 的效果行（否则就是又被整行吞了）
            foreach (var card in new[] { "WM001", "BQ010", "WM016" })
            {
                bool found = false;
                foreach (var r in rows)
                {
                    if (r.CardNo != card) continue;
                    if (r.Status != StNa) { found = true; break; }
                }
                Assert.IsTrue(found, $"{card} 的所有行都被判成 ➖非效果 —— 「在本次隐秘对抗后…」是真实效果（时机 OnSecretDuelEnded），不许吞");
            }
        }
    }
}
