using Script.Enums;
using Script.Game.Entities;
using System;
using System.Collections.Generic;

namespace Script.UI
{
    /// <summary>候选列表的"呈现通道"判定结果。</summary>
    public enum CardPickChannelKind
    {
        /// <summary>候选全部落在 cat-1 范围内 ⇒ 走**提示窗**（场上高亮 + 左键点选即提交）。</summary>
        FieldClick = 0,
        /// <summary>候选里含任意一张 cat-2 的卡 ⇒ 整个列表走**选择窗**（卡面网格 + 区域标签 + 确认）。</summary>
        Window = 1,
    }

    /// <summary>
    /// 【2026-10-29·收敛执行器】**呈现形态**——`CardPickChannelKind` 只有 2 值，不足以决定"用哪个 UI"：
    /// 两个值内部都还要再分岔（`FieldClick` 里"点一张即提交"与"多选后确认"是两套状态机；
    /// `Window` 里"有卡面的网格"与"没有卡面的列表"是两种控件）。
    ///
    /// 结果是判定收敛了、呈现没收敛：**1 个判定函数 / 6 个消费点 / 4 个实现**，
    /// 消费点各自再决定一次"高亮哪些、开不开窗、失败怎么退" ⇒ 出现"分类对了但 UI 没跟上"
    /// （B-JC043-1 / B-JC046-1 的形状）。本枚举把这层分岔**提到判定函数里**，
    /// 消费点只许把 `Decide` 的返回值交给 `ArenaOl.PresentPick`，不许自己 if。
    /// </summary>
    public enum PickPresentation
    {
        /// <summary>场上高亮 + 点一张即提交（单目标；含地区槽）。</summary>
        FieldSingle = 0,
        /// <summary>场上高亮 + 多选 + 提示窗确认（手牌多选 / 开局调度 / 弃牌上限 / `FieldMultiPick`）。</summary>
        FieldMultiConfirm = 1,
        /// <summary>卡面网格窗（候选含 cat-2：资产区、结附于卡的附属、锁定的封印）。</summary>
        CardGridWindow = 2,
        /// <summary>无卡面列表窗（候选**全部**没有可读卡面：对手手牌、牌库顶隐藏占位）。</summary>
        HiddenListWindow = 3,
    }

    /// <summary>
    /// 【选卡/找卡 UI 优化·批次 1】候选卡的 cat-1 / cat-2 分类器（**纯静态、双端可共用**）。
    ///
    /// 判定原则（方案 3.0–3.2）：
    /// - **逐卡实例、运行时判定**——不按效果声明、不按 `TargetKind` 静态映射；
    /// - 判定数据全部来自 `CardInstance` 现有字段（`CurrentZone` / `IsAttached` / `AttachedTo` /
    ///   `IsSeal` / `SealedBy` / `OwnerId`），**不新增任何字段**；
    /// - 只决定"要不要多开一个选择窗"，**不改变候选集合**（View 不增不减、不改合法性）。
    ///
    /// 归类（方案 3.1/3.2，**2026-10-19 用户口径最终确认**）：
    /// - **cat-1**：争夺区角色/暗藏者｜结附于**地区**的附属（`AttachedTo == null`）｜封印于**地区**的封印
    ///   （`SealedBy == null`）｜自己手牌（`OwnerId == chooserId`）｜秘社**卡本身**；
    /// - **cat-2**：结附/封印**于卡**的附属封印（宿主是**角色**或**秘社卡**，被折叠成角标、场上点不到）｜
    ///   **资产区（无条件）**｜牌库｜墓地｜对手手牌｜放逐区｜计分区｜堆叠｜隐藏占位｜任何拿不到可见场上 UI 的卡。
    ///
    /// **判据必须是"全部 cat-1"**：候选里只要混进一张 cat-2（例如同时有"结附于地区的附属"和
    /// "结附于角色的附属"），整单就必须走选择窗 —— 否则那张 cat-2 在场上没有可点 UI，
    /// 玩家会看到"高亮了却点不动 / 根本看不到高亮"。
    /// </summary>
    public static class CardPickChannel
    {
        /// <summary>单卡是否为 cat-1（可走场上高亮 + 左键点选）。</summary>
        /// <param name="inst">候选卡实例。</param>
        /// <param name="chooserId">本次做选择的玩家 id（决定"自己手牌"的归属）。</param>
        public static bool IsCat1(CardInstance inst, int chooserId)
        {
            if (inst == null) return false;
            // 隐藏占位（对手手牌/牌堆/地区牌堆）没有任何可读卡面，也没有可信的归属字段
            // ⇒ 一律 cat-2（fail-closed，宁多开一个窗，也不出现"高亮了点不到"）。
            if (inst.IsHidden) return false;
            switch (inst.CurrentZone)
            {
                case CardZone.AreaZone:
                    return true;   // 争夺区角色 / 暗藏者
                case CardZone.CouncilZone:
                    return true;   // 秘社（打出目标＝本方秘社的 11 张卡依赖它）
                case CardZone.Hand:
                    return inst.OwnerId == chooserId;   // 只认"自己手牌"；对手手牌 ⇒ cat-2
                case CardZone.AttachedZone:
                    // 结附于地区（host == null）⇒ cat-1；结附于角色/秘社/附属 ⇒ cat-2
                    return inst.IsAttached && inst.AttachedTo == null;
                case CardZone.SealedZone:
                    // 封印于地区（SealedBy == null）⇒ cat-1；封印于卡 ⇒ cat-2
                    return inst.IsSeal && inst.SealedBy == null;
                default:
                    // AssetZone（资产**无条件** cat-2）/ Deck / Graveyard / ScoreZone / Stack / Exiled
                    return false;
            }
        }

        /// <summary>按候选列表汇总：含任意一张 cat-2 ⇒ <see cref="CardPickChannelKind.Window"/>。</summary>
        public static CardPickChannelKind Classify(IEnumerable<CardInstance> candidates, int chooserId)
        {
            if (candidates != null)
            {
                foreach (var c in candidates)
                    if (!IsCat1(c, chooserId)) return CardPickChannelKind.Window;
            }
            // 全 cat-1（含空列表）：无窗可开，照旧走场上点选
            return CardPickChannelKind.FieldClick;
        }

        /// <summary>按候选 UID 列表汇总（联机侧 / 只有 UID 场景用）。</summary>
        public static CardPickChannelKind ClassifyUids(IEnumerable<string> uids, Func<string, CardInstance> resolve, int chooserId)
        {
            if (uids != null)
            {
                foreach (var uid in uids)
                {
                    var inst = resolve?.Invoke(uid);
                    if (!IsCat1(inst, chooserId)) return CardPickChannelKind.Window;
                }
            }
            return CardPickChannelKind.FieldClick;
        }

        /// <summary>这张卡在场上/窗里是否有**可读卡面**（有模板且未被隐藏占位遮住）。</summary>
        public static bool HasReadableFace(CardInstance inst)
            => inst != null && !inst.IsHidden && inst.PlayerTemplate != null;

        /// <summary>
        /// 【唯一判定入口】**该用哪种呈现形态**。
        ///
        /// 输入只有两样：候选实例、是否多选（多选是**流程语义**，不是候选属性，必须由调用方声明）。
        /// 三个维度按"先看合法性、再看有没有卡面、最后看选几张"的顺序判：
        ///  ① 全 cat-1 ⇒ 场上点选（多选则加确认按钮）；
        ///  ② 含 cat-2 且全部是无可读卡面的隐藏占位 ⇒ 无卡面列表。秘密计划的卡背可在网格中点选；
        ///  ③ 其余 ⇒ 卡面网格窗。
        ///
        /// 为什么"全部无卡面"才退列表：只混进**部分**隐藏占位时，网格窗仍能给出可认的卡面 + 名字，
        /// 而列表窗会丢掉所有卡面信息——信息量更大的那种优先。
        /// </summary>
        /// <param name="candidates">候选卡实例（**已解析**；解析失败的请先剔除，不要塞 null）。</param>
        /// <param name="chooserId">做选择的玩家（决定"自己手牌"归属）。</param>
        /// <param name="multiSelect">本次是否多选（true ⇒ 全 cat-1 时给确认按钮，而不是点一张即提交）。</param>
        /// <param name="hasAreaCandidates">
        /// 混合单选是否同时接受地区。地区可在场上点选；已有 CAT2 候选时，
        /// 网格还须容纳地区，故此时不能退成只有隐藏卡的列表。
        /// </param>
        public static PickPresentation Decide(IEnumerable<CardInstance> candidates, int chooserId, bool multiSelect,
            bool hasAreaCandidates = false)
        {
            bool allCat1 = true;
            bool anyGridCard = false;
            int total = 0;
            if (candidates != null)
            {
                foreach (var c in candidates)
                {
                    if (c == null) continue;      // null 不是候选，按"没给"处理；解析失败由调用方报
                    total++;
                    if (allCat1 && !IsCat1(c, chooserId)) allCat1 = false;
                    if (HasReadableFace(c) || (c.IsPlanFaceDown && c.CurrentZone == CardZone.AttachedZone))
                        anyGridCard = true;
                }
            }

            if (allCat1) return multiSelect ? PickPresentation.FieldMultiConfirm : PickPresentation.FieldSingle;
            if (total > 0 && !anyGridCard && !hasAreaCandidates) return PickPresentation.HiddenListWindow;
            return PickPresentation.CardGridWindow;
        }

        /// <summary>
        /// 【批4·2026-11-12 用户实测·XQ020】**多选请求**（服务端一次性聚合下发的 `Kind.FieldMultiPick`）该用哪种形态。
        ///
        /// 用户口径（原话）："目前不论有没有包含 CAT2 的卡都只能点选场上的高亮卡；
        /// 查看开窗规则，**有符合条件的 CAT2 卡时应该弹出候选窗**"。
        ///
        /// 旧实现的缺口：`FieldMultiPick` 这一支走到 `Decide` 得到 `CardGridWindow` 后**直接放弃**，
        /// 报一句"卡面网格不支持多选"再退回场上多选 —— 而 `CardPickWindow` 其实**早就支持多选**
        /// （`CardPickRequest.PickCount/MinPick/OnPickedMany`，2026-11-01 用户口径做的手牌多选）。
        /// 于是"候选里混了 cat-2（结附于角色的附属、资产区…）"这类单目标场景本来会开窗的，
        /// 在多目标槽场景反而**只能场上点选**，那些 cat-2 卡在场上点不到。
        ///
        /// 现在的口径（三种形态，仍由本类唯一判定）：
        ///  ① 全 cat-1 ⇒ `FieldMultiConfirm`（场上高亮 + 多选 + 确认）；地区槽的"禁止原地移动"、
        ///     "每个玩家场上至多 1 个"等展示层约束都由该状态机承担；
        ///  ② 含 cat-2 且**没有地区槽** ⇒ `CardGridWindow`（卡面网格**多选**；XQ020 就是这种）；
        ///  ③ 含 cat-2 且**有**地区槽 ⇒ 仍退回 `FieldMultiConfirm`：网格窗画不出地区候选，
        ///     硬开会让"地区必选"的确认条件永远无法满足。这是**已知缺口**（报错留痕，不静默）。
        /// </summary>
        public static PickPresentation DecideMultiPick(IEnumerable<CardInstance> candidates, int chooserId,
            bool hasAreaSlot)
        {
            var kind = Decide(candidates, chooserId, multiSelect: true);
            if (kind != PickPresentation.CardGridWindow) return kind;
            return hasAreaSlot ? PickPresentation.FieldMultiConfirm : PickPresentation.CardGridWindow;
        }
    }
}
