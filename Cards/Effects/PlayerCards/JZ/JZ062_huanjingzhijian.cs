using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ062 幻境之茧 效果（附属，`Cost = 3`）。
    /// 卡文：**不能移动** 进场触发：**从你的牌库中寻找一张印刷费用小于或等于3费的非人类【紫】角色牌，
    ///       将该牌封印在幻境之茧上，然后洗牌。**
    ///
    /// ① 「不能移动」＝ 静止规则 `StaticKind.CannotMoveWhileUnattached`（既有种类，JC121 空鸣御守同款），
    ///   消费点 `CardManager.MoveCardToArea`（机动/效果移动/置换的**唯一收口**）。
    ///   本卡永远不结附于角色 ⇒ 该规则全程生效，正好等于卡文没写条件的"不能移动"。
    ///   ⚠ 2026-11-11 更正：该规则的消费点用 `EffectEngine.HasPrintedStaticKind` 读**模板印刷的 `StaticEffects`**
    ///   （外加 `IsExertingEffects && AttachedTo == null`），**不看 `Timing`、也不看实例 `StaticFlags`**
    ///   ——下面沿用 `Continuous` 只是卡库既有写法，别用 `HasStaticFlag` 去验这条规则（恒为假）。
    ///
    /// ② 进场触发 ＝ `Search{"筛选","封印","自身","牌库"}`：
    ///  · 筛选串 `费用&lt;=3;!子类别:人类;颜色:紫;类别:角色`（`;`＝AND、段前缀 `!`＝取反）：
    ///    「印刷费用小于或等于3费」＝`费用&lt;=3`；「**非**人类」＝`!子类别:人类`；
    ///    「【紫】」＝`颜色:紫`（`TryParseColor` 认「紫」）；「角色牌」＝`类别:角色`；
    ///  · 去向 `"封印"` ＋ 附加 `"自身"` ⇒ `ApplySearchDestination` 的 `case "封印"` 用**本次结算的宿主**
    ///    作为封印载体，写 `"自身"` 即封印在幻境之茧自己身上（JC109 同款）；
    ///  · 「然后洗牌」由 `Search` 内置（检索落地后自动洗牌），**不要再写一个 Shuffle 动作**；
    ///  · `RequireSourceVersionUnchanged = true`：把牌库的牌封印到自身 ⇒ 自身若已离场/翻面/易主，本条不结算。
    /// </summary>
    public static class JZ062_huanjingzhijian_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ062_huanjingzhijian", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ062_1_CannotMove",
                CardText = "不能移动",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "不能移动",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.CannotMoveWhileUnattached },
                },
                Duration = "常驻",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ062_2_EnterSearchPurpleNonHumanSealSelf",
                CardText = "进场触发：从你的牌库中寻找一张印刷费用小于或等于3费的非人类【紫】角色牌，将该牌封印在幻境之茧上，然后洗牌。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                RequireSourceVersionUnchanged = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加, 范围]：去向＝封印，附加＝"自身"（宿主＝幻境之茧本身）
                        Args = new Array<string>
                        {
                            "费用<=3;!子类别:人类;颜色:紫;类别:角色", "封印", "自身", "牌库",
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场时从牌库找一张费用≤3 的非人类【紫】角色牌封印在自己身上并洗牌；没有合法牌则只洗牌。",
            });
        }
    }
}
