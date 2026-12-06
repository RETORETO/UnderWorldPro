using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM062 跑路 效果（事务卡 / 阴谋，费用 2）。
    /// 卡文：**快速行动：令目标本方罪犯角色潜伏，然后你可以将其移动到一个相邻地区上。**
    ///
    /// 切句（一条效果，两个动作）：
    ///  · 「令目标本方罪犯角色潜伏」＝`Latent{目标}`；
    ///  · 「**然后**你可以将其移动到一个相邻地区上」＝`Move{目标,选择相邻地区}`：
    ///     - `ThenDependent = true`：卡文有「然后」⇒ 前段潜伏**没做成**就不移动（判据§7.3）；
    ///     - 地区选择可取消，保留已执行的潜伏。
    ///
    /// 目标：角色 ＋ 本方（`Friendly`）＋ 子类别"罪犯"（`StaticSubCategory`）。卡文没写"其他" ⇒
    /// 事务卡自身不是角色候选，`CanTargetSelf` 保持缺省 true 不影响结果。
    ///
    /// 潜伏做成后才以该角色当前地区计算相邻候选。
    /// </summary>
    public static class WM062_paolu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM062_paolu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM062_1_LatentThenOptionalMove",
                Timing = EffectTiming.OnSorceryCast,   // 事务卡"打出即结算"
                PlayTiming = PlayTiming.Response,      // 卡文「快速行动」
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly,          // 「本方」
                        TargetRestriction.StaticSubCategory, // 「罪犯」
                    },
                    Param = "罪犯",
                },
                Actions = new Array<EffectAction>
                {
                    // ① 潜伏（翻面为暗藏者）
                    new EffectAction
                    {
                        Verb = ActionVerb.Latent,
                        Args = new Array<string> { "目标" },
                    },
                    // ② 然后**可以**移动到相邻地区
                    new EffectAction
                    {
                        Verb = ActionVerb.Move,
                        Args = new Array<string> { "目标", "选择相邻地区" },
                        ThenDependent = true,                  // 卡文「然后」
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动：令目标本方罪犯角色潜伏，然后你可以将其移动到一个相邻地区上。",
                FaqNote = "潜伏失败（如该角色已被翻面/受锁定标志禁止翻面）⇒ 后面的移动整段跳过；"
                        + "玩家选择不移动时只停留在「已潜伏」。移动落点必须是该角色所在地区的**相邻**地区。",
            });
        }
    }
}
