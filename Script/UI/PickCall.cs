using System;
using System.Collections.Generic;
using Script.Game.Entities;

namespace Script.UI
{
    /// <summary>
    /// 【2026-10-29·收敛执行器】一次"选卡呈现"的入参。
    ///
    /// 由**消费点**填（它知道候选从哪来、选完要干什么），交给 `ArenaOl.PresentPick` 按
    /// <see cref="PickPresentation"/> 分派。执行器**不做判断**——形态已经由
    /// <see cref="CardPickChannel.Decide"/> 算好了，这里只承载"画什么 + 选完通知谁"。
    ///
    /// 为什么要这个中间层：此前 6 个消费点各自拼窗口参数（标题默认值、取消文案、候选过滤
    /// 各写一遍），改名/改文案要改 6 处，且"某个点忘了传高亮回调"这类错误没有任何地方能发现。
    /// </summary>
    public sealed class PickCall
    {
        /// <summary>窗标题（＝效果/流程提示语）。空则由执行器按形态给默认值。</summary>
        public string Title = "";
        /// <summary>
        /// 窗口**抬头**（`TargetSelectionWindow` 顶栏那行，与 <see cref="Title"/> 的"已选择（n/m）"摘要不同）。
        /// 空 ⇒ 执行器按 `IsMulligan` 取默认（"开局调度" / "手牌上限弃牌"）。
        /// 必须显式给，否则"弃一张手牌"会顶着"手牌上限弃牌"的抬头（实测）。
        /// </summary>
        public string WindowTitle = "";
        /// <summary>标题下的一行提示。</summary>
        public string Hint = "";

        /// <summary>本次做选择的玩家（"自己手牌"的判定基准）。</summary>
        public int ChooserId;

        /// <summary>候选卡实例（**已解析**；解析失败的 UID 请只留在 <see cref="CardUids"/> 里）。</summary>
        public List<CardInstance> Cards = new List<CardInstance>();

        /// <summary>原始候选 UID（含解析失败的）——只用于诊断日志，不参与呈现。</summary>
        public List<string> CardUids = new List<string>();

        /// <summary>候选地区 UID（`FieldSingle` 用；可与卡候选并存）。</summary>
        public List<string> AreaUids = new List<string>();

        /// <summary>多选下限 / 上限（`FieldMultiConfirm` 用；上限 ≤0 表示不限制）。</summary>
        public int MinCount;
        public int MaxCount;
        /// <summary>时间标志分配时，每张卡的可取上限。确认时每个标志对应一个 UID，允许重复。</summary>
        public Dictionary<string, int> TimeMarkerLimits;

        /// <summary>是否给取消出口。强制流程（如手牌上限弃牌）为 false ⇒ 窗关不掉。</summary>
        public bool AllowCancel = true;
        public string ConfirmLabel = "确认";
        public string CancelLabel = "取消";

        /// <summary>
        /// 是否为**开局调度**（手牌多选的一个特殊流程语义，不是形态）。
        /// 影响两件事：窗标题显示"开局调度"、以及调度阶段结束时自动关掉本地窗。
        /// </summary>
        public bool IsMulligan;

        /// <summary>`FieldSingle` 的备用出口按钮文案（如"取消（不打出）"）；非空即显示。</summary>
        public string ExtraLabel;

        /// <summary>单选完成（`FieldSingle` / `CardGridWindow`）：回选中的卡 UID（地区走 <see cref="OnAreaPicked"/>）。</summary>
        public Action<string> OnSinglePicked;

        /// <summary>地区完成（`FieldSingle`）：回选中的地区 UID。为空则用 `OnSinglePicked`。</summary>
        public Action<string> OnAreaPicked;

        /// <summary>多选完成（`FieldMultiConfirm`）：回已选 UID（顺序＝候选顺序）。</summary>
        public Action<List<string>> OnMultiConfirmed;

        /// <summary>取消（`OnSinglePicked` / `OnMultiConfirmed` 与之互斥，保证恰好交付一次）。</summary>
        public Action OnCancelled;

        /// <summary>走备用出口（`ExtraLabel` 被点）。为空则与取消同义。</summary>
        public Action OnExtra;

        /// <summary>
        /// 服务端下发的原始请求（`FieldSingle` 回 `ChoiceResult`、`FieldMultiConfirm` 的场上多选要用）。
        /// 本地发起（无请求）时为 null。
        /// </summary>
        public Script.Net.ChoiceRequest ChoiceRequest;

        /// <summary>选中后要上行的 PlayCard 卡 UID（事务卡取目标路径）；非空即回填到执行器状态。</summary>
        public string PendingPlayCardUid;
    }
}
