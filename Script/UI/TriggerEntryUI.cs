using System;
using Godot;
using Script.Data.Cards;

namespace Script.UI
{
    /// <summary>
    /// 触发排序窗口内的触发卡条目（最小可拖拽单元）。
    /// 展示触发来源卡卡图、触发名称、效果文本、是否强制标记。
    /// 数据由 Arena / TurnManager 在打开排序窗口时注入。
    /// </summary>
    public partial class TriggerEntryUI : Control
    {
        [Export] public TextureRect CardArt;
        [Export] public Label NameLabel;
        [Export] public Label EffectText;
        [Export] public Label MandatoryBadge;

        /// <summary>触发数据载体。</summary>
        public object TriggerData { get; private set; }

        /// <summary>
        /// 【2026-11-07·G6】来源卡模板（用于悬浮预览）。三种卡都收（玩家 / 秘社 / 地区）——
        /// `CardHoverPreview.ShowFor(BaseCardData)` 对三者分别取图，秘社卡走 `CardImagePath`。
        /// </summary>
        public BaseCardData SourceTemplate { get; private set; }

        /// <summary>来源卡卡图路径（模板取不到时的兜底；只用于条目内那张小卡图）。</summary>
        public string SourceArtPath { get; private set; }

        public override void _Ready()
        {
            // 【G6】**刻意不接 `MouseEntered`**：条目里铺满 `CardArt`（`TextureRect` 默认
            // `MouseFilter=Stop`），而 Godot 的 `mouse_entered` 语义是"可见区域**未被其它控件遮挡**"——
            // 悬停在卡图上时父控件根本收不到信号，于是"最该出预览的地方"恰好没有预览。
            // 悬停改由窗口按**几何命中**驱动（`OnlineTriggerOrderWindow.TickEntryHover`），
            // 与双击入堆叠共用 `PickEntryAt` 这一个命中源，也不受任何子控件 mouse_filter 影响。
        }

        public override void _ExitTree()
        {
            // 拖拽重排会 Reparent，窗口关闭会整棵树释放 —— 两种情况都必须把浮层收掉，
            // 否则浮层留在窗内、条目已经没了（同一 owner 其它条目也关不掉它）。
            CardPreviewBus.EndHover(this);
        }

        /// <summary>【G6】弹出整卡浮层（由窗口的几何命中调用）。无模板 ⇒ 静默跳过（没有可画的东西）。</summary>
        public void ShowPreview()
        {
            if (SourceTemplate == null) return;
            CardPreviewBus.RequestHover(this, SourceTemplate, GetGlobalRect(), PreviewSide.Right);
        }

        /// <summary>【G6】收起浮层（归属校验在总线上做，不会关掉别人弹的那张）。</summary>
        public void HidePreview() => CardPreviewBus.EndHover(this);

        /// <summary>
        /// 该触发是否强制（强制触发不可拖入放弃区）。
        /// 新系统（EffectData 承载触发）已无"强制触发"概念——所有触发均为非强制、可由玩家选择入栈或放弃。
        /// 保留此字段仅为兼容 TriggerEntryUI 历史展示逻辑（徽章恒显"非强制"），不应在新逻辑中依赖。
        /// </summary>
        public bool IsMandatory { get; private set; }

        /// <summary>
        /// 初始化条目显示。
        ///
        /// `artPathOverride`（2026-10-20 新增）：**直接指定卡图路径**，优先于 `sourceTemplate`。
        /// 存在的理由：秘社卡（`CouncilCardData`）没有 `PlayerTemplate`，排序窗过去只传
        /// `t.Source?.PlayerTemplate` ⇒ 秘社触发在排序窗里**永远没有卡图**，
        /// 而秘社卡图路径又不能由 UID 前缀推出（见 `CardArtPath`），只能由调用方用
        /// `CardArtPath.ForInstance / ForCouncil` 算好后传进来。
        /// </summary>
        public void Setup(string name, string effectText, bool isMandatory, object triggerData = null,
                          BaseCardData sourceTemplate = null, string artPathOverride = null)
        {
            TriggerData = triggerData;
            IsMandatory = isMandatory;
            SourceTemplate = sourceTemplate;
            SourceArtPath = artPathOverride;
            if (NameLabel != null) NameLabel.Text = name;
            if (EffectText != null) EffectText.Text = effectText;
            if (MandatoryBadge != null)
            {
                MandatoryBadge.Text = isMandatory ? "强制" : "非强制";
                MandatoryBadge.Modulate = isMandatory ? new Color(1f, 0.5f, 0.5f) : new Color(0.7f, 0.7f, 0.7f);
            }

            // 加载来源卡卡图：显式路径优先，其次按模板类型取（与 CardUI 一致的规则）
            // 【G6】UID 前缀约定只对玩家卡成立；秘社/地区卡的路径推不出来。
            // 【2026-11-11·地区赢取触发卡图】`artPathOverride` 为空时也不能只剩文字：
            // 地区卡的卡图在 `AreaCardData.CardImagePath`（横卡 560×400，不按 UID 归档），
            // 秘社卡同理在 `CouncilCardData.CardImagePath`。这里按模板类型兜住全部三种卡种，
            // 覆盖单机排序窗 / 未传 artPathOverride 的调用方；联机仍由
            // `ArenaOl.ResolveSourceArtPathByUid` 算好精确路径优先传入。
            string path = !string.IsNullOrEmpty(artPathOverride)
                ? artPathOverride
                : sourceTemplate is AreaCardData areaTpl ? CardArtPath.ForArea(areaTpl)
                : sourceTemplate is CouncilCardData councilTpl ? CardArtPath.ForCouncil(councilTpl, councilTpl.UID)
                : (sourceTemplate is PlayerCardData playerTpl && !string.IsNullOrEmpty(playerTpl.UID)
                    ? CardArtPath.ForPlayer(playerTpl.UID)
                    : null);

            if (CardArt != null)
            {
                bool inverted = CardArtPath.IsInvertedCouncilForm(sourceTemplate as CouncilCardData);
                CardArt.FlipH = inverted;
                CardArt.FlipV = inverted;
                if (string.IsNullOrEmpty(path))
                {
                    CardArt.Visible = false;   // 无卡图（如来源卡已离场）：留给半透明底板，不显示白框
                }
                else
                {
                    // 【A-2】走 CardArtStore；Web 上在途时先占位，到货回调补图并打开可见
                    var art = CardArt;
                    CardArtStore.Request(path, tex =>
                    {
                        if (tex == null) return;
                        if (!GodotObject.IsInstanceValid(art)) return;
                        art.Texture = tex;
                        art.Visible = true;
                    });
                    if (art.Texture == null) art.Visible = OS.HasFeature("web");
                }
            }

            Name = $"TriggerEntry_{name}";
        }

        /// <summary>
        /// 该条目当前所在的放置区（由父窗口在拖拽/重排时维护）。
        /// 0 = 未设定；1 = OrderZone；2 = DiscardZone。
        /// </summary>
        public int CurrentZone { get; set; } = 0;
    }
}
