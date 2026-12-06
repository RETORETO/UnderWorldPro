using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ012 贴心旅伴 效果（角色 / 仙灵，费用 1，颜色 绿，领域 心灵，战力 1）。
    /// 卡文：**灵体 触发：当贴心旅伴进入一个地区时，在该地区的另一个目标角色上放置一个［黑刀］能力图标标志。**
    ///
    /// 实现（零新原语）：
    ///  · 「灵体」＝`Continuous` 授予 `Keyword=灵体`（与 LC007 同构；完整规则语义仍属 D 档）；
    ///  · 「进入一个地区时」＝`EnterTrigger`，并通过 `ObserveCrossAreaMove` 接收本卡移入新区的事件；
    ///  · 「该地区的另一个目标角色」＝`Target{Kind=Character, IsLocalZone=true, CanTargetSelf=false}`：
    ///    `IsLocalZone` 把候选收窄到进入的地区，`CanTargetSelf=false` 表达"**另一个**"；
    ///  · 「放置一个［黑刀］能力图标标志」＝`PlaceCounter{［黑刀］, 1, 目标}`——卡文用"标志"，
    ///    故是**卡上的指示物**（`CardInstance.Counters`），不是 `Gain` 授予图标属性。
    /// </summary>
    public static class JZ012_tiexinlvban_Effects
    {
        /// <summary>
        /// ［黑刀］能力图标标志在 `CardInstance.Counters` 里的**键名**。
        ///
        /// ⚠ **必须是不带方括号的图标名 `黑刀`**（不是卡面写法 `［黑刀］`）。理由：图标标志的唯一
        /// 折算入口是 `CardInstance.IconMarkToAttribute`（键＝`黑刀/黑眼/黑星/白眼/白刀/白星`），
        /// 它把标志折进 `CurrentStrength` 等当前属性、并计入 `IconCountRule.CountOnCard`。
        /// 写成 `［黑刀］` ⇒ 字典里多一个没人认的键：**标志确实放上去了（UI 能看到），但属性一点没加**
        /// （2026-11-22 用户实测报障："放置指示物没有让角色真的增加属性"）。
        /// 同类正确写法见 WM063《黑石》：`PlaceCounter{"黑刀","1","目标"}`。
        /// 守门：`CounterMarkNamingTests`（扫全部卡包，`［X］` 且 X 为合法图标名 ⇒ 红）。
        /// </summary>
        public const string BlackBladeMarker = "黑刀";

        public static void Register()
            => CardEffectFactory.Register("JZ012_tiexinlvban", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ012_1_LingTi",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                Duration = "常驻",
                CardText = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ012_2_PlaceBlackBladeOnOtherInLocal",
                Timing = EffectTiming.EnterTrigger,
                ObserveCrossAreaMove = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    IsLocalZone = true,          // "该地区"＝本卡进场落点
                    CanTargetSelf = false,       // "**另一个**角色"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { BlackBladeMarker, "1", "目标" },
                    },
                },
                Duration = "瞬时",
                CardText = "触发：当贴心旅伴进入一个地区时，在该地区的另一个目标角色上放置一个［黑刀］能力图标标志。",
                FaqNote = "目标必须与本卡**同地区**且不是本卡自己；本地区除本卡外没有角色时触发不收集（无合法目标）。",
            });
        }
    }
}
