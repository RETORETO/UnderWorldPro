using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ068 潜行伏击者 效果（角色 / 人类·宿主，费用 2，战力 1，防御 1）。
    /// 卡文：**隐匿 非资产** 触发：当潜行伏击者在暗藏者状态被敌方玩家检视或消灭时，
    ///       该玩家选择本地区中其所操控的一个角色，潜行伏击者对该角色造成1点创伤。
    ///
    /// 本文件只实现**前缀两行**（JZ068-1/2），零新原语：
    ///  · 「隐匿」＝`KeywordEffects.Stealth()`（`Scope=HandZone`，封"从手牌付费正面打出到争夺区"；
    ///    **仍可**秘密派遣进场的正是这张卡的设计前提）；
    ///  · 「非资产」＝`KeywordEffects.NonAsset()`（不占资产区、不提供资产；`EstablishAsset` 门禁消费）。
    ///
    /// JZ068-3（暗藏者被检视/消灭 → **由该玩家**选本地区其操控的一个角色 → 造成 1 点创伤）本文件未写，
    /// 台账留 ⬜ 待评估：决策窗推给谁有现成口径（`ChoiceSeatRules.RoleOf`），但"被检视"这个事件
    /// （`GameEvent` 里没有 `OnInspected`）与"暗藏者被消灭"（要区分**暗藏者状态**下的消灭）
    /// 两个入口都还没有对应时机。
    /// </summary>
    public static class JZ068_qianxingfujizhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ068_qianxingfujizhe", Build);

        private static void Build(PlayerCardData data)
        {
            var stealth = KeywordEffects.Stealth();
            stealth.EffectId = "JZ068_1_Stealth";
            stealth.CardText = "隐匿";
            data.EffectDataList.Add(stealth);

            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "JZ068_2_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(DamageAfterEnemyAction("JZ068_3_Inspected", EffectTiming.OnInspected));
            data.EffectDataList.Add(DamageAfterEnemyAction("JZ068_4_Destroyed", EffectTiming.OnDestroyed));
        }

        private static EffectData DamageAfterEnemyAction(string id, EffectTiming timing)
            => new EffectData
            {
                EffectId = id, Timing = timing,
                CardText = "触发：当潜行伏击者在暗藏者状态被敌方玩家检视或消灭时，该玩家选择本地区中其所操控的一个角色，潜行伏击者对该角色造成1点创伤。",
                TriggerCovertMode = CovertTriggerMode.CovertOnly,
                EventCardMustBeSelf = true, EventFaceDownOnly = true, EventCausedByEnemy = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.EachPlayerPick, Args = new Array<string>
                        { "争夺区", "类别:角色;朝向:正面", "必须", "创伤:1", "目标地区", "", "触发事件玩家" } },
                },
            };
    }
}
