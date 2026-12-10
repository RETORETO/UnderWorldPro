using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;

namespace Script.IO
{
    /// <summary>
    /// 【转变·2026-11-08】按 UID / 路径取**卡模板**的唯一收口。
    ///
    /// 为什么需要它：`EffectEngine.LoadPlayerTemplateByUid` 用的是"UID 前导字母＝包名"这条约定
    /// （`JC001…` → `PlayerCards/JC/`），对玩家卡成立；但**秘社/地区卡的 UID 前缀推不出包名**
    /// （`MSJZ02` → 目录是 `CouncilCards/JZ/`，`MSLC05` → `CouncilCards/LC/`）。
    /// 转变要把 MSJZ02 换成 ZHMSJZ02，靠前缀猜路径必然失败，故：
    ///   ① 优先用卡面自带的 `AlternateFormPath`（作者写全路径，零猜测）；
    ///   ② 只给了 `AlternateFormUid` 时，扫描三个模板根目录按"文件名 == UID"命中一次并缓存。
    ///
    /// 缓存：模板是 `Resource`，这里持强引用避免同一份资源反复 `Load`（客户端曾因"同批资源二次 Load"
    /// 在重开局时撞过 FATAL，见 `RefCountedFinalizerGuard`）。转变是低频操作，缓存不构成内存负担。
    /// </summary>
    public static class CardTemplateLookup
    {
        /// <summary>模板根目录（与 `NetClientCardManager.TemplateDirs` 同源）。</summary>
        private static readonly string[] Roots =
        {
            "res://Cards/Data/PlayerCards",
            "res://Cards/Data/AreaCards",
            "res://Cards/Data/CouncilCards",
        };

        /// <summary>UID → 模板（已加载缓存；键为 UID，空 UID 不入表）。</summary>
        private static readonly Dictionary<string, BaseCardData> _cache = new();

        /// <summary>UID → 资源路径（首次按 UID 扫描时建立；扫描不到也记空串，避免反复扫盘）。</summary>
        private static readonly Dictionary<string, string> _pathIndex = new();

        /// <summary>
        /// UID → 模板（**由调用方主动登记**，与 <see cref="_cache"/> 分开）。
        ///
        /// 🔴 【Web 进对局卡死 · 2026-11-11 根因】客户端 `NetClientCardManager.EnsureTemplateIndex`
        /// 会先一口气 `ResourceLoader.Load` 全部 723 张模板；随后 `RebuildFromRef` 走
        /// `ResolveByUid(r.BaseTemplateUid)` 查"印刷面模板"时，因为 `_cache` 的键是**资源路径**而不是 UID，
        /// 用 UID 查必然 miss ⇒ 又对**同一资源** `ResourceLoader.Load` 一次。
        /// 同一 native 对象的二次 Load 在桌面端只是复用缓存，但在 browser-wasm 上会打到已释放的
        /// gchandle 上 ⇒ `Aborted()` + `RuntimeError: unreachable`，整个 wasm 进程直接死
        /// （与 `RefCountedFinalizerGuard` 处理的同一类事故；那边只能"排空旧包装"，这边可以从源头不二次 Load）。
        ///
        /// 症状特征（排查时很容易认错方向）：**只有第一张真实模板卡会崩**。隐藏占位卡在
        /// `RebuildFromRef` 开头 `if (r.IsHidden) return` 就返回了，根本走不到这里，所以前面的
        /// 几十张 `hidden_*` 全部正常，日志停在第一张具名卡上，看起来像"那张卡的数据有问题"。
        /// </summary>
        private static readonly Dictionary<string, BaseCardData> _byUid = new();

        /// <summary>
        /// 登记一批"已经加载过"的模板，供 <see cref="ResolveByUid"/> 直接命中。
        ///
        /// 调用时机：任何**整库加载**之后（客户端 `NetClientCardManager.EnsureTemplateIndex`、
        /// 单机/服务端 `GameInitializer`）。登记之后同类查询不再触碰 `ResourceLoader`，
        /// 既避免 wasm 二次 Load，也省掉按 UID 的全库扫盘。
        /// </summary>
        public static void RegisterTemplate(BaseCardData tmpl)
        {
            if (tmpl == null || string.IsNullOrEmpty(tmpl.UID)) return;
            _byUid[tmpl.UID] = tmpl;
        }

        /// <summary>批量登记（见 <see cref="RegisterTemplate"/>）。</summary>
        public static void RegisterTemplates(System.Collections.Generic.IEnumerable<BaseCardData> tmpls)
        {
            if (tmpls == null) return;
            foreach (var t in tmpls) RegisterTemplate(t);
        }

        /// <summary>清空缓存（重开局/测试用：模板资源需要在同一进程内重新 Load 时调用）。</summary>
        public static void ClearCache()
        {
            _cache.Clear();
            _pathIndex.Clear();
            _byUid.Clear();
        }

        /// <summary>
        /// 【测试观测点】真正调用 <see cref="ResourceLoader"/>`Load` 的次数。
        ///
        /// 为什么需要它：web 上"同一资源二次 Load"是 wasm abort，而 **headless 桌面端复现不了那个崩溃**
        /// （桌面只是复用缓存）。没有这个计数，"热路径不该再 Load"这条约束在 CI 里就完全不可见，
        /// 谁哪天把登记逻辑删了都不会红，只能等玩家在浏览器里卡死。
        /// </summary>
        public static int LoadCallCountForTest { get; private set; }

        /// <summary>【测试】清零加载计数。</summary>
        public static void ResetLoadCallCountForTest() => LoadCallCountForTest = 0;

        /// <summary>按路径取模板：不存在 ⇒ null（fail-closed，绝不返回近似模板）。</summary>
        public static BaseCardData LoadByPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            if (_cache.TryGetValue(path, out var cached) && cached != null) return cached;
            if (!ResourceLoader.Exists(path)) return null;
            LoadCallCountForTest++;
            var t = ResourceLoader.Load<BaseCardData>(path);
            if (t != null)
            {
                // 【W-1·2026-11-12】按路径加载成功后**顺手按 UID 登记**：
                // 这样"先按路径拿、后按 UID 拿"的混用场景也只剩一次 Load（见 `_byUid` 注释）。
                // 不登记的话，同一个模板会以 `_cache[path]` 与 `_cache[uid]` 两份身份共存，
                // 且 `ResolveByUid` 一旦查不到就有再 Load 一次的机会 —— 正是 wasm abort 的入口。
                RegisterTemplate(t);
                // 【⑯·2026-11-11】**转变面模板必须在这里补做效果注入**：
                // `CardIndexBuilder.Build()` 把 `ZH…` 前缀（另一面）当同一个卡的投影跳过，不进卡索引
                // ⇒ `ZHJZ065` 这类模板从来没走过卡索引的 `CardEffectFactory.EnsureEffects`，
                // `EffectDataList` 是**空**的。于是"转过去"之后新面的持续/触发效果一条都不存在
                // （实测：ZHJZ065 转完防御力仍 0，当场满足 0 ≥ 0 的死亡判据而暴毙）。
                // `EnsureEffects` 自带 `_effectsInjected` 幂等守卫，对已注入的模板重复调用无副作用。
                if (t is PlayerCardData pcd) CardEffectFactory.EnsureEffects(pcd);
                _cache[path] = t;
            }
            return t;
        }

        /// <summary>
        /// 【W-1·2026-11-12】玩家卡模板的唯一取用入口（构筑 / 卡组校验 / 卡组初始化 / 效果引擎都走这里）。
        /// 语义：类型不对 ⇒ null（不静默转型）。
        ///
        /// 为什么必须有它：browser-wasm 上**对同一资源二次 `ResourceLoader.Load`** 会打到已释放的
        /// gchandle ⇒ `Aborted()`，整个 wasm 进程死（见 `_byUid` 的注释）。原先这些调用点各写各的
        /// 裸 `ResourceLoader.Load`，谁先在别处把模板加载过，第二次调用点就成了雷 —— 而**桌面端复现不了**，
        /// 只能靠"路径在进程内最多 Load 一次"这条不变量来防。
        /// </summary>
        public static PlayerCardData LoadPlayerByPath(string path) => LoadByPath(path) as PlayerCardData;

        /// <summary>【W-1】秘社卡模板的唯一取用入口（卡组校验 / 秘社替换 / 构筑面板）。</summary>
        public static CouncilCardData LoadCouncilByPath(string path) => LoadByPath(path) as CouncilCardData;

        /// <summary>【W-1】地区卡模板的唯一取用入口（世界牌堆加载）。</summary>
        public static AreaCardData LoadAreaByPath(string path) => LoadByPath(path) as AreaCardData;

        /// <summary>按 UID 取模板：先走"前缀＝包名"快路径，再退回全库扫描；找不到 ⇒ null。</summary>
        public static BaseCardData ResolveByUid(string uid)
        {
            if (string.IsNullOrWhiteSpace(uid)) return null;
            // 已登记（整库加载过）⇒ 直接命中，**绝不**再走 ResourceLoader（见 `_byUid` 的注释）。
            if (_byUid.TryGetValue(uid, out var registered) && registered != null) return registered;
            if (_cache.TryGetValue(uid, out var cached) && cached != null) return cached;

            // 快路径：玩家卡/地区卡/秘社卡的 UID 前导字母多数就是包名（JC001 → JC）
            string folder = WebSafeText.LeadingAsciiLetters(uid, "");
            if (!string.IsNullOrEmpty(folder))
                foreach (var root in Roots)
                {
                    var fast = LoadByPath($"{root}/{folder}/{uid}.tres");
                    if (fast != null) { _cache[uid] = fast; return fast; }
                }

            // 慢路径：全库扫描（结果按 UID 记入索引，含"没找到"）
            string hitPath = IndexOf(uid);
            if (string.IsNullOrEmpty(hitPath)) return null;
            var t = LoadByPath(hitPath);
            if (t != null) _cache[uid] = t;
            return t;
        }

        /// <summary>读取 <paramref name="from"/> 声明的"转变后那一面"；这张卡不具备转变能力 ⇒ null。</summary>
        public static BaseCardData ResolveAlternateForm(BaseCardData from)
        {
            if (from == null) return null;
            if (!string.IsNullOrWhiteSpace(from.AlternateFormPath))
            {
                var byPath = LoadByPath(from.AlternateFormPath);
                if (byPath != null) return byPath;
                GD.PrintErr($"[CardTemplateLookup] ⚠ {from.UID} 的 AlternateFormPath 加载失败：" +
                            $"{from.AlternateFormPath}（将按 AlternateFormUid 兜底）");
            }
            return ResolveByUid(from.AlternateFormUid);
        }

        /// <summary>UID → 路径（懒建索引；命中不了返回空串并记住"没有"）。</summary>
        private static string IndexOf(string uid)
        {
            if (_pathIndex.TryGetValue(uid, out var known)) return known;
            foreach (var root in Roots)
                foreach (var p in ResourceDirScan.TresRecursive(root))
                {
                    string file = p.Substring(p.LastIndexOf('/') + 1);
                    if (file.EndsWith(".tres", System.StringComparison.Ordinal))
                        file = file.Substring(0, file.Length - ".tres".Length);
                    if (_pathIndex.ContainsKey(file)) continue;
                    _pathIndex[file] = p;
                }
            if (!_pathIndex.TryGetValue(uid, out var path))
            {
                _pathIndex[uid] = "";
                return "";
            }
            return path;
        }
    }
}
