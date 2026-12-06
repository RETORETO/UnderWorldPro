using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.BQ
{
    /// <summary>
    /// MSBQ03_shengjiachongyaoye（圣甲虫药业，“斯卡拉跨国集团”）—— BQ 秘社（`秘社-企业`；黑；方碑序列；初始手牌 6）。
    ///
    /// 卡文（来源 `MSBQ03_shengjiachongyaoye.tres`）：
    ///  · 持续：构筑时你的牌组中只能包含【黑】、【白】和【中立】派系的牌。名称为无名尸体的牌，构筑时在牌组中的数量没有限制。
    ///  · 行动，2，横置：将你墓地中的一张名为无名尸体的牌封印在目标副名为圣甲虫产业的本方附属上。
    ///  · 持续：每有一张角色牌封印在其上，副名为圣甲虫产业的本方附属就获得一个［黑星］。
    ///  · 行动，3，横置：从你的牌库中寻找一张副名为圣甲虫产业的牌，展示该牌后置于你的手中，然后洗牌。该能力每局游戏只能发动一次。
    ///  · 初始手牌：6
    ///
    /// 落地要点：
    ///  · ① 构筑限制：白名单【黑】【白】【中立】由 `.tres` `Restrictions` 表达；「名称为无名尸体的牌构筑不限量」
    ///    经 `UnlimitedCopyCardNames.Add("无名尸体")` 接入 `DeckCopyLimit`（`DeckBuilder` 与 `GameDeckValidator` 共用）；
    ///  · ② 行动，2，横置（`MSBQ03_2_SealCorpseToScarabAttachment`）：指定目标副名为「圣甲虫产业」的本方附属
    ///    （`TargetKind.Attachment` ＋ `Friendly` ＋ `SubCardName("圣甲虫产业")`），结算经 `ActionVerb.Seal{"墓地","目标","","名称:无名尸体"}`
    ///    从本方墓地选 1 张「无名尸体」封印于该目标附属上；
    ///  · ③ 持续光环（`MSBQ03_3_AuraPowerPerSealedCharacter`）：`StaticEffectList` ＋ `IsAura = true`
    ///    ＋ `AuraKeyByEffect = true` ＋ `AuraTargetsAttachments = true` ＋ `AuraFilterSubCardName = "圣甲虫产业"`
    ///    ＋ `AuraTargetScaleExpr = "目标封印角色数"` → 按目标附属当前封印的角色牌张数逐张授予［黑星］（+1 势力），
    ///    由 `AreaStatsCalculator` 统一计入地区势力总值；封印/解封时经 `ReevaluateAuras` 实时增减；
    ///  · ④ 行动，3，横置（`MSBQ03_4_SearchScarabIndustryCard`）：`Target = null` ＋ `MaxUsesPerGame = 1`
    ///    ＋ `ActionVerb.Search{"副名:圣甲虫产业","手牌","展示","牌库"}`。
    /// </summary>
    [GlobalClass]
    public partial class MSBQ03_shengjiachongyaoye : CouncilCardData
    {
        public MSBQ03_shengjiachongyaoye()
        {
            // ① 构筑规则：名称为「无名尸体」的牌，构筑时在牌组中的数量没有限制
            UnlimitedCopyCardNames.Add("无名尸体");

            // ③ 持续：每有一张角色牌封印在其上，副名为圣甲虫产业的本方附属就获得一个［黑星］
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSBQ03_3_AuraPowerPerSealedCharacter",
                CardText = "持续：每有一张角色牌封印在其上，副名为圣甲虫产业的本方附属就获得一个［黑星］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.CouncilZone,
                IsAura = true,
                AuraKeyByEffect = true,
                AuraRelation = "本方",
                AuraTargetsAttachments = true,
                AuraFilterSubCardName = "圣甲虫产业",
                AuraTargetScaleExpr = "目标封印角色数",
                ContinuousPrereq = "常驻",
                ContinuousEffect = "每有一张角色牌封印在其上，副名为圣甲虫产业的本方附属就获得一个［黑星］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                },
                Target = null,
                Duration = "常驻",
                FaqNote = "按每张副名为「圣甲虫产业」的本方附属上当前封印的角色牌数量独立计算，每 1 张角色牌授予 1 个［黑星］（+1 势力）；"
                        + "封印的非角色牌不计入；解封或离场时实时扣除。",
            });

            // ② 行动，2，横置：将你墓地中的一张名为无名尸体的牌封印在目标副名为圣甲虫产业的本方附属上
            var optSeal = new CouncilActivationOption
            {
                OptionName = "行动2·横置·封印墓地无名尸体至圣甲虫产业附属",
            };
            optSeal.EffectDataList.Add(new EffectData
            {
                EffectId = "MSBQ03_2_SealCorpseToScarabAttachment",
                CardText = "行动，2，横置：将你墓地中的一张名为无名尸体的牌封印在目标副名为圣甲虫产业的本方附属上。",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 2,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Attachment,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly,
                        TargetRestriction.SubCardName,
                    },
                    Param = "圣甲虫产业",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "墓地", "目标", "", "名称:无名尸体" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付 2 费并横置圣甲虫药业，指定目标副名为「圣甲虫产业」的本方附属，从本方墓地选 1 张名为「无名尸体」的牌封印其上。",
            });
            ActivationOptions.Add(optSeal);

            // ④ 行动，3，横置：从牌库寻找一张副名为圣甲虫产业的牌，展示后置手并洗牌（每局一次）
            var optSearch = new CouncilActivationOption
            {
                OptionName = "行动3·横置·检索圣甲虫产业牌（每局一次）",
            };
            optSearch.EffectDataList.Add(new EffectData
            {
                EffectId = "MSBQ03_4_SearchScarabIndustryCard",
                CardText = "行动，3，横置：从你的牌库中寻找一张副名为圣甲虫产业的牌，展示该牌后置于你的手中，然后洗牌。该能力每局游戏只能发动一次。",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 3,
                Forced = false,
                MaxUsesPerGame = 1,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "副名:圣甲虫产业", "手牌", "展示", "牌库" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付 3 费并横置圣甲虫药业，从牌库中检索一张副名为「圣甲虫产业」的牌，公开展示后置入手牌并洗牌；每局游戏限一次。",
            });
            ActivationOptions.Add(optSearch);
        }
    }
}
