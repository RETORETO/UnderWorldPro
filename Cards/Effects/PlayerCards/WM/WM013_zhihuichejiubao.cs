using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM013 指挥车“鹫堡”（角色 / 载具 / 费用 2 / 防御 2 / 子卡名：**“猛禽”战术小组**）。
    ///
    /// 卡文：
    ///   公开
    ///   持续：每个回合中你所打出或付费现身的第一张副名为“猛禽”战术小组的牌，其所需费用减少2。
    ///   行动，横置：将指挥车“鹫堡”和本地区的另一个本方角色移动到一个相邻地区上。
    ///
    /// 落地：
    ///  · ①「公开」＝无条件 `KeywordEffects.Public()`（手牌期即公开，不可被秘密派遣）。
    ///  · ③「行动，横置」＝`CharacterActivated` ＋ `ActivateWindow="行动"` ＋ `ActivateCondition="横置本角色"`；
    ///    卡文**没有费用数字** ⇒ `Cost = 0`（与「行动2」区分）。
    ///    - 「移动到一个**相邻**地区」＝`NeedsAreaTarget = true` ＋ `AreaTargetAdjacentOnly = true`
    ///      （地区是线性槽位，相邻＝槽位 ±1 且**不含**本地区；DQ018 口径）；
    ///    - 「将**本卡**和本地区的另一个本方角色移动」＝两条 `Move`（`Args[0]`＝`"自身"` / `"目标"`），
    ///      两条都落到本次结算的 `targetAreaId`（先移本卡不会改变已选定的落点）；
    ///    - 「**另一个**」⇒ `CanTargetSelf = false`；「**本地区**的」⇒ `TargetRestriction.LocalZone`；
    ///      「本方」⇒ `TargetRestriction.Friendly`。
    ///  · ② 已落地（2026-11-28·D02）：`ContinuousCostMod{Amount=2, Filter="副名:“猛禽”战术小组",
    ///    CostScope="打出,现身", PerTurn=true}`——一条登记同时覆盖两条付费通道，共用"每回合第一张"额度。
    ///    副名筛选是**本轮新增**的 `CostModFilter` 前缀。
    /// </summary>
    public static class WM013_zhihuichejiubao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM013_zhihuichejiubao", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开（无条件前缀）
            var pub = KeywordEffects.Public();
            pub.EffectId = "WM013_1_Public";
            pub.CardText = "公开";
            pub.FaqNote = "卡面前缀「公开」无任何前提：本卡在**手牌**里即为公开信息（不可被秘密派遣）。";
            data.EffectDataList.Add(pub);

            // ② 持续：每个回合你所打出或付费现身的第一张「副名＝“猛禽”战术小组」的牌，费用 -2
            //
            // 【2026-11-28·D02 接入】旧注释说"两条付费通道无法共用一份每回合额度"——**该结论已过期**：
            // `ScopeMatchesChannel` 支持 `CostScope="打出,现身"`（逗号＝任一通道命中），登记项只有**一条**
            // （`_timedModStack` 里一个 `ConsumedTurn`）⇒ 打出与付费现身**共用**同一份"每回合一次"额度，
            // 不会各减一次。副名筛选本轮补进 `CostModFilter`（`副名:` 前缀，整串相等）。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM013_2_FirstRaptorCostMinusTwoPerTurn",
                CardText = "持续：每个回合中你所打出或付费现身的第一张副名为“猛禽”战术小组的牌，其所需费用减少2。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    Amount = 2,                    // 正值＝减费（实际费用 = 印刷费用 - mod）
                    Filter = "副名:“猛禽”战术小组",   // 副名整串相等（含中文引号，与 .tres 逐字一致）
                    CostScope = "打出,现身",         // 两条付费通道**共用**一条登记 ⇒ 共用一份额度
                    PerTurn = true,                // 每回合可再生的一次性（用掉后下回合自动恢复）
                },
                ContinuousEffect = "每回合第一张副名为“猛禽”战术小组的牌费用 -2",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "「打出或付费现身」是**同一份**每回合额度：本回合用打出用掉后，现身不再减；反之亦然。" +
                          "额度在回合开始时恢复；来源离场即整条失效。",
            });

            // ③ 行动，横置：本卡 + 本地区另一个本方角色 → 同一个相邻地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM013_3_MoveSelfAndAllyToAdjacent",
                ContinueWithoutLostTarget = true,
                CardText = "行动，横置：将指挥车“鹫堡”和本地区的另一个本方角色移动到一个相邻地区上。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 0,                       // 卡文无数字费用；代价＝横置自身
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                NeedsAreaTarget = true,         // 「移动到一个相邻地区」⇒ 另选一个地区作落点
                AreaTargetAdjacentOnly = true,  // 「**相邻**」：槽位 ±1，不含本地区
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = false,
                    IsLocalZone = true,      // 「另一个…角色」
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly,   // 本方
                        TargetRestriction.LocalZone,  // 本地区
                    },
                },
                Actions = new Array<EffectAction>
                {
                    // 落点＝本次结算的 `targetAreaId`（相邻地区）
                    new EffectAction
                    {
                        Verb = ActionVerb.Move,
                        Args = new Array<string> { "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                    new EffectAction { Verb = ActionVerb.Move, Args = new Array<string> { "目标" } },
                },
                Duration = "瞬时",
                FaqNote = "只能移到**相邻**地区（不能原地）；本卡与目标角色各自移动一次，两条移动落点相同。"
                        + "目标必须是**本地区**的**另一个**本方角色（不能选本卡自己）。",
            });
        }
    }
}
