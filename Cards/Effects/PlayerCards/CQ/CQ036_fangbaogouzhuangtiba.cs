using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ036 防暴构装体，八（机械/人工智能；帷幕守望；费用 4）。
    /// 卡文：**【帷幕守望】秘社限定　唯一
    ///        触发：当你打出一张法术牌时，或赢得一次隐秘对抗时，在其上放置一个［黑刀］能力图标标志。
    ///        然后你可以横置本地区所有［黑刀］能力图标少于防暴构装体，八的敌方角色。**
    ///
    /// 本轮落地「触发放黑刀」两条（「或」是**两个时机**，按红线拆成两条 `EffectId`）；
    ///  ①a `OnCardPlayed` ＋ `EventCardFilter="类别:事务;子类别:法术"` ＋ `EventCardRelation="本方"`
    ///     （与 CQ002② 同一门禁写法：只认**本方**打出的法术牌）；
    ///  ①b `OnSecretDuelWon` ＋ `Condition=WinnerIsSelf`（与 CQ037④ 同口径）。
    ///  两条动作都是 `PlaceCounter{"黑刀","1","自身"}`——「其」＝本卡：对抗支路根本没有"被打出的牌"，
    ///  两条要共用一个指向，只能是**防暴构装体自己**（末句"黑刀少于**防暴构装体，八**"也印证是自身累计）。
    ///
    /// ⛔ 末句「然后你可以横置本地区所有［黑刀］图标**少于**本卡的敌方角色」：现有 `Tap` 只对**单个**目标生效，
    ///    缺"按图标比较取群体再批量横置"的动词 ⇒ 工单 `NP50`。它挂在两个触发的**后半段**，
    ///    前半段（放黑刀）可以独立成立，故本轮先落地前半段。
    /// ⛔ 「【帷幕守望】秘社限定」：引擎**没有任何**秘社限定的运行期通道（全仓 grep 无消费点），
    ///    它属于**构筑层**规则（该卡只能进指定秘社的卡组）⇒ 工单 `NP52`。「唯一」已由数据 `IsUnique=true` 承载。
    /// </summary>
    public static class CQ036_fangbaogouzhuangtiba_Effects
    {
        private const string BlackBlade = "黑刀";

        public static void Register()
            => CardEffectFactory.Register("CQ036_fangbaogouzhuangtiba", Build);

        private static void Build(PlayerCardData data)
        {
            // ①a 打出法术牌 → 在自身上放一个［黑刀］标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ036_1_BlackBladeOnSorceryPlayed",
                CardText = "触发：当你打出一张法术牌时，在其上放置一个［黑刀］能力图标标志。",
                Timing = EffectTiming.OnCardPlayed,
                EventCardFilter = "类别:事务;子类别:法术",
                EventCardRelation = "本方",
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { BlackBlade, "1", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只认本方打出的「事务＋法术」牌（与 CQ002② 同一门禁）；标志放在本卡自己身上。",
            });

            // ①b 赢得隐秘对抗 → 在自身上放一个［黑刀］标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ036_2_BlackBladeOnDuelWon",
                CardText = "触发：当你赢得一次隐秘对抗时，在其上放置一个［黑刀］能力图标标志。",
                Timing = EffectTiming.OnSecretDuelWon,
                Forced = false,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { BlackBlade, "1", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只在本方赢下隐秘对抗时触发。",
            });
        }
    }
}
