using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ031 破茧者秘教线人 效果（角色 / 人类·宿主，费用 3，颜色 红，战力 1）。
    /// 卡文：**死亡触发：在本地区上放置一个本方势力标志。**
    ///
    /// 实现（零新原语）：
    ///  · `Timing = OnCardDied` ＋ **`EventCardMustBeSelf = true`**：
    ///    卡文没有"另一个/每当一个…死亡"，主语就是本卡自己 ⇒ 必须加自身门禁。
    ///    漏了这一条，场上任何角色死亡都会引爆它（同类事故见「死亡触发」口径定稿）。
    ///  · 门禁在**收集阶段**生效（`MatchesEventCardGate`），不是 `Condition` 谓词：
    ///    写成谓词会在结算时按 `TriggerContextCard ?? target` 重判，被 `ElseBranch` 吞掉。
    ///  · 「在本地区上放置一个本方势力标志」＝`PlaceToken{"势力标志","1"}`
    ///    （缺省落点＝死亡时所在地区；`CardManager.ResolveDeath` 已在进墓地前保留地区上下文）。
    /// </summary>
    public static class JZ031_pojianzhemijiaoxianren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ031_pojianzhemijiaoxianren", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ031_1_PlaceMarkerOnDeath",
                Timing = EffectTiming.OnCardDied,
                EventCardMustBeSelf = true,          // 「死亡触发」＝本卡自己死
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "1" },
                    },
                },
                Duration = "瞬时",
                CardText = "死亡触发：在本地区上放置一个本方势力标志。",
                FaqNote = "本卡死亡（进墓地）时在本卡当时所在地区放置一个本方势力标志；被牺牲也照常触发（牺牲＝死亡）。",
            });
        }
    }
}
