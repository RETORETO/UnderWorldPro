using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【覆盖度·批1·机制层】BUG 编号索引 ↔ 回归用例的**双向门禁**。
    ///
    /// 要解决的问题（用户 2026-10-29 连问两遍的两个问题的共同根因）：
    ///  · 「腾讯文档里这条 bug 修了没有？有没有回归用例？」—— 云文档只写"已修"，不写"哪条用例防它"；
    ///  · 「这张卡我验过／今天改了一版，还对不对？」—— 没有任何机制把"某次修复"钉在某条用例上。
    ///
    /// 做法：`文档/进度与核查/BUG编号索引.md` 给每条 bug 一个**只增不改**的编号（`B-<卡号>-<序号>`），
    /// 修好后在用例注释里写锚点 `【B-JC066-1】`（允许带后缀：`【B-JC114-3·2026-10-30 实测】`）。
    ///
    /// ## 判据（2026-11-03 扩成三条正反向）
    /// ① **正向**：索引里状态为「已修」且**不在缺锚点清单**里的编号，必须能在 `Script/Tests/` 找到锚点；
    /// ② **反向**：源码里**有锚点**的编号，台账状态**不得**是「未修」——已有用例守着却说没修，
    ///    说明状态列又失真了（这正是 2026-11-03「54 条标未修、实际几乎全修」那次的形态）；
    /// ③ **基线**：缺锚点清单条数 ≤ <see cref="MissingAnchorBaseline"/>，且与明细表双向自洽
    ///    （清单里的必须已修且仍无锚点；有锚点的必须从清单移除）。
    /// 另有：编号唯一、状态汇总与明细一致、解析自检（防止"解析不到 ⇒ 集合为空 ⇒ 永远绿"）。
    ///
    /// ## 边界
    /// 本判据证明"已修的 bug 有锚点 / 没修的 bug 没人宣称已修"，**不证明**那条用例真的覆盖该 bug 的
    /// 触发路径（锚点是可以随手写的）。要证明覆盖，只能靠负例：把修复点还原，对应用例必须红。
    /// 这也是《测试规范》§七之三把"负例"列为硬规则的原因。
    ///
    /// ## 缺锚点清单是什么
    /// 2026-11-03 用户确认「原 54 条未修实际几乎全修」后做的批量翻正：状态翻成「已修」，但其中 46 条
    /// 还没有锚点。清单就是这 46 条的**豁免基线 + 待办列表**（每行还标了"回归用例该写在哪"），
    /// 只许降不许升——补一条锚点就从清单删一条。
    /// </summary>
    public class BugIndexAuditTests : TestRunner
    {
        private const string IndexPath = "文档/进度与核查/BUG编号索引.md";
        private const string TestsDir = "res://Script/Tests";
        private const string MissingSectionHead = "## 已修但缺回归锚点";

        /// <summary>缺锚点清单基线（只许降）。补完锚点后**必须**下调此处并在提交信息里说明。</summary>
        private const int MissingAnchorBaseline = 12;

        private static string ReadProjectText(string resRelative)
        {
            try
            {
                using var f = FileAccess.Open("res://" + resRelative, FileAccess.ModeFlags.Read);
                return f?.GetAsText();
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>解析索引明细表：`| \`编号\` | 卡 | 问题 | 状态 | 防线 |` ⇒ (编号, 状态)。</summary>
        private static List<(string Id, string Status)> ParseIndex(string md, out int badRows)
        {
            var list = new List<(string, string)>();
            badRows = 0;
            if (string.IsNullOrEmpty(md)) return list;
            bool inDetail = false;
            foreach (var raw in md.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("## 明细", StringComparison.Ordinal)) { inDetail = true; continue; }
                if (!inDetail) continue;                       // 只认「明细」节，别把清单/汇总当明细
                if (!line.StartsWith("|", StringComparison.Ordinal)) continue;
                var parts = line.Split('|');
                if (parts.Length < 6) continue;
                string id = parts[1].Trim().Trim('`').Trim();
                if (!id.StartsWith("B-", StringComparison.Ordinal)) continue;
                string status = parts[4].Trim();
                if (status.Length == 0) { badRows++; continue; }
                list.Add((id, status));
            }
            return list;
        }

        /// <summary>解析「## 已修但缺回归锚点」一节的三列表：`| 编号 | 卡 | 建议套件 |`。</summary>
        private static List<string> ParseMissingAnchorList(string md)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(md)) return list;
            bool inSection = false;
            foreach (var raw in md.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith(MissingSectionHead, StringComparison.Ordinal)) { inSection = true; continue; }
                if (inSection && line.StartsWith("## ", StringComparison.Ordinal)) break;
                if (!inSection || !line.StartsWith("|", StringComparison.Ordinal)) continue;
                var parts = line.Split('|');
                if (parts.Length < 4) continue;
                string id = parts[1].Trim().Trim('`').Trim();
                if (id.StartsWith("B-", StringComparison.Ordinal)) list.Add(id);
            }
            return list;
        }

        /// <summary>解析「## 状态汇总」表：`| 状态 | 条数 | 说明 |` ⇒ {状态: 条数}。</summary>
        private static Dictionary<string, int> ParseSummary(string md)
        {
            var map = new Dictionary<string, int>();
            if (string.IsNullOrEmpty(md)) return map;
            bool inSection = false;
            foreach (var raw in md.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("## 状态汇总", StringComparison.Ordinal)) { inSection = true; continue; }
                if (inSection && line.StartsWith("## ", StringComparison.Ordinal)) break;
                if (!inSection || !line.StartsWith("|", StringComparison.Ordinal)) continue;
                var parts = line.Split('|');
                if (parts.Length < 4) continue;
                string key = parts[1].Trim();
                if (key.Length == 0 || key == "状态" || key.StartsWith("---", StringComparison.Ordinal)) continue;
                if (int.TryParse(parts[2].Trim(), out int n)) map[key] = n;
            }
            return map;
        }

        /// <summary>
        /// 锚点判定：`【编号】`，允许带后缀（`【B-JC114-3·2026-10-30 实测】`），
        /// 但编号后**不得紧跟数字**（否则 `B-JC114-3` 会误命中 `B-JC114-31`）。
        /// </summary>
        private static bool HasAnchor(string src, string id)
            => Regex.IsMatch(src, "【\\s*" + Regex.Escape(id) + "(?![0-9])");

        /// <summary>把 `Script/Tests/` 下所有 .cs 拼成一份文本（**排除本文件自身**，否则本文里的示例编号会自我命中）。</summary>
        private static string AllTestSources(out int files, out string error)
        {
            files = 0;
            error = null;
            var sb = new System.Text.StringBuilder();
            using var dir = DirAccess.Open(TestsDir);
            if (dir == null) { error = $"无法打开 {TestsDir}"; return ""; }
            foreach (var f in dir.GetFiles())
            {
                if (!f.EndsWith(".cs", StringComparison.Ordinal)) continue;
                if (f.StartsWith("BugIndexAuditTests", StringComparison.Ordinal)) continue;
                string txt = ReadProjectText("Script/Tests/" + f);
                if (txt == null) { error = $"无法读取 {TestsDir}/{f}"; return ""; }
                files++;
                sb.Append('\n').Append(txt);
            }
            return sb.ToString();
        }

        /// <summary>①【正向】索引里标「已修」且不在缺锚点清单里的 bug，必须有回归锚点。</summary>
        public void TestBugIndex_已修条目必须有锚点()
        {
            string md = ReadProjectText(IndexPath);
            Assert.IsNotNull(md, $"索引文件不可读：{IndexPath}（判据会因读不到而永远绿）");

            var rows = ParseIndex(md, out int badRows);
            Assert.IsTrue(rows.Count >= 40,
                $"索引应解析出 ≥40 条 bug（实际 {rows.Count}）：解析失效会让本判据永远绿；坏行 {badRows}");

            var missing = new HashSet<string>(ParseMissingAnchorList(md));
            Assert.IsTrue(missing.Count > 0,
                "缺锚点清单解析为空：要么清单被删（那么所有『已修』都得有锚点），要么解析失效，两者都必须当场暴露");

            string src = AllTestSources(out int files, out string err);
            Assert.IsNull(err, err ?? "");
            Assert.IsTrue(files >= 100, $"应扫到 ≥100 个测试源码文件（实际 {files}）");

            var bad = new List<string>();
            foreach (var r in rows)
            {
                if (!r.Status.Contains("已修", StringComparison.Ordinal)) continue;
                if (missing.Contains(r.Id)) continue;
                if (!HasAnchor(src, r.Id)) bad.Add(r.Id);
            }

            Assert.AreEqual(0, bad.Count,
                "以下 bug 标『已修』、不在缺锚点清单里，但 `Script/Tests/` 里没有 `【编号】` 锚点 ⇒ "
                + "「修了」这件事没有回归证据（改坏了没人知道）：\n  " + string.Join("\n  ", bad)
                + "\n两种修法：① 在覆盖该 bug 的用例注释里加 `【" + (bad.Count > 0 ? bad[0] : "B-JCxxx-n") + "】`；"
                + "② 若确实还没写用例，把它登记进「已修但缺回归锚点」清单（基线只许降）。");
        }

        /// <summary>②【反向·本轮新增】源码里有锚点 ⇒ 台账状态不得是「未修」。</summary>
        public void TestBugIndex_有锚点的编号不得标未修()
        {
            string md = ReadProjectText(IndexPath);
            Assert.IsNotNull(md, $"索引文件不可读：{IndexPath}");
            var rows = ParseIndex(md, out _);
            Assert.IsTrue(rows.Count >= 40, $"索引应解析出 ≥40 条（实际 {rows.Count}）");

            string src = AllTestSources(out int files, out string err);
            Assert.IsNull(err, err ?? "");
            Assert.IsTrue(files >= 100, $"应扫到 ≥100 个测试源码文件（实际 {files}）");

            var contradictions = new List<string>();
            foreach (var r in rows)
            {
                if (!r.Status.Contains("未修", StringComparison.Ordinal)) continue;
                if (HasAnchor(src, r.Id)) contradictions.Add(r.Id);
            }

            Assert.AreEqual(0, contradictions.Count,
                "以下 bug 在测试源码里**已经有 `【编号】` 锚点**（说明有人写了守护用例），台账却还标『未修』"
                + " ⇒ 状态列再次失真（2026-11-03 那次批量翻正就是治这个病）：\n  "
                + string.Join("\n  ", contradictions)
                + "\n修法：核对实现后把状态改成『已修』；若用例其实是 [KnownDefect] 锚点，请在台账备注里写明。");
        }

        /// <summary>③【基线】缺锚点清单：只许降、双向自洽（清单内已修且无锚点；有锚点的必须移出）。</summary>
        public void TestBugIndex_缺锚点清单只许降()
        {
            string md = ReadProjectText(IndexPath);
            Assert.IsNotNull(md, $"索引文件不可读：{IndexPath}");
            var rows = ParseIndex(md, out _);
            var statusOf = new Dictionary<string, string>();
            foreach (var r in rows) statusOf[r.Id] = r.Status;

            var missing = ParseMissingAnchorList(md);
            Assert.IsTrue(missing.Count > 0, "缺锚点清单为空 ⇒ 要么待办已清零（很好，请把基线改成 0），要么解析失效");

            string src = AllTestSources(out _, out string err);
            Assert.IsNull(err, err ?? "");

            Assert.IsTrue(missing.Count <= MissingAnchorBaseline,
                $"缺锚点清单 {missing.Count} 条 > 基线 {MissingAnchorBaseline}：本清单**只许降**。"
                + "要么补锚点，要么说明为什么新增了一条『已修但无证据』的条目（新增只能写『未修』或先写用例）。");

            var unknown = new List<string>();     // 清单里有、明细里没有
            var wrongStatus = new List<string>(); // 清单里有、但状态不是已修
            var alreadyAnchored = new List<string>(); // 清单里有、但已经有锚点（应移出）
            foreach (var id in missing)
            {
                if (!statusOf.TryGetValue(id, out string st)) { unknown.Add(id); continue; }
                if (!st.Contains("已修", StringComparison.Ordinal)) wrongStatus.Add(id);
                else if (HasAnchor(src, id)) alreadyAnchored.Add(id);
            }

            Assert.AreEqual(0, unknown.Count, "缺锚点清单里出现明细表中不存在的编号：\n  " + string.Join("\n  ", unknown));
            Assert.AreEqual(0, wrongStatus.Count,
                "缺锚点清单里的编号状态不是『已修』（清单语义＝已修但缺证据）：\n  " + string.Join("\n  ", wrongStatus)
                + "\n修法：真没修就从清单删除并改状态为『未修』。");
            Assert.AreEqual(0, alreadyAnchored.Count,
                "以下编号**已经有 `【编号】` 锚点**，必须从「已修但缺回归锚点」清单里删掉（并把基线下调）：\n  "
                + string.Join("\n  ", alreadyAnchored));

            GD.Print($"[BUG索引] 缺锚点清单 {missing.Count}/{MissingAnchorBaseline}（只许降）");
        }

        /// <summary>④ 编号必须唯一（重复编号会让门禁静默失配：一条用例锚点"命中"了两个 bug）。</summary>
        public void TestBugIndex_编号必须唯一()
        {
            string md = ReadProjectText(IndexPath);
            Assert.IsNotNull(md, $"索引文件不可读：{IndexPath}");
            var rows = ParseIndex(md, out _);
            Assert.IsTrue(rows.Count >= 40, $"索引应解析出 ≥40 条（实际 {rows.Count}）");

            var seen = new HashSet<string>();
            var dup = new List<string>();
            foreach (var r in rows)
                if (!seen.Add(r.Id)) dup.Add(r.Id);

            Assert.AreEqual(0, dup.Count,
                "索引里有重复编号（编号只增不改；重复会让一个锚点同时命中两条 bug）：\n  "
                + string.Join("\n  ", dup));
        }

        /// <summary>⑤ 状态汇总表的数字必须与明细表实际条数一致（旧表曾写「已修 47」而实际 49，无人发现）。</summary>
        public void TestBugIndex_汇总表必须与明细一致()
        {
            string md = ReadProjectText(IndexPath);
            Assert.IsNotNull(md, $"索引文件不可读：{IndexPath}");
            var rows = ParseIndex(md, out _);
            var summary = ParseSummary(md);
            Assert.IsTrue(summary.Count >= 3,
                $"状态汇总表应解析出 ≥3 行（实际 {summary.Count}）：解析失效会让一致性检查空跑");

            var actual = new Dictionary<string, int>();
            foreach (var r in rows)
            {
                string key = r.Status;
                actual[key] = actual.TryGetValue(key, out int n) ? n + 1 : 1;
            }

            var bad = new List<string>();
            foreach (var kv in actual)
            {
                if (!summary.TryGetValue(kv.Key, out int declared))
                    bad.Add($"『{kv.Key}』明细 {kv.Value} 条，汇总表里没有这一行");
                else if (declared != kv.Value)
                    bad.Add($"『{kv.Key}』汇总表写 {declared}，明细实际 {kv.Value}");
            }
            foreach (var kv in summary)
                if (!actual.ContainsKey(kv.Key))
                    bad.Add($"汇总表多出『{kv.Key}』{kv.Value} 条，明细里一条都没有");

            Assert.AreEqual(0, bad.Count,
                "状态汇总表与明细表不一致（汇总表是给人看的，一旦撒谎比没有更糟）：\n  "
                + string.Join("\n  ", bad));
        }

        /// <summary>⑥ 解析自检：条目数与状态分布必须像样，防"文件改格式 ⇒ 解析不到 ⇒ 全绿"。</summary>
        public void TestBugIndex_解析自检()
        {
            string md = ReadProjectText(IndexPath);
            Assert.IsNotNull(md, $"索引文件不可读：{IndexPath}");
            var rows = ParseIndex(md, out _);

            int notFixed = 0, fixedCount = 0;
            foreach (var r in rows)
            {
                if (r.Status.Contains("已修", StringComparison.Ordinal)) fixedCount++;
                else notFixed++;
            }

            Assert.IsTrue(notFixed > 0,
                $"索引里应有『尚未处理』的 bug（实际 {notFixed} 条）——若一条都没有，说明状态列被批量勾成了已修，门禁失去区分度");
            Assert.IsTrue(fixedCount > 0, "索引里应有『已修』条目（否则判据①永远空跑）");
            Assert.IsTrue(rows.Count >= 100, $"明细应 ≥100 条（实际 {rows.Count}）：解析口径一改就要在这里暴露");

            GD.Print($"[BUG索引] 共 {rows.Count} 条：已修 {fixedCount} / 其他 {notFixed}");
        }
    }
}
