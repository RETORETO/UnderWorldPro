using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// 十问及裁定见 JZ卡片制作批2；保留原有关键词和独立效果。
    /// </summary>
    public static class JZ028_huowateaifuluode_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ028_huowateaifuluode", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ028_2_EnemyDiscardSearchTop", Timing = EffectTiming.OnDiscard,
                CardText = "触发：每当敌方玩家弃牌时，自你牌库顶的四张牌中寻找一张吸血鬼角色牌，将该牌展示后以暗藏者状态置于本地区，然后将其余的牌洗回牌库。",
                Condition = new EffectCondition { Predicate = "DiscardByEnemy" }, Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Search, PauseForConfirm = true, Args = new Array<string> { "类别:角色;子类别:吸血鬼", "暗藏进场", "展示", "牌库顶:4" } } },
            });

            // ① 领袖
            var leader = KeywordEffects.Leader();
            leader.EffectId = "JZ028_1_Leader";
            leader.CardText = "领袖";
            data.EffectDataList.Add(leader);

            // ② 袭击2
            var strike = KeywordEffects.Strike(2);
            strike.EffectId = "JZ028_2_Strike2";
            data.EffectDataList.Add(strike);
        }
    }
}
