using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ021 仙子之翼刺青 效果（附属 / 纹身，费用 1，颜色 3，组织 猎魔人，`Defense = -1`）。
    /// 卡文：**结附于目标本方人类角色
    ///       持续：受此结附的角色额外具有仙灵类别。若你具有【先手标志】，该角色获得屏障。
    ///       行动，横置，牺牲一个仙灵角色：在目标角色上放置一个［黑刀］能力图标标志。**
    ///
    /// 实现（**零新原语**；唯一新东西是本批补的持续前提 `PrereqKind.FirstPlayerMark`）：
    ///  · 「结附于目标**本方**人类角色」＝`TargetRules` 同时含 `Friendly` ＋ `CurrentSubCategory("人类")`。
    ///    ⚠ `TargetRule.Make` 只接受**一个** restriction，第二个必须手动 `Restrictions.Add`
    ///    （照 LC026 的写法；漏一处就会出现"敌方人类也能被打出选中"或"非人类也能选中"）。
    ///    卡文写「本方」不是「另一个」⇒ 可以结附到**本方人类角色**上（含本方暗藏者不行——`Kind=Character` 本身排除暗藏者）。
    ///  · 两条「持续：」拆成**两条 EffectData**（不许塞一条里）：它们的**前提不同**
    ///    ——仙灵类别恒生效，屏障要看【先手标志】。`GrantToHost=true` 表示授予落点是**宿主**不是本附属。
    ///    「额外具有仙灵**类别**」走 `SubCategory`（不是 Keyword、不是 Icon，参照 WM035 的口径）。
    ///    「该角色获得屏障」走 `Keyword:屏障`（与 `KeywordEffects.Barrier()` 同一口径；
    ///    真正的"不能成为敌方目标"判定在 `CardManager.IsBarrierBlocking`，卡侧不另写）。
    ///  · 【先手标志】前提＝`PrereqSpec{Kind=FirstPlayerMark}`，判定 `PlayerManager.IsFirstPlayer(控制者)`。
    ///    ⚠ 它和 `EvaluateCondition` 的文本谓词「具有先手标志」**不是同一入口**（那条管发动/结算，
    ///    本项管持续前提），别合并——合并会一边生效一边失效。
    ///  · 「行动，横置，牺牲一个仙灵角色：在目标角色上放置一个［黑刀］能力图标标志」＝
    ///    `AttachmentActivated` ＋ `ActivateWindow="行动"`（无费用数字 ⇒ `Cost=0`）
    ///    ＋ `ActivateCondition="横置本角色"`（横置本附属自身）
    ///    ＋ `SacrificeCost{SubCategories=["仙灵"], ExcludeSource=false, AllowCovert=false}`
    ///    ＋ `PlaceCounter{［黑刀］,1,目标}`（与 JZ012 同一个黑刀标志常量口径）。
    ///    目标写「目标角色」没限地区/阵营/自己 ⇒ `CanTargetSelf=true`、不加 `IsLocalZone`。
    /// </summary>
    public static class JZ021_xianzizhiyiciqing_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ021_xianzizhiyiciqing", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标＝本方人类角色（"结附于目标本方人类角色"）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly, "人类"),
            };
            // `Make` 的 param 需配合 `CurrentSubCategory` 才生效（LC026 同款）
            data.TargetRules[0].Restrictions.Add(TargetRestriction.CurrentSubCategory);

            // 持续①：受此结附的角色额外具有仙灵类别
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ021_1_GrantFairySubCategory",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "受此结附的角色额外具有仙灵类别",
                Duration = "常驻",
                GrantToHost = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "SubCategory", Value = "仙灵", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                CardText = "持续：受此结附的角色额外具有仙灵类别。",
                FaqNote = "「仙灵」是**类别**（SubCategory），不是关键词；授予后该角色会被一切"
                        + "「本方仙灵角色」类效果认到（如 JZ015/JZ018 的计数）。",
            });

            // 持续②：若你具有【先手标志】，该角色获得屏障
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ021_2_BarrierIfFirstPlayer",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.FirstPlayerMark,
                },
                ContinuousEffect = "若你具有【先手标志】，该角色获得屏障",
                Duration = "常驻",
                GrantToHost = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                CardText = "持续：若你具有【先手标志】，该角色获得屏障。",
                FaqNote = "只对**当时具有先手标志**的那一方生效；先手标志整局固定（开局写入、不参与恢复）。",
            });

            // 行动，横置，牺牲一个仙灵角色：在目标角色上放置一个［黑刀］能力图标标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ021_3_SacrificeFairyPlaceBlackBlade",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",          // "横置"＝横置本附属自身
                Cost = 0,                                 // 卡文"行动"后无数字
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                SacrificeCost = new SacrificeCostSpec
                {
                    SubCategories = new Array<string> { "仙灵" },     // "牺牲一个**仙灵**角色"
                    ExcludeSource = false,
                    AllowCovert = false,
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = true,              // "目标角色"未排除自身
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { JZ012_tiexinlvban_Effects.BlackBladeMarker, "1", "目标" },
                    },
                },
                Duration = "瞬时",
                CardText = "行动，横置，牺牲一个仙灵角色：在目标角色上放置一个［黑刀］能力图标标志。",
                FaqNote = "牺牲仙灵角色是**代价**（入堆叠前付清）；放的是**本附属自己的黑刀标志**口径"
                        + "（与 JZ012 同一常量），落在玩家选的目标角色上。",
            });
        }
    }
}
