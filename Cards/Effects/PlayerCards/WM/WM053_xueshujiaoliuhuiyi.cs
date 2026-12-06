using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM053 学术交流会议（事务卡 / 研究 / 圣贤 / 费用4）。
    ///
    /// 卡文：
    ///   隐秘：若你的手牌数量等于或大于四张，+1
    ///   非资产
    ///   行动：抓若干张牌，直到你的手牌数量等于四张。
    ///
    /// 落地情况：
    ///  · ① 「隐秘：若你的手牌数量等于或大于四张，+1」＝卡数据的**有条件隐秘值**三件套：
    ///    `SecretValueConditional = 1` ＋ `SecretValueCondition = "HandAtLeast=4"`
    ///    （`SecretValue` 只承载**无条件**部分，本卡没有 ⇒ 保持 0；两者结算时**叠加**）。
    ///  · ② 「非资产」＝`KeywordEffects.NonAsset()`。
    ///  · ③ 「抓若干张牌，直到你的手牌数量等于四张」⇒ ⛔ **阻塞**：
    ///    `Draw` 只接受**定值**数量（`Args[0]` 走 `int.TryParse`），`ValueExpr` 族里也没有
    ///    "补到 N 张"这种**差值**取值（现有只有 `计数:`/`上一条动作数量`/`事件数量`/`代价数量` 这类
    ///    绝对计数，没有 `N − 当前值` 的算术）。写死"抓 4 张"会在手牌为 0 时抓 4、手牌为 3 时也抓 4，
    ///    与"**直到等于**四张"（手牌 ≥4 时抓 0）完全不同。见 `原语需求-WM.md` §12.5。
    /// </summary>
    public static class WM053_xueshujiaoliuhuiyi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM053_xueshujiaoliuhuiyi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘：若手牌 ≥4，+1（有条件隐秘值）
            data.SecretValueConditional = 1;
            data.SecretValueCondition = "HandAtLeast=4";

            // ② 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM053_2_NonAsset";
            data.EffectDataList.Add(nonAsset);

            // ③ 行动：抓若干张牌，直到手牌数量等于四张
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM053_3_DrawToFour",
                CardText = "行动：抓若干张牌，直到你的手牌数量等于四张。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,      // 卡文写"行动"，不是快速行动
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        // 「抓**直到**手牌 N 张」＝`DrawTo`（补差额），**不是** `Draw`（固定张数）。
                        // 用 `Draw{"4"}` 顶替会在手牌 3 张时抓 4 张（应抓 1 张）——数字全错且不报错。
                        Verb = ActionVerb.DrawTo,
                        Args = new Array<string> { "4", "自己" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "补到四张为止；已有四张或更多则一张不抓（『直到』是上限语义，不是必须抽到）。",
            });
        }
    }
}
