using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC034 心兽之道 效果（附属卡；`SubCategories = ["道途", "吸血鬼"]`，结附于本方秘社）。
    /// 卡文：结附于本方秘社。你只能操控至多一个道途。
    ///      持续：当你赢得一次战斗对抗时，若有本方吸血鬼角色参与了这次战斗对抗，你可以令目标对手弃一张手牌。
    ///
    /// 实现（效果级推进）：
    ///  · **「你只能操控至多一个道途」** ＝ `StaticKind.UniquePathAtMostOne` 静止标记（`Timing = Static`）；
    ///    消费点＝`PathRule`（新建，与 `LeaderRule` 同款——**用户 2026-09 口径：与领袖同一套处理，
    ///    存在多个道途时由该玩家选择一个牺牲**）：任何区域变更后（`ZoneManager.OnPostMove`）若该控制者场上
    ///    道途数 &gt; 1 且场上存在印了本规则的卡 → 立刻让该控制者选一个牺牲（不入堆叠、不可被响应；
    ///    牺牲＝死亡并广播死亡触发）；单机 `PromptPickCard`／联机 `Kind.SelectTarget`／无 UI 确定性兜底。
    ///  · 前缀「结附于本方秘社」＝**打出目标规则** `TargetRules = Council + Friendly`（与 JC012/JC039 等同款；
    ///    2026-09 修复：原先误以为"卡数据里已声明"，实际 .tres 不含 TargetRules ⇒ 该卡**无法打出**）。
    ///  · **第二条（战斗对抗获胜 → 若本方吸血鬼角色参与该次对抗 → 令目标对手弃一张手牌）已实现**：
    ///    谓词 `WinnerIsSelfWithAllySubCategoryInCombatArea`（`Param="吸血鬼"`，按正面角色资格和
    ///    `ParticipatedInCombat` 判断参战）＋ K24 玩家目标（目标对手）＋ `Discard{"1","目标玩家","自选"}`
    ///    （由对手**自己选择**弃哪张）。
    ///    **【2026-10-30 用户口径·改造为持续能力】**：卡文前缀是「持续」，不该走触发管线。现用
    ///    `EffectTiming.ContinuousDirect` + `DirectKind = CombatWon`：不入堆叠、不进触发排序窗、不可被响应；
    ///    消费点＝`CombatManager` 在**战斗对抗伤害分配落地之后**、广播 `OnCombatWon` **之前**调用
    ///    `EffectEngine.RunContinuousDirectAsync` 并 `await`（问控制者是否发动 → 当场取目标 → 弃牌落地），
    ///    完成才继续后续流程。原实现是 `OnCombatWon` 触发（排序窗 + 入堆叠 + 双方让过），语义不符。
    /// </summary>
    public static class JC034_xinshouzhidao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC034_xinshouzhidao", Build);

        private static void Build(PlayerCardData data)
        {
            // 【2026-09 修复·实测】"结附于本方秘社"必须由**打出目标规则**承担：
            // `CardManager.IsLegalPlayTarget` 逐条裁决 `TargetRules`，**空表＝任何目标都不合法**
            // ⇒ 缺这一行时 JC034 **完全无法打出**（实测 `IsLegalPlayTarget(本方秘社)=False`、
            // `TargetRules.Count=0`）。与其余 9 张「结附于本方秘社」的卡（JC009/012/025/033/039/053/068/082/117）同款。
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC034_A_UniquePathAtMostOne",
                Timing = EffectTiming.Static,          // 静止规则：落在卡上（`CardInstance.StaticFlags`）
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.UniquePathAtMostOne },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "同一玩家至多操控 1 个道途；超出上限时立刻由该玩家选择一个牺牲（规则性结算，不入堆叠）。",
            });

            // ==================== ② 赢得战斗对抗（且有本方吸血鬼角色参与）→ 目标对手弃一张手牌 ====================
            // 卡文："持续：当你赢得一次战斗对抗时，若有本方吸血鬼角色参与了这次战斗对抗，你可以令目标对手弃一张手牌。"
            // 口径：
            //  · "参与了这次战斗对抗"＝**用户 2026-10-30 定稿**：`CombatManager.ParticipatedInCombat`
            //    （在争夺区 + 本方 + 角色 + **未横置**）。横置的角色不提供能力值 ⇒ 没参战；
            //    原先的近似口径（只看"地区内有本方吸血鬼")会把已横置的也算进来，用户已报障并纠正。
            //    新谓词 `WinnerIsSelfWithAllySubCategoryInCombatArea`（`Param = "吸血鬼"`）复用它；
            //    ① 本卡控制者＝对抗获胜方 ② 战斗地区内存在**同控制者**的**吸血鬼角色**；
            //  · "你可以"＝`Forced = false`（弹"是否发动"两按钮，选否/取消即不发动）；
            //  · "目标对手"＝**玩家目标**（`Kind = Player` + `Restrictions = Enemy`，K24 在**本次直接结算时**锁定）；
            //  · 弃牌＝`Discard{"1","目标玩家","自选"}`（由该对手**自己选择**弃哪张，与 JC031 同款）。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC034_C_CombatWonDiscardIfAllyVampire",
                // 【2026-10-30 用户口径·改造】**持续能力，不是触发**：
                // 用户原文："JC034 的弃牌效果需要改造成持续效果，满足条件直接弹出窗口给控制者是否让对手弃牌，
                // 不需要经过触发流程，并且因为是持续效果，这个窗口是在战斗对抗伤害分配后立刻打开的，会阻塞进程，
                // 选择是否弃牌并且结算完弃牌后才会继续后续进程。"
                // ⇒ `ContinuousDirect`（不入堆叠、不进触发排序窗、不可被响应）＋ `DirectKind = CombatWon`；
                //    消费点＝`CombatManager` 在战斗对抗**伤害分配落地之后**、广播 `OnCombatWon` **之前**
                //    调用 `EffectEngine.RunContinuousDirectAsync` 并 `await` 到弃牌真正落地。
                //    原实现是 `OnCombatWon` 触发（会进排序窗 + 入堆叠 + 双方让过），与卡文前缀「持续」不符。
                Timing = EffectTiming.ContinuousDirect,
                DirectKind = ContinuousDirectKind.CombatWon,
                Scope = ZoneScope.AttachTarget,   // 结附在秘社上时生效（显式声明，避免生效区判定漏收集）

                Forced = false,
                DirectAskPrompt = "心兽之道：本方赢下了这次战斗对抗，且本地区有本方**未横置**的吸血鬼角色参与 —— 是否令目标对手弃一张手牌？",
                Condition = new EffectCondition
                {
                    Predicate = "WinnerIsSelfWithAllySubCategoryInCombatArea",
                    Param = "吸血鬼",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Discard, Args = new Array<string> { "1", "目标玩家", "自选" } },
                },
                Duration = "瞬时",
                FaqNote = "本方赢下该地区的战斗对抗、且该地区有本方**未横置**的吸血鬼角色参与了这次对抗时，"
                        + "你可以令目标对手自选弃一张手牌。横置的角色不提供能力值、不算参与对抗（2026-10-30 用户口径）。",
            });
        }
    }
}
