using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC029 组织营救（事务卡 / 战术，费用 2）。
    /// 卡文：**快速行动：选择一项： ·将目标本方角色移回其拥有者手上。 ·你获得【名誉点】【名誉点】。**
    ///
    /// 【LC 秘社批2·2026-11-08·用户口径变更】原按 FAQ「2 名誉点为洛城惊变战役专用 ⇒ 对战不实现」
    /// 只做了第一项。用户新口径："**名誉点后续改为了对战可以使用的资源，当做一种放置在秘社上的指示物**"
    /// ⇒ 第二项**回补**：名誉点＝秘社卡上的「名誉点」指示物（`EffectEngine.RenownMarker`），
    /// FAQ 那句"对战中仅能为洛杉矶警察局秘社提供作用"也随之失效（对战资源不需要秘社也能用）。
    ///
    /// 结构（**加而不改**，缺省路径逐字不变）：
    ///  · `Target` / `Actions` 仍是第一项（移回本方角色）——`modeIndex = -1` 时
    ///    `TargetFor(-1)`/`ActionsFor(-1)` 回退到它们，故**无网关的既有路径行为完全不变**；
    ///  · 新增 `Modes` 两项：有网关时走 `PlayModeCardAsync`（先选一项 → 选该项目的目标 → 入堆叠）。
    ///  · 「快速行动」＝ `PlayTiming.Response`（堆叠开放时可插队打出）；
    ///  · 「目标本方角色」＝ `TargetRules=[Character]` ＋ `TargetRestriction.Friendly`，
    ///    卡文写「本方」不是「另一个」⇒ `CanTargetSelf=true`（与 JC002 系列同一约定）；
    ///  · 「移回其**拥有者**手上」＝ `ActionVerb.Bounce`（回**拥有者**手牌，不是控制者）；
    ///  · 「你获得【名誉点】【名誉点】」＝ `PlaceCounter{名誉点, 2, 己方秘社}`——用户口径下名誉点
    ///    是**秘社上的指示物**，故写秘社对象而不是 `Gain`（`Gain` 是属性/关键字通道）。
    /// </summary>
    public static class LC029_zuzhiyingjiu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC029_zuzhiyingjiu", Build);

        /// <summary>「将目标本方角色移回其拥有者手上」的目标声明（模式1 与缺省路径共用）。</summary>
        private static TargetSpec OwnCharacterTarget() => new TargetSpec
        {
            Kind = TargetKind.Character,
            NeedsSelection = true,
            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
            CanTargetSelf = true,                // 卡文未写"另一个"
        };

        private static Array<EffectAction> BounceAction() => new Array<EffectAction>
        {
            new EffectAction { Verb = ActionVerb.Bounce, Args = new Array<string> { "目标" } },
        };

        /// <summary>「你获得【名誉点】【名誉点】」＝在**本方秘社上**放 2 个名誉点指示物。</summary>
        private static Array<EffectAction> GainTwoRenown() => new Array<EffectAction>
        {
            new EffectAction
            {
                Verb = ActionVerb.PlaceCounter,
                Args = new Array<string> { global::Script.Manager.EffectEngine.RenownMarker, "2", "己方秘社" },
            },
        };

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                // 打出目标＝角色，且必须是**本方**（`TargetRestriction.Friendly`）。
                // ⚠ 打出阶段的合法性由**卡级 `TargetRules`** 判（`CardManager.IsLegalPlayTarget`），
                // 效果里的 `Target.Restrictions` 只约束结算取目标 ⇒ 两处都要写，缺一处就会
                // "敌方角色也能被打出选中"（实测踩过）。
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                // 名字保留（既有用例 `LCCardBatchB4Tests.TestLC029_*` 按它取；语义已扩成"选择一项"）
                EffectId = "LC029_1_BounceOwnCharacter",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,        // 快速行动
                Condition = new EffectCondition { Predicate = "Always" },
                // 缺省（未选模式，`modeIndex=-1`）走这一份＝第一项，旧行为逐字不变
                Target = OwnCharacterTarget(),
                Actions = BounceAction(),
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "将目标本方角色移回其拥有者手上",
                        CardText = "将目标本方角色移回其拥有者手上。",
                        Target = OwnCharacterTarget(),
                        Actions = BounceAction(),
                    },
                    new EffectMode
                    {
                        Label = "你获得 2 名誉点",
                        CardText = "你获得【名誉点】【名誉点】。",
                        // 无目标：`GetModeAvailability` 对 `Kind=None` 恒返回可用，客户端不会置灰
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = GainTwoRenown(),
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动：选择一项：·将目标本方角色移回其拥有者手上。·你获得【名誉点】【名誉点】。",
                FaqNote = "名誉点按 2026-11-08 用户口径＝**对战可用的资源**，以「名誉点」指示物的形式放置在秘社上；"
                        + "原 FAQ『获得 2 名誉点为战役模式专用』已失效。",
            });
        }
    }
}
