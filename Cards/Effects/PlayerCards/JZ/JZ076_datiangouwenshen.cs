using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ076 大天狗纹身 效果（附属，`Cost = 1`）。
    /// 卡文：**结附于目标人类角色** 持续：受此结附的角色获得护卫1，且额外具有罪犯类别。
    ///       行动，横置，牺牲一个罪犯角色：若所牺牲角色所在地区上没有本方势力标志，
    ///       则在该地区上放置一个本方势力标志。
    ///
    /// ① 结附目标 ＝ 人类角色（不限阵营，同 JZ057）。
    ///
    /// ② 持续 ＝ `GrantToHost=true`：`Attribute:护卫 1`（＝护卫N 的唯一判据，见 `KeywordEffects.Guard`）
    ///   ＋ `SubCategory:罪犯`。
    ///   ⚠ 护卫写的是**属性**而不是关键词——"护卫1"在引擎里就是 `Attribute:护卫` 的数值，
    ///   分配逻辑在 `GuardAllocationRule`（与 `KeywordEffects.Guard(1)` 完全同一条授予）。
    ///
    /// ③ 「行动，横置，牺牲一个罪犯角色：**若所牺牲角色所在地区上没有本方势力标志**，
    ///   则**在该地区**上放置一个本方势力标志」：
    ///   `AttachmentActivated` + `ActivateWindow="行动"` + `ActivateCondition="横置本角色"`（横置本附属）
    ///   ＋ `SacrificeCost{SubCategories=["罪犯"]}` +
    ///   `PlaceToken{"势力标志","1","","所牺牲角色所在地区"}` ＋
    ///   `RequirePredicate="所牺牲角色所在地区无本方势力标志"`（动作级"若…则…"，不是整条效果的门禁）。
    ///   原语依据（`原语需求-JZ.md` ④b，已落地）：
    ///   落点取本条发动的牺牲代价快照，标志检查与放置均以原发动座位为准。
    /// </summary>
    public static class JZ076_datiangouwenshen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ076_datiangouwenshen", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory, "人类"),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ076_1_GrantGuardAndCrook",
                CardText = "持续：受此结附的角色获得护卫1，且额外具有罪犯类别。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "护卫1，且额外具有罪犯类别",
                Duration = "常驻",
                GrantToHost = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "护卫", Amount = 1 },
                    new EffectGrant { Kind = "SubCategory", Value = "罪犯", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                FaqNote = "授予落在**宿主**：护卫 1（对手分配战斗伤害须先给它分满 1 点）＋「罪犯」类别。",
            });

            // 行动，横置，牺牲一个罪犯角色：所牺牲角色所在地区没有本方标志 ⇒ 在该地区放一个本方势力标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ076_3_SacrificeCrookPlaceMark",
                CardText = "行动，横置，牺牲一个罪犯角色：若所牺牲角色所在地区上没有本方势力标志，则在该地区上放置一个本方势力标志。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",     // "横置"＝横置本附属自身
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                SacrificeCost = new SacrificeCostSpec
                {
                    SubCategories = new Array<string> { "罪犯" },   // "牺牲**一个罪犯角色**"
                    ExcludeSource = false,
                    AllowCovert = false,                             // 未写"暗藏者" ⇒ 不可牺牲暗藏者
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        // Args: [类型, 数量, 去重标签（空＝不启用）, 落点选择器]
                        Args = new Array<string> { "势力标志", "1", "", "所牺牲角色所在地区" },
                        RequirePredicate = "所牺牲角色所在地区无本方势力标志",
                    },
                },
                Duration = "瞬时",
                FaqNote = "代价＝横置本纹身、牺牲一个罪犯角色；收益＝在**那个角色所在地区**放一个本方势力标志" +
                          "（该地区已插着你的标志时不放）。牺牲发生在别的地区时，标志落在那个地区、不是纹身所在地区。",
            });
        }
    }
}
