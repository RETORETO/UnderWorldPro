using Script.Net;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-07·P1a】本地"乐观表现"的范围（Scope）—— **允许范围白名单**。
    ///
    /// ## 铁律：只改表现，绝不写 Model
    /// 预测路径**不得**调用任何 `ZoneManager` / `CardManager` 的写方法（移动卡、改横置、扣费…）。
    /// 服务端仍是唯一真相：本地只提前播一段**可能被撤销**的动画。
    /// 违反这条 = 客户端自己改规则，重连/拒绝后必然状态漂移。
    ///
    /// ## 为什么不是所有意图都乐观
    /// 只有"**松手瞬间就能确定目标位**"的操作才配有预测：
    ///  · 出牌 / 暗藏 / 建立资产：落点由玩家鼠标位置直接决定 ⇒ `CardMove`；
    ///  · 发动能力：目标合法性由服务端裁决（可能改目标、可能不成立）⇒ 只敢做 `HighlightOnly`；
    ///  · 抽牌 / 伤害 / 调度 等：没有"本地提前演一遍"的语义 ⇒ `None`。
    ///
    /// 白名单是**保守**的：新增一项之前先问"松手那一刻我确定它要去哪吗"，
    /// 不确定就不要进 `CardMove` —— 猜错会让玩家看到"飞过去又被拉回来"。
    /// </summary>
    public enum PresentationScope
    {
        /// <summary>不做任何乐观表现（等服务端快照）。</summary>
        None = 0,

        /// <summary>只做"高亮/选中"级别的即时反馈，不移动任何卡。</summary>
        HighlightOnly = 1,

        /// <summary>允许立刻播一段卡的位移（松手即飞），可被 `CancelLocalPresentation` 撤销。</summary>
        CardMove = 2,
    }

    /// <summary>
    /// 意图 → 乐观范围。**唯一判据**；不要在调用点写 `if (kind == PlayCard) ...`。
    /// </summary>
    public static class LocalPresentationPolicy
    {
        public static PresentationScope For(PlayerIntent.Kind kind)
        {
            switch (kind)
            {
                // 落点由鼠标位置直接决定：手牌 → 争夺区 / 资产区 / 暗藏位。
                case PlayerIntent.Kind.PlayCard:
                case PlayerIntent.Kind.DeployCovert:
                case PlayerIntent.Kind.EstablishAsset:
                    return PresentationScope.CardMove;

                // 目标合法性由服务端裁决（可能被改判/不成立）⇒ 只高亮，不位移。
                case PlayerIntent.Kind.ActivateAbility:
                case PlayerIntent.Kind.ActivateAreaAbility:
                    return PresentationScope.HighlightOnly;

                // 其余（让过/抽牌/伤害/调度/退牌/横置取费/调试/时钟订阅…）没有可提前演出的位移语义。
                default:
                    return PresentationScope.None;
            }
        }

        /// <summary>该意图是否允许"松手即飞"。</summary>
        public static bool AllowsCardMove(PlayerIntent.Kind kind)
            => For(kind) == PresentationScope.CardMove;

        /// <summary>诊断用：一行摘要。</summary>
        public static string Describe(PlayerIntent.Kind kind) => $"{kind}={For(kind)}";
    }

    /// <summary>
    /// 【批4·2026-11-12 用户实测·XQ020】**预测表现什么时候该回退**（唯一判据）。
    ///
    /// 场景：打出卡时本地先播"松手即飞"（`BeginLocalPresentation`：手牌那张 `Visible=false`、
    /// 落点停一张 Ghost）。服务端**可能根本不接受**这次出牌——玩家在后续选择窗里取消，
    /// 或选了两个不同玩家的卡（组合非法）。这两条路径都只让服务端 `return false`：
    /// 既没有 `IntentResult` 失败回执（意图早已成功回执，玩家是在**后续窗口**里被中止的），
    /// 也没有"卡被移动"的快照，于是预测表现永远等不到吸附：
    /// 手牌里那张一直藏着、Ghost 一直停在落点 —— 用户报的"卡在手牌区外不回手牌"。
    ///
    /// 判据只有两条输入：
    ///  · `stillInHand`：最新快照里这张卡**还在自己的手牌**（服务端没接受 → 它没动）；
    ///  · `hasOpenDecision`：本座位**还有开着的本地决策**（取目标态 / 一个窗多选 / 未回包请求）。
    ///
    /// 两者同时成立才算中止。少任何一个都会出错：
    ///  · 只看"还在手牌" → 流程进行中（等服务端推下一份快照的那几帧）就误回退 ⇒ 卡飞回来了又飞走；
    ///  · 只看"没开窗" → 换视角/换局时把没结算的预测当成中止。
    /// </summary>
    public static class LocalPresentationRollback
    {
        /// <summary>该条预测表现是否应回退（撤销 Ghost + 恢复手牌可见）。</summary>
        public static bool ShouldRollback(bool stillInHand, bool hasOpenDecision)
            => stillInHand && !hasOpenDecision;
    }
}
