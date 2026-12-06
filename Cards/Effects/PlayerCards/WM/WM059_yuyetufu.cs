using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM059 雨夜屠夫（角色）。
    ///
    /// 卡文：
    ///   杀伤1
    ///   触发：当雨夜屠夫**进入一个地区**时，消灭位于**该地区**，且印刷费用小于或等于1的目标敌方角色。
    ///
    /// 落地十问要点：
    ///  · 「进入一个地区」＝ `Timing=OnMove`（换区即触发，含从任何区域进入争夺区），
    ///    并必须写 `EventCardMustBeSelf=true` —— 不写的话**任何**卡换区都会引爆本卡的触发。
    ///  · 「位于**该地区**」：来源卡此刻就在刚进入的地区 ⇒ `IsLocalZone`。
    ///    不要写成"目标地区"（那是本次结算的 `targetAreaId`，与"进入的那个地区"是两回事）。
    ///  · 「印刷费用 ≤1」＝ `TargetRestriction.CostAtMost`（读模板费用，不是当前减免后的费用）。
    ///  · 「杀伤1」＝ `KeywordEffects.Kill(1)`（参与对抗且未横置才生效，引擎内判）。
    /// </summary>
    public static class WM059_yuyetufu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM059_yuyetufu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 杀伤1
            var kill = KeywordEffects.Kill(1);
            kill.EffectId = "WM059_1_Kill1";
            data.EffectDataList.Add(kill);

            // ② 进入地区触发：消灭该地区印刷费用≤1的敌方角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM059_2_EnterAreaDestroyCheapEnemy",
                Timing = EffectTiming.EnterTrigger,
                ObserveCrossAreaMove = true,
                EventCardMustBeSelf = true,        // 「当**雨夜屠夫**进入…」（不写则全场换区都触发）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    IsLocalZone = true,            // 「位于该地区」
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Enemy,
                        TargetRestriction.CostAtMost,
                    },
                    Param = "1",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy },
                },
                Duration = "瞬时",
                FaqNote = "本卡进入一个地区时，消灭该地区中印刷费用 ≤1 的一个敌方角色（没有合法目标就不触发）。",
            });
        }
    }
}
