using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ054 阿塔玛斯奉献仪式 效果（事务卡 / 仪式·死亡，费用 2，颜色 黑，领域 死）。
    /// 卡文：**快速行动：目标玩家牺牲一个角色。**
    ///
    /// 实现（零新原语）：
    ///  · 「快速行动」＝`OnSorceryCast` ＋ `PlayTiming.Response`（有优先权即可打出，含响应窗口）；
    ///  · 「**目标玩家**」＝`Target{Kind=Player, NeedsSelection=true}`（玩家选一位玩家，
    ///    通常是对手，但卡文没限定"敌方" ⇒ 不擅自加 `Enemy` 限制）；
    ///  · 「牺牲一个角色」＝`SacrificeChoice{"角色","目标玩家","任意"}`：
    ///    由**被指定的那位玩家自己**选一个他的角色（口径 A11/A12），无候选则跳过（什么都不付出）；
    ///    牺牲＝死亡，照常触发死亡时机（`ResolveDeath(Sacrifice)`）。
    ///
    /// ⚠ 与 `BribeOrSacrifice`（JC128 替罪羊）的区别：那条带"否则…"的二选一分支与标志门槛，
    /// 本条只有单一路径，别混用。
    /// </summary>
    public static class JZ054_atamasifengxianyishi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ054_atamasifengxianyishi", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Player),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ054_1_TargetPlayerSacrificesCharacter",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.SacrificeChoice,
                        // [种类, 谁, 地区]
                        Args = new Array<string> { "角色", "目标玩家", "任意" },
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动：目标玩家牺牲一个角色。",
                FaqNote = "由被指定的玩家**自己**选择牺牲哪个角色；他没有角色时什么都不付出（效果不报错）。",
            });
        }
    }
}
