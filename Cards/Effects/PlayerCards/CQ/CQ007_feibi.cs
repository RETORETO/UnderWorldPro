using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ007 菲碧·π 效果（角色，费用 3，防御 1；副名 巡查使；吸血鬼/法师）。
    /// 卡文：**进场触发：若本方秘社上没有【隐秘】，则放置一个【隐秘】标志。
    ///        触发：当一个本方吸血鬼或法师角色成为敌方事务牌的目标时，抓一张牌。**
    ///
    /// ① 已落地：`EnterTrigger` ＋ `Condition{Predicate="CouncilMarkEquals|隐秘,0"}`
    ///    ＋ `PlaceCounter{"隐秘","1","己方秘社"}`。
    ///    · 谓词不是新写的——`CouncilMarkEquals` 早就在（WM006 的「没有【暴露】」用的就是它），
    ///      参数是 `<标志名>,<数量>`，非法标志名**不按 0 处理**（`JzWmLifecyclePrimitiveTests` 已守门）。
    ///      ⚠ 上一轮曾把它记成"缺『秘社上没有某标志』谓词"，是误判。
    ///    · 放置落点走 `PlaceCounter` 的秘社集合分支（`己方秘社`），内部仍收口 `CouncilMarks.Add`
    ///      ⇒ 与【暴露】的等量抵消自动生效（不会造出"两种标志并存"）。
    ///    · `Forced=false`：卡文起头是「进场触发：」而不是「进场强制触发：」——
    ///      按规则书 08_能力和触发轮 §8.3.3 的**起头四字**判据属**可选**触发（用户 2026-11-18 重申）。
    ///
    /// ② 已落地（2026-11-28·NP65）：新时机 `EffectTiming.OnBecomeTarget`（触点＝`TurnManager.PlayCard`
    ///    入栈后逐卡目标各广播一次）。四个条件全在**收集层**：
    ///    · 事件**主体**（被指定的角色）＝本方 ＋ 吸血鬼或法师 ⇒ `EventSubjectRelation/Filter`（本轮新增）；
    ///    · 事件**卡**（指定它的那张牌）＝敌方 ＋ 事务牌 ⇒ `EventCardRelation="敌方"` ＋ `EventCardFilter="类别:事务"`。
    ///    为什么不用 `OnCardPlayed`：那个是"有牌被打出"，与目标无关，覆盖不到"指定某个角色为目标"，
    ///    而且多目标打出会对同一角色重复计（本时机逐卡目标各一次，天然不重复）。
    ///
    /// ③（WM058-1 那类"支付或终止"）不在本时机范围内：那需要**征收窗**，见回执 §十二。
    /// </summary>
    public static class CQ007_feibi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ007_feibi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 进场触发：秘社上没有【隐秘】→ 放一个【隐秘】
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ007_1_PlaceSecretIfNone",
                Timing = EffectTiming.EnterTrigger,
                Condition = new EffectCondition { Predicate = "CouncilMarkEquals|隐秘,0" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "隐秘", "1", "己方秘社" },
                    },
                },
                Forced = false,
                Duration = "瞬时",
                CardText = "进场触发：若本方秘社上没有【隐秘】，则放置一个【隐秘】标志。",
                FaqNote = "条件是**放置前**判定的：秘社上已有【隐秘】则不做事（不会再放一个）。"
                        + "若有【暴露】而放了这个【隐秘】，走 `CouncilMarks.Add` 的等量抵消。"
                        + "卡文没有「强制触发」四字 ⇒ 可选（§8.3.3 起头四字判据）。",
            });

            // ② 触发：本方吸血鬼/法师角色成为敌方事务牌的目标 ⇒ 抓一张
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ007_2_DrawWhenAllyBecomesEnemySorceryTarget",
                CardText = "触发：当一个本方吸血鬼或法师角色成为敌方事务牌的目标时，抓一张牌。",
                Timing = EffectTiming.OnBecomeTarget,
                Scope = ZoneScope.AreaZone,          // 菲碧本人在争夺区旁听
                // 事件主体（成为目标的角色）：本方 ＋ 吸血鬼或法师
                EventSubjectRelation = "本方",
                EventSubjectFilter = "子类别:吸血鬼,法师",
                // 事件卡（指定它的那张牌）：敌方 ＋ 事务牌
                EventCardRelation = "敌方",
                EventCardFilter = "类别:事务",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Forced = false,                      // 卡文「触发：」无「强制」⇒ 可选
                Duration = "瞬时",
                FaqNote = "四个条件各管一边：\"本方\"与\"吸血鬼或法师\"判**被指定的角色**（事件主体），"
                        + "\"敌方\"与\"事务牌\"判**指定它的那张牌**（事件卡）。"
                        + "别把主体的条件写进事件卡筛选（会变成\"敌方吸血鬼事务牌\"，永远不成立）。",
            });
        }
    }
}
