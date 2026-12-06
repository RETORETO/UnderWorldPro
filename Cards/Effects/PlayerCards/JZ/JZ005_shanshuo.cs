using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ005 闪烁 效果（事务卡 / 法术·空间，费用 2，颜色 绿，秘社 帷幕守望）。
    /// 卡文：**快速行动：令目标本方角色闪烁。（将该角色翻面为暗藏者，然后将其现身至正面）**
    ///
    /// 这是「闪烁」机制的**定义卡**——机制本体不是卡侧拼两条动作，而是
    /// `ActionVerb.Flicker` 一个动作原语（`Script/Data/Effects/EffectAction.cs`），
    /// 实现在 `Script/Manager/EffectEngine.cs` 的 `case ActionVerb.Flicker`。
    ///
    /// 【2026-11-10 用户裁定】两问两答，落地口径以此为准：
    ///  ① 「`SetCovert(true)` → `RevealCard` 串联即可，这个过程不是只有一次进程时机吗？
    ///     变为暗藏者是不会发进场广播的。闪烁也会触发现身，因为版本号刷新，附属需要离场，
    ///     指示物以及其他临时状态也都会刷新」
    ///     ⇒ 中间态该发生的事**真实发生**（`OnLatent` 广播、版本号刷新、附属被消灭离场、
    ///        指示物/伤害/临时授予在现身时重置），末尾**照常触发现身**（`UncoverTrigger`）。
    ///  ② 「翻面是潜伏和现身的总和，翻面对于正面角色是潜伏，对于暗藏者是现身，并不冲突」
    ///     ⇒ 卡文括号句「翻面为暗藏者，然后现身至正面」＝ 潜伏 + 现身，不是第三种语义。
    ///
    /// 结构化解析：
    ///  · 「快速行动」＝`OnSorceryCast` ＋ `PlayTiming.Response`（有优先权即可打出，含响应窗口，
    ///    与同包 JZ054/JZ074、JC008/LC029 同款）；
    ///  · 「目标**本方**角色」＝卡级 `TargetRules=[Character + Friendly]` ＋ 效果 `Target.Restrictions=[Friendly]`。
    ///    ⚠ 两处都要写：打出阶段合法性只认卡级 `TargetRules`（`CardManager.IsLegalPlayTarget`），
    ///    效果里的 `Target.Restrictions` 只约束结算取目标（LC029 注释里记了这条踩坑）；
    ///  · 卡文写「本方」不是「另一个」⇒ `CanTargetSelf = true`；
    ///  · 动作＝`Flicker`，`Args` 留空（缺省取效果目标）。
    ///
    /// 「闪烁**只对角色**生效」（规则书 §17.1.0）：附属／地区／秘社不能闪烁，暗藏者也不再是"角色"。
    /// 这层判定**不写在卡侧**——重复实现必然与 `EffectEngine` 分叉；卡侧只管把目标圈成"本方角色"，
    /// 剩下由原语用 `MarkActionIneffective` 收口（失败还会顺带阻断「然后」从属段）。
    /// </summary>
    public static class JZ005_shanshuo_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ005_shanshuo", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                // 打出目标＝本方角色（卡文"目标本方角色"）
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ005_1_FlickerOwnCharacter",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,       // 快速行动：有优先权即可打出
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    CanTargetSelf = true,               // 卡文未写"另一个"
                },
                Actions = new Array<EffectAction>
                {
                    // 一个动作完成"潜伏 → 立刻现身"；不拆成两条（拆开会插进动作结算边界，
                    // 且潜伏失败时的 `_priorSegmentFailed` 会污染后续独立动作的语义）
                    new EffectAction { Verb = ActionVerb.Flicker },
                },
                Duration = "瞬时",
                CardText = "快速行动：令目标本方角色闪烁。（将该角色翻面为暗藏者，然后将其现身至正面）",
                FaqNote = "净结果仍是正面角色，但期间该角色**真的经历过**暗藏者状态："
                        + "自身「被潜伏」触发会成立、其上「结附于角色」的附属被消灭离场、"
                        + "指示物/伤害/临时授予在现身时被重置（横置保留）。",
            });
        }
    }
}
