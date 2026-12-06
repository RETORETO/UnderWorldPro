using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ058 噩梦残像 效果（角色 / 梦魇，费用 0，颜色 紫，领域 心灵，战力 1）。
    /// 卡文：**灵体 现身触发：遏制1。**
    ///
    /// 实现（零新原语）：
    ///  · 「灵体」＝`Continuous` 授予 `Keyword=灵体`（照 LC007 写法）；
    ///  · 「现身触发」＝`UncoverTrigger`（翻面揭示时广播）；
    ///  · 「遏制1」＝`Curb{"1","对手"}`（`Script/Manager/CurbRule.cs` 唯一实现：
    ///    移除该玩家 N 个**势力标志**，不足则其牺牲等量角色）。
    ///
    /// ⚠ 「遏制」只作用于**势力标志**，与"移除卡上指示物"（`RemoveCounter`）不是同一份数据。
    /// </summary>
    public static class JZ058_emengcanxiang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ058_emengcanxiang", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ058_1_LingTi",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                Duration = "常驻",
                CardText = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ058_2_Curb1",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Curb,
                        Args = new Array<string> { "1", "对手" },
                    },
                },
                Duration = "瞬时",
                CardText = "现身触发：遏制1。",
                FaqNote = "遏制由**对手**承受：移除对手 1 个势力标志，没有标志则对手牺牲一个角色。",
            });
        }
    }
}
