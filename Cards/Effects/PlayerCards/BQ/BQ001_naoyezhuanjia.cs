using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ001 脑叶专家（角色，人类/法师/学者，帷幕守望，费用 1，黄，心领域）。
    /// 卡文：
    ///   持续：在进行隐秘对抗时，你所展示的牌获得+X，X等于封印在本方秘社上的名为精神锚点之卡牌的数量。
    ///   现身触发：从你手中选择一张【星】领域的牌，将其封印在本方秘社上，然后抓一张牌。
    /// </summary>
    public static class BQ001_naoyezhuanjia_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ001_naoyezhuanjia", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 持续：进行隐秘对抗时，你所展示的牌 +X（X = 封印在本方秘社上且名为「精神锚点」的牌数）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ001_1_SecretDuelAnchorBonus",
                CardText = "持续：在进行隐秘对抗时，你所展示的牌获得+X，X等于封印在本方秘社上的名为精神锚点之卡牌的数量。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "隐秘对抗展示加成",
                SecretDuelShownBonusFilter = "",
                SecretDuelShownBonusExpr = "计数:秘社封印牌:自己:名称:精神锚点",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "仅本角色正面在场时生效；仅统计封印在本方秘社上且卡名精确为「精神锚点」的卡牌数量（敌方秘社或其他名称的封印牌不计）。",
            });

            // ② 现身触发：从手中选一张【星】领域牌封印在本方秘社上，然后抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ001_2_UncoverSealStarAndDraw",
                CardText = "现身触发：从你手中选择一张【星】领域的牌，将其封印在本方秘社上，然后抓一张牌。",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "手牌", "本方秘社", "", "领域:星空" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "「然后抓一张牌」为从属段（ThenDependent=true）：若手中无【星】领域牌或未完成封印，则跳过抓牌。",
            });
        }
    }
}
