using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH006 水晶球（附属 / 法器 / 帷幕守望 / 费用 1 / 蓝忠诚 1 / 星空领域）。
    ///
    /// 卡文：**结附于目标本方角色
    ///        进场触发：抓一张牌，然后弃一张牌。
    ///        持续：受此结附的角色获得智谋。（当你赢得此角色所参与的调查对抗时，在本地区放置一个本方势力标志。）**
    ///
    /// 落地十问要点：
    ///  · 打出目标：`TargetRules = [Character + Friendly]`（「结附于目标本方角色」）；
    ///  · ① 进场触发：`EnterTrigger` ＋ `Scope = ZoneScope.AttachTarget` ＋ `Forced = false` ＋
    ///    `Draw{"1"}` → `Discard{"1", "自己", "自选"}`（`ThenDependent = true`，对照 XQ017 / WM001）；
    ///  · ② 持续授予宿主：`Continuous` ＋ `Scope = ZoneScope.AttachTarget` ＋ `GrantToHost = true` ＋
    ///    `ContinuousGrants[{Kind = "Keyword", Value = "智谋", Amount = 1}]`：
    ///    运行期授予宿主「智谋」，由 `TriggerRegistry` 经 `KeywordEffects.RuntimeTriggerTemplates()["智谋"]`
    ///    在 `OnInvestigationWon` 自动合成触发（宿主若已无条件固有智谋则跳过防双触；离场或解附自动收回）。
    /// </summary>
    public static class BH006_shuijingqiu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH006_shuijingqiu", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标：结附于目标本方角色
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),
            };

            // ① 进场触发：抓一张牌，然后弃一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH006_1_EnterDrawThenDiscard",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "自己", "自选" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                CardText = "进场触发：抓一张牌，然后弃一张牌。",
                FaqNote = "本附属进场结附后触发（非强制，可在排序窗放弃）；先抓 1 张牌，然后自选弃置 1 张手牌。",
            });

            // ② 持续：受此结附的角色获得智谋
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH006_2_GrantHostZhiMou",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                GrantToHost = true,
                ContinuousEffect = "受此结附的角色获得智谋",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "智谋", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：受此结附的角色获得智谋。（当你赢得此角色所参与的调查对抗时，在本地区放置一个本方势力标志。）",
                FaqNote = "授予落在结附宿主上；智谋触发由运行期关键词合成通道自动生效；本附属离场或宿主解附时自动收回。",
            });
        }
    }
}
