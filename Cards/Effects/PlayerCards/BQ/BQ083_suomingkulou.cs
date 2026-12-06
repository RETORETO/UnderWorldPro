using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ083 索命骷髅（角色 / 不死生物·骷髅·诅咒 / 费用 4 / 死亡领域 / 方碑序列）。
    /// 卡文：**进场触发：消灭本地区的目标角色。**
    ///
    /// 实现要点：
    ///  · 卡文未写「其他」或「敌方」⇒ 按《十问》§4.4 显式设 `CanTargetSelf = true`（可指定自身与友方/敌方角色）；
    ///  · `IsLocalZone = true` 限定同一地区（`AreaSlot`），外地区角色与暗藏者不可选。
    /// </summary>
    public static class BQ083_suomingkulou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ083_suomingkulou", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ083_1_EnterDestroyLocalCharacter",
                CardText = "进场触发：消灭本地区的目标角色。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    IsLocalZone = true,
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Destroy,
                        Args = new Array<string> { "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅限本地区正面角色（不含暗藏者与外地区角色）；卡文未写「其他」或「敌方」，故可指定自身及友方角色。",
            });
        }
    }
}
