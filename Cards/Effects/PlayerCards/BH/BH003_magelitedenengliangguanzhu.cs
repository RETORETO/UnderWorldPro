using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH003 玛格丽特的能量灌注（事务 / 法术·元素 / 帷幕守望 / 费用 2 / 蓝忠诚 1 / 隐秘 +3）。
    ///
    /// 卡文：**隐秘：+3　快速行动：目标角色获得［黑刀］［黑刀］或+2防御力直到回合结束。**
    ///
    /// 落地十问要点：
    ///  · 「隐秘：+3」已落 `.tres` 的 `SecretValue = 3`，不另建效果段；
    ///  · 「快速行动」＝ `OnSorceryCast` ＋ `PlayTiming.Response`（响应档，不设 `LimitToActionPhaseOnly`）；
    ///  · 「［黑刀］［黑刀］或+2防御力」＝ `Modes` 二选一（打出付费前选定、入堆叠后不可更改）：
    ///      - 模式 1：`Gain{"黑刀", "2", "目标"}` —— `EffectEngine.ApplyGain` 对图标名自动走
    ///        `IconToAttribute("黑刀") == "战斗"`，**单动作同步写入 `Icon:黑刀 ×2` 与 `Attribute:战斗 ×2`**
    ///        并随 `Duration = "直到回合结束"` 登记双通道时效项，严禁再额外写一条 `Gain{"战斗","2"}` 以免双算；
    ///      - 模式 2：`Gain{"防御", "2", "目标"}` —— 走 `Attribute:防御` 通道，回合结束自动撤销；
    ///  · 目标「目标角色」未写「其他」/「本方」/「本地区」⇒ 全场任意角色，`CanTargetSelf = true`（十问 §4.0/§4.4）。
    /// </summary>
    public static class BH003_magelitedenengliangguanzhu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH003_magelitedenengliangguanzhu", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH003_1_QuickBladesOrDefense",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "目标角色获得［黑刀］［黑刀］直到回合结束",
                        CardText = "目标角色获得［黑刀］［黑刀］直到回合结束。",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            NeedsSelection = true,
                            CanTargetSelf = true,
                        },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.Gain,
                                Args = new Array<string> { "黑刀", "2", "目标" },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "目标角色获得+2防御力直到回合结束",
                        CardText = "目标角色获得+2防御力直到回合结束。",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            NeedsSelection = true,
                            CanTargetSelf = true,
                        },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.Gain,
                                Args = new Array<string> { "防御", "2", "目标" },
                            },
                        },
                    },
                },
                Duration = "直到回合结束",
                CardText = "快速行动：目标角色获得［黑刀］［黑刀］或+2防御力直到回合结束。",
                FaqNote = "打出并付费前选定模式（获得两个［黑刀］或+2防御力），入堆叠后不可更改；效果持续至回合结束自动还原。",
            });
        }
    }
}
