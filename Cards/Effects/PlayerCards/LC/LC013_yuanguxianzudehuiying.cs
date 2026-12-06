using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC013 远古先祖的回应（事务卡 / 法术，费用 1）。
    /// 卡文：**快速行动：预测1，抓一张牌，威胁进度-1。你可以将远古先祖的回应封印于目标黄昏地区上。**
    /// FAQ：**「威胁进度-1」为洛城惊变战役模式专用，在对战中此能力无法生效** ⇒ 对战侧不实现（不是缺口）。
    ///
    /// 落地口径：
    ///  · 「快速行动」＝ `PlayTiming.Response` + `TargetRules=[Area]`（打出时选目标地区，走 `targetUid`
    ///    → `StackEntry.TargetAreaId` → `ResolveEffect` 的 `targetAreaId`）；
    ///  · 「目标**黄昏**地区」＝ `EffectData.PlayAreaSubCategory="黄昏"`（**本批新增**）。
    ///    唯一判据 `EffectEngine.IsLegalPlayAreaTarget` 同时被 `PlayCard` 权威复检与免费打出候选枚举调用；
    ///    激活/触发路径则由 `GetLegalAreaTargets` 读同一字段。子类别来自**地区模板**（TK002 黄昏界域授予）。
    ///  · R23：「你可以封印」在打出前决定：是则选择并锁定黄昏地区，否则无地区入栈；取消不打出。
    ///    OptionalPlayAreaTarget只放行明确声明者；结算时不重复询问，先等待预测完成再抓牌。
    ///  · 「封印于目标地区上」＝ `Seal{"自身","目标地区"}`（**本批新增**的宿主写法）：
    ///    `ResolveSeal` 用 `targetAreaId` 从 `AreaManager.GetAreaInstance` 取地区实例作宿主。
    ///    地区实例本身也是 `CardInstance`，`SealCard` 可承载封印牌；**不能**用地区 UID 去 CardManager 查。
    ///
    /// ⚠ 「威胁进度」是战役资源，本工程对战模式没有该计数器 ⇒ 按 FAQ 明确省略，不要补一个假计数器。
    /// </summary>
    public static class LC013_yuanguxianzudehuiying_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC013_yuanguxianzudehuiying", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),   // 打出目标＝地区
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC013_1_PredictDrawOptionalSeal",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,     // 快速行动
                OptionalPlayAreaTarget = true,
                PlayAreaSubCategory = "黄昏",          // 「目标黄昏地区」
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "1" } },
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "自身", "目标地区" },
                        Optional = false,              // 「**你可以**将…封印于…」
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动：预测1，抓一张牌，威胁进度-1。你可以将远古先祖的回应封印于目标黄昏地区上。",
                FaqNote = "威胁进度-1 为洛城惊变战役模式专用，对战不生效（FAQ）；"
                        + "预测1、抓一张牌是强制的，只有『封印到目标黄昏地区』可选；"
                        + "目标地区须具有『黄昏』子类别。",
            });
        }
    }
}
