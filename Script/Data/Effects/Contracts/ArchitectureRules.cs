using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Script.Data.Effects.Contracts
{
    /// <summary>
    /// 【S11.2】源码类型索引。**这是文件系统事实，不是语义断言**：它只回答"哪个类型名定义在哪个文件"，
    /// 以及"这个文件的文本里出现过某个标识符没有"。
    ///
    /// <para>为什么需要它：`Wired=true` 只是登记表上的一个布尔值。要让"已迁移消费者是否真的调用了
    /// 公共入口"变成机器可判的，必须能从一个符号（`EffectEngine.Draw`）走到源文件，再在文件里找入口符号。
    /// 符号→文件这一半是结构事实，扫一次即可；语义对错仍由行为用例承担。</para>
    /// </summary>
    public interface ITypeSourceIndex
    {
        /// <summary>已索引的源文件（相对仓库根，`/` 分隔，序数升序）。空表示没扫到——调用方必须判失败。</summary>
        IReadOnlyList<string> Files { get; }

        /// <summary>类型名 → 定义它的文件（可能多个：`partial` 就是这么用的）。</summary>
        IReadOnlyList<string> FilesOfType(string typeName);

        /// <summary>读文件文本（相对路径）。取不到返回 false，**不返回空串冒充"文件里什么都没有"**。</summary>
        bool TryReadFile(string relativePath, out string text);
    }

    /// <summary>扫 `Script/**/*.cs` 的真实实现。不缓存整库文本（只在被问到时读并记住）。</summary>
    public sealed class SourceTypeIndex : ITypeSourceIndex
    {
        private static readonly Regex TypeDecl = new(
            "^[ \t]*(?:\\[[^\\]]*\\][ \t]*)*(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|unsafe|new|file)[ \t]+)*" +
            "(class|record|struct|interface|enum)[ \t]+([A-Za-z_][A-Za-z0-9_]*)",
            RegexOptions.Compiled | RegexOptions.Multiline);

        private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
        {
            "class", "record", "struct", "interface", "enum", "where", "partial",
        };

        private readonly List<string> _files = new();
        private readonly Dictionary<string, List<string>> _byType = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _text = new(StringComparer.Ordinal);
        private readonly string _root;

        private SourceTypeIndex(string root) => _root = root;

        public IReadOnlyList<string> Files => _files;

        /// <summary>
        /// 扫项目 Script 与 Cards 中的生产源码。一个文件都没扫到 ⇒ 返回空索引，
        /// 由 <see cref="ArchitectureRules.ValidateArchitecture"/> 判 `SCAN.EMPTY`（空扫描不得当作通过）。
        /// </summary>
        public static SourceTypeIndex LoadScriptTree(string projectRootAbs)
        {
            var idx = new SourceTypeIndex(projectRootAbs);
            var opts = new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0,
            };
            var sources = new[] { "Script", "Cards" }.Select(folder => Path.Combine(projectRootAbs, folder))
                .Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", opts));
            foreach (string abs in sources)
            {
                string rel = idx.Relative(abs);
                idx._files.Add(rel);
                string text;
                try { text = File.ReadAllText(abs); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }

                foreach (Match m in TypeDecl.Matches(text))
                {
                    string name = m.Groups[2].Value;
                    if (Keywords.Contains(name)) continue;
                    if (!idx._byType.TryGetValue(name, out var list))
                        idx._byType[name] = list = new List<string>();
                    if (!list.Contains(rel)) list.Add(rel);
                }
            }
            idx._files.Sort(StringComparer.Ordinal);
            foreach (var list in idx._byType.Values) list.Sort(StringComparer.Ordinal);
            return idx;
        }

        private string Relative(string abs)
        {
            string root = _root.Replace('\\', '/').TrimEnd('/') + "/";
            string norm = abs.Replace('\\', '/');
            return norm.StartsWith(root, StringComparison.Ordinal)
                ? norm.Substring(root.Length)
                : norm;
        }

        public IReadOnlyList<string> FilesOfType(string typeName)
            => !string.IsNullOrWhiteSpace(typeName) && _byType.TryGetValue(typeName.Trim(), out var list)
                ? list
                : (IReadOnlyList<string>)Array.Empty<string>();

        public bool TryReadFile(string relativePath, out string text)
        {
            text = null;
            if (string.IsNullOrWhiteSpace(relativePath)) return false;
            if (_text.TryGetValue(relativePath, out text)) return text != null;
            string abs = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                if (!File.Exists(abs)) { _text[relativePath] = null; return false; }
                text = File.ReadAllText(abs);
                _text[relativePath] = text;
                return true;
            }
            catch (IOException) { _text[relativePath] = null; return false; }
            catch (UnauthorizedAccessException) { _text[relativePath] = null; return false; }
        }
    }

    /// <summary>
    /// 【S11.2】架构级反例判据。**不判断卡的语义对错**，只判三件事：
    /// ① 每条 `Wired` 消费者的符号能落到真实类型上（防"写了不存在的消费者"）；
    /// ② 每条 `Wired` 消费者的文件里能找到本契约的某个入口／上游消费者符号（防"标了接线但代码没动"）；
    /// ③ 空扫描、无消费者、无公共入口一律报违规（防"删掉校验对象换绿"）。
    ///
    /// <para>**强度边界写清楚**：② 是**可达性**判据。符号出现在文件里可能来自注释、相邻方法或同名局部变量，
    /// 所以它能挡住"Wired 开着但代码根本没改"，挡不住"接了入口之后又写了一层分叉"。
    /// 后者仍需真实行为用例（卡级承诺＋场景）。不把可达性说成"语义已验证"。</para>
    /// </summary>
    public static class ArchitectureRules
    {
        /// <summary>符号拆段：`EffectEngine.Draw（card）` → `[EffectEngine, Draw]`（去括号注释与泛型实参）。</summary>
        public static List<string> SymbolSegments(string symbol)
        {
            string s = (symbol ?? "").Trim();
            int cut = s.IndexOfAny(new[] { '（', '(' });
            if (cut >= 0) s = s.Substring(0, cut);
            cut = s.IndexOf('<');
            if (cut >= 0) s = s.Substring(0, cut);
            return s.Split('.').Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .ToList();
        }

        /// <summary>符号里**第一个能定位到源文件**的段即类型名；一个都定位不到返回 null。</summary>
        public static string ResolveTypeName(string symbol, ITypeSourceIndex index)
        {
            foreach (var seg in SymbolSegments(symbol))
                if (index.FilesOfType(seg).Count > 0) return seg;
            return null;
        }

        public static List<RuleViolation> ValidateArchitecture(
            IReadOnlyList<EffectContractDescriptor> contracts,
            ITypeSourceIndex index,
            string sourceLabel = "Script/Data/Effects/Contracts/EffectContractRegistry.cs")
        {
            var v = new List<RuleViolation>();
            if (contracts == null || contracts.Count == 0)
            {
                v.Add(Make(null, "contracts", sourceLabel, "契约集合为空（SCAN.EMPTY）——空扫描不得当作架构通过"));
                return v;
            }
            if (index == null || index.Files.Count == 0)
            {
                v.Add(Make(null, "sourceIndex", sourceLabel,
                    "源码索引为空（SCAN.EMPTY）——没有类型→文件索引就无法验证消费者落在哪里，" +
                    "不能因为『找不到』就当作『没问题』"));
                return v;
            }

            foreach (var c in contracts)
            {
                string id = c.ContractId;

                if (c.Consumers.Count == 0)
                    v.Add(Make(id, "consumers", sourceLabel,
                        "契约没有任何消费者登记——『没有消费者的契约』与『没人用的空壳』外观相同，必须显式写明"));

                if (c.SharedEntrySymbols.Count == 0)
                {
                    v.Add(Make(id, "sharedEntrySymbols", sourceLabel,
                        "契约未声明公共入口符号——没有入口就无法判定消费者是否绕过公共判定"));
                    continue;   // 没有入口时下面的可达性判定无意义，避免刷屏
                }

                // ① 入口符号必须落在真实文件里，且文件文本里真的出现了该方法名（防改名后残留）
                var reach = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in c.SharedEntrySymbols)
                {
                    var segs = SymbolSegments(entry);
                    if (segs.Count == 0)
                    {
                        v.Add(Make(id, "sharedEntrySymbols", sourceLabel, "公共入口符号为空串"));
                        continue;
                    }
                    string type = ResolveTypeName(entry, index);
                    if (type == null)
                    {
                        v.Add(Make(id, "sharedEntrySymbols", sourceLabel,
                            $"公共入口 {entry} 无法定位到源文件（类型不存在或符号拼错）"));
                        continue;
                    }
                    string member = segs[segs.Count - 1];
                    var files = index.FilesOfType(type);
                    bool seen = files.Any(f => index.TryReadFile(f, out var t) && t != null
                                               && t.IndexOf(member, StringComparison.Ordinal) >= 0);
                    if (!seen)
                        v.Add(Make(id, "sharedEntrySymbols", sourceLabel,
                            $"公共入口 {entry} 的类型 {type} 存在（{files.Count} 个文件），但文件里找不到标识符 {member}（疑似改名/删除）"));
                    reach.Add(member);
                    reach.Add(type);
                }
                if (reach.Count == 0) continue;

                // ② 每条 Wired 消费者：符号要能落地，文件里要能找到入口（或已被接受的上游消费者）
                var wired = c.Consumers.Where(x => x.Wired).ToList();
                if (wired.Count == 0) continue;

                var pending = new List<(ContractConsumerBinding binding, List<string> files, string member)>();
                foreach (var w in wired)
                {
                    var segs = SymbolSegments(w.Symbol);
                    string type = ResolveTypeName(w.Symbol, index);
                    if (type == null || segs.Count == 0)
                    {
                        v.Add(Make(id, "consumers", sourceLabel,
                            $"消费者 {w.Symbol} 无法定位到源文件（类型不存在或符号拼错）"));
                        continue;
                    }
                    pending.Add((w, index.FilesOfType(type).ToList(), segs[segs.Count - 1]));
                }

                // 不动点：接上入口的消费者本身也算"可达"，薄适配层（只转调上游）才能被认出来。
                bool changed = true;
                int rounds = 0;
                while (changed && pending.Count > 0 && rounds++ <= wired.Count + 1)
                {
                    changed = false;
                    for (int i = pending.Count - 1; i >= 0; i--)
                    {
                        var (binding, files, member) = pending[i];
                        bool hit = files.Any(f => index.TryReadFile(f, out var t) && t != null
                                                  && reach.Any(sym => t.IndexOf(sym, StringComparison.Ordinal) >= 0));
                        if (!hit) continue;
                        reach.Add(member);   // 接上入口的消费者本身算可达，薄适配层才能被认出来
                        pending.RemoveAt(i);
                        changed = true;
                    }
                }

                foreach (var (binding, files, member) in pending)
                {
                    string where = files.Count == 1 ? files[0] : string.Join("／", files);
                    v.Add(Make(id, "consumers", sourceLabel,
                        $"消费者 {binding.Symbol} 标记为已接线，但 {where} 里找不到本契约任何公共入口" +
                        $"（入口：{string.Join("、", c.SharedEntrySymbols)}），也找不到任何已接线的上游消费者" +
                        "—— 疑似仍走自己的分支"));
                }
            }

            return v;
        }

        private static RuleViolation Make(string id, string field, string loc, string msg)
            => new() { RecordId = id, Field = field, Location = loc, Message = msg };
    }
}
