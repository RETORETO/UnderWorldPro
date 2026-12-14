using System;
using System.Text;
using Godot;
using Script.Data.Cards;

namespace Script.Tests
{
/// <summary>
/// 【Web「进对局就卡死」· 2026-11-11】模板查表"不得二次加载"的守门。
///
/// 事故：客户端 `NetClientCardManager.EnsureTemplateIndex` 先一口气 Load 完 723 张模板；
/// 紧接着 `CardManager.RebuildFromRef` 为了拿"印刷面模板"调 `CardTemplateLookup.ResolveByUid`。
/// 该方法的 `_cache` 键是**资源路径**、不是 UID，用 UID 查必然 miss ⇒ 对**同一资源**再 Load 一次。
/// 桌面端只是复用缓存，browser-wasm 上却会打到已释放的 gchandle ⇒ `Aborted()` +
/// `RuntimeError: unreachable`，整个 wasm 进程死掉 —— 玩家看到的就是"进对局完全卡死"。
///
/// 🔴 为什么必须有这组用例：**headless 复现不了那个崩溃**（桌面不崩）。
/// 没有守门的话，谁哪天把 `RegisterTemplates` 那行删了都不会红，只能等玩家再报一次。
/// 所以这里用"加载计数不该增加"来间接约束 Web 行为（钩子见 `CardTemplateLookup.LoadCallCountForTest`）。
/// </summary>
public class CardTemplateLookupTests : TestRunner
{
    /// <summary>任意一张真实模板；快路径按"前导字母 = 包名"命中，不需要全库扫描。</summary>
    private const string SampleUid = "JC001_tonglingmaotouying";

    /// <summary>示例模板的相对路径（与 <see cref="SampleUid"/> 对应）。</summary>
    private const string SamplePath = "res://Cards/Data/PlayerCards/JC/JC001_tonglingmaotouying.tres";

    // ==================== 1) 行为：登记后按 UID 查询不得再触碰 ResourceLoader ====================

    /// <summary>
    /// 单独验证批量登记对 UID 查询的作用，故意从外部加载样本，绕过路径缓存，
    /// 所以 `_cache`（键是路径）里根本没有这批模板。若先跑一遍 `ResolveByUid`，路径已被缓存，
    /// 之后删掉登记逻辑也照样命中 —— 那样的用例永远是绿的，等于没测。
    /// </summary>
    public void Test登记后按UID查询不得再加载资源()
    {
        Script.IO.CardTemplateLookup.ClearCache();
        Script.IO.CardTemplateLookup.ResetLoadCallCountForTest();

        // 模拟外部模板源，避免路径缓存掩盖登记表缺失。
        var direct = ResourceLoader.Load<BaseCardData>(SamplePath);
        Assert.IsTrue(direct != null, "前置条件：示例模板 " + SamplePath + " 应能加载（卡表/路径变了要同步改本用例）");
        Assert.IsTrue(direct.UID == SampleUid, "前置条件：模板 UID 应为 " + SampleUid + "，实际 " + (direct.UID ?? "null"));

        Script.IO.CardTemplateLookup.RegisterTemplate(direct);
        Script.IO.CardTemplateLookup.ResetLoadCallCountForTest();

        var again = Script.IO.CardTemplateLookup.ResolveByUid(SampleUid);
        Assert.IsTrue(ReferenceEquals(direct, again), "登记后必须返回**同一实例**，不能是重新 Load 出来的副本");
        Assert.IsTrue(Script.IO.CardTemplateLookup.LoadCallCountForTest == 0,
            "登记后按 UID 查询不得再调用 ResourceLoader.Load（实测加载次数="
            + Script.IO.WebSafeText.Int(Script.IO.CardTemplateLookup.LoadCallCountForTest)
            + "）。browser-wasm 上同一资源二次 Load 会直接 Aborted()，Web 端表现为进对局即卡死");

        Script.IO.CardTemplateLookup.ClearCache();
    }

    // ==================== 2) 行为：未登记时同一路径仍只 Load 一次（原有缓存语义不许被改坏） ====================

    public void Test未登记时同一路径只加载一次()
    {
        Script.IO.CardTemplateLookup.ClearCache();
        Script.IO.CardTemplateLookup.ResetLoadCallCountForTest();

        var a = Script.IO.CardTemplateLookup.ResolveByUid(SampleUid);
        int after1 = Script.IO.CardTemplateLookup.LoadCallCountForTest;
        Assert.IsTrue(a != null && after1 >= 1, "首次解析应至少加载一次");

        var b = Script.IO.CardTemplateLookup.ResolveByUid(SampleUid);
        Assert.IsTrue(ReferenceEquals(a, b), "第二次必须命中缓存");
        Assert.IsTrue(Script.IO.CardTemplateLookup.LoadCallCountForTest == after1,
            "同一路径第二次解析不得重复加载");

        Script.IO.CardTemplateLookup.ClearCache();   // 收尾：别把状态留给别的用例
    }

    public void TestVisibleSnapshotLoadsOnlyItsTemplateAcrossBothSeats()
    {
        Script.IO.CardTemplateLookup.ClearCache();
        Script.IO.CardTemplateLookup.ResetLoadCallCountForTest();
        var first = new Script.Net.Godot.NetClientCardManager();
        var second = new Script.Net.Godot.NetClientCardManager();
        try
        {
            var card = new Script.Net.ZoneCardRef { Uid = "visible", TemplateUid = SampleUid, OwnerId = 1,
                ControllerId = 1, ZoneOwnerId = 1, Zone = Script.Enums.CardZone.Hand };
            var one = first.RebuildFromRef(card);
            var two = second.RebuildFromRef(card);
            Assert.IsNotNull(one);
            Assert.IsNotNull(two);
            Assert.IsTrue(!ReferenceEquals(one, two) && ReferenceEquals(one.Template, two.Template));
            Assert.AreEqual(1, Script.IO.CardTemplateLookup.LoadCallCountForTest);
            Assert.IsTrue(ReferenceEquals(first.RebuildFromRef(card), one));
        }
        finally
        {
            second.Free();
            first.Free();
            Script.IO.CardTemplateLookup.ClearCache();
        }
    }

    public void Test双端建库及核心区取模板不重复加载()
    {
        const string corePath = "res://Cards/Data/PlayerCards/TK/TK011_xiugesidehexinqu.tres";
        Script.IO.CardTemplateLookup.ClearCache();
        var first = new Script.Net.Godot.NetClientCardManager();
        var second = new Script.Net.Godot.NetClientCardManager();
        try
        {
            first.EnsureTemplateIndex();
            Script.IO.CardTemplateLookup.ResetLoadCallCountForTest();
            second.EnsureTemplateIndex();
            Assert.IsNotNull(Script.IO.CardTemplateLookup.LoadPlayerByPath(corePath));
            Assert.AreEqual(0, Script.IO.CardTemplateLookup.LoadCallCountForTest);
        }
        finally
        {
            second.Free();
            first.Free();
            Script.IO.CardTemplateLookup.ClearCache();
        }
    }

    // ==================== 3) 契约：客户端建完模板库必须登记 ====================

    public void Test契约_客户端建完模板库必须登记给查表()
    {
        string src = StripCommentLines(Read("res://Script/Net/Godot/NetClientCardManager.cs"));
        Assert.IsTrue(src.Contains("CardTemplateLookup.RegisterTemplates(_templates.Values)"),
            "`NetClientCardManager.EnsureTemplateIndex` 末尾必须把整库登记给 `CardTemplateLookup`；"
            + "删掉它 = 第一张具名卡归位时会对同一资源二次 Load ⇒ Web 端进对局即 wasm abort");
    }

    // ==================== 4) 契约：ResolveByUid 必须先查登记表 ====================

    public void Test契约_按UID查询必须先查登记表()
    {
        string src = StripCommentLines(Read("res://Script/IO/CardTemplateLookup.cs"));
        int iReg = src.IndexOf("_byUid.TryGetValue(uid", StringComparison.Ordinal);
        int iCache = src.IndexOf("_cache.TryGetValue(uid", StringComparison.Ordinal);
        Assert.IsTrue(iReg >= 0, "`ResolveByUid` 里应存在 `_byUid.TryGetValue(uid, …)` 登记表查询");
        Assert.IsTrue(iCache >= 0, "`ResolveByUid` 里应保留原有的 `_cache.TryGetValue(uid, …)`");
        Assert.IsTrue(iReg < iCache, "登记表查询必须**先于** `_cache`：否则登记的值永远轮不到命中");

        int iClear = src.IndexOf("_byUid.Clear()", StringComparison.Ordinal);
        Assert.IsTrue(iClear >= 0, "`ClearCache()` 必须一并清 `_byUid`；否则重开局会拿到上一局的旧模板实例");
    }

    // ==================== 5) 行为：先按路径、后按 UID ⇒ 仍然只 Load 一次 ====================

    /// <summary>
    /// 【W-1】构筑界面/卡组校验/卡组初始化都是**按路径**拿模板，对局内归位是**按 UID** 拿。
    /// 两条路各自 Record 一次就会二次 Load（wasm abort）。`LoadByPath` 成功后顺手按 UID 登记，
    /// 使"先路径后 UID"也只剩一次加载 —— 这条用例就是那个不变量的守门。
    /// </summary>
    public void Test按路径加载后按UID查询不得再加载()
    {
        Script.IO.CardTemplateLookup.ClearCache();
        Script.IO.CardTemplateLookup.ResetLoadCallCountForTest();

        var byPath = Script.IO.CardTemplateLookup.LoadPlayerByPath(SamplePath);
        Assert.IsTrue(byPath != null, "前置条件：示例模板应能按路径加载（" + SamplePath + "）");
        int afterPath = Script.IO.CardTemplateLookup.LoadCallCountForTest;
        Assert.IsTrue(afterPath == 1, "首次按路径加载应恰好 1 次，实测 " + Script.IO.WebSafeText.Int(afterPath));

        var again = Script.IO.CardTemplateLookup.LoadPlayerByPath(SamplePath);
        Assert.IsTrue(ReferenceEquals(byPath, again), "同一路径第二次必须命中缓存（返回同一实例）");

        var byUid = Script.IO.CardTemplateLookup.ResolveByUid(SampleUid);
        Assert.IsTrue(ReferenceEquals(byPath, byUid), "按 UID 拿到的必须是同一个实例（不能是重新 Load 的副本）");
        Assert.IsTrue(Script.IO.CardTemplateLookup.LoadCallCountForTest == 1,
            "「先按路径、后按 UID」全程只得 1 次 ResourceLoader.Load，实测 "
            + Script.IO.WebSafeText.Int(Script.IO.CardTemplateLookup.LoadCallCountForTest)
            + " 次。多出来的那次就是 browser-wasm 上的 Aborted()");

        Script.IO.CardTemplateLookup.ClearCache();
    }

    // ==================== 6) 契约：运行期模板加载不得再有裸 ResourceLoader.Load ====================

    /// <summary>
    /// 【W-1】裸 Load 的隐患是"看谁先加载过"：同一路径第二次 Load 在桌面端只是复用缓存，
    /// 在 browser-wasm 上却是 `Aborted()`（整个进程死、try/catch 兜不住、headless 复现不了）。
    /// 所以运行期一律走 `CardTemplateLookup.Load*ByPath`（路径在进程内最多 Load 一次＋顺带按 UID 登记）。
    ///
    /// 客户端建库、修格斯核心区、效果生成指示物也必须复用同一路径缓存。
    /// </summary>
    public void Test契约_运行期模板加载必须走统一入口()
    {
        string[] mustBeFunneled =
        {
            "res://Script/UI/DeckBuilder.cs",
            "res://Script/Manager/DeckManager.cs",
            "res://Script/Manager/ZoneManager.cs",
            "res://Script/Manager/EffectEngine.cs",
            "res://Script/Net/Godot/NetClientCardManager.cs",
            "res://Script/Manager/GameInitializer.cs",
            "res://Script/Manager/LocalWorldDeckProvider.cs",
            "res://Script/Net/Godot/GameDeckValidator.cs",
        };
        foreach (var f in mustBeFunneled)
        {
            string body = StripCommentLines(Read(f));
            var hit = FindRawTemplateLoad(body);
            Assert.IsTrue(hit == null,
                f + " 里仍有裸模板加载：`" + (hit ?? "") + "`。改走 `Script.IO.CardTemplateLookup.Load*ByPath`；"
                + "browser-wasm 上同一资源二次 Load 会直接 Aborted()（桌面端看不出来）");
        }
    }

    private static readonly string[] RawTemplateLoadPatterns =
    {
        "ResourceLoader.Load<PlayerCardData>",
        "ResourceLoader.Load<CouncilCardData>",
        "ResourceLoader.Load<AreaCardData>",
        "ResourceLoader.Load<BaseCardData>",
        "ResourceLoader.Load<Script.Data.Cards.",
        "GD.Load<Script.Data.Cards.",
        "GD.Load<PlayerCardData>",
        "GD.Load<CouncilCardData>",
        "GD.Load<AreaCardData>",
        "GD.Load<BaseCardData>",
    };

    private static string FindRawTemplateLoad(string src)
    {
        foreach (var p in RawTemplateLoadPatterns)
            if (src.Contains(p, StringComparison.Ordinal)) return p;
        return null;
    }

    // ==================== 助手 ====================

    private static string StripCommentLines(string src)
    {
        var sb = new StringBuilder(src.Length);
        foreach (var line in src.Split('\n'))
        {
            if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
            sb.Append(line).Append('\n');
        }
        return sb.ToString();
    }

    private static string Read(string resRelative)
    {
        using var f = FileAccess.Open(resRelative, FileAccess.ModeFlags.Read);
        if (f == null) return "";
        return f.GetAsText();
    }

    // ==================== 7) 回归锁：构建器未注册时不得标记"已注入" ====================

    /// <summary>
    /// 🔴 【2026-11-13 用户实测回归】"已经测试通过的卡双击『无可激活能力』"——整库卡牌效果消失。
    ///
    /// 根因链：大厅选卡组阶段 `GameDeckValidator.Validate` → `CardTemplateLookup.LoadPlayerByPath`
    /// → `LoadByPath`（那里为 ZH 转变面补了 `EnsureEffects`）**早于** `AllEffects.RegisterAll()`；
    /// 旧 `EnsureEffects` 查不到构建器也把 `_effectsInjected` 置 true ⇒ 模板"已注入且效果为空"，
    /// 等开局真正注入时被幂等守卫挡回，**永久没有效果**。
    ///
    /// 本用例锁口径：**"注入过"必须等价于"按构建器填充过"**。
    /// 用一个永远不会注册的 UID 构造，断言 `_effectsInjected` 必须保持 false（否则注册完成后注不进）。
    /// </summary>
    public void Test未注册构建器的模板不得标记已注入()
    {
        var probe = new PlayerCardData
        {
            UID = "TS_never_registered_probe",
            CardName = "探针_未注册",
        };
        Assert.IsFalse(Script.Data.Effects.CardEffectFactory.IsRegistered(probe.UID),
            "前置条件：该 UID 必须没有构建器（否则本用例失去意义）");

        Script.Data.Effects.CardEffectFactory.EnsureEffects(probe);

        Assert.IsFalse(probe._effectsInjected,
            "未注册构建器时**不得**置 `_effectsInjected`：一旦置位，注册完成后这张模板永远注不进效果"
            + "（用户实测表现＝双击『无可激活能力』、整库效果消失）");
        Assert.AreEqual(0, probe.EffectDataList?.Count ?? 0, "未注册卡效果应为空列表（与旧行为一致）");
    }

    /// <summary>
    /// 7) 的补锁：**已经**被误标成"已注入且空"的模板必须能自愈。
    ///
    /// 为什么需要：修好时序只能防新的，同一进程里已有的毒化模板（用户不重启就会撞上重开局）仍会是空。
    /// 判据："已注入 + 效果 0 条 + 该 UID 确实有构建器" ⇒ 不可能的正常态 ⇒ 重新注入。
    /// </summary>
    public void Test已误标的空模板应能自愈注入()
    {
        Cards.Effects.AllEffects.RegisterAll();   // 幂等：保证 JC032 有构建器（真实卡，不依赖是否已跑过对局）

        var tmpl = Script.IO.CardTemplateLookup.LoadPlayerByPath(
            "res://Cards/Data/PlayerCards/JC/JC032_xuezuzhanglao.tres");
        Assert.IsTrue(tmpl != null, "JC032 模板应可加载");
        Assert.IsTrue(Script.Data.Effects.CardEffectFactory.IsRegistered(tmpl.UID),
            "JC032 应有构建器");

        // 伪造"旧版毒化"现场：标记为已注入、列表为空
        tmpl.EffectDataList.Clear();
        tmpl._effectsInjected = true;

        Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);

        Assert.IsTrue(tmpl.EffectDataList.Count > 0,
            "已注入且空＝不可能的正常态 ⇒ 必须自愈重新注入（否则同进程重开局后该卡仍无任何效果）");
    }
    }
}
