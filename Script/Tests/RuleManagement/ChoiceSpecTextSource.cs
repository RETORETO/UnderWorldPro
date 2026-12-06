using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using Script.Data.Cards;

namespace Script.Tests
{
    /// <summary>
    /// 【S11.3·2026-11-16 第三轮 §四.3「ChoiceSpec 生成视图」】把决策窗声明里的**卡名／卡文**改成
    /// **由卡资源生成的视图**，不再依赖手抄。
    ///
    /// <para>**修的是什么**：`ChoiceSpec` 里 `CardName` / `CardText` 是当初为了让评审不用翻卡而手抄进去的
    /// ——两份事实（`.tres` 与声明表）从此各写各的。卡文一改（哪怕是错别字级别的修订），声明表就悄悄过期，
    /// 而所有"声明与卡数据一致"的判据查的都是 `EffectId`／`Timing`，**没有一个看文本**。
    /// 于是最该被核对的东西（这张卡的窗口是为哪句话登记的）反而无人核对。</para>
    ///
    /// <para>**做法**：本类从 `.tres` **生成**文本视图（`BuildView`），并提供**漂移判定**（`Verify`）：
    ///  · 声明表里若还抄着文本，必须与资源逐字一致，否则报漂移；
    ///  · 新登记的条目一律不抄（`ChoiceSpecsXQ.S(id, …)` 重载），文本只由本视图提供。
    /// 这样"手抄"从**事实来源**退化成**可删除的缓存**，且缓存一旦过期立刻被判红。</para>
    ///
    /// <para>**没做什么（写清楚免得读成已收口）**：① 既有 60 余条 JC／JZ／WM 条目里的手抄文本**尚未删除**
    /// （本轮只保证它们不许漂移，删除是纯机械清理，留给下一批）；② 本视图目前只在测试进程内使用，
    /// **没有**落成 `文档/进度与核查/规则契约/生成/choice-specs.json` 产物（那需要接入 `export` 的产物清单
    /// 与证据轴，属单独一批）。</para>
    /// </summary>
    public static class ChoiceSpecTextSource
    {
        /// <summary>一张卡的文本视图（全部来自资源，不是声明表）。</summary>
        public sealed class SpecTextView
        {
            public string CardId;
            public string CardName;
            /// <summary>卡面全文（含 FAQ 段）。</summary>
            public string CardText;
            /// <summary>去掉 FAQ 段后的正文（审计判据用的就是这一段）。</summary>
            public string CardTextWithoutFaq;
            /// <summary>声明表里是否还抄着文本（true＝缓存，需与资源一致）。</summary>
            public bool TableCopiedName;
            public bool TableCopiedText;
        }

        public sealed class Result
        {
            public List<SpecTextView> Views { get; } = new();
            /// <summary>声明表抄了文本、但与资源不一致（必须为空）。</summary>
            public List<string> Drift { get; } = new();
            /// <summary>资源里找不到这张卡（CardId 拼错／卡被删）。</summary>
            public List<string> Missing { get; } = new();
        }

        /// <summary>从资源生成视图，并核对"表里若抄了就必须一致"。</summary>
        public static Result Build(IEnumerable<ChoiceSpec> specs, Func<string, PlayerCardData> loader)
        {
            var result = new Result();
            // 资源是 Godot 对象：整轮生成期间必须**保持强引用**（否则中途被 GC 终结，
            // mono 侧会报 `Condition "gchandle.is_released()" is true`）。放在局部列表里，
            // 生命周期只覆盖本次生成——不要放进静态缓存（那会把对象留到引擎拆解之后，反而必崩）。
            var keepAlive = new List<BaseCardData>();
            foreach (var spec in specs)
            {
                if (spec == null || string.IsNullOrEmpty(spec.CardId)) continue;
                BaseCardData tmpl = spec.CardId.StartsWith("MS", StringComparison.Ordinal)
                    ? LoadCouncilByCardId(spec.CardId) : loader?.Invoke(spec.CardId);
                if (tmpl == null)
                {
                    result.Missing.Add(spec.CardId);
                    continue;
                }
                keepAlive.Add(tmpl);

                string full = tmpl is CouncilCardData council ? council.CardText ?? "" : JoinLines((PlayerCardData)tmpl);
                var view = new SpecTextView
                {
                    CardId = spec.CardId,
                    CardName = tmpl.CardName,
                    CardText = full,
                    CardTextWithoutFaq = StripFaq(full),
                    TableCopiedName = !string.IsNullOrEmpty(spec.CardName),
                    TableCopiedText = !string.IsNullOrEmpty(spec.CardText),
                };
                result.Views.Add(view);

                if (view.TableCopiedName && !Same(spec.CardName, tmpl.CardName))
                    result.Drift.Add($"{spec.CardId}: 表里的卡名『{spec.CardName}』≠ 资源『{tmpl.CardName}』");
                if (view.TableCopiedText && !Same(Normalize(spec.CardText), Normalize(full)))
                    result.Drift.Add($"{spec.CardId}: 表里的卡文与资源不一致（卡文改过但声明表没跟上）");
            }
            return result;
        }

        private static bool Same(string a, string b)
            => string.Equals(a ?? "", b ?? "", StringComparison.Ordinal);

        private static string Normalize(string s)
            => (s ?? "").Replace("\r", "").Replace("\n", "").Trim();

        private static string JoinLines(PlayerCardData tmpl)
        {
            var sb = new StringBuilder();
            if (tmpl?.Effects != null)
                foreach (var line in tmpl.Effects)
                    if (!string.IsNullOrEmpty(line)) sb.Append(line).Append(' ');
            return sb.ToString().Trim();
        }

        private static string StripFaq(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int faq = s.IndexOf("FAQ：", StringComparison.Ordinal);
            return (faq >= 0 ? s.Substring(0, faq) : s).Trim();
        }

        /// <summary>卡号 → 资源路径（**扫一次建表**；逐次 `DirAccess` 扫描在大批量加载时既慢又不稳）。</summary>
        private static readonly Dictionary<string, string> PathByCardId = new(StringComparer.Ordinal);

        /// <summary>已加载模板的强引用（**进程级**）。Godot 资源在 finalizer 里被回收会让 mono 直接崩
        /// （`Condition "gchandle.is_released()" is true`，本类实测过），故本工具类干脆不释放。</summary>
        private static readonly List<PlayerCardData> StrongRefs = new();
        private static readonly List<CouncilCardData> CouncilRefs = new();

        public static CouncilCardData LoadCouncilByCardId(string cardId)
        {
            if (cardId == null || cardId.Length < 5 || !cardId.StartsWith("MS", StringComparison.Ordinal))
                return null;
            string dir = "res://Cards/Data/CouncilCards/" + cardId.Substring(2, 2) + "/";
            foreach (string file in DirAccess.GetFilesAt(dir))
            {
                if (!file.EndsWith(".tres", StringComparison.Ordinal)
                    || !file.StartsWith(cardId + "_", StringComparison.Ordinal)) continue;
                var council = ResourceLoader.Load<CouncilCardData>(dir + file);
                if (council != null) CouncilRefs.Add(council);
                return council;
            }
            return null;
        }

        public static PlayerCardData LoadByCardId(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return null;
            if (PathByCardId.Count == 0) BuildPathIndex();
            if (!PathByCardId.TryGetValue(cardId, out var path))
            {
                GD.PrintErr($"[ChoiceSpecText] 卡号 {cardId} 在 PlayerCards 各包里找不到资源");
                return null;
            }
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(path);
            if (tmpl != null)
            {
                Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
                StrongRefs.Add(tmpl);
            }
            return tmpl;
        }

        private static void BuildPathIndex()
        {
            const string root = "res://Cards/Data/PlayerCards/";
            foreach (var pack in DirAccess.GetDirectoriesAt(root))
            {
                string dir = root + pack + "/";
                foreach (var f in DirAccess.GetFilesAt(dir))
                {
                    if (!f.EndsWith(".tres", StringComparison.Ordinal)) continue;
                    int i = f.IndexOf('_');
                    if (i <= 0) continue;
                    PathByCardId[f.Substring(0, i)] = dir + f;
                }
            }
            GD.Print($"[ChoiceSpecText] 路径索引建好：{PathByCardId.Count} 张卡");
        }

        /// <summary>全部声明（含 XQ／JZ 等已并入表的包）。</summary>
        public static IEnumerable<ChoiceSpec> AllSpecs()
        {
            foreach (var kv in ChoiceSpecTable.All) yield return kv.Value;
        }
    }
}
