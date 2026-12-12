using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC017 江莲 效果（角色，妖/阴，费用 6）。
    /// 卡文：**屏障 准备步骤触发：将一张你墓地中的法术牌或阴牌封印在江莲上，然后预测1。**
    ///
    /// 实现（零新原语＋已补的 `Seal` 墓地来源）：
    ///  · 「屏障」＝ `KeywordEffects.Barrier()`。
    ///  · 「准备步骤触发」＝ `OnTurnStarted` ＋ `Forced=false`（卡文没写"强制"）。
    ///  · 「将一张你墓地中的法术牌或阴牌封印在江莲上」＝ `Seal{"墓地","自身","","子类别:法术,阴"}`
    ///    （`Args[0]="墓地"`＝本批补的墓地来源；`Args[1]="自身"`＝宿主持江莲；`Args[3]` 按 `DeckSearchFilter`
    ///    语法 `,`＝OR，即"法术 或 阴"）。
    ///  · 「然后预测1」＝ `Predict{"1"}` ＋ `ThenDependent=true`（封印未落地则不预测）。
    /// </summary>
    public static class LC017_jianglian_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC017_jianglian", Build);

        private static void Build(PlayerCardData data)
        {
            var barrier = KeywordEffects.Barrier();
            barrier.EffectId = "LC017_0_Barrier";
            data.EffectDataList.Add(barrier);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC017_1_SealGraveyardThenPredict",
                Timing = EffectTiming.OnTurnStarted,
                RequireSourceVersionUnchanged = true,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "墓地", "自身", "", "子类别:法术,阴" } },
                    new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "1" }, ThenDependent = true },
                },
                Duration = "瞬时",
                CardText = "准备步骤触发：将一张你墓地中的法术牌或阴牌封印在江莲上，然后预测1。",
                FaqNote = "准备步骤触发：从你墓地选一张法术/阴牌封印在江莲上，然后预测1；封印未落地则跳过预测。",
            });
        }
    }
}
