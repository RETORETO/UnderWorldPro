using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ019 熵力化身 效果（角色，幽灵，鸣钟教派，费用「—」= 不能正打）。
    /// 卡文：**灵体 杀伤3 熵力化身不能正面打出或付费现身。
    ///       手牌行动0：将熵力化身从你的手中放置进场，且置于地区一。
    ///       你只能在场上有四个或更多时间标志时发动此能力。**
    ///
    /// ① **灵体**（既有关键词）：`KeywordEffects` 没有独立入口，按 JC110 同款"持续关键字授予"补
    ///    （消费点＝`DamageRules.IsSpirit`；缺它则灵体的伤害防止永不生效）。
    ///
    /// ② **杀伤3** ＝ `KeywordEffects.Kill(3)`（既有实现）：授予 `Attribute="杀伤"`，
    ///    战斗对抗获胜时把本地区参战角色的杀伤求和进可分配伤害。
    ///
    /// ③ **不能正面打出或付费现身**（本批新增 `PlayerCardData.CannotBePlayedNormally`）：
    ///    不是 `StaticKind`——静止效果要"来源卡在场"才生效，而本限制恰恰在卡**不在场上**时成立；
    ///    拦截两处玩家主动上桌入口：`TurnManager.PlayCard`（正面打出）与 `RevealCovert`（付费现身）。
    ///    卡数据侧写在 `.tres`（`CannotBePlayedNormally = true`），效果脚本不重复声明。
    ///
    /// ④ **手牌行动0**（K27 既有通道）：`Timing = CharacterActivated` ＋ `Scope = HandZone`
    ///    ＋ `ActivateWindow = "行动"` ＋ `Cost = 0`；`RequireSourceVersionUnchanged = true`
    ///    （手牌行动结算时自身已不在手牌/状态已变 ⇒ 结算失败，与 JC110 同口径）。
    ///
    /// ⑤ **发动前提：场上 ≥4 个时间标志**（本批新增谓词 `BoardMarkerAtLeast`）：
    ///    用户 2026-11-03 口径：「场上所有时间标志要检查所有**角色卡 / 地区卡 / 秘社卡 / 附属卡**
    ///    上的时间标志（比起之前的规定，这里增加了秘社和地区的检查）」。
    ///    ⇒ 不能用 `AreaMarkerAtLeast`（那个只数**某一个地区内**，且不含秘社）。
    ///    写成效果级 `Condition`：`ActivateEligibility.ConditionAllowsActivation` 会据此
    ///    **不生成激活候选**（不是点了才失败），联机投影同解。
    ///
    /// ⑥ 落点「置于地区一」＝ `MoveToZone` 的 `Args[4]`（本批新增地区落点，`ResolveAreaSlot`）。
    /// </summary>
    public static class XQ019_shanglihuashen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ019_shanglihuashen", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 灵体（关键词授予）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ019_A_Spirit",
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

            // ② 杀伤3（`KeywordEffects.Kill` 同上：共享模板不带 EffectId，由卡脚本补）
            var kill = KeywordEffects.Kill(3);
            kill.EffectId = "XQ019_A_Kill3";
            data.EffectDataList.Add(kill);

            // ③ 手牌行动0：从手牌放置进场，置于地区一（前提：场上 ≥4 个时间标志）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ019_1_HandActionPlaceInAreaOne",
                RequireSourceVersionUnchanged = true,   // 结算时自身已不在手牌/状态已变 ⇒ 失败
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.HandZone,             // 【K27】"手牌行动"＝在手牌中发动的激活能力
                ActivateWindow = "行动",                 // 卡文"手牌行动0"（行动步骤）
                Cost = 0,                               // 卡文"手牌行动**0**"
                Forced = false,                         // 卡文"你可以"（激活能力本就由玩家决定）
                // "你只能在场上有四个或更多时间标志时发动此能力"：不满足 ⇒ 连候选都不生成
                Condition = new EffectCondition { Predicate = "BoardMarkerAtLeast", Param = "时间标志,4", PredicateAtTriggerOnly = true },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "自身", "争夺区", "正面", "", "地区一" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "手牌行动0（免费）：把本卡从手牌正面放进场，且位于地区一。"
                        + "仅发动时检查场上时间标志是否至少 4 个（角色、地区、秘社、附属都算）。结算仍要求本卡为原手牌身份。"
                        + "本卡不能正面打出，也不能付费现身。",
            });
        }
    }
}
