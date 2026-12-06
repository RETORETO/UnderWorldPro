using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ009 依莲娜·弗朗索瓦（吸血鬼/法师；王座会；费用 6）。
    /// 卡文：**现身触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的吸血鬼、法师或魔宠牌获得+3。
    ///        结束步骤触发：本回合中，若你曾赢得隐秘对抗，将你墓地中印刷费用小于或等于3的目标
    ///        吸血鬼、法师或魔宠角色牌放置进场，并置于本地区。**
    ///
    /// 本轮落地 ①（② 阻塞在 `NP47`）：
    ///  ① `UncoverTrigger` ＋ `NextSecretDuelBonus{3, "子类别:吸血鬼,法师,魔宠"}` 然后 `SecretDuel` ——
    ///     `NP45`（2026-11-16）落地后一次性展示加成带筛选：只有本次**展示的那张牌**命中三类之一才 +3。
    ///     逗号＝"任一中选"（`DeckSearchFilter` 既有口径，与 `NP02-C` 同源）。
    ///  ② 【NP47·2026-11-17 落地】`OnTurnEnded`（结束步骤触发）＋ 条件谓词 `WonSecretDuelThisTurn`
    ///     ＋ `UnsealToArea{墓地, 正面, …, "本地区"}`。
    ///     · 「本回合中，若你**曾**赢得隐秘对抗」是**回合内历史事实**，不是本次事件 ⇒ 不能写 `WinnerIsSelf`
    ///       （结束步骤里没有对抗事件，那个谓词恒不满足）。记账＝`TimedMod{SecretDuelWonThisTurn}`，
    ///       写入点唯一（`SecretDuelApplyRewardAndFinish`），回合结束自动出栈。
    ///     · 「并置于**本地区**」＝ `Args[5]="本地区"`（本轮补的目的地参数：结束步骤没有"目标地区"可锁，
    ///       旧实现只会判"推不出目标地区"让动作失效）。
    ///       落点读**触发时的地区快照**（`SourceAreaDeclaredAsLocal`），不是结算时的实时位置（CQ-F07）。
    ///     · 【CQ-F07·2026-11-30】卡文的"**目标**…角色牌"＝入堆叠前从本方墓地选定并锁版本
    ///       （`Target{Kind=Graveyard,Filter=…}`），结算只落地、不再开窗替换选择。
    ///     · 筛选里的子类别按**卡数据**写 `吸血鬼,法师,魔宠`——旧注释里的"魔幻"是笔误
    ///       （`Cards/Data/PlayerCards/CQ/CQ009_yiliannafulangsuowa.tres` 的卡文与卡池子类别都是「魔宠」）。
    /// </summary>
    public static class CQ009_yiliannafulangsuowa_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ009_yiliannafulangsuowa", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ009_1_SecretDuelWithBonus3ForThreeSubs",
                CardText = "现身触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的吸血鬼、法师或魔宠牌获得+3。",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 顺序不可颠倒：先挂加成、再发起对抗（反了就是"对抗打完了才加上成"）
                    new EffectAction
                    {
                        Verb = ActionVerb.NextSecretDuelBonus,
                        Args = new Array<string> { "3", "子类别:吸血鬼,法师,魔宠" },
                    },
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "只有本次展示的那张牌属于吸血鬼/法师/魔宠之一时才 +3；展示别的牌不加（一次性窗口照旧消费）。",
            });

            // ② 结束步骤触发：本回合曾赢得隐秘对抗 ⇒ 从墓地放一张 ≤3 费的三类角色牌进本地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ009_2_ReanimateFromGraveIfWonDuelThisTurn",
                CardText = "结束步骤触发：本回合中，若你曾赢得隐秘对抗，将你墓地中印刷费用小于或等于3的" +
                           "目标吸血鬼、法师或魔宠角色牌放置进场，并置于本地区。",
                Timing = EffectTiming.OnTurnEnded,
                Scope = ZoneScope.AreaZone,
                Forced = false,   // 卡文无"必须"⇒ 触发排序窗口可放弃（本工程既有口径，见 JC011 的注释）
                Condition = new EffectCondition { Predicate = "WonSecretDuelThisTurn" },
                // 【CQ-F07·2026-11-30】卡文写「…的**目标**吸血鬼、法师或魔宠角色牌」⇒ 必须在**入堆叠前**
                // 从本方墓地选出这一张并锁 UID/版本（对手据此响应），结算只负责落地、不再替换选择。
                // 旧声明 `Kind=None` ＋ 结算期 `SelectZoneCard` 挑牌 ⇒ 目标不是"入堆叠时锁定"的那张。
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    Filter = "费用<=3;子类别:吸血鬼,法师,魔宠;类别:角色",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    // Args：[来源区, 朝向, 宿主(与墓地来源无关), 筛选, 归属, 目的地]
                    // 「由我操控」是**同义重申**（牌从自己墓地里出来，拥有者本来就是自己）；
                    // 显式写着是为了让"谁来操控"这件事在数据里可见，不靠"碰巧拥有者相同"。
                    new EffectAction
                    {
                        Verb = ActionVerb.UnsealToArea,
                        Args = new Array<string>
                        {
                            "墓地", "正面", "自身",
                            "费用<=3;子类别:吸血鬼,法师,魔宠;类别:角色",
                            "由我操控", "本地区",
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "判的是**本回合任意一次**隐秘对抗的胜负（含对手回合里赢的那次），不是「本次事件」；"
                        + "回合切换即失效。墓地没有合格牌时不放置（本动作不生效，不影响其它效果）。",
            });
        }
    }
}
