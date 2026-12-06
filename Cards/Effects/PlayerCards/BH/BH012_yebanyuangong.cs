using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH012 夜班员工（附属 / 身份·伪装 / 猎魔人 / 费用 1 / 红忠诚 1）。
    ///
    /// 卡文（以 `BH012_yebanyuangong.tres` 原文为准）：
    /// **结附于目标本方暗藏者
    ///   持续：当你赢得受此结附的暗藏者所参与的势力对抗时，抓一张牌。**
    ///
    /// 落地要点（严格按 `BH-R02` 裁定）：
    ///  · ① 结附于目标本方暗藏者 ＝ `TargetRule.Make(TargetKind.Covert, TargetRestriction.Friendly)`；
    ///  · ② 持续直结（`BH012_1_DirectDrawOnAttachedCovertPowerWin`）：
    ///      - `Timing = EffectTiming.ContinuousDirect` ＋ `DirectKind = ContinuousDirectKind.PowerCombatWon`
    ///        ＋ `Scope = ZoneScope.AttachTarget` ＋ `Forced = true`（引擎级无堆叠直结，不入堆叠、不进触发排序窗、不可被响应）；
    ///      - `Condition = WinnerIsSelfAndAttachedCovertParticipated`（获胜方为本卡控制者，且受此结附的宿主处于未横置暗藏态、
    ///        位于本次势力对抗地区且未被锁定/地区规则排除势力对抗）；
    ///      - 动作 `Draw{"1"}`；
    ///  · ③ 宿主版本号更新/翻面现身脱落：宿主经 `RevealCard`、`RevealCovert` 或 `SetCovert(false)` 翻面/离场更新版本号时，
    ///      本附属立即脱落进入拥有者墓地，其对宿主的影响同步终止。
    /// </summary>
    public static class BH012_yebanyuangong_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH012_yebanyuangong", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Covert, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH012_1_DirectDrawOnAttachedCovertPowerWin",
                Timing = EffectTiming.ContinuousDirect,
                DirectKind = ContinuousDirectKind.PowerCombatWon,
                Scope = ZoneScope.AttachTarget,
                Forced = true,
                Condition = new EffectCondition { Predicate = "WinnerIsSelfAndAttachedCovertParticipated" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "常驻",
                CardText = "持续：当你赢得受此结附的暗藏者所参与的势力对抗时，抓一张牌。",
                FaqNote = "BH-R02 裁定：引擎级无堆叠直结；宿主翻面现身/离场等任何导致版本号更新或离开宿主的情形下，本附属立即脱落进墓地且影响结束。",
            });
        }
    }
}
