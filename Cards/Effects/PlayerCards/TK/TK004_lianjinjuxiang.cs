using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK004 炼金巨像 效果（**指示物角色** `CategoryFlag = 33`，`Cost = -1`；魔像/炼金；炼金师学会）。
    /// 卡文：**不能被附属结附　持续：当你进行一次隐秘对抗时，你所展示的【炼金师学会】牌获得+1。**
    ///
    /// 两条：
    ///  ① 「不能被**附属**结附」——注意与 TK013 野狼（不能被**装备**结附）**不是一回事**：
    ///     `StaticKind.CannotBeAttached` 的既有判定只在"被结附的是**装备**子类别"时生效
    ///     （`CardManager.IsLegalPlayTarget` ＋ 两处唯一判定都带 `HasSubCategory("装备")` 前置），
    ///     TK013 的注释也把本条列为"当前无通道（另案）"。本轮补上通道：同一条静止规则按 `StaticEffect.Param`
    ///     区分范围——空/`装备`＝只拦装备（旧行为逐字不变），`任意`＝拦**所有附属**
    ///     （读写见 `EffectEngine.GetCannotBeAttachedScope`）。故本卡写 `Param = "任意"`。
    ///  ② 「持续：当你进行一次隐秘对抗时，你所展示的【炼金师学会】牌获得+1」＝**持续型**展示加成
    ///     （`EffectData.SecretDuelShownBonus` ＋ `SecretDuelShownBonusFilter`，先例 WM021/BQ038）：
    ///     与"**本次**对抗+1"（一次性 `NextSecretDuelBonus`）的区别是它**每次**对抗都加，直到本卡离场。
    ///     筛选口径与 `DeckSearchFilter` 完全一致，`组织:炼金师学会` 即"【炼金师学会】牌"。
    /// </summary>
    public static class TK004_lianjinjuxiang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("TK004_lianjinjuxiang", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 不能被附属结附（拦所有附属，不只是装备）
            var noAttach = KeywordEffects.CannotBeAttached();
            noAttach.EffectId = "TK004_1_CannotBeAttachedAny";
            noAttach.CardText = "不能被附属结附";
            noAttach.FaqNote = "任何附属（装备/祝福/诅咒…）都不能结附到本角色；不是只拦装备（那见 TK013 野狼）。";
            noAttach.StaticEffects = new Array<StaticEffect>
            {
                new StaticEffect { Kind = StaticKind.CannotBeAttached, Param = "任意" },
            };
            data.EffectDataList.Add(noAttach);

            // ② 持续：隐秘对抗展示的【炼金师学会】牌 +1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "TK004_2_SecretDuelAlchemistShownBonus1",
                CardText = "持续：当你进行一次隐秘对抗时，你所展示的【炼金师学会】牌获得+1。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "隐秘对抗时你所展示的【炼金师学会】牌 +1",
                SecretDuelShownBonus = 1,
                SecretDuelShownBonusFilter = "组织:炼金师学会",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只加「你所展示的」牌，且只加【炼金师学会】组织；对手展示的同组织牌不加。" +
                          "持续生效（每次对抗都加），不是一次性。",
            });
        }
    }
}
