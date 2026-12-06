using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【隐秘对抗】规则的**唯一纯逻辑收口**（用户 2026-10-31 口径 + 规则书 12.1~12.4）。
    ///
    /// 隐秘对抗**不是一种对抗类型**（不绑定地区、不比调查/战力/势力、不参与"每地区 3 种对抗"），
    /// 而是由卡文/能力开启的一次性**动作组合**，固定四步：
    ///  ① 双方各把**牌库顶一张牌置入手牌**——**不是抓牌**（不广播 OnDraw、不因牌库空判负、做不成也不影响后续）；
    ///  ② 双方各**秘密**展示一张手牌（全部选完才同时公开）；**经过①后仍无手牌**的一方存在 ⇒ 本次对抗**不发生**；
    ///  ③ 比较「**印刷费用** ＋ **隐秘能力值**」（`PlayerCardData.SecretValue`），大者获胜；**相等 ⇒ 无人获胜**；
    ///  ④ 获胜方**二选一**：己方秘社 +1【隐秘】／对手秘社 +1【暴露】（落点 `CouncilMarks.Add`，含等量抵消）。
    ///
    /// 本类只放**无副作用的判定与落地计算**（卡片面值、比大小、奖励落点），
    /// 交互流程（选牌窗、二选一窗）在 `EffectEngine.SecretDuel*` —— 与其它动词"流程在引擎、规则在规则类"一致。
    /// 这样"点数怎么算""谁赢""标记放哪"可以**直接单测**，不必起对局。
    /// </summary>
    public static class SecretDuelRule
    {
        /// <summary>胜者二选一的回包 UID 哨兵：在**己方秘社**放 1 个【隐秘】。</summary>
        public const string OwnSecretOption = "__secretduel_own";

        /// <summary>胜者二选一的回包 UID 哨兵：在**对手秘社**放 1 个【暴露】。</summary>
        public const string ExposeOpponentOption = "__secretduel_expose";

        /// <summary>
        /// 展示牌的**比较点数** = 印刷费用 + 隐秘能力值。
        /// · 印刷费用＝**模板值**（`PlayerCardData.Cost`），不是当前费用、不是能力值（规则书 12.2）；
        /// · `Cost &lt; 0`（不可直接打出）按 **0** 计，避免负值把点数拉低成负数；
        /// · 隐秘能力值取 `SecretValue`（卡面「隐秘：+N」；无条件修正）。
        /// · `blankSecretBox=true` ⇒ 「隐秘能力框视作空白」（WM067-2）：**+0**，印刷费用照算。
        /// </summary>
        public static int Score(CardInstance shown, bool blankSecretBox = false)
        {
            var t = shown?.PlayerTemplate;
            if (t == null) return 0;
            int cost = t.Cost > 0 ? t.Cost : 0;
            if (blankSecretBox) return cost;
            return cost + t.SecretValue;
        }

        /// <summary>
        /// **全量**点数 ＝ `Score`（印刷费用＋无条件隐秘值）＋ **有条件隐秘值** ＋ **展示加成**。
        ///
        /// 后两项由 `EffectEngine` 求好再传进来（条件判定要读对局状态、加成要扫生效中的持续效果），
        /// 本类**不查任何注册表**——保持"纯函数、可直接单测"。两项目分开传而不是先加成一个数，
        /// 是为了单测失败时能指出错在哪一项。
        /// 加成为负时照常相减（卡文目前没有减项，不做 clamp，避免把作者写错的值悄悄吃掉）。
        /// </summary>
        public static int ScoreWith(CardInstance shown, int conditionalSecret, int shownBonus,
            bool blankSecretBox = false)
            => Score(shown, blankSecretBox) + conditionalSecret + shownBonus;

        /// <summary>
        /// 比大小：返回**获胜方座位**（1/2）；相等 ⇒ **-1（无人获胜）**。
        /// ⚠ 隐秘对抗**不使用先手破平特权**（规则书 11.6 / 12.6）：相等就是无人获胜。
        /// </summary>
        public static int WinnerOf(int pointsOfSeat1, int pointsOfSeat2)
            => pointsOfSeat1 > pointsOfSeat2 ? 1
             : pointsOfSeat2 > pointsOfSeat1 ? 2
             : -1;

        /// <summary>对手座位。</summary>
        public static int OpponentOf(int playerId) => playerId == 1 ? 2 : 1;

        /// <summary>
        /// 落地胜者奖励：`ownSecret=true` ⇒ **己方秘社** +1【隐秘】；否则 ⇒ **对手秘社** +1【暴露】。
        /// 返回实际净放置数量（被等量抵消时可能为 0）。
        /// </summary>
        public static int ApplyReward(ZoneManager zm, CardManager cm, int winnerId, bool ownSecret)
        {
            if (winnerId <= 0) return 0;
            if (ownSecret)
                return CouncilMarks.Add(zm, cm, winnerId, CouncilMarks.Secret, 1);
            return CouncilMarks.Add(zm, cm, OpponentOf(winnerId), CouncilMarks.Exposed, 1);
        }

        /// <summary>二选一窗的两个按钮文案（与哨兵 UID 一一对应）。</summary>
        public static (string Own, string Expose) OptionLabels(ZoneManager zones, int winner)
        {
            bool offsetsExposed = CouncilMarks.CountOn(CouncilMarks.GetCouncil(zones, winner), CouncilMarks.Exposed) > 0;
            bool offsetsSecret = CouncilMarks.CountOn(CouncilMarks.GetCouncil(zones, OpponentOf(winner)), CouncilMarks.Secret) > 0;
            return (offsetsExposed ? "抵消己方秘社的 1 个【暴露】（手牌上限 +1）" : "在己方秘社放 1 个【隐秘】（手牌上限 +1）",
                offsetsSecret ? "抵消对手秘社的 1 个【隐秘】（其手牌上限 −1）" : "在对手秘社放 1 个【暴露】（其手牌上限 −1）");
        }
    }
}
