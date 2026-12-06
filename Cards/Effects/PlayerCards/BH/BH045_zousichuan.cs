using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH045 走私船（附属 / 设施·研究 / 方碑序列 / 费用 3 / 灰忠诚 1）。
    ///
    /// 卡文：**【隐秘】撤回　结附于目标地区
    ///        进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+2。
    ///        触发：当你赢得一次隐秘对抗时，将你墓地中的目标角色或附属牌置于你的手上。**
    ///
    /// 落地十问要点：
    ///  · 打出目标：`TargetRules = [TargetRule.Make(TargetKind.Area)]`（「结附于目标地区」）；
    ///  · ①「【隐秘】撤回」＝ `KeywordEffects.Withdraw()` 叠加 `PrereqSpec{CouncilMark, CouncilMarks.Secret, 1}`
    ///    （`Withdraw()` 默认 `Scope = Specified` → 对附属推导为 `AttachTarget`，匹配 `AttachedZone`；
    ///    有 `PrereqSpec` 时 `HasUnconditionalInherentKeyword("撤回") == false`，由 `ReevaluatePrereqs` 实时开关）；
    ///  · ② 进场触发：`EnterTrigger` ＋ `Scope = AttachTarget` ＋ `NextSecretDuelBonus{"2"}` ＋ `SecretDuel`
    ///    （顺序不可颠倒：先挂一次性展示值 +2，再进行隐秘对抗，对照 CQ037 / CQ034）；
    ///  · ③ 赢得隐秘对抗触发：`OnSecretDuelWon` ＋ `Scope = AttachTarget` ＋ `Condition = WinnerIsSelf`（平手不广播），
    ///    目标为本方墓地中的角色或附属牌（`TargetKind.Graveyard` ＋ `StructuredFilter = true` ＋ `Filter = "类别:角色,附属"`
    ///    ＋ `Restrictions = [Friendly]`），动作＝`ActionVerb.Bounce`（`EffectEngine` 显式放行声明了
    ///    `TargetKind.Graveyard` 的 `Bounce` 将墓地目标移回拥有者手牌，对照 WM033）。
    /// </summary>
    public static class BH045_zousichuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH045_zousichuan", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标：结附于目标地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // ① 【隐秘】撤回
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "BH045_1_SecretWithdraw";
            withdraw.CardText = "【隐秘】撤回";
            withdraw.ContinuousPrereq = "本方秘社有【隐秘】标志";
            withdraw.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Secret,
                Amount = 1,
            };
            withdraw.ContinuousEffect = "【隐秘】撤回（本方秘社有【隐秘】标志时，地区被赢取时回拥有者手牌而非牌库底）";
            withdraw.FaqNote = "仅当本方秘社上有【隐秘】标志时具有撤回；标志移除后失去撤回，地区被赢取时改回牌库底。";
            data.EffectDataList.Add(withdraw);

            // ② 进场触发：本次隐秘对抗 +2，然后进行一次隐秘对抗
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH045_2_EnterSecretDuelBonus2",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.NextSecretDuelBonus, Args = new Array<string> { "2" } },
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                CardText = "进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+2。",
                FaqNote = "先挂一次性展示加成 +2，再发起隐秘对抗；仅影响本次对抗中本方展示牌的比较值。",
            });

            // ③ 触发：当你赢得一次隐秘对抗时，将你墓地中的目标角色或附属牌置于你的手上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH045_3_WinDuelRecoverFromGrave",
                Timing = EffectTiming.OnSecretDuelWon,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    StructuredFilter = true,
                    Filter = "类别:角色,附属",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Bounce },
                },
                Duration = "瞬时",
                CardText = "触发：当你赢得一次隐秘对抗时，将你墓地中的目标角色或附属牌置于你的手上。",
                FaqNote = "仅本方赢得隐秘对抗时触发（平手或落败不触发）；目标限于本方墓地中的角色牌或附属牌（事务牌不可选）。",
            });
        }
    }
}
