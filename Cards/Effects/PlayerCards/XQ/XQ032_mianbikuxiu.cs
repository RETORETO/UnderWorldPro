using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ032 面壁苦修 效果（附属，修行，圣贤，费用 1，分值 1）。
    /// 卡文：**结附于本方秘社 1分值
    ///       触发：当你赢得一次调查对抗时，在面壁苦修上放置一个冥想标志。
    ///       快速行动，自面壁苦修上移除至少四个冥想标志，将面壁苦修置入你的计分区：抓三张牌。**
    ///
    /// ① **结附于本方秘社**：`TargetRules = {TargetKind.Council + Friendly}`（只许本方秘社；
    ///    `Restrictions=Friendly` 必须显式写——秘社目标池双方都扫，不筛会把对手秘社也当候选）；
    ///    `Score = 1` 是**印刷分值**，写在 `.tres`（`Score = 1`），不靠效果。
    ///
    /// ② **调查对抗获胜触发**（用户 2026-11-03 口径：「调查对抗获胜触发时机**参考威名时机**即可，
    ///    时机上只是**战斗对抗获胜变为效果对抗获胜**」）：
    ///    直接用既有 `EffectTiming.OnInvestigationWon`（与 `OnCombatWon` 成对，触点
    ///    `CombatManager` 调查对抗分出胜者后广播；平局/0:0 不广播）+ 条件 `WinnerIsSelf`
    ///    （本卡控制者 == 对抗获胜方，`winnerId` 经堆叠透传）——与 JC072/JC082 同一套。
    ///    `Forced = false`：卡文只写"触发："、没有"强制/必须"⇒ 可放弃
    ///    （《卡文落地十问》§三-3；2026-11-09 XQ/LC 卡文核查修正）。
    ///
    /// ③ **快速行动：移除 ≥4 个冥想标志 → 置入计分区 → 抓三张**：
    ///     · `Timing = AttachmentActivated` ＋ `ActivateWindow = "快速"`（快速行动，不限制行动步骤）；
    ///     · 前提 `Condition{CardMarkerAtLeast, "冥想标志,4"}`：不足 4 个时**不生成激活候选**
    ///       （`ActivateEligibility.ConditionAllowsActivation`），不是"点了才发现做不到"；
    ///     · 【P04·2026-11-13】**代价是复合的**：`CounterCost{Markers=冥想标志, Amount=4, AtLeast, SelfOnly,
    ///       MoveSourceToZone=计分区}`——**标志移除**与**本卡置入计分区**同属一次入堆叠前支付
    ///       （旧实现把两者写成结算动作 ⇒ 响应窗口里卡还在附属区、标志还没扣，与"发动代价入堆叠前付清"冲突）；
    ///       预检（至少 4 个 ＋ 落点可解析）全过才提交 ⇒ 任一不过则一个标志都不移、卡不动、不入堆叠；
    ///     · 结算动作只剩卡文冒号后的 `Draw{"3"}`。
    /// </summary>
    public static class XQ032_mianbikuxiu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ032_mianbikuxiu", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标：只许**本方秘社**（卡文"结附于本方秘社"）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ① 触发：赢得调查对抗 → 在面壁苦修上放置一个冥想标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ032_1_MeditationOnInvestigationWon",
                Timing = EffectTiming.OnInvestigationWon,
                // 门禁：本方赢得本次调查对抗（与威名同款；平局/无胜者时事件本身就不广播）
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Forced = false,                       // 卡文只写"触发："、无"强制/必须"⇒ 可放弃
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "冥想标志", "1", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "你每赢得一次调查对抗，就在本卡上放一个冥想标志（平局不放）。",
            });

            // ② 快速行动：移除至少四个冥想标志 → 本卡置入你的计分区 → 抓三张
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ032_2_RemoveFourToScoreAndDrawThree",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速",              // 卡文"快速行动"
                Forced = false,                      // 激活能力由玩家决定发动
                // 说明：旧实现在这里挂 `Condition{CardMarkerAtLeast,"冥想标志,4"}` 当发动前提。
                // 【P04·2026-11-13】标志改为**发动代价**后，该条件必须撤掉——否则结算时会**再判一次**，
                // 而此刻标志已作为代价移除 ⇒ 条件恒不满足、抓牌被 ElseBranch 吞掉（实测：卡进计分区但不抓牌）。
                // "不足四个不能发动"仍有两道同源门禁：① `ActivateEligibility` 第 160 行按
                // `GetCounterCostCandidates`（`SelfOnly` ⇒ 只数本卡）判候选为空即不可发动（UI 置灰）；
                // ② `PayCounterCost` 的 `AtLeast` 预检（权威侧 fail-closed，未付清不入堆叠）。
                // 【P04·2026-11-13】**复合发动代价**（全部在**入堆叠之前**付清，不可被响应）：
                //  · 移除「至少四个」冥想标志——`AtLeast=true` 表示 4 是**下限**（可多不可少），`SelfOnly=true`
                //    表示只数**本卡**身上的标志（别的卡的冥想标志不能代付）；
                //  · "将面壁苦修置入你的计分区"是这个代价的**第二分量**（`MoveSourceToZone`）——
                //    旧实现把它写成结算动作 ⇒ 响应窗口里还能看到"卡还在附属区、标志还没扣"，
                //    与"发动代价在入堆叠前付清"的总口径冲突（本轮 T03 的缺陷）。
                //  · 纪律：`PayCounterCost` 先做**全部预检**（标志是否够『至少 4』＋ 落点是否可解析），
                //    预检不过 ⇒ 一个标志都不移、卡也不动、不入堆叠。
                CounterCost = new CounterCostSpec
                {
                    Markers = new Array<string> { "冥想标志" },
                    Amount = 4,                 // 下限（卡文"至少四个"）
                    AtLeast = true,
                    SelfOnly = true,
                    MoveSourceToZone = "计分区",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 代价（标志＋置入计分区）已在入堆叠前付清 ⇒ 结算只剩卡文冒号后的「抓三张牌」。
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "3" } },
                },
                Duration = "瞬时",
                FaqNote = "快速行动：移除本卡上至少四个冥想标志，把本卡置入你的计分区（两者都是发动代价，在入堆叠前付清），"
                        + "然后抓三张牌。冥想标志不足四个时无法发动。",
            });
        }
    }
}
