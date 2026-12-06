using Godot;
using Script.Data.Cards;
using Script.Game;
using Script.Game.Entities;
using Script.Interfaces;
using System.Collections.Generic;
using System.Linq;

public partial class WorldDeckManager : Node
{
    // 彻底方案B：世界牌库持有地区卡实例（CardInstance），开局实例化全部地区卡，
    // 抽地区/展示/赢取全部走实例，赢取时实例直接进入玩家分数区（ScoreZone）。
    // 牌堆（索引0为顶部）
    private List<CardInstance> _deck = new List<CardInstance>();

    /// <summary>随机源（由 GameInitializer 注入）。禁止在本类内 new Random()。</summary>
    private IRandomSource _rng;
    private IWorldDeckProvider _provider;
    private CardManager _cardManager;

    // 公开属性
    public int Count => _deck.Count;

    public void Initialize(IWorldDeckProvider provider, IRandomSource rng, CardManager cardManager)
    {
        _provider = provider;
        _rng = rng;
        _cardManager = cardManager;
        // 加载全部地区卡数据，逐张实例化为 CardInstance（ownerId=0 中立，赢取时改 ControllerId）。
        var areaDataList = _provider.LoadAllAreas();
        // 【赢取地区触发·2026-11】加载后即构建各地区的"赢取触发"效果（按 UID 查 AreaEffectFactory）。
        foreach (var data in areaDataList) Script.Data.Effects.AreaEffectFactory.EnsureEffects(data);
        _deck = areaDataList
            .Select(data => _cardManager.CreateCardInstance(data, 0))
            .ToList();
        Shuffle();
        GD.Print($"【WorldDeckManager】已加载并实例化 {_deck.Count} 张地区卡，已洗牌");
    }

    /// <summary>
    /// 对局级重置（B2：单场景常驻 + 显式 Reset）。
    /// 由 GameInitializer.ResetMatch 调用：复用已保存的依赖（_provider/_rng/_cardManager）
    /// 重新加载并洗牌全部地区卡，产生一套全新的地区卡实例。
    /// </summary>
    public void Reset()
    {
        _deck.Clear();
        // 复用已保存的依赖重建（依赖在首次 Initialize 时保存，常驻场景下无需重新注入）
        var areaDataList = _provider.LoadAllAreas();
        // 【赢取地区触发·2026-11】重置时同样构建各地区的"赢取触发"效果。
        foreach (var data in areaDataList) Script.Data.Effects.AreaEffectFactory.EnsureEffects(data);
        _deck = areaDataList
            .Select(data => _cardManager.CreateCardInstance(data, 0))
            .ToList();
        Shuffle();
        GD.Print($"[WorldDeckManager] Reset: 世界牌库已重建并洗牌, 共 {_deck.Count} 张");
    }

    public void Shuffle()
    {
        // 随机源统一走注入的 IRandomSource，保证同种子下地区牌序可复现。
        _rng.Shuffle(_deck);
    }

    /// <summary>
    /// 从牌堆顶部抽取一张（不放回，返回实例）
    /// </summary>
    public CardInstance DrawTop()
    {
        if (_deck.Count == 0) return null;
        var card = _deck[0];
        _deck.RemoveAt(0);
        return card;
    }

    /// <summary>
    /// 从牌堆顶部抽取 N 张（返回实例列表）
    /// </summary>
    public List<CardInstance> DrawTop(int count)
    {
        var result = new List<CardInstance>();
        for (int i = 0; i < count && _deck.Count > 0; i++)
        {
            result.Add(DrawTop());
        }
        return result;
    }

    public IReadOnlyList<CardInstance> GetAllAreas() => _deck.AsReadOnly();

    // ==================== 【PM·更换地区】按编号取 / 放回底 ====================
    /// <summary>
    /// 按**地区编号**（模板 UID 下划线前的部分，如 `DQ001`；不区分大小写）从牌堆中取出**最上面一张**（不放回）。
    ///
    /// 语义（用户 2026-10-31）：**地区卡组里没有对应卡 ⇒ 命令无效**——所以本方法找不到时返回 null，
    /// 调用方必须在**动场上地区之前**先调它，否则会出现"旧地区已放回、新地区取不出"的半截状态。
    /// </summary>
    public CardInstance TakeByNumber(string areaNumber)
    {
        string want = AreaNumberOf(areaNumber);
        if (want.Length == 0) return null;
        for (int i = 0; i < _deck.Count; i++)
        {
            var card = _deck[i];
            if (card == null) continue;
            if (!Script.IO.WebSafeText.EqualsIgnoreCaseAscii(AreaNumberOf(card.Template?.UID), want)) continue;
            _deck.RemoveAt(i);
            return card;
        }
        return null;
    }

    /// <summary>
    /// 把一张地区卡实例**放回牌堆底部**（更换地区命令用）。
    ///
    /// 放底而不是洗回：调试命令必须可复现（同一串命令 ⇒ 同一结果），洗牌会让"下一次抽到什么"随机，
    /// 也让测试无法断言。字段复位到"中立、在牌堆"——地区卡不属于任何玩家（`Owner/Controller = 0`）。
    /// </summary>
    public void PutOnBottom(CardInstance card)
    {
        if (card == null) return;
        card.CurrentZone = Script.Enums.CardZone.Deck;
        card.ZoneDetailId = "";
        card.OwnerId = 0;
        card.ControllerId = 0;
        _deck.Add(card);
    }

    /// <summary>地区编号归一化：取模板 UID 中**第一个下划线之前**的部分并去空白（`DQ001_chenmodefeixu` → `DQ001`）。</summary>
    public static string AreaNumberOf(string templateUid)
    {
        if (string.IsNullOrEmpty(templateUid)) return "";
        int idx = templateUid.IndexOf('_');
        return (idx > 0 ? templateUid.Substring(0, idx) : templateUid).Trim();
    }

    /// <summary>注入 CardManager 引用（客户端投影用：ApplySnapshotUids 需按 UID 命中实例）。</summary>
    public void SetCardManager(CardManager cardManager) => _cardManager = cardManager;

    // ==================== C/S 化·第三批：世界牌库投影 ====================
    /// <summary>导出地区牌堆剩余卡快照（自顶向下顺序，含 TemplateUid），供快照下行。
    /// 用 ZoneCardRef 而非纯 UID，使跨进程客户端可从模板重建地区卡实例。</summary>
    public System.Collections.Generic.List<Script.Net.ZoneCardRef> ToSnapshotUids()
    {
        var list = new System.Collections.Generic.List<Script.Net.ZoneCardRef>();
        foreach (var c in _deck)
        {
            if (c == null) continue;
            list.Add(new Script.Net.ZoneCardRef
            {
                Uid = c.UID,
                // 【2026-11-06·A3】地区牌堆也带稳定身份：A5 的"地区卡 → 世界牌堆（反向）"要靠它配对，
                // 与玩家牌库同一个理由（`Zone == Deck` 但没有独立节点，只能靠账本记锚点）。
                StableId = c.StableId,
                TemplateUid = c.Template?.UID ?? "",
                OwnerId = c.OwnerId,
                Zone = Script.Enums.CardZone.Deck,
                IsHidden = c.IsHidden,   // Phase B：隐藏占位（信息隔离）标记随投影保留
            });
        }
        return list;
    }

    /// <summary>
    /// 从快照重建客户端投影的地区牌堆（仅联网投影/重连调用，对单机零影响）。
    /// 用 CardManager.RebuildFromRef 解析实例：同进程共享 CardManager 直接命中；跨进程独立
    /// CardManager（NetClientCardManager）走 ResolveInstance 从模板按权威 UID 重建。
    /// </summary>
    public void ApplySnapshotUids(System.Collections.Generic.List<Script.Net.ZoneCardRef> refs)
    {
        _deck.Clear();
        if (refs != null)
        {
            foreach (var r in refs)
            {
                var inst = _cardManager?.RebuildFromRef(r); // 命中或从模板重建
                if (inst != null) _deck.Add(inst);
            }
        }
    }
}