using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ029 锐齿颈环 效果（附属，`Cost = 2`）。
    /// 卡文：**非资产** 结附于本方秘社 进场触发：目标玩家弃一张手牌。
    ///       触发：当一个本方吸血鬼角色现身时，你可以将锐齿颈环移回其拥有者手中。
    ///
    /// ① 「非资产」＝ `KeywordEffects.NonAsset()`（手牌期即生效，`EstablishAsset` 门禁消费）。
    /// ② 结附目标 ＝ **本方秘社**：`TargetKind.Council` + `TargetRestriction.Friendly`。
    /// ③ 进场触发 ＝ `EnterTrigger` + 目标玩家（任意，含自己 ⇒ 不加阵营限制）
    ///   + `Discard{"1","目标玩家","自选"}`——卡文没有"随机"字样 ⇒ 由该玩家**自己选**
    ///   （与 JC031 的"随机弃"是两回事，第三个参数不要写成"随机"）。
    ///
    /// **「触发：当一个本方吸血鬼角色**现身**时，你可以将锐齿颈环移回其拥有者手中」**：
    ///  ④ = `EffectTiming.UncoverTriggerOther`（**旁观现身**，本批新增）。
    ///  诊断纠偏（用户 2026-11-11 指出）：这条卡住的地方**不是**"现身没有广播"——
    ///  `CardManager.RevealCard` 早就在 `_triggerEmitPoints.UncoverTrigger(...)` 里
    ///  `Emit(GameEvent.UncoverTrigger, ctx)` 且 `ctx.SourceCard` ＝**现身的那张卡**，任何卡都收得到。
    ///  真正挡住旁观者的是 `TriggerRegistry` 的**收集侧**自身语义门禁（规则 1.6：
    ///  `card != ctx.SourceCard ⇒ continue`）。故补齐方式与 `EnterTriggerOther` **完全同构**：
    ///  共用同一个总线事件、广播侧一个字节不动，只在"每个事件可接受的时机集合"里放行新值。
    ///  事件卡筛选一律走收集层门禁（`EventCardFilter="子类别:吸血鬼"` ＋ `EventCardRelation="本方"`），
    ///  **不**写进 `Condition`（结算时会按玩家选定的目标重判 ⇒ 整条被 `ElseBranch` 吞掉）。
    /// </summary>
    public static class JZ029_ruichijinghuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ029_ruichijinghuan", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附目标＝本方秘社
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "JZ029_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 进场触发：目标玩家弃一张手牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ029_2_EnterTargetPlayerDiscard",
                CardText = "进场触发：目标玩家弃一张手牌。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    // 卡文只写"目标玩家"＝任意玩家（含自己）
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "目标玩家", "自选" },   // 无"随机"字样 ⇒ 由该玩家自选
                    },
                },
                Duration = "瞬时",
                FaqNote = "结附落地时指定一位玩家（任意，含自己），该玩家自己选一张手牌弃掉。",
            });

            // ④ 旁观现身：一个本方吸血鬼角色现身 → 可把本卡移回**拥有者**手中
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ029_3_UncoverAllyVampireReturnSelfToHand",
                CardText = "触发：当一个本方吸血鬼角色现身时，你可以将锐齿颈环移回其拥有者手中。",
                Timing = EffectTiming.UncoverTriggerOther,   // 旁观现身（与 EnterTriggerOther 同构）
                Scope = ZoneScope.AttachTarget,
                Forced = false,                             // 卡文"你可以" ⇒ 可选
                // 事件卡门禁（只在**收集阶段**判一次）：现身的是不是"本方"的"吸血鬼"
                EventCardFilter = "子类别:吸血鬼;类别:角色",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                EventCardRelation = "本方",
                // 卡文没写"另一个"（本卡是附属、本身不会现身）⇒ 不加 EventCardExcludeSelf，
                // 也没写"本地区"（结附于秘社，没有地区基准）⇒ 不加 EventCardSameAreaAsSelf。
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        // "移回其**拥有者**手中"：MoveToZone 的"手牌"去向经
                        // `CardManager.MoveCardToHand` → `MoveToHand(inst, inst.OwnerId)`，归属是拥有者。
                        Verb = ActionVerb.MoveToZone,
                        RequireSourceVersionUnchanged = true,
                        Args = new Array<string> { "自身", "手牌" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只认本方吸血鬼角色的现身；回到**拥有者**手里（被夺控过也回原主）。",
            });
        }
    }
}
