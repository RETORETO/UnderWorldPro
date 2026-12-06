using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM084 命运无常 —— 事务（`命运`，费用 1）。
    ///
    /// 卡文（来源 `WM084_mingyunwuchang.tres` 的 `Effects`）：
    /// 「行动：每位玩家选择一项或多项，并各自执行：
    ///    ·牺牲一个附属，然后抓一张牌。
    ///    ·将一个本方角色横置并置于本方资产区作为一个资产。
    ///    ·移除两个本方势力标志，然后将本方墓地中的目标角色置于你的手中。」
    ///
    /// 口径（用户 2026-12-01 裁定）：
    ///  · **三项依次问"是否执行"**（不新开多选面板）；第三项被选中后**再取目标**（本方墓地中的角色）；
    ///  · 每位玩家**各自**选、各自执行，互不干涉（甲的牺牲不影响乙的选项）；
    ///  · 卡文没有"可以不做" ⇒ **至少一项**：逐项询问后仍未完成任何项，须由玩家明确选择一项（见 `EffectEngine.RunEachPlayerItemsAsync`）。
    ///
    /// 落地形态：`EffectData.EachPlayerItems`（`Modes` 表达不了"每位玩家各自选"）——
    /// 每项的"可做性"由 `EffectMode.RequirePredicate` + 目标候选共同决定，
    /// **不可做的项不问**（无附属可牺牲、没有未横置角色、本方势力标志不足两个、本方墓地无角色）。
    ///
    /// 三项各自的实现要点：
    ///  ① 目标＝本方附属（`TargetKind.Attachment` + `Friendly`；附属在 `AttachedZone`，走区域牌堆式选卡），
    ///     动作 `Sacrifice{"目标"}`（本条动词的目标模式本次新增）+ `Draw{1}`（`ThenDependent`：没牺牲成不抓牌）。
    ///  ② 目标＝本方角色，`Tap` 后 `MoveToZone{目标, 资产区}`（落点＝**该玩家**的资产区，靠结算期控制者覆盖）。
    ///  ③ 前提 `本方势力标志至少|2`（`CurbRule.TotalMarks` 同源计数）；动作 `Curb{"2","自己"}`
    ///     （＝由该玩家按地区分配移除 2 个本方势力标志，与"遏制X"同一套分配窗/兜底）+
    ///     `Bounce{目标}`（墓地角色移回其拥有者手中）。
    /// </summary>
    public static class WM084_mingyunwuchang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM084_mingyunwuchang", Build);

        private static void Build(PlayerCardData data)
        {
            // 各项选择都不在"打出时"发生（各玩家在结算时各自选），故打出本身不取目标。
            data.TargetRules = new Array<TargetRule>();

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM084_1_EachPlayerPickOneOrMore",
                CardText = "行动：每位玩家选择一项或多项，并各自执行：·牺牲一个附属，然后抓一张牌。"
                         + "·将一个本方角色横置并置于本方资产区作为一个资产。"
                         + "·移除两个本方势力标志，然后将本方墓地中的目标角色置于你的手中。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                ContinueWithoutLostTarget = true,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                EachPlayerItems = new Array<EffectMode>
                {
                    // ① 牺牲一个附属，然后抓一张牌
                    new EffectMode
                    {
                        Label = "牺牲一个附属，然后抓一张牌",
                        CardText = "·牺牲一个附属，然后抓一张牌。",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Attachment,
                            NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                        },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.Sacrifice,
                                Args = new Array<string> { "目标" },
                            },
                            new EffectAction
                            {
                                Verb = ActionVerb.Draw,
                                Args = new Array<string> { "1" },
                                ThenDependent = true,   // 没牺牲成（被防止/已离场）⇒ 不抓牌
                            },
                        },
                    },
                    // ② 将一个本方角色横置并置于本方资产区作为一个资产
                    new EffectMode
                    {
                        Label = "将一个本方角色横置并置于本方资产区作为一个资产",
                        CardText = "·将一个本方角色横置并置于本方资产区作为一个资产。",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                        },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "目标" } },
                            new EffectAction
                            {
                                Verb = ActionVerb.MoveToZone,
                                // [对象, 目的区, 朝向]；落点＝**该玩家**的资产区（结算期控制者＝正在选的那位）
                                Args = new Array<string> { "目标", "资产区", "正面" },
                            },
                        },
                    },
                    // ③ 移除两个本方势力标志，然后将本方墓地中的目标角色置于你的手中
                    new EffectMode
                    {
                        Label = "移除两个本方势力标志，然后将本方墓地中的目标角色置于你的手中",
                        CardText = "·移除两个本方势力标志，然后将本方墓地中的目标角色置于你的手中。",
                        RequirePredicate = "本方势力标志至少",
                        RequireParam = "2",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Graveyard,
                            NeedsSelection = true,
                            Filter = "类别:角色",
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                        },
                        Actions = new Array<EffectAction>
                        {
                            // [X, 被遏制者]；"自己"＝由该玩家按地区分配移除 2 个本方势力标志
                            new EffectAction { Verb = ActionVerb.Curb, Args = new Array<string> { "2", "自己", "精确" } },
                            new EffectAction { Verb = ActionVerb.Bounce, Args = new Array<string> { "目标" }, ThenDependent = true },
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "每位玩家各自选一项或多项：三项依次询问是否执行，第三项选中后再选本方墓地中的角色；"
                        + "当前做不成的项不会被问（没有附属／没有可选角色／势力标志不足两个／本方墓地没有角色）。"
                        + "逐项询问未完成任何项时，要求玩家从可执行的选项中选一项。",
            });
        }
    }
}
