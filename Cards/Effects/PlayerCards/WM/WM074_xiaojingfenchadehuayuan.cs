using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM074 小径分叉的花园（附属 / 设施·结界·梦境 / 费用 1 / 梦境行者 / 隐秘 +6）。
    ///
    /// 卡文：
    ///   隐秘：+6
    ///   结附于目标地区
    ///   持续：所有本地区的角色获得迟缓。
    ///   行动1，横置：预测1。在本方秘社上放置一个【暴露】。
    ///
    /// 落地：
    ///  · 隐秘 +6 是**卡数据**（`.tres` 的 `SecretValue = 6`），不写效果。
    ///  · 「结附于**目标地区**」＝`TargetRules = Area`（打出时选地区）。
    ///  · 「所有**本地区**的角色获得迟缓」＝光环：`IsAura` ＋ **`AuraLocalZoneOnly = true`**
    ///    （比的是**来源卡**的 `ZoneDetailId`，地区附属的 `ZoneDetailId` 就是所结附的地区）
    ///    ＋ `AuraRelation = "双方"`（卡文没写"本方"）＋ `ContinuousGrants{Keyword="迟缓"}`
    ///    （消费点＝`SlowKeywordRule.ShouldEnterTapped`，即"进场那一刻横置"；已在场的角色不追溯）。
    ///    ⚠ 不能开 `AuraIncludesSelf`：本卡是附属、不是角色。
    ///  · 「行动1，横置」＝`AttachmentActivated` ＋ `ActivateWindow="行动"` ＋ `ActivateCondition="横置本角色"`
    ///    ＋ `Cost = 1`；「预测1」＝`Predict{"1"}`；「在本方秘社上放置一个【暴露】」＝
    ///    `PlaceCounter{"暴露","1","己方秘社"}` —— 秘社标志走 `IsCouncilSetSubject` 的秘社分支、
    ///    收口在 `CouncilMarks.Add`（含【隐秘】↔【暴露】等量抵消，净放置可能为 0）。
    ///    卡文用句号分句但两件事同一次发动，故一条效果两个动作。
    /// </summary>
    public static class WM074_xiaojingfenchadehuayuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM074_xiaojingfenchadehuayuan", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附于目标地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // 持续：所有本地区的角色获得迟缓
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM074_2_AuraLocalSlow",
                CardText = "持续：所有本地区的角色获得迟缓。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有本地区的角色获得迟缓",
                IsAura = true,
                AuraRelation = "双方",              // 卡文没限定本方
                AuraLocalZoneOnly = true,           // 「**本地区**」＝来源卡（地区附属）所在地区
                AuraIncludesSelf = false,           // 本卡是附属，不是角色
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = SlowKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "双方角色都吃；只作用于**本地区**（结附的那个地区）。"
                        + "「迟缓」＝进场那一刻横置，已在场的角色不会被追溯横置。",
            });

            // 行动1，横置：预测1；在本方秘社上放置一个【暴露】
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM074_3_PredictThenExposed",
                CardText = "行动1，横置：预测1。在本方秘社上放置一个【暴露】。",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 1,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "1" } },
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        // 对象＝"己方秘社"：走秘社集合分支，落点收口 `CouncilMarks.Add`（含互斥抵消）
                        Args = new Array<string> { "暴露", "1", "己方秘社" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "先预测 1（检视牌库顶 1 张，任意顺序置顶或置底），然后在本方秘社放一个【暴露】。"
                        + "本方秘社上原本有【隐秘】时会等量抵消（净放置可能为 0）。",
            });
        }
    }
}
