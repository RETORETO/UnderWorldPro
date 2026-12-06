using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ026 暮天使莉芮尔 效果（角色，费用 3 ＋ 蓝忠诚 1；天使/异界；方碑序列）。
    /// 卡文：**非资产　持续：若你的墓地中有七张或更多牌，暮天使莉芮尔获得［黑眼］和［黑刀］。
    ///        触发：每当有一张或更多角色牌从本方牌库置入墓地时，你可以弃一张牌，若你如此做，抓一张牌。**
    ///
    /// 三条已全部实现：
    ///  ① 非资产；
    ///  ② 持续：前提「控制者墓地 ≥ 7 张」→ 自身获得［黑眼］［黑刀］
    ///     （`PrereqKind.GraveyardAtLeast`，读 `ZoneManager.GetZoneCards(Graveyard, controller)`；
    ///      持续层每次重判，墓地张数变化立刻反映）；
    ///  ③ 触发（CQ-F02 / NP09）：「每当有一张或更多角色牌从本方牌库置入墓地时，你可以弃一张牌，
    ///     若你如此做，抓一张牌」——`OnDeckCardsEnteredGraveyard` 批次时机（同一次牌库入墓动作只收集一次，
    ///     逐张 `OnEnterGraveyard` 保持原语义）；`EventCardRelation="本方"` ＋ `EventCardFilter="类别:角色"`；
    ///     动作链 `Discard{"1","自己","自选"}`（`Optional=true`）→ `Draw{"1"}`（`ThenDependent=true`）。
    ///     拒绝、空手或弃牌未落地均阻断从属抓牌。
    /// </summary>
    public static class CQ026_mutianshiliruier_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ026_mutianshiliruier", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "CQ026_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 墓地 ≥ 7 → 自身获得［黑眼］［黑刀］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ026_2_BlackEyeBlackBladeIfGrave7",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "若你的墓地中有七张或更多牌",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.GraveyardAtLeast,
                    Amount = 7,
                },
                ContinuousEffect = "暮天使莉芮尔获得［黑眼］和［黑刀］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：若你的墓地中有七张或更多牌，暮天使莉芮尔获得［黑眼］和［黑刀］。",
                FaqNote = "读**控制者自己的**墓地（多控夺控时按当前控制者）；门槛是「七张或更多」，含任意类型的牌。" +
                          "持续层每次重判：墓地掉到 6 张立刻失去两个图标。",
            });

            // ③ 触发：每当有一张或更多角色牌从本方牌库置入墓地时，你可以弃一张牌，若你如此做，抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ026_3_DiscardThenDrawOnDeckCharToGrave",
                CardText = "触发：每当有一张或更多角色牌从本方牌库置入墓地时，你可以弃一张牌，若你如此做，抓一张牌。",
                Timing = EffectTiming.OnDeckCardsEnteredGraveyard,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                EventCardRelation = "本方",
                EventCardFilter = "类别:角色",
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "自己", "自选" },
                        Optional = true,
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "批次语义：同一次牌库入墓动作即使置入多张角色牌也只触发一次；两次独立操作各自触发一次。" +
                          "全为非角色、敌方牌库或从手牌弃置不触发；拒绝弃牌、手牌为空或弃牌未落地时不抓牌。",
            });
        }
    }
}
