using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM008 扭曲命运（事务卡）。
    ///
    /// 卡文：
    ///   非资产
    ///   快速行动：终止目标堆叠中的事务牌。（将被终止的卡牌置于其拥有者的墓地且不生效。）
    ///
    /// 落地十问要点：
    ///  · 第 3 问（切句）：「非资产」是关键词段，「快速行动：…」是结算段 ⇒ 两条 EffectData。
    ///  · 第 5 问（时机）：事务卡"打出即结算"⇒ `OnSorceryCast`；「快速行动」⇒ `PlayTiming.Response`
    ///    （响应档＝任意有优先权时都能打出，不设 `LimitToActionPhaseOnly`）。
    ///  · 第 7 问（目标）：`TargetKind.StackCard`（堆叠里的**实体卡**）＋筛选 `类别:事务`。
    ///    能力/触发在堆叠里没有实体卡，选不到——这是引擎侧既定语义，不需要卡侧再过滤。
    ///  · 第 8 问（动作）：`TerminateStackPlay{"目标"}` ＝ 置入拥有者墓地且本次不结算。
    ///
    /// 本卡零新原语。
    /// </summary>
    public static class WM008_niuqumingyun_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM008_niuqumingyun", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM008_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 快速行动：终止目标堆叠中的事务牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM008_2_TerminateStackSorcery",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.StackCard,
                    NeedsSelection = true,
                    Filter = "类别:事务",
                    CanTargetSelf = true,   // 判据㉕：卡文没写"其他"；事务卡自身在结算前已出堆叠，实际取不到
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.TerminateStackPlay, Args = new Array<string> { "目标" } },
                },
                Duration = "瞬时",
                CardText = "快速行动：终止目标堆叠中的事务牌。",
                FaqNote = "只终止**事务牌**；被终止的卡进其拥有者墓地且本次不结算，但『被打出』这件事已发生，其他触发照常。",
            });
        }
    }
}
