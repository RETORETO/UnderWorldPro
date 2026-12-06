using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH047 失眠症患者互助组（角色 / 人类 / 梦境行者 / 费用 2 / 紫忠诚 1 / 防御 1 / 隐秘 +1）。
    ///
    /// 卡文：**隐秘：+1　公开　非资产
    ///        持续：你所打出或付费翻面的【梦境行者】牌，其所需费用减少1。**
    ///
    /// 落地十问要点：
    ///  · 「隐秘：+1」已落 `.tres` 的 `SecretValue = 1`，不另建效果段；
    ///  · ①「公开」＝ `KeywordEffects.Public("BH047_1_Public")`（不可秘密派遣为暗藏者）；
    ///  · ②「非资产」＝ `KeywordEffects.NonAsset()`（`BH047_2_NonAsset`，不可用于建立资产基础行动）；
    ///  · ③ 持续减费：`ContinuousCostModSpec{ Amount = 1, Filter = "组织:梦境行者", CostScope = "打出,现身", PerTurn = false }`：
    ///      - `CostModFilter.OrgPrefix == "组织:"` 精确匹配 `Organization == "梦境行者"`；
    ///      - `CostScope = "打出,现身"` 同时覆盖打出与付费翻面（现身）两条通道；
    ///      - 卡文无「每回合第一张」限制 ⇒ `PerTurn = false`（常驻整回合不限次数，来源离场即失效）。
    /// </summary>
    public static class BH047_shimianzhenghuanzhehuzhuzu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH047_shimianzhenghuanzhehuzhuzu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开
            var pub = KeywordEffects.Public("BH047_1_Public");
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ② 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BH047_2_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ③ 持续：打出或付费翻面的【梦境行者】牌费用减少 1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH047_3_DreamwalkerCostMinusOne",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    Amount = 1,
                    Filter = "组织:梦境行者",
                    CostScope = "打出,现身",
                    PerTurn = false,
                },
                ContinuousEffect = "你所打出或付费翻面的【梦境行者】牌，其所需费用减少1",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：你所打出或付费翻面的【梦境行者】牌，其所需费用减少1。",
                FaqNote = "不限每回合张数（PerTurn=false），仅对本方打出或付费翻面（现身）的【梦境行者】组织牌生效；本卡离场即撤销。",
            });
        }
    }
}
