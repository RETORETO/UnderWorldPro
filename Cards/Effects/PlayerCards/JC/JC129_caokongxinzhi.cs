using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC129 操控心智 效果（事务卡，法术/心灵）。
    /// 卡文：行动：你获得目标敌方角色的控制权直到回合结束。
    ///
    /// 实现（P3：控制权转移原语 + 到期归还调度）：
    ///  · 目标 ＝ `Character` + `Enemy`（目标**敌方**角色）；
    ///  · 动作 ＝ 新动词 `GainControl{自身/目标, 直到回合结束}`：
    ///    只改**控制者**（`ControllerId`，`OwnerId` 不变，与引擎内"夺控"口径一致），
    ///    经 `ZoneManager.ChangeController` 统一出口（不变版，仍重算光环和前提并刷新界面）；
    ///  · **直到回合结束** ＝ 登记时效项（`TimedMod{Kind="Control", PlayerId=原控制者}`），
    ///    回合结束由 `ExpireTurnEndEffects` **归还**给原控制者（卡已离场则安全跳过）。
    /// </summary>
    public static class JC129_caokongxinzhi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC129_caokongxinzhi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC129_1_GainControlUntilEndOfTurn",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,     // 卡文"行动："（行动阶段打出）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.GainControl, Args = new Array<string> { "目标", "直到回合结束" } },
                },
                Duration = "直到回合结束",
                FaqNote = "获得目标敌方角色的控制权，直到回合结束。已有其它夺控仍生效时，回合结束只撤本效果。"
                        + "\n【⑥-2 清单①：锁了谁】锁定目标角色的版本号；翻面等真正变版才失去旧目标。"
                        + "单纯夺控不变版，仍按下方敌我限制复检。"
                        + "\n【⑥-2 清单②：合法性中途变了怎么办】结算前复检『仍是敌方角色』（`TargetValidity`：敌我）；"
                        + "不满足 ⇒ `Illegal` 不结算。**获得屏障不刷版本号**，故屏障本身不作废本次夺控"
                        + "（屏障只影响『能不能被敌方卡牌指定为目标』的候选侧）。",
            });
        }
    }
}
