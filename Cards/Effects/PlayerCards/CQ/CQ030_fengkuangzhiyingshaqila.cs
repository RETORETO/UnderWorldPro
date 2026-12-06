using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ030 疯狂之影刹奇拉 效果（角色，费用 4 ＋ 紫忠诚 1；梦魇/梦境；梦境行者）。
    /// 卡文：**隐秘：+2。　非资产　灵体　【隐秘】屏障
    ///        持续：除非是敌方玩家的行动步骤，否则所有敌方暗藏者不能付费翻面。**
    ///
    /// 四条已全部落地（CQ-F03）：
    ///  ① 「隐秘：+2」＝**卡数据** `SecretValue`（`.tres` 已填 2，不是效果代码）；
    ///  ② 非资产 → `KeywordEffects.NonAsset()`；
    ///  ③ 灵体 → **无条件**持续授予 `Keyword=灵体`（卡面「非资产 灵体 【隐秘】屏障」，【隐秘】只修饰紧邻的屏障，A11）；
    ///  ④ 【隐秘】屏障 → 带 `PrereqSpec=CouncilMark(隐秘,1)` 的持续授予 `Keyword=屏障`；
    ///  ⑤ 持续：除非是敌方玩家的行动步骤，否则所有敌方暗藏者不能付费翻面 →
    ///     `StaticKind.EnemyCovertPaidRevealOnlyInOwnActionStep`（仅作用于付费现身入口，不拦截效果翻面与己方暗藏者）。
    /// </summary>
    public static class CQ030_fengkuangzhiyingshaqila_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ030_fengkuangzhiyingshaqila", Build);

        private static void Build(PlayerCardData data)
        {
            // ② 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "CQ030_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ③ 灵体（无条件——【隐秘】只修饰其后的屏障）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ030_2_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "无条件固有灵体：被分配普通伤害时，本地区本方领域图标数多于敌方则防止（创伤不防止）。",
            });

            // ④ 【隐秘】屏障
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ030_3_BarrierIfSecret",
                CardText = "【隐秘】屏障",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】屏障",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "有【隐秘】标志时才具有屏障（屏障只拦『被指定为目标』，不拦群体效果）。",
            });

            // ⑤ 持续：除非是敌方玩家的行动步骤，否则所有敌方暗藏者不能付费翻面
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ030_4_EnemyCovertPaidRevealOnlyOwnAction",
                CardText = "持续：除非是敌方玩家的行动步骤，否则所有敌方暗藏者不能付费翻面。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "除非是敌方玩家的行动步骤，否则所有敌方暗藏者不能付费翻面",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.EnemyCovertPaidRevealOnlyInOwnActionStep },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "仅限制敌方玩家的付费翻面（现身）通道，不影响敌方在自己行动步骤付费翻面，也不影响己方暗藏者或效果驱动翻面。"
                        + "本卡处于暗藏、文本失效或离场时限制不生效。",
            });
        }
    }
}
