using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC014 米达伦 效果（角色 / 天使·异界，费用 9，战力 3，防 4，`IsUnique = true`）。
    /// 卡文：**灵体 唯一 屏障 手牌行动，先兆（从手中展示此牌），2：本回合中，
    ///       防止目标【圣贤】角色将受到的所有伤害。该能力只能在准备步骤发动且每回合只能发动一次。**
    ///
    /// 实现 1/2/3/4 全部：
    ///  · 「灵体」＝ `Keyword` 授予（与 JC010/LC007 同构）。
    ///  · 「唯一」＝ **构筑限制**（`IsUnique = true`，`DeckCopyLimit` 消费），不是效果。
    ///  · 「屏障」＝ `KeywordEffects.Barrier()`。
    ///  · 「手牌行动，先兆（从手中展示此牌），2：…」＝本批新增的**先兆**效果：
    ///       - `Scope=HandZone` + `Timing=CharacterActivated`（K27 手牌行动通道，复用）；
    ///       - `OmenReveal=true`（**本批新增**）：发动被接受时公开展示本卡，不改规则状态、不离开手牌；
    ///       - `OnlyPhases="准备步骤"`（**本批新增** `PhaseGateRule.PreparePhaseName` 登记）：
    ///         白名单外一律拒绝，且**不走** `ActivateWindow` 含「行动」的 `CanEnterBasicActionMask`
    ///         （那条会把准备步骤挡掉 —— 准备步骤不是任何人的行动步骤）；
    ///       - `MaxUsesPerTurn=1`（既有机芯）、`Cost=2`；
    ///       - 目标 `Filter="组织:圣贤"`：卡文「【圣贤】」是**组织**（与 JC081 的 `组织:圣贤` 同口径）；
    ///       - `PreventDamage{"目标"}` + `Duration="直到回合结束"`（与 JC078 光能盾同款）。
    ///
    /// ⚠ 两条容易写反的地方：① 不能把 `ActivateWindow` 写成「行动」（会被
    ///    `CanEnterBasicActionMask` 要求「自己的行动步骤」⇒ 准备步骤永远发动不了）；
    ///    ② `OnlyPhases` 的名字必须先在 `PhaseGateRule.IsTokenActive` 登记，否则静默变成「永远不可发动」。
    /// </summary>
    public static class LC014_midalun_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC014_midalun", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC014_1_LingTi",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
            });

            var barrier = KeywordEffects.Barrier();
            barrier.EffectId = "LC014_2_Barrier";
            data.EffectDataList.Add(barrier);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC014_3_4_OmenPreventDamage",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.HandZone,          // 【K27】手牌行动
                ActivateWindow = "准备",              // ⚠ 不含「行动」：准备步骤不是行动步骤
                OnlyPhases = PhaseGateRule.PreparePhaseName,
                Cost = 2,                            // 「…，2：」
                MaxUsesPerTurn = 1,                  // 「每回合只能发动一次」
                OmenReveal = true,                   // 「先兆（从手中展示此牌）」
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = true,             // 卡文没有「其他/敌方」等排除措辞 ⇒ ㉕ 默认允许取自身
                    StructuredFilter = true,
                    Filter = "组织:圣贤",             // 「目标【圣贤】角色」＝组织:圣贤（同 JC081）
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PreventDamage, Args = new Array<string> { "目标" } },
                },
                Duration = "直到回合结束",            // 「本回合中」＝时效项（同 JC078）
                CardText = "手牌行动，先兆（从手中展示此牌），2：本回合中，防止目标【圣贤】角色将受到的所有伤害。"
                         + "该能力只能在准备步骤发动且每回合只能发动一次。",
                FaqNote = "先兆＝发动时公开展示本卡（不改规则状态、不离开手牌）；"
                        + "限准备步骤、每回合一次；防止的是**伤害**（创伤不受影响），回合结束自动失效。",
            });
        }
    }
}
