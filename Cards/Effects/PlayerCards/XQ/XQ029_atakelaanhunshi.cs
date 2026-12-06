using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ029 阿塔科拉安魂师 效果（角色，人类/法师，圣贤，费用 2；能力图标/防御力＝［黑星］/1）。
    /// 卡文：**快速行动1：阿塔科拉安魂师获得［黑眼］和声望直到回合结束，然后你可以将任一玩家墓地中的
    ///       目标角色置于其拥有者的牌库底。该能力每回合只能发动一次。**
    ///
    /// 实现（**零新原语**，三段都是既有动词）：
    ///  · 「**快速行动1**」＝ `Timing = CharacterActivated` ＋ `ActivateWindow = "快速"` ＋ `Cost = 1`
    ///    （JC069 警犬「快速行动2」同款：快速＝有优先权即可发动，堆叠开放时可响应插队）；
    ///  · 「**获得［黑眼］和声望直到回合结束**」＝ 两条 `Gain{"黑眼"/"声望", "1", "自身"}`
    ///    ＋ `Duration = "直到回合结束"`（时效项登记进 `TimedMod`，回合结束由 `ExpireTurnEndEffects` 撤销）。
    ///    ⚠ 主语是**本卡自身**（`Args[2]="自身"`），不是目标——别写成缺省（缺省也会落到来源卡，写出来是为了显式）；
    ///  · 「**然后你可以**将任一玩家墓地中的**目标角色**置于其**拥有者**的牌库底」＝
    ///    `Target = Graveyard ＋ Filter="类别:角色"`（`TargetZonePool` 按 P1→P2 并集收集 ⇒ "任一玩家墓地"）
    ///    ＋ `MoveToZone{"目标","牌库底","正面","拥有者"}`（XQ049 葬礼同款）＋ 动作级 `Optional = true`（"你可以"）；
    ///  · 「**该能力每回合只能发动一次**」＝ `MaxUsesPerTurn = 1`。
    ///
    /// ✅ **"然后你可以"已落地**（2026-11-11）：`TargetSpec.Optional = true` ⇒ 墓地没有角色牌时
    /// 仍可发动，只结算前面的 Gain；有角色牌时照常问目标。
    /// 【2026-11-19 修复】此前"仍可发动"只到入堆叠为止：结算时 `ValidateTargetAtResolve` 把
    /// "空目标"一律判 `Lost` ⇒ 整条不结算（实测：发动成功但调查仍为 0、没有声望）。
    /// 现在由 `StackEntry.OptionalTargetSkipped` 显式携带"**合法未选择**"这一状态（与"已选后丢失"
    /// 分开），结算返回 `NoTarget`：自身两段照常兑现，`MoveToZone{"目标"…}` 因无目标自然跳过。
    /// </summary>
    public static class XQ029_atakelaanhunshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ029_atakelaanhunshi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ029_1_GainDarkEyeRenownThenDeckBottom",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",              // 卡文"快速行动"
                Cost = 1,                            // "快速行动**1**"
                MaxUsesPerTurn = 1,                  // "该能力每回合只能发动一次"
                ContinueWithoutLostTarget = true,     // 只有回牌库底依赖墓地目标
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,     // "**任一玩家**墓地"：不加 Restrictions（双方墓地并集）
                    NeedsSelection = true,
                    Filter = "类别:角色",            // "目标**角色**"——墓地里的非角色牌不能选
                    // 【2026-11-11】卡文「然后**你可以**…」⇒ 目标可选：墓地没有角色牌时仍可发动，
                    // 只做前面的"获得黑眼与声望"（用户实测的缺陷：空墓地时整条能力发不动）。
                    Optional = true,
                },
                Actions = new Array<EffectAction>
                {
                    // ①② 本卡获得黑眼（调查图标）与声望，各到回合结束
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "黑眼", "1", "自身" },
                        // 【S06·2026-11-14·Q08】本卡授予：旧条目不得给变版后的新身份加图标/声望。
                        RequireSourceVersionUnchanged = true,
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "声望", "1", "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                    // ③ "然后你可以…"：可选的一段；置于**其拥有者**的牌库底（不是你的）
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "牌库底", "正面", "拥有者" },
                        Optional = true,
                        ThenDependent = true,        // 卡文"**然后**"⇒ 从属段（前段没落地就不做这段）
                    },
                },
                Duration = "直到回合结束",            // 黑眼/声望的时效；动作本身瞬时
                CardText = "快速行动1：阿塔科拉安魂师获得［黑眼］和声望直到回合结束，然后你可以将任一玩家墓地中的目标角色置于其拥有者的牌库底。该能力每回合只能发动一次。",
                FaqNote = "黑眼＝调查图标、声望＝势力对抗后的势力标志；两者都只到回合结束。"
                        + "置于**其拥有者**的牌库底（墓地里的牌属于谁就回谁的牌库）。"
                        + "每回合只能发动一次。"
                        + "「然后**你可以**」＝后段可选：两方墓地都没有角色牌（或玩家选择不选）时，"
                        + "本能力照常发动，只结算『获得［黑眼］和声望』，不发生任何移动。",
            });
        }
    }
}
