using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH040 西哈努克唤灵者（角色，人类/法师，方碑序列，费用 2，黑忠诚 1，死领域，先手调查 1，防御 1）。
    /// 卡文：
    ///   现身触发：将你墓地中的目标不死生物角色牌以暗藏者状态置于本地区。
    ///   神秘学博弈·牺牲一个角色（手牌行动，牺牲一个角色，从你手中弃掉此牌：进行一次隐秘对抗。）
    /// </summary>
    public static class BH040_xihanukehuanlingzhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH040_xihanukehuanlingzhe", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 现身触发：将你墓地中的目标不死生物角色牌以暗藏者状态置于本地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH040_1_UncoverReviveUndeadCovert",
                CardText = "现身触发：将你墓地中的目标不死生物角色牌以暗藏者状态置于本地区。",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    Filter = "类别:角色;子类别:不死生物",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PutToArea,
                        Args = new Array<string> { "暗藏" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅能选择本方墓地中具有「不死生物」子类别的角色牌；结算时先翻面为暗藏者再置入西哈努克唤灵者现身所在地区（照常广播进场）。",
            });

            // ② 神秘学博弈·牺牲一个角色（手牌行动，牺牲一个角色，从你手中弃掉此牌：进行一次隐秘对抗。）
            data.EffectDataList.Add(KeywordEffects.MysticGambit(
                cost: 0,
                effectId: "BH040_2_MysticGambitSacrificeCharacter",
                sacrificeCost: new SacrificeCostSpec()));
        }
    }
}
