using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM029 被胁迫的政要（角色 / 人类·宿主·政治家·邪教徒 / 费用 1 / 防御 1）。
    ///
    /// 卡文：**公开
    ///        持续：若其上有指示物标志，被胁迫的政要获得声望。若有卡牌封印在其上，被胁迫的政要获得屏障。
    ///        死亡触发：本回合中，所有其上有指示物标志的角色获得声望，所有有卡牌封印在其上的角色获得屏障。**
    ///
    /// 三段全部落地（2026-11-28·D04 之前本卡后两段标 ⛔，理由事后核对均不成立）：
    ///  · ① 「公开」＝`KeywordEffects.Public()`（手牌期不可被秘密派遣为暗藏者）。
    ///  · ② 「若**其**上有指示物标志／有卡牌封印在其上 ⇒ 获得声望／屏障」：
    ///    旧备注说"缺按**目标自身**状态逐卡求值的通道"，属**误判**——卡文的"其"指**本卡自己**
    ///    （被胁迫的政要），不是别的目标；授予落点也是本卡。因此普通 `PrereqSpec` ＋ `ContinuousGrants`
    ///    就是正确形态（`EffectEngine` 判前提时读的就是**来源卡自己**）。
    ///    新增前提：`PrereqKind.SelfHasAnyCounter`（其上有任意指示物标志）；
    ///    封印那半沿用本轮 D09/D14 加的 `PrereqKind.SelfHasSealedCards`。
    ///  · ③ 「本回合中，所有其上有指示物标志的角色获得声望，所有有卡牌封印在其上的角色获得屏障」：
    ///    **群体授予**，对象按**每张卡自己的**状态筛、**不限阵营**、排除暗藏者（卡文写"角色"）。
    ///    `Gain` 的群体主体新增两种逐卡条件写法（`所有其上有指示物标志的角色` / `所有其上有封印牌的角色`），
    ///    逐卡走同一条 `ApplyGain` ⇒ 时效项**逐卡**登记，回合结束各自还原。
    ///
    /// ⚠ 「声望」是**触发型**关键词：运行期授予由 `TriggerRegistry` 的 K13 通道合成 `Renown()` 触发形态
    ///   （判据是 `card.HasKeyword` ＋ `!HasUnconditionalInherentKeyword`），所以"获得声望"不是只改显示，
    ///   势力对抗结束后真的会放势力标志。带前提的模板级授予（②）同样走这条：前提成立时实例上有授予。
    /// </summary>
    public static class WM029_beixiepodezhengyao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM029_beixiepodezhengyao", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开（无条件；卡文没有【暴露】前缀）
            var pub = KeywordEffects.Public();
            pub.EffectId = "WM029_1_Public";
            pub.CardText = "公开";
            pub.FaqNote = "手牌期不能被秘密派遣为暗藏者（`KeywordEffects.Public()` 口径）。";
            data.EffectDataList.Add(pub);

            // ② 持续：其上有指示物标志 ⇒ 声望
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM029_2_RenownIfHasMarker",
                CardText = "持续：若其上有指示物标志，被胁迫的政要获得声望。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "其上有指示物标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    // Param 留空＝任意指示物标志（与目标筛选 `HasCounter{Param="*"}` 同口径）
                    Kind = PrereqKind.SelfHasAnyCounter,
                },
                ContinuousEffect = "其上有指示物标志时获得声望",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "标志被移除即失去声望（`CardManager.AddCounter/RemoveCounter` 会触发 `ReevaluatePrereqs`，"
                        + "不需要卡脚本自己刷新）。声望的**触发形态**由运行期授予通道合成，不是只改卡面显示。",
            });

            // ② 持续：其上封印有卡牌 ⇒ 屏障
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM029_2b_BarrierIfSealed",
                CardText = "持续：若有卡牌封印在其上，被胁迫的政要获得屏障。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "其上有封印的卡牌",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.SelfHasSealedCards,
                    Amount = 1,
                },
                ContinuousEffect = "其上有封印牌时获得屏障",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "封印的牌被解封/移除即失去屏障；`SealedCards` 空时本段不成立。",
            });

            // ③ 死亡触发：本回合中，群体授予（逐卡条件筛，不限阵营）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM029_3_DeathMassGrants",
                CardText = "死亡触发：本回合中，所有其上有指示物标志的角色获得声望，"
                         + "所有有卡牌封印在其上的角色获得屏障。",
                Timing = EffectTiming.OnCardDied,
                EventCardMustBeSelf = true,          // 「死亡触发：」＝本卡自己死（否则任何角色死亡都触发）
                Forced = false,                       // 卡文没写「强制」
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 群体主体＝逐卡条件型：按**每张卡自己**身上的标志筛，不限阵营
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "声望", "1", "所有其上有指示物标志的角色" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "屏障", "1", "所有其上有封印牌的角色" },
                    },
                },
                Duration = "直到回合结束",             // 「本回合中」⇒ 逐卡登记时效项，回合结束各自还原
                FaqNote = "两条群体授予各自按**目标自己**的卡面状态判（有指示物标志／有封印牌），"
                        + "不以来源卡为准、也不限敌我；暗藏者不是「角色」，不参与。"
                        + "授予持续到本回合结束，不是常驻。",
            });
        }
    }
}
