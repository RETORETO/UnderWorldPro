using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH004 幻灭实质（事务 / 法术·命运 / 帷幕守望 / 费用 2 / 蓝忠诚 1 / 隐秘 +3）。
    ///
    /// 卡文：**隐秘：+3　快速行动：终止堆叠中的目标附属牌。预测2。**
    ///
    /// 落地十问要点：
    ///  · 「隐秘：+3」已落 `.tres` 的 `SecretValue = 3`，不另建效果段；
    ///  · 「快速行动」＝ `OnSorceryCast` ＋ `PlayTiming.Response`；
    ///  · 「堆叠中的目标附属牌」＝ `TargetKind.StackCard` ＋ `Filter = "类别:附属"` ＋ `CanTargetSelf = true`
    ///    （对照 WM008 / XG004；只命中堆叠中正在打出的实体附属牌）；
    ///  · 「终止堆叠中的目标附属牌。预测2。」两句以句号分隔、无「然后」从属关系 ⇒
    ///    `ContinueWithoutLostTarget = true` 且 `Predict{"2"}` 的 `ThenDependent = false`（对照 LC010 R22）：
    ///    即使目标附属在响应期间已离开堆叠，终止动作跳过后仍继续执行预测 2。
    /// </summary>
    public static class BH004_huanmieshizhi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH004_huanmieshizhi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH004_1_TerminateStackAttachmentAndPredict2",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                ContinueWithoutLostTarget = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.StackCard,
                    NeedsSelection = true,
                    Filter = "类别:附属",
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.TerminateStackPlay,
                        Args = new Array<string> { "目标" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        Args = new Array<string> { "2" },
                        ThenDependent = false,
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动：终止堆叠中的目标附属牌。预测2。",
                FaqNote = "只终止堆叠中的附属牌；「预测2」为独立后段（不以「然后」衔接），目标离栈或被保护时仍照常预测2。",
            });
        }
    }
}
