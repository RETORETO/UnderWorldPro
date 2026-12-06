using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ010 邪物克星 效果（角色，人类/猎手，猎魔人，费用 4）。
    /// 卡文：**撤回 手牌触发：当对手的卡牌或能力令你弃掉邪物克星时，你可以将其放置进场，且置于地区一。**
    ///
    /// 口径（用户 2026-11-03 裁定）：「手牌触发…**实际上是从手牌丢弃在墓地触发**，原本的描述可能
    /// 造成程序上的误解」⇒ 触发时**卡已在墓地**，不是在手里"预触发"。三处一起表达：
    ///  · 时机 ＝ `OnDiscard`（唯一出口 `TurnManager.DiscardCards` 已广播）；
    ///  · 生效区 ＝ `Scope = ZoneScope.Graveyard` —— 弃牌后卡在墓地，故这条效果此刻才"生效"；
    ///    （`IsEffectActiveInZone` 会按**实时区**判定，`Graveyard` 匹配 `CardZone.Graveyard`）
    ///  · 事件卡门禁 ＝ `EventCardMustBeSelf` —— `OnDiscard` 是"任何卡被弃"都广播，
    ///    不加这道门禁会让**每张手牌被弃**都触发墓地里所有邪物克星（与 XQ012「死亡触发」同一个坑）。
    ///
    /// 动作 ＝ `MoveToZone{"自身","争夺区","正面",…,"地区一"}`：从墓地**放置进场**并置于**地区一**。
    ///  · 落点走本批新增的 `Args[4]`（地区落点）。原先"来源卡此刻在墓地 ⇒ `ZoneDetailId` 为空 ⇒
    ///    推不出落点就跳过"会让效果**静默什么都不做**（全库 6 张同族写法，见 `ResolveAreaSlot`）；
    ///  · `Forced = false`：卡文"**你可以**"（触发排序窗口里可选择不入栈）。
    ///
    /// ⚠ **致因归因（2026-11-09 用户裁定"补『对手造成』归因，原语级"）**：
    /// 卡文限定「**对手的卡牌或能力**令你弃掉」，而弃牌唯一出口只记"谁弃的"
    /// （`TriggeringPlayerId`＝弃牌者，此处恒为你自己）⇒ 光靠它无法区分"对手令你弃"与"你自己主动弃"。
    /// 本轮补上**致因玩家**通道（`TriggerContext.CausePlayerId` ＋ `CardInstance.LastDiscardCausePlayerId`
    /// ＋ `TurnManager.DiscardCards(..., causePlayerId)`），本卡条件改判谓词 **`DiscardCausedByEnemy`**：
    ///  · 致因为**对手** ⇒ 触发；致因为**自己**（付费弃牌）或**无致因**（回合结束弃牌上限）⇒ 不触发。
    ///  · 注意与 `DiscardByEnemy` **不同**：那个看"弃牌者是不是敌方"（JC040），本卡要看"谁逼成的"。
    ///
    /// 撤回 ＝ `KeywordEffects.Withdraw()`（既有实现，不是新原语）。
    /// </summary>
    public static class XQ010_xiewukexing_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ010_xiewukexing", Build);

        private static void Build(PlayerCardData data)
        {
            // 卡面关键词「撤回」（既有实现）
            // ⚠ `KeywordEffects.Withdraw()` 返回的是**无 EffectId 的共享模板**，必须由卡脚本补 id：
            //   判据⑳（结构卫生）要求每张卡的每个效果节点 `EffectId` 非空，模板自己不带。
            //   这与 JC016 的写法一致（`withdraw.EffectId = "JC016_A_Withdraw"`）。
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "XQ010_A_Withdraw";
            data.EffectDataList.Add(withdraw);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ010_1_EnterFromGraveyardOnDiscard",
                Timing = EffectTiming.OnDiscard,
                Scope = ZoneScope.Graveyard,     // 弃牌后卡已在墓地 ⇒ 本效果此刻生效
                EventCardMustBeSelf = true,      // "手牌触发：当…弃掉**邪物克星**时"＝事件卡就是本卡
                Forced = false,                  // 卡文"你可以"
                Condition = new EffectCondition { Predicate = "DiscardCausedByEnemy" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        // Args：[主体, 目的区, 朝向, 牌库归属(不适用), **地区落点**]
                        Args = new Array<string> { "自身", "争夺区", "正面", "", "地区一" },
                        // 【P03·2026-11-13】本条动作动的是**来源卡自己** ⇒ 绑定"入堆叠时的来源版本"
                        // （弃牌已把卡送进墓地，版本在其后捕获）。入堆叠后若对手用「葬礼」把它移去牌库，
                        // 结算时不得再从**新区域**把它拉进场（实测：会从牌库直接进场落地区一）。
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "从手牌被弃时触发（生效期间仍视为在手牌，结算结束后才置入墓地），可将其从墓地正面放置进场地一。"
                        + "只认『对手的卡牌或能力』造成的那次弃牌：自己付费弃牌、回合结束手牌上限等无对手致因的弃牌不触发。",
            });
        }
    }
}
