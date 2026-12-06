using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// ZHWM026 卡迪纳家族密使（角色 / 雾 / 古妮薇尔背面）。
    ///
    /// 卡文：灵体　准备步骤触发：若有敌方玩家的手牌数量少于或等于三张，转变。
    ///
    /// 落地十问要点：
    ///  · 「灵体」＝`KeywordEffects` 的持续关键字（不能被非灵体角色阻挡等，判定在战斗侧）。
    ///  · 「准备步骤触发」＝`OnTurnStarted`（回合开始广播，覆盖"准备步骤/开始步骤"）。
    ///    卡文没有「强制」⇒ `Forced = false`（玩家可在触发排序窗放弃）。
    ///  · 条件「敌方手牌 ≤3」＝既有谓词 `OpponentHandLe3`（敌我按触发控制者，手牌数量在结算时实时求值）。
    ///  · 动作「转变」＝`TransformCard{"自身"}` ⇒ 翻回正面 WM026。
    /// </summary>
    public static class ZHWM026_guniweier_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("ZHWM026_guniweier", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 灵体
            var spirit = new EffectData
            {
                EffectId = "ZHWM026_1_Spirit",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "灵体",
                FaqNote = "灵体角色只能被灵体角色阻挡（规则书「灵体」词条）。",
            };
            data.EffectDataList.Add(spirit);

            // ② 准备步骤触发：敌方手牌 ≤3 ⇒ 转变
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "ZHWM026_2_PrepTransformIfOpponentHandLe3",
                CardText = "准备步骤触发：若有敌方玩家的手牌数量少于或等于三张，转变。",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AreaZone,
                Forced = false,                              // 卡文无「强制」
                Condition = new EffectCondition { Predicate = "OpponentHandLe3" },
                RequireSourceVersionUnchanged = true,       // 旧背面能力只转变发动时的这张背面
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.TransformCard,
                        Args = new Array<string> { "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "每个准备步骤开始时检查：若任一敌方玩家手牌 ≤3，可转变为正面 WM026。",
            });
        }
    }
}
