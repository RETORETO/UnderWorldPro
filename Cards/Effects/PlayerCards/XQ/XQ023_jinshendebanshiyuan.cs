using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ023 谨慎的办事员 效果（角色，人类/文员，费用 1；前缀「公开」「撤回」）。
    /// 卡文：**公开 撤回 快速行动2，横置：将目标本方资产移回其拥有者手上，然后将谨慎的办事员横置并置于你的资产区作为一个资产。**
    ///
    /// 实现（**零新原语**，三个动作拼出来）：
    ///  · 前缀两条各自显式装载：`KeywordEffects.Public()` / `KeywordEffects.Withdraw()`。
    ///  · 「快速行动2，横置：」＝ 激活能力的三件套（JC024 S．P．T董事局同款）：
    ///    `Timing = CharacterActivated` ＋ `ActivateWindow = "快速"` ＋ `Cost = 2`（卡文里的 **2 是费用**，不是次数）
    ///    ＋ `ActivateCondition = "横置本角色"`（**横置是发动代价**，冒号前那一串是费用清单）。
    ///  · 动作链（卡文有「然后」⇒ 后两条 `ThenDependent`，前一段没做成就不硬做）：
    ///    ① `Bounce{"目标"}`：`ReturnCardToHand`，对资产区的卡同样适用（资产区没有"必须在争夺区"的限制）；
    ///    ② `Tap{"自身"}`：横置自身——**与代价那次横置是同一状态的幂等写入**，卡文把"横置"在费用里和效果里各写了一次，
    ///       照抄即可，不会出现"横置两次"的问题；
    ///    ③ `MoveToZone{"自身","资产区"}`：`ZoneManager.MoveToAsset` **保留卡状态**（不复位）⇒ 到资产区仍是横置着的，
    ///       且"什么时候进资产区就什么时候算资产"（`CardManager.MapInstanceToTargetKind` 按 `CurrentZone` 判定），
    ///       **不需要**改 `CategoryFlag`，也不需要额外的"成为资产"原语。
    ///  · 目标 `TargetKind.Asset` + `Friendly`：资产属于非争夺区目标，走 `TargetZonePool`（双方各扫一遍，
    ///    靠 `Friendly` 收成本方；不设就会把对手的资产也列为候选）。
    /// </summary>
    public static class XQ023_jinshendebanshiyuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ023_jinshendebanshiyuan", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- 前缀：公开 + 撤回 ----
            var publicKw = KeywordEffects.Public();
            publicKw.EffectId = "XQ023_0_Public";
            data.EffectDataList.Add(publicKw);

            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "XQ023_0_Withdraw";
            data.EffectDataList.Add(withdraw);

            // ---- 快速行动2，横置：资产回手，自身进资产区 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ023_1_BounceFriendlyAssetThenBecomeAsset",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                Cost = 2,                                  // 卡文"快速行动**2**"（同 JC024 口径：2 是费用）
                ActivateCondition = "横置本角色",           // 冒号前的"横置"＝发动代价
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Asset,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Bounce, Args = new Array<string> { "目标" } },
                    // 【P03·2026-11-13】后两条动的是**来源卡自己** ⇒ 绑定"入堆叠时的来源版本"。
                    // 入堆叠后若本卡被「谋杀」杀死（版本已变），结算时不得再把墓地里的它横置着搬进资产区。
                    // 注意：「资产回手」那条不绑定——它处理的是**目标**，与本卡身份变化无关（不被整条取消）。
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap, Args = new Array<string> { "自身" }, ThenDependent = true,
                        RequireSourceVersionUnchanged = true,
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "自身", "资产区" },
                        ThenDependent = true,
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "先选一个**本方**资产回手；随后本卡横置着进入你的资产区，从此按资产对待" +
                          "（它不再是争夺区角色，也不再提供角色能力值）。⚠ 资产区没有候选时不能发动。",
            });
        }
    }
}
