using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK005 梦魇 效果（**指示物角色** `CategoryFlag = 33`，`Cost = -1`）。
    /// 卡文：**灵体**
    ///
    /// 语义（规则书 16.1 / 16.3.12）：灵体＝**条件型持续防止普通伤害**——本地区本方领域图标数
    /// **大于**敌方时才防止，不是"无条件防伤"；被横置则不提供词条（16.2 通则 1）。
    /// 判定唯一出口 `DamageRules.IsSpiritPrevention`，钩子 `CardManager.DamagePreventer`（创伤不走此路）。
    ///
    /// ⚠ `KeywordEffects` 目前**没有 `Spirit()` 工厂**（JZ064/JC105 都是手写同款），此处照手写口径声明；
    /// 不为此新造工厂——一致性收益不足以支付"第二个入口"的维护成本。
    /// </summary>
    public static class TK005_mengyan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("TK005_mengyan", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "TK005_1_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                FaqNote = "灵体：被分配普通伤害时，若本地区本方魔法领域图标数多于敌方则防止；创伤不是伤害，不防止。",
            });
        }
    }
}
