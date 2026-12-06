using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC016 江月 效果（角色，费用 6，战力 3，防 2，领域 4）。
    /// 卡文：**创伤1 准备步骤触发：从你的牌库中寻找一张法术或阴牌，将该牌置于你的墓地，然后洗牌。
    ///       在目标地区上放置一个本方势力标志。**
    ///
    /// 实现：
    ///  · 当前卡图及2026-11-20用户反馈为「创伤2」；旧卡库文本中的1已同步修正。
    ///  · 「准备步骤触发」＝ `EffectTiming.OnTurnStarted`（回合开始广播，覆盖卡文"准备步骤触发"）。
    ///  · 「寻找一张法术或阴牌，置于墓地，然后洗牌」＝ `Search{"子类别:法术,阴","墓地"}`
    ///    —— 去向 `"墓地"` 是**本次新增**的分支（`ApplySearchDestination` 的 `case "墓地":`），
    ///    收尾洗牌由 `LandSearchPicks` 的通用逻辑负责（卡文正是"然后洗牌"）。
    ///    "法术或阴"＝ 段内逗号 ＝ **OR**（`DeckSearchFilter` 语法），与卡文"法术**或**阴牌"一致。
    ///  · 「在目标地区放置一个本方势力标志」＝ `PlaceToken{"势力标志","1"}`
    ///    ＋ `Target = Area`：落点由 `ResolveTokenPlacementArea` 取"本次目标地区"（缺省才是来源地区）。
    ///  · 卡文两句之间是句号而非"然后"⇒ **不是从属段**，`ThenDependent` 保持缺省 false
    ///    （检索不到牌也照样放标志）。
    /// </summary>
    public static class LC016_jiangyue_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC016_jiangyue", Build);

        private static void Build(PlayerCardData data)
        {
            var trauma = KeywordEffects.Trauma(2);
            // 已登记EffectId保留稳定身份；末尾旧数值不作为规则来源。
            trauma.EffectId = "LC016_1_Trauma1";
            data.EffectDataList.Add(trauma);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC016_2_PrepareSearchToGraveyardThenPowerMark",
                Timing = EffectTiming.OnTurnStarted,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Area,
                    NeedsSelection = true,
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "子类别:法术,阴", "墓地" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "1", "自己", "目标地区" },
                    },
                },
                Duration = "瞬时",
                CardText = "准备步骤触发：从你的牌库中寻找一张法术或阴牌，将该牌置于你的墓地，然后洗牌。在目标地区上放置一个本方势力标志。",
                FaqNote = "两句以句号分隔，不是从属段 ⇒ 检索不到牌也照常放置势力标志。",
            });
        }
    }
}
