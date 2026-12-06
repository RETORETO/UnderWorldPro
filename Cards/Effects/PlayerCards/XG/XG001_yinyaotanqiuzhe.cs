using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG001 银钥探求者 效果（自原 XG001_yinyaotanqiuzhe 构造函数迁移，逻辑不变）。
    /// 反应触发（XG001-1）：当该角色在场上时，玩家打出一张具有"法术"子类型的事务卡，控制者抓一张牌。
    /// </summary>
    public static class XG001_yinyaotanqiuzhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG001_yinyaotanqiuzhe", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG001_1_DrawOnSorcery",
                Timing = EffectTiming.OnCardPlayed,
                // ⚠ 卡文是「**当 你** 打出一张法术牌时」：必须显式声明本方，
                //   否则收集期没有事件卡阵营门禁 ⇒ **对手**打出法术时本方这张也触发抓牌（多触发一半场合）。
                //   同类先例：CQ002_2 / CQ006_4a 都写了 `EventCardRelation = "本方"`。
                EventCardFilter = "类别:事务;子类别:法术",
                EventCardRelation = "本方",
                Forced = false,
                Condition = new EffectCondition { Predicate = "PlayedSorcery" },
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } }
                },
                Duration = "瞬时",
                FaqNote = "打出一张具有'法术'子类型的事务时触发；玩家可选"
            });
        }
    }
}
