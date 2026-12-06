using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ036 菲尼克斯（角色 / 吸血鬼 / 王座会 / 费用 5 / 紫忠诚 2 / 调 2 / 战 1 / 势 1 / 防 3 / 唯一）。
    ///
    /// 卡文：**现身触发：自你牌库顶的六张牌中寻找任意数量的装备、武器或状态附属牌，将这些牌展示后置于你的手中，将其余牌洗回牌库。
    ///        行动1，牺牲一个结附于本方角色上的附属：进行一次隐秘对抗，本次隐秘对抗中你获得+2。**
    ///
    /// 落地十问要点：
    ///  · ① 现身触发：`UncoverTrigger` ＋ `Scope = AreaZone` ＋ `Forced = false`；
    ///      - 动作＝`ActionVerb.Search{"类别:附属;子类别:装备,武器,状态", "手牌", "展示", "牌库顶:6", "", "", "任意数量"}`：
    ///        从牌库顶 6 张中任选 0～N 张装备/武器/状态附属牌展示并置入手牌，其余洗回牌库。
    ///  · ② 行动1，牺牲一个结附于本方角色上的附属：`CharacterActivated` ＋ `ActivateWindow = "行动"` ＋ `Cost = 1`；
    ///      - 代价＝`CardCostSpec{ FromZone = "结附于本方角色的附属", Count = 1, Mandatory = true, CostAction = Sacrifice{"目标"} }`：
    ///        仅可选本方操控且结附于本方正面角色（含菲尼克斯自身）上的附属，排除地区附属、秘社附属、
    ///        结附于敌方角色的附属及敌方附属；入堆叠前支付牺牲；
    ///      - 动作＝`NextSecretDuelBonus{"2"}` ＋ `SecretDuel`（先挂一次性 +2 加成再发起隐秘对抗）。
    /// </summary>
    public static class BQ036_feinikesi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ036_feinikesi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 现身触发：牌库顶 6 张寻任意数量装备/武器/状态附属牌展示置手，其余洗回牌库
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ036_1_UncoverSearchTop6Attachments",
                CardText = "现身触发：自你牌库顶的六张牌中寻找任意数量的装备、武器或状态附属牌，将这些牌展示后置于你的手中，将其余牌洗回牌库。",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string>
                        {
                            "类别:附属;子类别:装备,武器,状态",
                            "手牌",
                            "展示",
                            "牌库顶:6",
                            "",
                            "",
                            "任意数量",
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅检查牌库顶 6 张中的装备、武器或状态附属牌，可任选 0 张至全部符合条件的牌展示后置手，其余洗回牌库。",
            });

            // ② 行动1，牺牲一个结附于本方角色上的附属：进行一次隐秘对抗，本次隐秘对抗中你获得+2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ036_2_ActionSacrificeAttachedForDuel",
                CardText = "行动1，牺牲一个结附于本方角色上的附属：进行一次隐秘对抗，本次隐秘对抗中你获得+2。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "行动",
                Cost = 1,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                CardCost = new CardCostSpec
                {
                    FromZone = "结附于本方角色的附属",
                    HostSelf = false,
                    Count = 1,
                    Mandatory = true,
                    CostAction = new EffectAction
                    {
                        Verb = ActionVerb.Sacrifice,
                        Args = new Array<string> { "目标" },
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.NextSecretDuelBonus, Args = new Array<string> { "2" } },
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "行动窗口支付 1 费并牺牲一个由你操控且结附于本方正面角色上的附属（地区/秘社/敌方角色附属不可选）；"
                        + "结算时先挂本次隐秘对抗 +2 再进行隐秘对抗。",
            });
        }
    }
}
