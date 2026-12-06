using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ018 任秋雨 效果（角色，费用 4 ＋ 灰忠诚 3；人类／超能力者／特工；国家机构；战 2／势 1／防 2）。
    /// 卡文：**隐秘：+1，在本次隐秘对抗后，若本方秘社为哨兵，你可以在目标角色或暗藏者上放置一个锁定标志。
    ///        进场触发：在本地区的所有敌方角色和暗藏者上各放置一个锁定标志。
    ///        触发：当一个其上有锁定标志的敌方角色或暗藏者离场时，抓一张牌。**
    ///
    /// 三条（「隐秘：+1」是卡数据 `SecretValue`，不是效果条目）：
    ///  ① `OnSecretDuelEnded` ＋ `秘社是|哨兵` ＋ `Forced=false` ＋ 目标「角色或暗藏者」→ 放一个锁定标志。
    ///     · 与 **WM043 精准打击①** 是同一句话，逐字复用其形态；
    ///     · `秘社是` 比的是**秘社卡名**（哨兵＝MSJC014）；`秘社为`／`秘社组织` 比的是**组织名**，用错恒不成立；
    ///     · 该时机**含平手**，不能用"赢了"类谓词；参与门禁由引擎内建（只扫本次两张展示牌）。
    ///  ② `EnterTrigger` ＋ `MassMode=AllInArea` ＋ `Restrictions=[Enemy]` ＋ `KindAlt=Covert`
    ///     → 本地区所有敌方角色与暗藏者各放一个。
    ///     · 暗藏者在 `MapInstanceToTargetKind` 里映射为 `Covert`，只写 `Character` 会把它们整批挡掉；
    ///     · 群体集合按"扫条件"取，不是"指定目标"⇒ 屏障不参与（引擎既有口径，见 `MassTargetPool`）；
    ///     · 卡文起头「进场触发：」不是「进场强制触发：」⇒ `Forced=false`（§8.3.3 起头四字）。
    ///  ③ `OnCardLeft` ＋ `OnCardDied` ＋ `EventCardRelation="敌方"` ＋ `EventCardHasCounter="锁定标志"`
    ///     → 抓一张牌。
    ///     · 两条时机都挂的判据见工单 NP67 §3；死亡**不**广播 `OnCardLeft`，故不会重复触发；
    ///     · 「其上有锁定标志」走**新字段**（`EventCardFilter` 的语法没有"标志"维度），
    ///       判定在收集阶段、读 `HasCounterForGate`（死亡走快照、非死亡读实时）；
    ///     · `EventCardExcludeSelf` 不必写：本卡是己方，"敌方"已排除它。
    /// </summary>
    public static class CQ018_renqiuyu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ018_renqiuyu", Build);

        /// <summary>「目标角色或暗藏者」的目标声明（①②共用）。</summary>
        private static TargetSpec CharacterOrCovert() => new TargetSpec
        {
            Kind = TargetKind.Character,
            KindAlt = TargetKind.Covert,      // 「角色**或**暗藏者」
            CanTargetSelf = true,             // 十问 §4.4：卡文未写「其他」
            NeedsSelection = true,
        };

        private static Array<EffectAction> PlaceLockMarker() => new Array<EffectAction>
        {
            new EffectAction
            {
                Verb = ActionVerb.PlaceCounter,
                Args = new Array<string> { "锁定标志", "1", "目标" },
            },
        };

        private static void Build(PlayerCardData data)
        {
            // ① 在本次隐秘对抗后，若本方秘社为哨兵，你可以在目标角色或暗藏者上放置一个锁定标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ018_1_LockMarkerIfSentinel",
                CardText = "在本次隐秘对抗后，若本方秘社为哨兵，你可以在目标角色或暗藏者上放置一个锁定标志。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Forced = false,                          // 卡文"你可以"
                Condition = new EffectCondition
                {
                    Predicate = "秘社是",                 // 秘社**卡名**（不是组织名）
                    Param = "哨兵",
                },
                Target = CharacterOrCovert(),
                Actions = PlaceLockMarker(),
                Duration = "瞬时",
                FaqNote = "只有本卡作为展示牌参与了本次隐秘对抗才触发（参与门禁引擎内建）；"
                        + "本方秘社不是「哨兵」时整条不触发。",
            });

            // ② 进场触发：在本地区的所有敌方角色和暗藏者上各放置一个锁定标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ018_2_LockMarkerAllEnemyLocal",
                CardText = "进场触发：在本地区的所有敌方角色和暗藏者上各放置一个锁定标志。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Covert,         // 「角色和暗藏者」
                    MassMode = MassMode.AllInArea,       // 本地区内所有符合条件的卡
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                    CanTargetSelf = false,               // 卡文"敌方"，本卡是己方；显式写死免得日后被改坏
                    NeedsSelection = false,
                },
                Actions = PlaceLockMarker(),
                Duration = "瞬时",
                FaqNote = "群体动作一次结算；本地区＝进场落点地区。没有敌方角色/暗藏者时不做事。",
            });

            // ③ 触发：当一个其上有锁定标志的敌方角色或暗藏者离场时，抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ018_3_DrawOnLockedEnemyLeave",
                CardText = "触发：当一个其上有锁定标志的敌方角色或暗藏者离场时，抓一张牌。",
                Timing = EffectTiming.OnCardLeft,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                EventCardRelation = "敌方",
                EventCardHasCounter = "锁定标志",
                EventCardMustBeCharacterOrCovert = true,   // 【CQ-F10】仅限离场前为角色或暗藏者（排除附属/封印）
                Forced = false,
                Duration = "瞬时",
                FaqNote = "「离场」按 **A13 裁定**（2026-11-19）覆盖一切「从争夺区前往非争夺区」的形式，"
                        + "**死亡也在内**（另外「正面翻面为背面」同样算离场）。因此本卡只需要这一条时机："
                        + "`ZoneManager.MoveToGraveyard` 现在也会广播 `OnCardLeft`，"
                        + "原先另挂的 `OnCardDied` 副本已删除（否则同一次死亡会抓两张）。",
            });
        }
    }
}
