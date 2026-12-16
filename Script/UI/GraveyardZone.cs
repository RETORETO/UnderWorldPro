using Godot;
using Script.Enums;
using Script.Game.Entities;
using Script.UI;
using System.Collections.Generic;

public partial class GraveyardZone : Control
{
    [Export] private PackedScene _cardUIScene;
    [Export] private Control _cardContainer;
    [Export] private Label _countLabel;

    private List<CardUI> _graveyardCards = new List<CardUI>();
    private string _zoneName = "墓地";

    // 【P0】墓地是"缩略牌堆"：面板只有 100×140，卡面按面板尺寸缩放（刻意小于战场卡 140×196），
    // 故这里不引用 CardLayoutHelper；CustomMinimumSize 必须与 Size 同设，否则被 140×196 的最小尺寸钳回。
    private const float CARD_WIDTH = 100;
    private const float CARD_HEIGHT = 140;

    public void Initialize(PackedScene cardUIScene)
    {
        _cardUIScene = cardUIScene;
        _graveyardCards.Clear();
        ArrangeCards();
        UpdateCount();
    }

    /// <summary>
    /// 将 CardUI 添加到墓地 UI 容器（纯表现层操作）
    /// 注意：CurrentZone 由 CardManager.MoveCardToGraveyard 统一管理，此处不再修改
    /// </summary>
    public void AddCard(CardUI cardUI)
    {
        if (cardUI == null) return;
        // 从原父节点移除
        cardUI.GetParent()?.RemoveChild(cardUI);
        // 添加到墓地容器
        AddChild(cardUI);
        cardUI.SetFace(true); // 墓地显示正面
        if (!_graveyardCards.Contains(cardUI)) _graveyardCards.Add(cardUI);
        ArrangeCards();
        UpdateCount();
        // 【2026-11-04】默认不打印：联机是"每份快照全量重建墓地"，逐张一行会把日志刷满
        // （一次对局几千行），排查真正的问题时全被噪声盖住。需要时由 `ArenaOl` 的
        // `VerbosePresentation` 一并打开（见 `ArenaOl` 里对 `VerboseLog` 的赋值）。
        if (VerboseLog)
            GD.Print($"[墓地] 卡牌 UI {cardUI.Instance?.PlayerTemplate?.CardName} 已加入墓地显示");
    }

    /// <summary>逐张加入墓地时是否打印日志（默认关闭，见 `AddCard` 的注释）。</summary>
    public static bool VerboseLog { get; set; }

    // 调用方已完成节点增删，整批只排版一次。
    internal void SetOrderedCards(List<CardUI> ordered)
    {
        _graveyardCards.Clear();
        _graveyardCards.AddRange(ordered);
        ArrangeCards();
        UpdateCount();
    }

    public void Clear()
    {
        // 【7-1·第二批】先摘后销毁：`QueueFree` 是延迟释放，同帧内重建时旧卡仍挂在容器下，
        // 新卡同名（`CardUI`）会被 Godot 自动改名 ⇒ 节点名漂移（headless 手泵帧不会执行删除队列，现象更明显）。
        foreach (var card in _graveyardCards)
        {
            if (card == null || !GodotObject.IsInstanceValid(card)) continue;
            var parent = card.GetParent();
            if (parent != null) parent.RemoveChild(card);
            card.QueueFree();
        }
        _graveyardCards.Clear();
        ArrangeCards();
        UpdateCount();
    }

    public void ArrangeCards()
    {
        if (_graveyardCards.Count == 0) return;

        Vector2 basePos = _cardContainer.GlobalPosition;
        // 【2026-10-19 用户口径】墓地错位**与牌库一致**：原写死 5px/张，几十张会斜出面板；
        // 现与 `DeckZone` 同源（`CardLayoutHelper.PileStep(count, 0.25f, 10f)`），张数多时自动压缩。
        float spread = CardLayoutHelper.PileStep(_graveyardCards.Count, 0.25f, 10f);
        for (int i = 0; i < _graveyardCards.Count; i++)
        {
            var card = _graveyardCards[i];
            card.TargetPosition = basePos + new Vector2(i * spread, i * spread);
            card.AnchorLeft = 0;
            card.AnchorRight = 0;
            card.AnchorTop = 0;
            card.AnchorBottom = 0;
            card.CustomMinimumSize = new Vector2(CARD_WIDTH, CARD_HEIGHT);
            card.Size = new Vector2(CARD_WIDTH, CARD_HEIGHT);
            card.Scale = Vector2.One;
            card.SnapRotation();   // 墓地卡强制立置；走 Snap 而不是裸写，避免残留的横置过渡把角度拉走
            card.PivotOffset = new Vector2(CARD_WIDTH, CARD_HEIGHT) / 2f;
            card.ZIndex = i;
            if (!card.IsFaceUp) card.SetFace(true);
        }
    }

    private void UpdateCount()
    {
        if (_countLabel != null)
        {
            // 【2026-10-20·用户口径】张数文字改为封/附同款角标风格（"墓地×12"），并抬到绝对层避免被卡背遮挡
            CardBadgeStyle.ApplyZoneCountLabel(_countLabel);
            _countLabel.Text = $"{_zoneName}×{_graveyardCards.Count}";
        }
    }

    public void SetHeadquarters(bool isHeadquarters)
    {
        string name = isHeadquarters ? "集团总部" : "墓地";
        if (_zoneName == name) return;
        _zoneName = name;
        UpdateCount();
    }

    public List<CardUI> GetCards() => _graveyardCards;
    public int Count => _graveyardCards.Count;
    public void RemoveCardUI(CardUI cardUI) => _graveyardCards.Remove(cardUI);
}
