using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM055 瓦伦丁的储存卡（附属 / 法器·设备 / 费用 1 / 圣贤 / 副名“新型魔法书”）。
    ///
    /// 卡文：**结附于本方秘社
    ///        触发：当你从手中打出一张法术牌时，在该牌结算并置于墓地后，将该牌从墓地封印在瓦伦丁的储存卡上。
    ///        行动，横置：若本方秘社上有【隐秘】，牺牲瓦伦丁的储存卡。**
    ///
    /// 本批落地：①「结附于本方秘社」、②「法术牌结算后改封印在储存卡上」、③「行动，横置：有【隐秘】则牺牲本卡」。
    ///
    /// 落地要点：
    ///  · 「结附于本方秘社」必须写进 `TargetRules`（`.tres` 不带目标规则）——
    ///    `TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly)`。空表 ⇒ 整张卡打不出（JC034 踩过）。
    ///  · ③ 是**附属激活**（`AttachmentActivated`）＋「横置」→ `ActivateCondition = "横置本角色"`
    ///    （这是本作惯例写法，判定只看 `card.IsTapped`，附属同样适用，不是"必须是角色"）。
    ///    「行动」后**没有数字** ⇒ `Cost = 0`。
    ///  · 「若本方秘社上有【隐秘】」写在 `Condition`：`ConditionAllowsActivation` 会把它当**发动门禁**
    ///    （不是"能点但没效果"），结算时还会再判一次。
    ///  · 牺牲＝`ActionVerb.Sacrifice` 不带 `Args`（缺省对象＝来源卡自身）。
    ///  · ② 「在该牌**结算并置于墓地后**」＝**常规触发**（`SealPlayedSorceryOnResolve`，R36 裁定）：
    ///    主体事件照常发生（法术牌**真的进墓地**，墓地进场触发
    ///    照常收集/派发），然后触发效果把它从墓地搬到储存卡上。用户原话：「触发效果推送的时候在原子锁内，
    ///    实际结算的时候在原子锁释放后这张卡在墓地。所以这张卡描述是有一些问题的，并不是替代式效应。
    ///    按常规触发效果处理。」
    ///    落点＝`TurnManager` 的两处"结算收尾"（正常结算完毕 / 挂起后收尾）：**先 `MoveCardToGraveyard`**，
    ///    再由 `EffectEngine.TrySealResolvedSorcery` 从墓地搬运。被反制、目标丢失而不结算的法术
    ///    不进这条路径，自然也不会被搬走。
    ///    不设 `Forced`：卡文只写「触发：」，无「强制」。
    /// </summary>
    public static class WM055_walundingdechucunka_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM055_walundingdechucunka", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 结附于本方秘社
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ② 你打出的法术牌结算后由触发效果从墓地封入本卡（R36：常规触发，不是替代式效应）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM055_2_SealResolvedSorcery",
                CardText = "触发：当你从手中打出一张法术牌时，在该牌结算并置于墓地后，将该牌从墓地封印在瓦伦丁的储存卡上。",
                Timing = EffectTiming.Continuous,     // 结算收尾钩子（引擎无"结算后"独立时机），见字段注释
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "本方打出的法术牌结算完毕进墓地后，由本卡触发效果将其封入储存卡",
                SealPlayedSorceryOnResolve = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                // 不设 `Forced`：卡文只写「触发：」，无「强制」。
                FaqNote = "主体事件照常：法术牌**真的进墓地**（墓地进场触发照常派发），随后由本卡搬到储存卡上。"
                        + "只认**结算完毕**的法术牌：被反制、或因目标丢失而不结算的牌照常留在墓地。"
                        + "只认本卡控制者自己打出的法术（卡文『**你**从手中打出』）；对手的法术不受影响。",
            });

            // ③ 行动，横置：若本方秘社上有【隐秘】，牺牲本卡
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM055_3_SacrificeIfSecret",
                CardText = "行动，横置：若本方秘社上有【隐秘】，牺牲瓦伦丁的储存卡。",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",   // 惯例写法：横置本卡自身（附属同样走 IsTapped 判定）
                Cost = 0,                          // 卡文「行动，」后无数字
                Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,1" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Sacrifice } },
                Duration = "瞬时",
                FaqNote = "本方秘社没有【隐秘】时按钮不可点（Condition 同时作发动门禁）；牺牲的是本卡自己。",
            });
        }
    }
}
