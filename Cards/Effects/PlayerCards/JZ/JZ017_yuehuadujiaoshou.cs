using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ017_yuehuadujiaoshou_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ017_yuehuadujiaoshou", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ017_1_Untargetable",
                CardText = "持续：不能被卡牌或能力指定为目标。",
                Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "不能被指定为目标", Amount = 1 },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ017_2_DeathDomainSluggish",
                CardText = "持续：所有本地区的【死】角色获得迟缓。",
                Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                // ⚠ `AuraIncludesSelf = false`（用户 2026-11-22 口径）：卡文「所有本地区的【死】角色获得迟缓」
                // 里的"所有"指的是**其他**卡——提供光环的这张卡自己**不获得**迟缓。
                // 写成 true 会让光环落回普通持续授予路径、给自己也发一份 ⇒ 月华独角兽若本身是【死】领域
                // （或被后续效果改成【死】），它会被自己的光环横置（迟缓＝横置进场）。
                // 判据：`EffectEngine` 注册持续效果时 `if (!e.AuraIncludesSelf) continue;`。
                IsAura = true, AuraRelation = "双方", AuraIncludesSelf = false,
                AuraFilterDomain = MagicDomain.Death, AuraLocalZoneOnly = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "迟缓", Amount = 1 },
                },
            });
        }
    }
}

