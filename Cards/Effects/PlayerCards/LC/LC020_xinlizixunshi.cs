using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC020 心理咨询师 效果（角色，人类/医疗员，费用 2）。
    /// 卡文：**进场触发：选择本地区的目标角色，移除该角色上的所有创伤标志。**
    ///
    /// 实现（零新原语＋已补的 `RemoveTrauma`）：
    ///  · 「进场触发」＝ `EnterTrigger` ＋ `Forced=false`（卡文没写"强制"）。
    ///  · 「本地区的目标角色」＝ `Character` ＋ `IsLocalZone=true` ＋ `CanTargetSelf=true`（判据㉕：
    ///    卡文没写"其他/另一个" ⇒ 默认允许取自身）。
    ///  · 「移除该角色上的所有创伤标志」＝ `RemoveTrauma{"目标"}`（缺省移除**全部**创伤）。
    /// </summary>
    public static class LC020_xinlizixunshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC020_xinlizixunshi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC020_1_RemoveAllTraumaFromLocalTarget",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    IsLocalZone = true,
                    NeedsSelection = true,
                    CanTargetSelf = true,       // 判据㉕：没写"其他"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.RemoveTrauma, Args = new Array<string> { "目标" } },
                },
                Duration = "瞬时",
                CardText = "进场触发：选择本地区的目标角色，移除该角色上的所有创伤标志。",
                FaqNote = "进场时移除本地区一个目标角色的全部创伤（创伤与伤害并计的永久标记）。",
            });
        }
    }
}
