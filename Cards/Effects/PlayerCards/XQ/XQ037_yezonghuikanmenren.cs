using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ037 夜总会看门人 效果（角色，人类/罪犯，费用 2）。
    /// 卡文：**进场触发：若夜总会看门人位于有本方势力标志的地区，则在该地区上放置一个本方势力标志。**
    ///
    /// 进场即可收集。条件和放置都取原身份看门人在结算时的地区，按触发时的席位判定。
    /// </summary>
    public static class XQ037_yezonghuikanmenren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ037_yezonghuikanmenren", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ037_1_AddOwnPowerMarkIfAreaOwned",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always", BranchPredicate = "AreaMarkOwner", Param = "自己,1" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        RequireSourceVersionUnchanged = true,
                        Args = new Array<string> { "势力标志", "1", "", "来源当前地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场即可发动。结算时，若原身份的看门人所在地区已有发动方的势力标志，就在该地区再放一个。",
            });
        }
    }
}
