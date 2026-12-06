using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH013 星野的决意（附属 / 状态 / 猎魔人 / 费用 2 / 红忠诚 1）。
    ///
    /// 卡文：**结附于目标本方角色
    ///        持续：受此结附的角色获得［黑刀］和+2防御力，并获得威名。
    ///        手牌触发：当你从手中弃掉星野的决意时，你可以将其从墓地放置进场并结附于目标本方角色上。**
    ///
    /// 落地十问要点：
    ///  · 打出目标：`TargetRules = [Character + Friendly]`（「结附于目标本方角色」）；
    ///  · ① 持续授予宿主（`GrantToHost = true` ＋ `Scope = AttachTarget`）：
    ///      - `Icon:黑刀 ×1` ＋ `Attribute:战斗 ×1`（双通道成对，对照 CQ038 / CQ015）；
    ///      - `Attribute:防御 ×2`（+2 防御力）；
    ///      - `Keyword:威名 ×1`（运行期授予宿主，由 `KeywordEffects.RuntimeTriggerTemplates()` 自动合成
    ///        威名触发，宿主离场或解附时自动收回）；
    ///  · ② 手牌触发（用户 2026-11-03 口径，对照 XQ010）：从手牌弃置入墓后在墓地收集触发：
    ///      - `Timing = OnDiscard` ＋ `Scope = ZoneScope.Graveyard` ＋ `EventCardMustBeSelf = true` ＋ `Forced = false`；
    ///      - 卡文写「当你从手中弃掉」未限敌方致因 ⇒ `Condition = Always`（主动弃牌与被对手弃牌均可触发）；
    ///      - 目标＝`TargetKind.Character` ＋ `Restrictions = [Friendly]` ＋ `NeedsSelection = true` ＋ `CanTargetSelf = true`；
    ///      - `RequireSourceVersionUnchanged = true`（效果级＋动作级）：结算前若本卡已离开墓地（版本号变更）则阻断；
    ///      - 动作＝`ActionVerb.Attach{"目标"}`：经 `ZoneManager.AttachAndRegister` 从墓地移入附属区并建立宿主绑定，
    ///        立即登记 `GrantToHost` 授予。
    /// </summary>
    public static class BH013_xingyedejueyi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH013_xingyedejueyi", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标：结附于目标本方角色
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),
            };

            // ① 持续：宿主获得［黑刀］、+2防御力与威名
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH013_1_GrantHostBladeDefenseWeiMing",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                GrantToHost = true,
                ContinuousEffect = "受此结附的角色获得［黑刀］和+2防御力，并获得威名",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 2 },
                    new EffectGrant { Kind = "Keyword", Value = "威名", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：受此结附的角色获得［黑刀］和+2防御力，并获得威名。",
                FaqNote = "授予落在结附宿主上；威名由运行期关键词合成通道生效；本附属离场或宿主解附时自动收回。",
            });

            // ② 手牌触发：从手中弃掉时，可从墓地放置进场并结附于目标本方角色上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH013_2_AttachFromGraveOnDiscard",
                Timing = EffectTiming.OnDiscard,
                Scope = ZoneScope.Graveyard,
                EventCardMustBeSelf = true,
                Forced = false,
                RequireSourceVersionUnchanged = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Attach,
                        Args = new Array<string> { "目标" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                CardText = "手牌触发：当你从手中弃掉星野的决意时，你可以将其从墓地放置进场并结附于目标本方角色上。",
                FaqNote = "从手牌弃置入墓后收集触发（不限主动弃牌或对手造成的弃牌，可选放弃）；"
                        + "若结算前本卡离开墓地（版本变动），则不再结附进场。",
            });
        }
    }
}
