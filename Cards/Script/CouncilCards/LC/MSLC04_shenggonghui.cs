using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.LC
{
    /// <summary>
    /// MSLC04_shenggonghui（圣公会）—— 洛城（LC）秘社批次 1。
    ///
    /// 卡文（来源 Card.xml，`<set num="204">洛城`，`白·圣贤`）：
    ///   持续：构筑时你的牌组中只能包含【白】和【中立】派系的牌。
    ///   行动，2，横置：威胁进度-1。
    ///   行动，3，横置：横置一个本方僧侣，然后若其所在地区上没有势力标志，则放置一个本方势力标志。
    ///   初始手牌：7。
    ///
    /// FAQ（官方原文）："威胁进度为洛城惊变**战役模式专用**，故圣公会一行动能力在**对战中无法生效**。"
    ///   ⇒ ①「行动2，横置：威胁进度-1」**不实现**（战役专用，沿用 LC029 先例）。
    ///     审计侧由 `CouncilEffectAuditTests.CampaignOnlyRows` 登记（MSLC04 第 1 行），
    ///     所以"卡文 2 条行动行、脚本 1 个选项"是**已登记的口径**，不是漏做。
    ///
    /// 实现要点（②「行动3，横置：横置一个本方僧侣 → 若该地区无势力标志则放本方标志」）：
    ///  · 目标＝**本方僧侣角色**：`Kind = Character` ＋ `Friendly` ＋ `Filter = "子类别:僧侣"` ＋ `NeedsSelection`；
    ///  · 先 `Tap{目标}`（这一步**无条件**，卡文"横置一个本方僧侣"是必做）；
    ///  · 再 `PlaceToken{势力标志, 1, "", 目标}`：落点选择器 `Args[3] = "目标"` ⇒ 放**该僧侣所在地区**
    ///    （秘社实例没有 `ZoneDetailId`，不指定落点会静默跳过）；
    ///  · 条件挂在**动作级** `RequirePredicate = "地区无势力标志"`（不是 `EffectData.Condition`）：
    ///    卡文是"横置…，**然后若**…则放置"——横置必须照做，只有"放标志"这一步受条件约束。
    ///    放到 `EffectData.Condition` 会让整条能力在已有标志时**根本不能发动**（与卡面相反）。
    /// </summary>
    [GlobalClass]
    public partial class MSLC04_shenggonghui : CouncilCardData
    {
        public MSLC04_shenggonghui()
        {
            // —— 选项1：行动3，横置本秘社；横置一个本方僧侣 → 该地区无势力标志则放一个本方势力标志 ——
            var opt1 = new CouncilActivationOption { OptionName = "横置·3费·横置本方僧侣，该地区无标志则放本方势力标志" };
            opt1.EffectDataList.Add(new EffectData
            {
                EffectId = "MSLC04_2_TapMonkThenMark",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 3,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    StructuredFilter = true,
                    Filter = "子类别:僧侣",
                },
                Actions = new Array<EffectAction>
                {
                    // ① 横置该僧侣（无条件，必做）
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "目标" } },
                    // ② 然后若其所在地区没有势力标志，则在该地区放置一个本方势力标志
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "1", "", "目标" },
                        RequirePredicate = "地区无势力标志",
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "『然后若其所在地区上没有势力标志』只管『放标志』这一步："
                          + "地区已有任何一方的势力标志时，僧侣仍会被横置，只是不放标志。",
            });

            ActivationOptions.Add(opt1);
        }
    }
}
