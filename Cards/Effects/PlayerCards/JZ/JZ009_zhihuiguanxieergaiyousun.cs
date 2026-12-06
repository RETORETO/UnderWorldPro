using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ009_zhihuiguanxieergaiyousun_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ009_zhihuiguanxieergaiyousun", Build);

        private static void Build(PlayerCardData data)
        {
            var leader = KeywordEffects.Leader();
            leader.EffectId = "JZ009_1_Leader";
            data.EffectDataList.Add(leader);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ009_2_RecruitRaptor",
                CardText = "行动X：从你的牌库中寻找一张副名为“猛禽”战术小组，且印刷费用为X的角色牌，将其正面置于本地区，然后洗牌。该能力每回合只能发动一次。",
                Timing = EffectTiming.CharacterActivated, ActivateWindow = "行动", MaxUsesPerTurn = 1,
                VariableManaCost = true, ValueExpr = "代价数量", AllowZeroValue = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                // ⚠ **不写 `RequireSourceVersionUnchanged`**（用户 2026-11-22 口径："每回合只能进行一次
                // 需要参考 XQ005（用户原话写「XQ05」），角色版本号更新可以再次使用"）。
                //  · "每回合一次"由 `MaxUsesPerTurn = 1` 承担（与 XQ005 同款）；
                //  · "版本号更新可再次使用"由 `CardInstance.BumpVersion()` 自动兑现——它在自增
                //    `VersionId` 的同时调 `ResetAbilityUsesThisTurn()`（翻面/离场/换区都会走到）；
                //  · 而 `RequireSourceVersionUnchanged = true` 的语义恰恰相反：**结算时若版本号变了就跳过**。
                //    两句话叠在一起会出现"翻面后按钮亮着、点下去却什么都不结算（费用已付）"——
                //    用户看到的"版本号更新后用不了"正是这条标记，不是次数计数。
                //  · 本能力的目标是 `None`（检索，不取目标卡），没有"目标身份是否还是同一张"的问题
                //    ⇒ 这条保护本来就不该挂（XQ005 也没挂）。
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search,
                        Args = new Array<string> { "类别:角色;副名:“猛禽”战术小组;费用=$X", "进场" } },
                },
            });
        }
    }
}
