using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ011 伊丽莎白，"知更鸟" 效果（角色，费用 3，人类/猎手，战力1 防御1）。
    /// 卡文：**撤回 杀伤1** 触发：当伊丽莎白，"知更鸟"**进入一个地区**时，**你可以**将其横置，
    ///       **若你如此做**，消灭位于本地区，且**防御力大于或等于3**的目标角色。
    ///
    /// 实现（与 JC087 格鲁尼的走私客同一套"可选 → 若你如此做"范式）：
    ///  · **撤回 / 杀伤1** ＝ `KeywordEffects.Withdraw()` + `KeywordEffects.Kill(1)`（卡面词条必须由卡脚本登记，
    ///    `.tres` 只放文本不参与装配——JC061 曾因漏登记机动而"效果不触发"）。
    ///  · **触发＝`OnMove`**（"进入一个地区"＝位置变更之后）：`ZoneManager.MoveToArea` 在位置变更后广播，
    ///    **进场（手牌→争夺区）与跨地区移动都覆盖**；`TriggerRegistry` 对 `OnMove` 走"自身语义"
    ///    （只收集事件卡本卡），正好对上卡文"当**伊丽莎白**进入一个地区时"。
    ///  · **"你可以"** ＝ `Forced = false`（触发排序窗里由控制者决定要不要结算）。
    ///  · 动作链：① `Tap{"自身"}`（"将其横置"）→ ② `Destroy`（`ThenDependent = true`，卡文"若你如此做"）。
    ///    口径：横置一个**已经横置**的卡仍算"如此做"（卡文只要求"它是横置状态"，不要求"状态发生变化"），
    ///    故这里不需要"状态未变化就判失败"的额外机制——否则 JC013「横置目标…**然后**消灭其上封印的牌」
    ///    会因目标本就横置而错误跳过从属段。
    ///  · **目标** ＝ 角色 + `IsLocalZone`（"位于**本地区**"）+ `Restrictions = [DefenseAtLeast]`、`Param = "3"`
    ///    （"防御力**大于或等于**3"）。⚠ 读**当前**防御力而非印刷值——卡文没写"印刷防御力"（XQ007 圣水才写）。
    ///    这个限制是本次新增的：此前精筛里完全没有"防御力"维度（`CostAtLeast` 读的是**印刷费用**）。
    /// </summary>
    public static class XQ011_yilishabaizhigengniao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ011_yilishabaizhigengniao", Build);

        private static void Build(PlayerCardData data)
        {
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "XQ011_A_Withdraw";
            data.EffectDataList.Add(withdraw);

            var kill = KeywordEffects.Kill(1);
            kill.EffectId = "XQ011_B_Kill1";
            data.EffectDataList.Add(kill);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ011_1_EnterTapSelfThenDestroyHighDefense",
                Timing = EffectTiming.OnMove,     // "进入一个地区"＝位置变更后（覆盖进场 + 跨地区移动）
                Forced = false,                   // 卡文"你可以"
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    // 【F04·2026-11-13】卡文没写"另一个/其他"⇒ 自身也可以是目标。
                    // 原来靠"印刷防御 1 < 门槛 3"解释"自身永远不合法"，但下面这条限制读的是**当前**防御力
                    // （被"获得+2防御力"抬到 3 时伊丽莎白自己就合格）⇒ 必须在声明层放行，由筛选自然决定。
                    CanTargetSelf = true,
                    IsLocalZone = true,           // "位于本地区"
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.DefenseAtLeast,
                    },
                    Param = "3",                  // "防御力大于或等于3"
                },
                Actions = new Array<EffectAction>
                {
                    // ① "你可以将其横置"——"其"指本卡自身
                    // 【S06·2026-11-14·Q08】本卡身份锁：来源变版后不得横置**新身份**（也不因失败而消灭目标）。
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "自身" }, RequireSourceVersionUnchanged = true },
                    // ② "若你如此做，消灭…"——从属段（①未生效则跳过）
                    new EffectAction { Verb = ActionVerb.Destroy, ThenDependent = true },
                },
                Duration = "瞬时",
                FaqNote = "进入地区时可将自身横置；若如此做，消灭本地区防御力≥3 的目标角色（读当前防御力）。",
            });
        }
    }
}
