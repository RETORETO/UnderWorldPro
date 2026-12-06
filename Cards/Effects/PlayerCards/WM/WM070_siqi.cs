using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM070 丝琪（角色）。
    ///
    /// 卡文：
    ///   混乱
    ///   触发：当丝琪进入一个地区时，本地区上的目标角色失去所有的［黑星］和［白星］能力图标，丝琪获得这些图标直到回合结束。
    ///   行动，将一张你手中的人类牌封印在丝琪上：丝琪获得机动直到本回合结束。
    ///
    /// </summary>
    public static class WM070_siqi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM070_siqi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 混乱
            var e1 = KeywordEffects.Confusion();
            e1.EffectId = "WM070_1_Confusion";
            e1.CardText = "混乱";
            e1.FaqNote = "进入地区时由 ConfusionEntryRule 随机决定落点（含有概率仍进原地区）。";
            data.EffectDataList.Add(e1);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM070_2_TransferStarsOnArrival",
                CardText = "触发：当丝琪进入一个地区时，本地区上的目标角色失去所有的［黑星］和［白星］能力图标，丝琪获得这些图标直到回合结束。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                EventCardMustBeSelf = true,
                ObserveCrossAreaMove = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = true,
                    IsLocalZone = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.TransferIconsUntilTurnEnd, Args = new Array<string> { "黑星,白星" } },
                },
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM070_3_SealHumanForManeuver",
                CardText = "行动，将一张你手中的人类牌封印在丝琪上：丝琪获得机动直到本回合结束。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    HostSelf = false,
                    Filter = "子类别:人类",
                    CostAction = new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "目标", "自身" } },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        // [关键词名, 数量, 谁]；"机动" 不是图标/属性名 ⇒ 走 `ApplyGain` 的 default 分支
                        // （`Grant("Keyword")`），配合 `Duration` 里的"回合结束"登记 TimedMod，回合末自动撤销。
                        Args = new Array<string> { "机动", "1", "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "封印手牌里的人类牌作为代价；封印成功后丝琪获得机动直到回合结束（没封印成功则什么也得不到）。",
            });
        }
    }
}
