using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC122 哈克·亚当斯 效果（角色）。
    /// 卡文：快速行动2：在目标角色或暗藏者上放置一个锁定标记。
    ///      持续：只要哈克·亚当斯在场，所有具有锁定标记的角色或暗藏者不能翻面。
    ///
    /// 实现：
    ///  · ①**放置锁定标记**：角色激活（快速 + 费用2 + `PlaceCounter`，`IncludeCovert=true`）；
    ///  · ②**「具有锁定标记的卡不能翻面」**——`StaticKind.NoRevealWithLockCounter` 静止规则：
    ///    前提满足时登记来源，判定 `EffectEngine.IsFlipBlocked(card)`（＝`IsRevealBlocked` 的方向无关版本）。
    ///    消费点三个：`TurnManager.RevealCovert`（玩家现身）／`ActionVerb.Uncover`（效果现身）／
    ///    `ActionVerb.Latent`（效果潜伏 ⇒ **B-JC122-1**：2026-10-30 用户实测补齐，此前只封现身方向）。
    /// </summary>
    public static class JC122_hakeyadangsi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC122_hakeyadangsi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC122_1_PlaceLockMarker",
                CardText = "快速行动2：在目标角色或暗藏者上放置一个锁定标记。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                Cost = 2,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    // 【2026-09 整体复查·修复】卡文"目标角色或暗藏者"**未排除自身** ⇒ 按 JC004 既定口径允许取自身
                    CanTargetSelf = true,
                    IncludeCovert = true,   // 卡文"目标角色或暗藏者"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "锁定标记", "1", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "快速行动2：在目标角色或暗藏者上放置一个锁定标记。",
            });

            // ② 持续：只要本卡在场，带锁定标记的卡不能【翻面】（静止规则；离场自动注销）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC122_2_NoRevealForLockedCovert",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",              // 卡文"只要哈克·亚当斯在场"
                ContinuousEffect = "所有具有锁定标记的角色或暗藏者不能翻面",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.NoRevealWithLockCounter, Param = "锁定标记,锁定标志" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本卡在场期间，场上带锁定标记/锁定标志的卡**不能翻面**（两个方向都封："
                        + "暗藏者不能现身、正面角色不能潜伏；玩家发动的现身与效果驱动的翻面同样被拦）。",
            });
        }
    }
}
