using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ065 葛丽特和汉塞尔 效果（角色，`Cost = 1`，人类／宿主；`AlternateFormUid = ZHJZ065`）。
    /// 卡文：**强制触发：当葛丽特和汉塞尔封印着三张或更多牌时，转变。**
    ///
    /// · 这是**状态触发**（`EffectTiming.StateCondition`）而不是事件触发：卡文没有任何"当…时"的事件，
    ///   而是"**此刻的局面**＝此卡封印着 ≥3 张"。局面变化来自十几种互不相同的动作（放牌/移牌/转变…），
    ///   挂不上单一 `GameEvent` ⇒ 走 `TurnManager.TryEvaluateStateTriggers` 的局面收尾重算，
    ///   判据唯一收口 `StateTriggerRule`（谓词**白名单**＋「已触发」记账，记账必须在入堆**之前**）。
    /// · 谓词 ＝ `SealedAtLeast`（`Param = "3"`，已在 `StateTriggerRule.AllowedPredicates` 中登记）；
    ///   计数读 `CardInstance.SealedCards.Count`（与取值表达式 `计数:封印牌:自身` 同一字段，不在这里重数封印区）。
    /// · 动作 ＝ `TransformCard{"自身"}`：唯一收口 `CardManager.TransformCard`
    ///   （按卡数据 `AlternateFormPath` 换整张卡面，实例级账本——UID/归属/所在区/结附封印/标志/伤害全部保留）。
    ///   ⚠ 转变后**新卡面**（ZHJZ065）自带「防御力＝其上封印牌数」「准备步骤强制：对本地区所有非灵体角色造成1点创伤」，
    ///   不在本卡脚本里。
    /// </summary>
    public static class JZ065_gelitehehansaier_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ065_gelitehehansaier", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ065_1_TransformWhenThreeSealed",
                CardText = "强制触发：当葛丽特和汉塞尔封印着三张或更多牌时，转变。",
                Timing = EffectTiming.StateCondition,
                Forced = true,                                  // 卡文"**强制**触发"
                Condition = new EffectCondition
                {
                    Predicate = "SealedAtLeast",                // 本卡封印牌数 ≥ N
                    Param = "3",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.TransformCard,
                        Args = new Array<string> { "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "局面收尾时重算：此卡上封印的牌数一旦达到 3 张就**强制**转变为 ZHJZ065（同一实例，" +
                          "封印关系与卡上标志全部保留）；每局只触发一次。",
            });
        }
    }
}
