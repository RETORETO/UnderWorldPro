using Godot;
using Script.Enums;
using Script.Game.Entities;

namespace Script.UI
{
    /// <summary>整卡浮层弹在锚点卡片的哪一侧。</summary>
    public enum PreviewSide
    {
        /// <summary>右侧（空间不足自动翻左）。场上/资产/秘社等常规区域默认。</summary>
        Right = 0,
        /// <summary>强制左侧。</summary>
        Left = 1,
        /// <summary>上方（手牌在屏幕底部，浮层必须往上弹，否则会掉出视口）。</summary>
        Above = 2,
    }

    /// <summary>
    /// 【2026-10-21·用户口径】单张卡的"鼠标悬浮表现"配置——三种效果**可同时开启**（此前是三选一互斥分支）。
    ///
    /// 用户口径（本轮定稿）：**本体放大上浮 + 整卡浮层并存，且含手牌**。
    ///  · `Scale`／`LiftPx`：卡本体以底边固定向上放大并上浮（复用 P5 手牌那套：1.18x / 28px）；
    ///  · `RaiseZ`：抬层标记（**当前表内没有一项单独使用**：唯一带它的 `Stacked` 同时开了 `Scale`，
    ///    抬层实际由 `CardUI.UpdateHoverVisual` 在 `_hoverT > 0` 时执行）。
    ///    字段保留是给"层叠区只要露全卡面"留的语义位；`CardUI` 里对应的死分支已于 2026-11-07（G7）删除，
    ///    要恢复"只抬层不放大"请**先**在表里配出 `RaiseZ && !Scale`，再在 `CardUI` 补回该分支。
    ///  · `Preview`：弹 `CardHoverPreview` 整卡图浮层（260×364，地区卡横版 364×364）。
    ///
    /// 【为什么要"底边固定 + LiftPx=0"】上浮 28px 是为**手牌**设计的（手牌在屏幕底部，上浮不遮挡任何东西）。
    /// 场上/争夺区/资产区的卡上下都有别的元素，整体上浮会压到相邻区域，故这些区域只放大、不位移。
    /// </summary>
    public readonly struct HoverStyle
    {
        public readonly bool Scale;
        public readonly bool RaiseZ;
        public readonly bool Preview;
        public readonly float ScaleMax;
        public readonly float LiftPx;
        public readonly PreviewSide Side;

        public HoverStyle(bool scale, bool raiseZ, bool preview, float scaleMax, float liftPx, PreviewSide side)
        {
            Scale = scale;
            RaiseZ = raiseZ;
            Preview = preview;
            ScaleMax = scaleMax > 0f ? scaleMax : 1f;
            LiftPx = liftPx;
            Side = side;
        }

        /// <summary>完全不响应（牌库卡背、世界牌堆、放逐区）。</summary>
        public static readonly HoverStyle None = new HoverStyle(false, false, false, 1f, 0f, PreviewSide.Right);

        /// <summary>只弹整卡浮层，本体不动（墓地/堆叠——这两处是堆叠排布，放大没有意义）。</summary>
        public static readonly HoverStyle PreviewOnly =
            new HoverStyle(false, false, true, 1f, 0f, PreviewSide.Right);

        /// <summary>手牌：放大 1.18 + 上浮 28 + 浮层往上弹（沿用 P5 既有手感）。</summary>
        public static readonly HoverStyle Hand =
            new HoverStyle(true, false, true, CardUI.HoverScaleMax, CardUI.HoverLiftPx, PreviewSide.Above);

        /// <summary>场上类（争夺区角色 / 附属 / 封印 / 秘社）：放大 1.15 + 浮层。</summary>
        public static readonly HoverStyle Field =
            new HoverStyle(true, false, true, 1.15f, 0f, PreviewSide.Right);

        /// <summary>层叠类（资产区 / 分数区）：抬层 + 放大 1.10 + 浮层（放大倍率压小，避免盖住相邻卡）。</summary>
        public static readonly HoverStyle Stacked =
            new HoverStyle(true, true, true, 1.10f, 0f, PreviewSide.Right);

        /// <summary>地区卡（争夺区槽位 / 分数区赢取地区）：放大 1.12 + 浮层。</summary>
        public static readonly HoverStyle AreaCard =
            new HoverStyle(true, false, true, 1.12f, 0f, PreviewSide.Right);
    }

    /// <summary>
    /// 【2026-10-21】悬浮表现策略表 —— **逐区域默认值的唯一真相源**。
    ///
    /// 用户口径："分区自定义"：默认值写在这里，后续微调**只改这张表**，不必动 `CardUI` / `AreaCardUI`。
    /// 表里每一行都有明确理由（见注释），改之前请先读为什么要这么定。
    ///
    /// 判定入参全部是**纯数据**（`CardZone` + 两个布尔），不依赖场景树 ⇒ 可以 headless 单测
    /// （见 `Script/Tests/CardHoverTests.cs`）。
    /// </summary>
    public static class CardHoverPolicy
    {
        /// <summary>
        /// 玩家卡（`CardUI`）的悬浮表现。
        /// </summary>
        /// <param name="zone">实例当前所在区域（`CardInstance.CurrentZone`）。</param>
        /// <param name="isHandContext">父容器是否为 `HandContainer`（手牌需要"往上弹浮层"）。</param>
        /// <param name="stackedMode">是否层叠排布（资产区/分数区，`CardUI.StackedMode`）。</param>
        public static HoverStyle For(CardZone zone, bool isHandContext, bool stackedMode)
        {
            if (isHandContext && zone == CardZone.Hand) return HoverStyle.Hand;

            switch (zone)
            {
                // 【牌库】卡背区域。以前 `CovertInspectRule` 对"自己的卡"一律放行 ⇒ 悬停牌库会直接
                // 弹出**该牌正面**（单机可复现、联机因无实例不弹，两侧行为不一致，且等于泄露牌序）。
                // 用户口径：牌库不响应。要恢复的话把这一行改成 HoverStyle.PreviewOnly 即可。
                case CardZone.Deck:
                    return HoverStyle.None;

                // 【墓地】公开信息，保留单卡浮层；但墓地是"一摞叠起来的卡"，放大只会糊成一团，
                // 故不放大。整块区域的悬浮展开面板（CardBadgePeek）不受影响。
                case CardZone.Graveyard:
                case CardZone.HeadquartersZone:
                // 核心区卡按秘社尺寸静止展示，悬浮只打开整卡预览。
                case CardZone.CoreZone:
                    return HoverStyle.PreviewOnly;

                // 【堆叠】条目是被 `StackEntryUI` 每帧硬锁位置、且 `ProcessMode=Disabled` 的卡，
                // 放大动画根本不会跑（`_Process` 不执行），故只弹浮层。
                case CardZone.Stack:
                    return HoverStyle.PreviewOnly;

                // 【资产区 / 分数区】层叠平铺：抬层（露全卡面）+ 小幅放大 + 浮层。
                case CardZone.AssetZone:
                case CardZone.ScoreZone:
                    return HoverStyle.Stacked;

                // 【争夺区 / 结附区 / 封印区 / 秘社】场上类：放大 + 浮层。
                case CardZone.AreaZone:
                case CardZone.AttachedZone:
                case CardZone.SealedZone:
                case CardZone.CouncilZone:
                    return HoverStyle.Field;

                // 【放逐区】没有 UI，防御性返回。
                default:
                    return HoverStyle.None;
            }
        }

        /// <summary>地区卡（`AreaCardUI`，没有 `CardInstance`）的悬浮表现：靠祖先节点判定。</summary>
        public static HoverStyle ForAreaCard(Node card)
        {
            for (Node n = card?.GetParent(); n != null; n = n.GetParent())
            {
                // 世界牌堆＝双方共用的地区牌堆，全是卡背纯装饰，无信息可看。
                if (n is WorldDeckZone) return HoverStyle.None;
                // 堆叠面板里的"赢取地区"副本：只弹浮层（面板内的卡被硬锁位置）。
                if (n is StackEntryUI) return HoverStyle.PreviewOnly;
            }
            return HoverStyle.AreaCard;
        }

        /// <summary>秘社卡固定场上级表现（秘社是公开信息，没有区域歧义）。</summary>
        public static HoverStyle ForCouncil() => HoverStyle.Field;

        /// <summary>把策略表压成一行摘要（诊断日志/单测用）。</summary>
        public static string Describe(HoverStyle s)
            => $"scale={(s.Scale ? s.ScaleMax.ToString("0.00") : "-")} lift={s.LiftPx:0} "
               + $"raiseZ={s.RaiseZ} preview={s.Preview} side={s.Side}";
    }
}
