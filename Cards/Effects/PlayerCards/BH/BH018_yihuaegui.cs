using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH018 异化鳄龟（角色 / 鳄·龟·魔宠 / 王座会 / 费用 4 / 棕忠诚 1 / 战力 2 / 防御 2）。
    ///
    /// 卡文：**隐匿　袭击1　不能被装备结附
    ///        持续：若本地区有本方法师或吸血鬼角色，异化鳄龟获得［黑眼］［黑星］。
    ///        快速行动，弃一张名为鲜血的牌：潜伏。**
    ///
    /// 落地要点：
    ///  · ① 隐匿 ＝ `KeywordEffects.Stealth()`（不能从手牌付费正面打出到争夺区）；
    ///  · ② 袭击1 ＝ `KeywordEffects.Strike(1)`；
    ///  · ③ 不能被装备结附 ＝ `KeywordEffects.CannotBeAttached()`（仅拦截子类别含「装备」的附属）；
    ///  · ④ 持续 ＝ `ContinuousPrereqSpec.AnyOf` 组合两条 `AreaHasOtherFriendlySubCategory`
    ///    （`IncludeSelf = true`，卡文未写「其他」，异化鳄龟自身被授予法师/吸血鬼时亦满足），
    ///    授予 `Icon:黑眼` + `Attribute:调查` + `Icon:黑星` + `Attribute:势力`；
    ///  · ⑤ 快速行动 ＝ `CharacterActivated` ＋ `ActivateWindow = "快速"` ＋
    ///    `CardCost{ FromZone = "手牌", HostSelf = false, Count = 1, Mandatory = true, AsDiscard = true, Filter = "名称:鲜血" }`
    ///    （精确匹配卡名「鲜血」并经唯一弃牌出口弃置）＋ `ActionVerb.Latent`（带 `RequireSourceVersionUnchanged`）。
    /// </summary>
    public static class BH018_yihuaegui_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH018_yihuaegui", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐匿
            var stealth = KeywordEffects.Stealth();
            stealth.EffectId = "BH018_1_Stealth";
            stealth.CardText = "隐匿";
            data.EffectDataList.Add(stealth);

            // ② 袭击1
            var strike = KeywordEffects.Strike(1);
            strike.EffectId = "BH018_2_Strike1";
            strike.CardText = "袭击1";
            data.EffectDataList.Add(strike);

            // ③ 不能被装备结附
            var noEquip = KeywordEffects.CannotBeAttached();
            noEquip.EffectId = "BH018_3_CannotBeEquipped";
            noEquip.CardText = "不能被装备结附";
            noEquip.FaqNote = "只拦截子类别含「装备」的附属；非装备附属不受本条阻止。";
            data.EffectDataList.Add(noEquip);

            // ④ 持续：若本地区有本方法师或吸血鬼角色，异化鳄龟获得［黑眼］［黑星］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH018_4_LocalMageOrVampireBonus",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "若本地区有本方法师或吸血鬼角色",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    AnyOf = new Array<ContinuousPrereqSpec>
                    {
                        new ContinuousPrereqSpec
                        {
                            Kind = PrereqKind.AreaHasOtherFriendlySubCategory,
                            Param = "法师",
                            IncludeSelf = true,
                        },
                        new ContinuousPrereqSpec
                        {
                            Kind = PrereqKind.AreaHasOtherFriendlySubCategory,
                            Param = "吸血鬼",
                            IncludeSelf = true,
                        },
                    },
                },
                ContinuousEffect = "若本地区有本方法师或吸血鬼角色，异化鳄龟获得［黑眼］［黑星］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "势力", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：若本地区有本方法师或吸血鬼角色，异化鳄龟获得［黑眼］［黑星］。",
                FaqNote = "本地区存在任一正面本方法师或吸血鬼角色（含自身被授予对应类别的情形）即满足，仅生效一次不因同时存在而翻倍。",
            });

            // ⑤ 快速行动，弃一张名为鲜血的牌：潜伏
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH018_5_QuickDiscardBloodLatent",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                Cost = 0,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    HostSelf = false,
                    Count = 1,
                    Mandatory = true,
                    AsDiscard = true,
                    Filter = "名称:鲜血",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Latent,
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动，弃一张名为鲜血的牌：潜伏。",
                FaqNote = "从手牌弃置 1 张卡名精确为「鲜血」的牌作为发动代价（广播 OnDiscard），随后令异化鳄龟潜伏。",
            });
        }
    }
}
