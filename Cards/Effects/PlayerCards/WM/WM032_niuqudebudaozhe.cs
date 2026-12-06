using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM032 扭曲的布道者（角色 / 人类·邪教徒 / 鸣钟教派）。
    ///
    /// 卡文：
    ///   隐秘：若场上有已毁灭的地区，或你的计分区有毁灭标志，+3
    ///   触发：当你赢得一次隐秘对抗时，在所有已毁灭的地区上放置一个本方势力标志。
    ///
    /// 落地十问要点：
    ///  · ①「隐秘：若…，+3」是**有条件隐秘值**（不是效果）：卡数据 `SecretValueConditional = 3`
    ///    ＋ `SecretValueCondition` 写条件。条件串走同一个谓词系统（`EffectEngine.ConditionalSecretOf`），
    ///    支持 `&`（且）与 `||`（或）；本条是两个原子谓词的**或**：
    ///      - `场上有已毁灭地区`：场上仍带毁灭标志的地区数 > 0；
    ///      - `计分区有毁灭标志`：已毁灭的地区被赢取时会**连地区卡带标志一起**进计分区，
    ///        此时场上已经查不到 ⇒ 必须另查计分区（`param`＝`自己`，即"**你的**计分区"）。
    ///  · ②「在每个已毁灭的地区上放置一个本方势力标志」＝`PlaceToken` 的**集合落点**
    ///    `Args[3]="已毁灭地区"`（2026-11-17 批K 新增）：逐地区各放一次，集合为空即零次。
    ///    ⚠ 不要写成 `Args[3]="自身"`：那是本卡所在地区一个点，卡文要的是**所有**已毁灭地区。
    ///  · 「当你赢得**一次**隐秘对抗时」＝`OnSecretDuelWon` ＋ `WinnerIsSelf`
    ///    （只在分出胜者时广播、平手不发；本卡是否参与由收集侧的参与者列表锁定）。
    /// </summary>
    public static class WM032_niuqudebudaozhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM032_niuqudebudaozhe", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘：若场上有已毁灭的地区，或你的计分区有毁灭标志，+3
            data.SecretValueConditional = 3;
            data.SecretValueCondition = "场上有已毁灭地区||计分区有毁灭标志=自己";

            // ② 触发：当你赢得一次隐秘对抗时，在所有已毁灭的地区上放置一个本方势力标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM032_1_PowerMarkOnDestroyedAreas",
                CardText = "触发：当你赢得一次隐秘对抗时，在所有已毁灭的地区上放置一个本方势力标志。",
                Timing = EffectTiming.OnSecretDuelWon,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        // Args[3]＝集合落点：场上所有仍带毁灭标志的地区，逐地区各放 1 枚。
                        Args = new Array<string> { "势力标志", "1", "", "已毁灭地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢得隐秘对抗（平手不算）后，在场上**每个**已毁灭的地区各放 1 枚本方势力标志；"
                        + "没有已毁灭地区时什么都不放。已进计分区的地区不在场上，不会被再放一次。",
            });
        }
    }
}
