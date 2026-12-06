using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH030 引咎辞职（事务 / 策略 / 国家机构 / 费用 1 / 绿忠诚 1 / 隐秘 +2）。
    ///
    /// 卡文：**隐秘：+2　快速行动：目标敌方玩家选择一个其所操控的角色，令该角色潜伏。你获得1【名誉点】。**
    ///
    /// 落地要点：
    ///  · 「隐秘：+2」已在 `.tres` 的 `SecretValue = 2` 表达；
    ///  · 「快速行动」＝ `OnSorceryCast` ＋ `PlayTiming.Response`；
    ///  · 「目标敌方玩家」＝ `TargetKind.Player` ＋ `TargetRestriction.Enemy`（卡级 `TargetRules` 与效果 `Target` 双声明）；
    ///  · 动作 1：`EachPlayerPick{ "争夺区", "类别:角色;朝向:正面", "必须", "潜伏", "任意", "", "目标玩家" }`
    ///    ——由锁定的目标敌方玩家从其操控的正面角色中选 1 个令其潜伏（绕过屏障；若无角色则跳过）；
    ///  · 动作 2：`PlaceCounter{ EffectEngine.RenownMarker, "1", "己方秘社" }`
    ///    ——独立第二句（不标 `ThenDependent`），即便目标敌方玩家无角色可潜伏，你仍照常获得 1 点【名誉点】。
    /// </summary>
    public static class BH030_yinjiucizhi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH030_yinjiucizhi", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Player, TargetRestriction.Enemy),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH030_2_QuickEnemyLatentAndGainRenown",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.EachPlayerPick,
                        Args = new Array<string>
                        {
                            "争夺区",
                            "类别:角色;朝向:正面",
                            "必须",
                            "潜伏",
                            "任意",
                            "",
                            "目标玩家",
                        },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { EffectEngine.RenownMarker, "1", "己方秘社" },
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动：目标敌方玩家选择一个其所操控的角色，令该角色潜伏。你获得1【名誉点】。",
                FaqNote = "只可指定敌方玩家为目标；由该敌方玩家自行挑选 1 个其操控的正面角色潜伏（无角色时跳过），然后你独立获得 1 点名誉点。",
            });
        }
    }
}
