using System.Collections.Generic;
using Script.Data.Effects;

namespace Script.Manager
{
    /// <summary>
    /// 【2026-10-30】**决策窗该推给谁**——唯一的判定来源。
    ///
    /// 背景（用户实测定稿，单机复现、联机未测）：
    ///  · JC034「令目标对手弃一张手牌」在单机里把**对手的 6 张手牌**弹给了**发动方**，发动方替对方点了；
    ///  · 遏制X 的分配窗同理，窗里看不出"这是谁在分配自己的势力标志"。
    ///  服务端侧两个请求的 `PlayerId` **都是对的**（JC034→目标玩家、遏制→被遏制者），
    ///  错的是**客户端按当前渲染视角画窗**，而本地双座位热座里"视角"与"答者"可以是两个人。
    ///
    /// 这一层要解决的不是那次渲染 bug（那在 `ArenaOl` 已修），而是更上游的问题：
    /// **"这个窗该发给谁"此前没有任何显式声明**——它埋在 `EffectEngine` 的两个局部表达式里
    /// （`how == "由施术者指定" ? 控制者 : 弃牌者`、`RequestChoice(curbed, …)`），
    /// 制作新卡时既没有地方可查、也没有判据能拦。于是"令对手做选择"的效果写错成"自己选"，
    /// 只有人肉试玩才能发现（而且通常发现不了——热座下两个座位都在同一块屏幕上）。
    ///
    /// 口径（用户 2026-10-30，两次修正后的定稿）：
    ///  · **默认**推给**发动效果的一方**（`EffectController`）；
    ///  · 卡文把"选哪一个"交给**另一位玩家**时（「令目标玩家弃一张手牌（自选）」「由对手自己选择并牺牲」
    ///    「目标玩家选择并移除…」「遏制1」的分配），推给那位（`DesignatedPlayer`）。
    ///
    /// **反例（用户 2026-10-30 纠正，务必记住）**：不能概括成"处置谁的东西就由谁自己选"。
    /// A 查看/检视 B 的手牌、B 的牌库顶、B 的角色牌，处置的确实是 B 的东西，但**看的人、选的人是 A**
    /// （JC057 监控员「查看目标玩家手牌」、JC111「查看目标玩家牌库顶」、JC062 检视目标牌）⇒ 仍判
    /// `EffectController`。真正的判据是**卡文把选择权授予了谁**，不是"东西归谁"。
    ///
    /// 本类只做**声明式推导**（纯函数、无运行时状态）：
    ///  · 引擎侧用它算 `chooser`，不再各写一份 if；
    ///  · 判据侧用它算出"这条效果按卡数据该推给谁"，与 `ChoiceSeatAuditTests.Seats` 的登记对账
    ///    ⇒ 没登记就红，等于**制作流程强制回答"推给谁"**。
    /// </summary>
    public enum ChoiceSeatRole
    {
        /// <summary>发动效果的一方（默认）。</summary>
        EffectController = 0,

        /// <summary>
        /// 卡文**指定的另一位玩家**：被弃牌者 / 被遏制者 / 被要求牺牲者 / 目标玩家。
        /// 注意名字只说"指定"，不说"牌主"——A 看 B 的手牌时牌主是 B，但选择者是 A。
        /// </summary>
        DesignatedPlayer = 1,
    }

    public static class ChoiceSeatRules
    {
        /// <summary>Discard 的第三个参数：由**施术者**从对方的牌里指定（选择者＝控制者）。</summary>
        public const string DiscardHowCasterPicks = "由施术者指定";
        /// <summary>Discard 的第三个参数：随机弃（**不开窗**）。</summary>
        public const string DiscardHowRandom = "随机";
        /// <summary>Discard 的第三个参数（缺省）：由牌主自选。</summary>
        public const string DiscardHowOwnerPicks = "自选";

        /// <summary>
        /// 这条动作**按卡数据**该把决策窗推给谁。
        /// 返回 <see cref="ChoiceSeatRole.EffectController"/> 的也包括"根本不产生决策窗"的动作
        /// （随机弃、纯状态变更）——判据只需关心"非默认"的那一小撮。
        /// </summary>
        public static ChoiceSeatRole RoleOf(ActionVerb verb, IList<string> args)
        {
            switch (verb)
            {
                case ActionVerb.Discard:
                    {
                        string how = ArgAt(args, 2, DiscardHowOwnerPicks);
                        if (how == DiscardHowRandom) return ChoiceSeatRole.EffectController;      // 无窗
                        if (how == DiscardHowCasterPicks) return ChoiceSeatRole.EffectController; // 施术者指定自己的选择
                        string who = ArgAt(args, 1, "自己");
                        // "自己"＝牌主就是控制者 ⇒ 选择者仍是控制者（默认口径，不必特判）。
                        return IsSelfSide(who) ? ChoiceSeatRole.EffectController : ChoiceSeatRole.DesignatedPlayer;
                    }
                case ActionVerb.Curb:
                    {
                        // 遏制X（Args ＝ `[X, 被遏制者]`，被遏制者缺省 "对手"）：由**被遏制者**按地区分配
                        // "移除本方势力标志" ⇒ 选择者＝被处置方。只有明文写"自己/自身"时才是控制者
                        //（`CurbRule` 的缺省就是"对手"，所以缺省必须算 DesignatedPlayer，不能按"自己"兜底）。
                        string who = ArgAt(args, 1, "对手");
                        return IsSelfSide(who) ? ChoiceSeatRole.EffectController : ChoiceSeatRole.DesignatedPlayer;
                    }
                case ActionVerb.SacrificeChoice:
                    {
                        // 牺牲（Args[1] ＝ 谁：`每位玩家` / `目标玩家` / `对手` / `自己`）。
                        // 后三种里前三种都是"由被处置方自己挑牺牲哪一个" ⇒ 非默认座位；
                        // `每位玩家` 尤其容易被误当成"发动方统一选"——实际是逐个座位各自选（口径 A11）。
                        string who = ArgAt(args, 1, "目标玩家");
                        return IsSelfSide(who) ? ChoiceSeatRole.EffectController : ChoiceSeatRole.DesignatedPlayer;
                    }
                case ActionVerb.BribeOrSacrifice:
                    {
                        // 「除非**目标玩家**选择并移除 N 个他所拥有的势力标志，否则该玩家牺牲一个角色」
                        //（JC128 替罪羊）：选择的永远是**目标玩家**，不是控制者。
                        // 注：本动作要求目标必须是玩家（当前唯一用例 `Restrictions=Enemy`）；若将来出现
                        // "目标＝自己" 的写法，这里要改成读目标而不是恒判 DesignatedPlayer。
                        return ChoiceSeatRole.DesignatedPlayer;
                    }
                default:
                    return ChoiceSeatRole.EffectController;
            }
        }

        /// <summary>
        /// 这条动作**会不会真的弹出决策窗**（用于判据跳过"没有窗"的动作）。
        /// 目前只对 `Discard` 有例外（随机弃＝服务端直接落地，不问任何人）。
        /// </summary>
        public static bool ProducesChoice(ActionVerb verb, IList<string> args)
        {
            if (verb == ActionVerb.Discard)
                return ArgAt(args, 2, DiscardHowOwnerPicks) != DiscardHowRandom;
            return true;
        }

        /// <summary>
        /// **弃牌**这一步的选择者。与 <see cref="RoleOf"/> 同源，供引擎直接调用，避免两处口径漂移。
        /// </summary>
        /// <param name="discarderId">牌主（谁的牌要被弃）。</param>
        /// <param name="controllerId">效果控制者。</param>
        /// <param name="how">`Discard` 的第三个参数。</param>
        public static int ResolveDiscardChooser(int discarderId, int controllerId, string how)
        {
            if (how == DiscardHowCasterPicks && controllerId > 0) return controllerId;
            return discarderId;
        }

        /// <summary>"自己/自身/本方/缺省" —— 牌主就是控制者的一侧。</summary>
        private static bool IsSelfSide(string who)
            => string.IsNullOrEmpty(who) || who == "自己" || who == "自身" || who == "本方";

        private static string ArgAt(IList<string> args, int i, string fallback)
            => (args != null && args.Count > i && !string.IsNullOrEmpty(args[i])) ? args[i] : fallback;
    }
}
