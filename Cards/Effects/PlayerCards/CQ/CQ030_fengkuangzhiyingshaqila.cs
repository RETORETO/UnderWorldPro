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
    /// 落地范围（本轮 3／4）：
    ///  ① 「隐秘：+2」＝**卡数据** `SecretValue`（`.tres` 已填 2，**不是**效果代码，台账记 ➖）；
    ///  ② 非资产 → `KeywordEffects.NonAsset()`；
    ///  ③ 【隐秘】灵体 → 持续授予 `Keyword=灵体` ＋ `PrereqSpec=CouncilMark(隐秘)`
    ///     （`KeywordEffects` 没有 `Spirit()` 工厂，手写口径与 TK005/JC105 一致）；
    ///  ④ 【隐秘】屏障 → 同上，`Keyword=屏障`。
    ///
    /// ⛔ **④（最后一句）本轮未实现**：卡文限定的是「**付费翻面**」这一条通道、且**排除敌方自己的行动步骤**，
    /// 与既有 `StaticKind.NoRevealWithLockCounter`（JC122：带锁定标记的卡**任何方向**都不能翻面）语义不同 ——
    /// 前者只封玩家付费现身（`TurnManager.RevealCovert`），不封效果驱动的翻面（`ActionVerb.Uncover`），
    /// 且只在"非敌方行动步骤"时生效。缺一条对应的静止规则（工单 `NP43`），故本轮不声明，
    /// **不用** JC122 那条代替（会把效果翻面也一并封掉、且不区分步骤）。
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

            // ③ 【隐秘】灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ030_2_SpiritIfSecret",
                CardText = "【隐秘】灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "有【隐秘】标志时才具有灵体：被分配普通伤害时，本地区本方领域图标数多于敌方则防止（创伤不防止）。",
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
        }
    }
}
