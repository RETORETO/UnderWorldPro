using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ072 卢锡安博士（角色 / 人类·学者 / 圣贤 / 费用 5 ＋ 白忠诚 1 / 副名：遗传病学专家 / 独有）。
    /// 卡文：**进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的【白】和【黑】牌获得+2。
    ///        结束步骤触发：本回合中，若你曾赢得隐秘对抗，从你牌库顶的五张牌中寻找一张研究附属牌或
    ///        副名为圣甲虫产业的附属牌，将其放置进场并结附于本地区，将其余的牌洗回牌库。**
    ///
    /// 实现要点：
    ///  ① 进场隐秘对抗 + 本次展示的【白】/【黑】牌 +2：
    ///     `Timing = EnterTrigger` ＋ `Scope = ZoneScope.AreaZone` ＋ `Forced = false`，
    ///     `ActionVerb.SecretDuel` 带本次展示加成参数 `"加成|自己|颜色:白,黑|+2"`
    ///     （`ParseSecretDuelBonuses` 仅作用于本次对抗，`ShownBonusOf` 走 `DeckSearchFilter.Matches`
    ///       + `CardColorNames`，对本方展示的【白】或【黑】牌 +2，不对敌方或其他颜色生效，且若对抗因空手未发生不泄漏到后续对抗）。
    ///  ② 结束步骤触发：本回合曾赢得隐秘对抗 → 从牌库顶 5 张寻找「研究附属 OR 圣甲虫产业附属」直接结附于本地区并洗牌：
    ///     `Timing = OnTurnEnded` ＋ `Scope = ZoneScope.AreaZone` ＋ `Forced = false`，
    ///     `Condition = WonSecretDuelThisTurn`（NP47 回合历史事实，非本次事件 `WinnerIsSelf`），
    ///     `ActionVerb.Search`：
    ///       - `Args[0]` 筛选：`"类别:附属;子类别:研究|类别:附属;副名:圣甲虫产业"`（利用 `DeckSearchFilter` 顶层 `|` 跨字段 OR，`;` 优先级高于 `|`）；
    ///       - `Args[1]` 去向：`"结附"`；
    ///       - `Args[2]` 附加：`"地区"`（直接结附于本地区，落点走 `sourceAreaAtTrigger` / `ResolveSearchArea`）；
    ///       - `Args[3]` 范围：`"牌库顶:5"`（`TryResolveTopDeckScope` 仅检视牌库顶 5 张；选中落位后或未找到均执行洗牌，符合「将其余的牌洗回牌库」）。
    /// </summary>
    public static class BQ072_luxianboshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ072_luxianboshi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 进场触发：进行一次隐秘对抗，本次对抗中你所展示的【白】和【黑】牌获得 +2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ072_1_EnterSecretDuelWhiteBlackBonus2",
                CardText = "进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的【白】和【黑】牌获得+2。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.SecretDuel,
                        // 格式：加成|归属|筛选|数值；仅作用于本次隐秘对抗中控制者展示的【白】或【黑】牌
                        Args = new Array<string> { "加成|自己|颜色:白,黑|+2" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅本次隐秘对抗中控制者展示的【白】或【黑】牌获得 +2；其他颜色牌及敌方展示牌均不获加成。",
            });

            // ② 结束步骤触发：本回合曾赢得隐秘对抗 → 顶 5 搜研究附属或圣甲虫产业附属结附本地区并洗牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ072_2_EndStepSearchResearchOrScarabAttachArea",
                CardText = "结束步骤触发：本回合中，若你曾赢得隐秘对抗，从你牌库顶的五张牌中寻找一张研究附属牌或副名为圣甲虫产业的附属牌，将其放置进场并结附于本地区，将其余的牌洗回牌库。",
                Timing = EffectTiming.OnTurnEnded,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "WonSecretDuelThisTurn" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加, 范围]
                        // 顶层 `|` 跨字段 OR：`类别:附属;子类别:研究` 或 `类别:附属;副名:圣甲虫产业`
                        Args = new Array<string>
                        {
                            "类别:附属;子类别:研究|类别:附属;副名:圣甲虫产业",
                            "结附",
                            "地区",
                            "牌库顶:5",
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "读回合内隐秘对抗胜负历史（平手/敌方胜/未对抗均不触发）；落点为触发时本角色所在地区，其余牌洗回牌库。",
            });
        }
    }
}
