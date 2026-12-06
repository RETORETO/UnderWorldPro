using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ031 嗜杀怪客 效果（角色，费用 4 ＋ 绿忠诚 1；副名 恐怖面具；梦魇/罪犯；防御 1、先手战力 4）。
    /// 卡文：**混乱
    ///        进场触发：消灭本地区印刷费用最低的角色。若有多个角色费用同为最低，则由你选择其中一个。
    ///        墓地触发：当你赢得一次隐秘对抗时，将嗜杀怪客从墓地中放置进场。**
    ///
    /// A5 裁定省略回场落点。墓地触发结算时由混乱规则从合法地区中决定落点。
    /// </summary>
    public static class CQ031_shishaguaike_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ031_shishaguaike", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 混乱
            var confusion = KeywordEffects.Confusion();
            confusion.EffectId = "CQ031_1_Confusion";
            confusion.CardText = "混乱";
            data.EffectDataList.Add(confusion);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ031_2_DestroyLowestCost",
                CardText = "进场触发：消灭本地区印刷费用最低的角色。若有多个角色费用同为最低，则由你选择其中一个。",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.DestroyLowestCostCharacter } },
            });

            // ③ 墓地触发：赢得隐秘对抗 ⇒ 从墓地放置进场
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ031_3_PutIntoPlayFromGraveOnDuelWon",
                CardText = "墓地触发：当你赢得一次隐秘对抗时，将嗜杀怪客从墓地中放置进场。",
                Timing = EffectTiming.OnSecretDuelWon,
                Scope = ZoneScope.Graveyard,          // 本卡此刻在墓地，必须声明生效区
                Forced = false,                       // 卡文「触发：」非「强制触发：」（§8.3.3）
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        // 【CQ-F11·2026-11-30】只处理**登记的墓地实例**：
                        //  · `RequireSourceVersionUnchanged` ⇒ 结算时比入堆叠时的来源版本号，
                        //    离墓（进手牌/牌库/资产区）会抬版本 ⇒ 本条动作跳过（不回场）；
                        //  · `Args[5]="锁定墓地对象"` ⇒ 落地段再复检"仍在墓地"，fail-closed。
                        // 为什么必须两件都有：触发入堆叠后、结算前，对手可能把这张牌从墓地捞走；
                        // 旧实现只写 `Args[0]="自身"` ⇒ 会从**新区域**把它拉回场上（越权复活）。
                        RequireSourceVersionUnchanged = true,
                        Args = new Array<string>
                        {
                            "自身", "争夺区", "正面", "", "混乱落点", "锁定墓地对象",
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "本方赢得隐秘对抗时，结算由混乱规则决定落点。",
            });
        }
    }
}
