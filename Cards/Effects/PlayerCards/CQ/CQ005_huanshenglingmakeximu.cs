using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ005 换生灵马克西姆 效果（角色，费用 2 ＋ 红忠诚 1；换生灵；防御 1；独有「马克西姆」）。
    ///
    /// 卡文：**隐秘：+4。 行动2：换生灵马克西姆成为目标角色的复制品，但其名称仍为换生灵马克西姆，
    ///        且仍然具有此能力。**
    ///
    ///  · 「隐秘：+4」是数据字段 `SecretValue=4`（卡面没有条件、没有附加效果），**不需要**效果节点；
    ///    隐秘对抗的评分直接读模板（`PlayerCardData.SecretValue`）。
    ///  · 「行动2」＝ `CharacterActivated` ＋ `ActivateWindow="行动"` ＋ `Cost=2`
    ///    （与 CQ013「快速行动3」、JC033「行动1」同一套激活四件套；「行动」＝自己的行动步骤、堆叠为空）。
    ///  · 「成为目标角色的复制品」＝ `ActionVerb.BecomeCopy`：
    ///    按**目标卡的模板**造实例私有副本（效果/能力图标/子类别/魔法领域/副卡名/费用/类别都随目标），
    ///    **卡名、编号与独有卡名仍是换生灵马克西姆自己**（`CloneForCopy` 显式保留），**标志等动态属性一概不复制**
    ///    （它们根本不在模板上）。收口＝`CardInstance.ApplyCopyOf`，模板资源一个字节都不改。
    ///  · 「且仍然具有此能力」＝ `Args[2]="此能力"`：复制后把自己这一条能力追加回副本的效果表，
    ///    否则目标的效果表会把"成为复制品"覆盖掉 ⇒ 只能复制一次。追加的是**正在结算的这一条 EffectData**，
    ///    所以费用（行动2）与原卡完全同源，不会出现"复制后行动费变了"。
    ///  · 生命周期（用户 2026-11-30 裁定延伸）：复制是**只属于本实例的在场状态**，离场（回手/进墓地/进牌库）
    ///    即回印刷面（`CardInstance.ResetToBaseState` 清 `_copyTemplate`）；翻面等版本号变动**不**作废
    ///    （卡文没有"复制品一离开那个状态就失效"的语义，这一点与 `TransformCard` 的"翻面即变回"不同）。
    ///
    /// 目标口径：「目标角色」在本引擎里＝**正面角色**（暗藏者要写 `Kind=Covert` 才进候选，卡文没写），
    /// 不限敌我（卡文没有「本方」）；来源自身不在候选里（`CanTargetSelf` 缺省 false——复制自己没有意义，
    /// 且引擎对「目标角色」的缺省口径就是不把来源自己算进去，不为一个退化情形单开例外）。
    /// </summary>
    public static class CQ005_huanshenglingmakeximu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ005_huanshenglingmakeximu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ005_2_BecomeCopyOfTargetCharacter",
                CardText = "行动2：换生灵马克西姆成为目标角色的复制品，但其名称仍为换生灵马克西姆，且仍然具有此能力。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",                 // 卡文"行动2"＝自己的行动步骤
                Cost = 2,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,          // 目标角色（正面；不限敌我）
                    CanTargetSelf = true,                 // 十问 §4.4：卡文未写「其他」，默认允许指定自身（ApplyCopyOf 已做幂等处理）
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.BecomeCopy,
                        // 对象＝自身（成为复制品的那张）；来源＝本次选定的目标角色；保留＝正在结算的这一条能力
                        Args = new Array<string> { "自身", "目标", "此能力" },
                    },
                },
                Duration = "常驻",
                FaqNote = "只复制目标卡的**模板**（效果/能力图标/子类别/魔法领域/副卡名/费用/类别），"
                        + "卡名与编号仍是换生灵马克西姆；目标身上的标志/伤害/横置等动态属性不复制；"
                        + "换生灵马克西姆自己身上的标志/伤害也保留（复制不是'换成另一张卡'）。"
                        + "复制后仍保留「行动2：成为…的复制品」这一条能力，离场即回印刷面。",
            });
        }
    }
}
