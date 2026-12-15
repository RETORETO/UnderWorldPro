using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ013 命定的薇儿丹迪 效果（角色，费用 7 ＋ 紫忠诚；人类/圣者/灾难；防御 1）。
    /// 卡文：**进场触发：若本方秘社为末日钟，毁灭目标地区，或在目标已毁灭的地区上放置一个本方势力标志。
    ///        快速行动3：进行一次隐秘对抗。若你赢得本次隐秘对抗，令命定的薇儿丹迪闪烁。
    ///        离场强制触发：消灭本地区上的所有其他角色。**
    ///
    ///  ① `EnterTrigger` ＋ `秘社是|末日钟` ＋ **分支**（`BranchPredicate="目标地区已毁灭"`）：
    ///     · 已毁灭 ⇒ `Actions`＝放本方势力标志；未毁灭 ⇒ `ElseBranch`＝`DestroyArea{"目标"}`。
    ///     · 用**效果级分支**而不是"先毁灭再判断"：`DestroyArea` 会立刻给地区放上毁灭标志，
    ///       若把"放势力标志"写在它后面并用动作级条件，条件求值时毁灭已经发生 ⇒ 两边都做。
    ///       分支在**结算开始**求值，看到的是"毁灭之前"的状态，这才是卡文"**或**"的语义。
    ///     · 「末日钟」按秘社**卡名**匹配（`秘社是`）——同 CQ019/CQ018 口径；
    ///       `秘社为`/`秘社组织` 比的是组织名，用错恒不成立。
    ///     · 卡文起头「进场触发：」不是「进场强制触发：」⇒ `Forced=false`（§8.3.3 起头四字）。
    ///  ② 对抗用该次结算的胜负与来源版本判断是否闪烁。
    ///  ③ `OnCardLeft` ＋ `Forced=true` ＋ `MassMode=AllInArea` ＋ `CanTargetSelf=false`
    ///     → 本地区所有**其他**角色（含双方）。
    ///     · 「本地区」可用：`OnCardLeft` 的发点在区域字段改写**之前**，`ctx.TargetAreaId` 就是离场前所在地区。
    ///     · 只挂 `OnCardLeft`、**不**挂 `OnCardDied`：**A13 已裁定**（2026-11-19）——
    ///       「任意形式从争夺区前往非争夺区都算离场，此外正面翻面为背面也算离场」⇒ 死亡本来就走 `OnCardLeft`
    ///       （`ZoneManager.MoveToGraveyard` 新增广播），所以**一条时机天然覆盖死亡**，不需要再挂 `OnCardDied`
    ///       （挂了反而会重复：死亡会同时发两条）。原 NP67 给 CQ038／CQ018 各挂两条的写法已随之删除。
    /// </summary>
    public static class CQ013_mingdingdeweierdandi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ013_mingdingdeweierdandi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 进场触发：秘社为末日钟 ⇒ 已毁灭则放标志，未毁灭则毁灭该地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ013_1_DestroyOrPlaceMark",
                CardText = "进场触发：若本方秘社为末日钟，毁灭目标地区，或在目标已毁灭的地区上放置一个本方势力标志。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,                          // 「进场触发」非「进场强制触发」（§8.3.3）
                Condition = new EffectCondition
                {
                    Predicate = "秘社是",                 // 秘社**卡名**（不是组织名）
                    Param = "末日钟",
                    // 分支在结算开始求值 ⇒ 看到的是"毁灭之前"的状态
                    BranchPredicate = "目标地区已毁灭",
                    ElseBranch = new Array<EffectAction>
                    {
                        // 未毁灭：毁灭该地区（每地区最多 1 个标志，`AreaManager.AddDestroyMark` 收口）
                        new EffectAction { Verb = ActionVerb.DestroyArea, Args = new Array<string> { "目标" } },
                    },
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Area,              // 目标＝一个地区（不要求本地区：卡文没有"本地区"）
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    // 已毁灭：在该地区放一个本方势力标志（落点选择器 "目标地区"）
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "1", "", "目标地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "秘社不是「末日钟」时整条不触发（`秘社是` 比秘社卡名）。"
                        + "两个分支互斥：已毁灭的地区**只**放标志、不再毁灭；未毁灭的地区**只**毁灭、不放标志。",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ013_2_DuelThenFlicker",
                CardText = "快速行动3：进行一次隐秘对抗。若你赢得本次隐秘对抗，令命定的薇儿丹迪闪烁。",
                Timing = EffectTiming.CharacterActivated, ActivateWindow = "快速行动", Cost = 3,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.SecretDuel, FlickerSourceOnDuelWin = true } },
            });

            // ③ 离场强制触发：消灭本地区上的所有其他角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ013_3_DestroyOtherCharactersLocal",
                CardText = "离场强制触发：消灭本地区上的所有其他角色。",
                Timing = EffectTiming.OnCardLeft,
                EventCardMustBeSelf = true,
                Forced = true,                           // 卡文写「离场**强制**触发」
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    MassMode = MassMode.AllInArea,       // 本地区内所有角色
                    CanTargetSelf = false,               // 「**其他**角色」⇒ 排除本卡自身
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy, Args = new Array<string> { "目标" } },
                },
                Duration = "瞬时",
                FaqNote = "「本地区」＝离场**前**所在地区（`OnCardLeft` 在区域字段改写前广播）。"
                        + "双方角色都消灭，不只是敌方。"
                        + "「离场」按 A13 裁定（2026-11-19）＝任意形式从争夺区前往非争夺区（含死亡）＋正面翻面为背面；"
                        + "死亡同样走 `OnCardLeft`，故只挂这一条时机即覆盖两种情形，不另挂 `OnCardDied`。",
            });
        }
    }
}
