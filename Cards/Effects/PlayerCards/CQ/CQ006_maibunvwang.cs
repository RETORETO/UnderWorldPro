using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ006 麦布女王 效果（角色，费用 5 ＋ 绿忠诚 1；仙灵/法师/异界；仙灵）。
    /// 卡文：**非资产　领袖　持续：所有其他本方仙灵角色获得［黑眼］。
    ///        触发：当你打出一张法术牌时，或赢得一次隐秘对抗时，在目标地区上生成一个仙灵斗士角色指示物。**
    ///
    /// 四段（「或」＝**两个独立触发时机**，引擎一条效果只能挂一个 `Timing`，故拆两条、动作体完全一致）：
    ///  ① 非资产（`KeywordEffects.NonAsset`）；
    ///  ② 领袖（`KeywordEffects.Leader`，规则性唯一约束由 `LeaderRule` 在进场时执行）；
    ///  ③ 光环：本方 ＋ 子类别「仙灵」→ ［黑眼］（调查 +1）。
    ///     · 「其他」＝光环天然排除来源自身（`t == source` 直接跳过，见 `ApplyAura`），
    ///       不需要额外开关，也**不要**用子类别去排除自己（本卡自己就是仙灵）；
    ///     · 不限地区（卡文没有「本地区」）。
    ///  ④ 触发（法术牌／隐秘对抗胜利）→ 在**目标地区**生成一个仙灵斗士角色指示物
    ///     （模板 `TK006_xianlingdoushi`，`CategoryFlag=33`＝指示物角色）。
    /// </summary>
    public static class CQ006_maibunvwang_Effects
    {
        /// <summary>仙灵斗士角色指示物的模板 UID（`Cards/Data/PlayerCards/TK/TK006_xianlingdoushi.tres`）。</summary>
        public const string SpriteTokenUid = "TK006_xianlingdoushi";

        public static void Register()
            => CardEffectFactory.Register("CQ006_maibunvwang", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "CQ006_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 领袖
            var leader = KeywordEffects.Leader();
            leader.EffectId = "CQ006_2_Leader";
            leader.CardText = "领袖";
            data.EffectDataList.Add(leader);

            // ③ 所有其他本方仙灵角色获得［黑眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ006_3_AuraBlackEyeToSprites",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraRelation = "本方",
                AuraFilterSubCategory = "仙灵",
                ContinuousEffect = "所有其他本方仙灵角色获得［黑眼］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：所有其他本方仙灵角色获得［黑眼］。",
                FaqNote = "不限地区（卡文无「本地区」）；光环天然排除来源自身 ⇒「其他」已成立，本卡自己不额外获得［黑眼］。",
            });

            // ④a 打出一张法术牌 → 目标地区生成一个仙灵斗士指示物
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ006_4a_TokenOnSorceryPlayed",
                Timing = EffectTiming.OnCardPlayed,
                // 事件卡门禁：**本方打出的法术牌**（收集阶段判，事件卡是既成事实；`;`＝AND、`:`＝字段）
                EventCardFilter = "类别:事务;子类别:法术",
                EventCardRelation = "本方",
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        // [模板 UID] ; [数量] ; [落点＝本次结算的目标地区]
                        Args = new Array<string> { SpriteTokenUid, "1", "目标地区" },
                    },
                },
                Duration = "瞬时",
                CardText = "触发：当你打出一张法术牌时，在目标地区上生成一个仙灵斗士角色指示物。",
                FaqNote = "「法术牌」＝事务卡且当前子类别含「法术」；本卡自己不是事务牌，不会自我触发。" +
                          "目标地区由发动者选择，可以是任意争夺区。",
            });

            // ④b 赢得一次隐秘对抗 → 目标地区生成一个仙灵斗士指示物
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ006_4b_TokenOnSecretDuelWon",
                Timing = EffectTiming.OnSecretDuelWon,
                Forced = false,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        Args = new Array<string> { SpriteTokenUid, "1", "目标地区" },
                    },
                },
                Duration = "瞬时",
                CardText = "触发：当你赢得一次隐秘对抗时，在目标地区上生成一个仙灵斗士角色指示物。",
                FaqNote = "只在**本方获胜**的隐秘对抗上触发（平手/对方获胜不触发）；与④a 是两个独立时机。",
            });
        }
    }
}
