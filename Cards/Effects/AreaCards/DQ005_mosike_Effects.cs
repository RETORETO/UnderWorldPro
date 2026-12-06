using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ005 莫斯科 —— 地区卡"赢取触发"效果（赢取流程第5步，赢取者可选是否发动）。
    ///
    /// 卡文（赢取触发）：由赢取莫斯科的玩家开始，每位玩家各牺牲一个角色，然后抓等同于他所牺牲的
    /// 角色的**防御力数值**的牌。
    ///
    /// 实现：赢取者选择发动后，逐条结算 EffectDataList。本卡仅一条效果：
    ///  · 动作 `SacrificeChoice{"角色","每位玩家","任意","抓防御力"}` ⇒ 双方各自牺牲一个角色，
    ///    且每位玩家牺牲落地后**立刻抓 = 该角色（牺牲前）的实例防御**（`CurrentDefense`）张牌；
    ///  · 顺序由 EffectEngine.ResolveSacrificeChoice 控制：来源为地区卡时以
    ///    `source.ControllerId`（＝赢取者）为先手（先选者后选者可见）。
    /// </summary>
    /// </summary>
    public static class DQ005_mosike_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ005_mosike", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ005_A_WinTriggerSacrifice",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    MassMode = MassMode.Single,     // 牺牲由动作内部按"每位玩家"逐个处理
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        // Args[3]="抓防御力" ⇒ 每位玩家在**自己**牺牲落地后，抓 = 该角色（牺牲前）**实例防御** 张。
                        Verb = ActionVerb.SacrificeChoice,
                        Args = new Array<string> { "角色", "每位玩家", "任意", "抓防御力" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取莫斯科：每位玩家各牺牲一个角色（赢取者先选），然后抓等同于他所牺牲的角色的防御力数值的牌。",
            });
        }
    }
}
