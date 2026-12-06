using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ080 回收专员（角色 / 人类·雇员·学者 / 费用 3 / 方碑序列）。
    /// 卡文：**公开　撤回
    ///        进场触发：将你墓地中的目标角色牌置于你的手中。
    ///        触发：当一个副名为圣甲虫产业的本方附属进场时，令回收专员潜伏。**
    ///
    /// 实现要点：
    ///  ① 公开：`KeywordEffects.Public()`。
    ///  ② 撤回：`KeywordEffects.Withdraw()`。
    ///  ③ 进场触发：本方墓地目标角色牌回手（同 JC086 / XG028：`Kind = Graveyard`, `Filter = "类别:角色"`, `Friendly`）。
    ///  ④ 旁观进场触发：`EnterTriggerOther` ＋ `EventCardRelation = "本方"`
    ///     ＋ `EventCardFilter = "类别:附属;副名:圣甲虫产业"` ＋ `EventCardExcludeSelf = true`，
    ///     动作 `Latent`（带 `RequireSourceVersionUnchanged = true` 防换版误翻面）。
    /// </summary>
    public static class BQ080_huishouzhuanyuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ080_huishouzhuanyuan", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开
            var pub = KeywordEffects.Public("BQ080_1_Public");
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ② 撤回
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "BQ080_2_Withdraw";
            withdraw.CardText = "撤回";
            data.EffectDataList.Add(withdraw);

            // ③ 进场触发：将你墓地中的目标角色牌置于你的手中
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ080_3_EnterReturnGraveyardCharacter",
                CardText = "进场触发：将你墓地中的目标角色牌置于你的手中。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    Filter = "类别:角色",
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "手牌" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场时指定本方墓地中的一张角色牌置入手牌；目标在结算前离开墓地则判丢失。",
            });

            // ④ 触发：当一个副名为圣甲虫产业的本方附属进场时，令回收专员潜伏
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ080_4_LatentOnScarabAttachmentEnter",
                CardText = "触发：当一个副名为圣甲虫产业的本方附属进场时，令回收专员潜伏。",
                Timing = EffectTiming.EnterTriggerOther,
                Scope = ZoneScope.AreaZone,
                EventCardRelation = "本方",
                EventCardFilter = "类别:附属;副名:圣甲虫产业",
                EventCardExcludeSelf = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Latent,
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "本方副名为「圣甲虫产业」的附属进场时，可令本角色翻面为暗藏者；敌方或非圣甲虫产业附属不触发。",
            });
        }
    }
}
