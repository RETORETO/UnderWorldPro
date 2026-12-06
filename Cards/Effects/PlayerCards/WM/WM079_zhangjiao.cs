using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM079 张角（角色 / 病毒·互联网 / 费用 3 / 副名「天公将军.BETA」）。
    ///
    /// 卡文：
    ///   混乱 准备步骤
    ///   触发：从你的牌库中寻找一张名为无知路人的角色牌，将该角色放置于目标地区，然后洗牌。
    ///   持续：若任一地区上有名为无知路人的本方角色，张角参与该地区的势力对抗。
    ///
    /// 落地三条：
    ///  · 「混乱」＝`KeywordEffects.Confusion()`（进入地区时随机落点，`ConfusionEntryRule` 消费）；
    ///  · 「准备步骤」只是**下一行触发的时机前缀**，本作惯例＝`OnTurnStarted`（先例 JC055／CQ034：
    ///    卡文没有「你的」⇒ 每个准备步骤都收集，不额外加"本方回合"限制）；
    ///  · 「参与该地区的势力对抗」＝新字段 `EffectData.CrossAreaPowerFilter`：张角**不在**那个地区，
    ///    但只要那个地区有**本方正面角色**命中筛选（`名称:无知路人;类别:角色`），它的势力值就计进
    ///    该地区的势力合计。消费点＝`EffectEngine.CrossAreaPowerContribution` →
    ///    `AreaStatsCalculator.SumPlayerValue(Power)`／`GetAreaStats`（显示与结算同源）。
    ///    张角已在该地区时**不再加**（逐卡求和已计入，避免双计）。
    /// </summary>
    public static class WM079_zhangjiao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM079_zhangjiao", Build);

        private const string PasserbyFilter = "类别:角色;名称:无知路人";

        private static void Build(PlayerCardData data)
        {
            // ① 混乱
            var confusion = KeywordEffects.Confusion();
            confusion.EffectId = "WM079_1_Confusion";
            confusion.CardText = "混乱";
            confusion.FaqNote = "进入地区（打出/暗藏派遣/现身/效果置入）时由 `ConfusionEntryRule` 随机决定落点。";
            data.EffectDataList.Add(confusion);

            // ② 准备步骤触发：检索「无知路人」角色牌 → 目标地区 → 洗牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM079_2_PrepareSearchUnknownPasserby",
                CardText = "准备步骤触发：从你的牌库中寻找一张名为无知路人的角色牌，将该角色放置于目标地区，然后洗牌。",
                Timing = EffectTiming.OnTurnStarted,   // 准备步骤（先例 JC055／CQ034）
                Scope = ZoneScope.AreaZone,            // 本卡须在场上（争夺区）
                Forced = false,                        // 卡文无「强制」⇒ 排序窗可放弃（规则书 8.3.3）
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // Args：[筛选, 去向(进场), 附加, 范围(整库)]
                        // 去向「进场」的落点＝本次结算的**目标地区**（`ResolveSearchArea` 优先取 targetAreaId）。
                        Args = new Array<string> { PasserbyFilter, "进场", "", "牌库" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "检索一律强制、找不到也洗牌（A53 口径）；「目标地区」由发动者在结算时选择。"
                        + "卡文没有「你的准备步骤」⇒ 每个准备步骤都会收集（与 JC055／CQ034 同口径）。",
            });

            // ③ 持续：任一地区有本方「无知路人」⇒ 张角参与该地区的势力对抗
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM079_3_JoinPowerContestWherePasserby",
                CardText = "持续：若任一地区上有名为无知路人的本方角色，张角参与该地区的势力对抗。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "任一地区有本方『无知路人』角色 ⇒ 本卡参与该地区的势力对抗",
                CrossAreaPowerFilter = PasserbyFilter,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只加**势力**对抗（调查/战斗没有这条卡文）；张角自己横置或在该地区时都不额外加。"
                        + "「本方角色」按控制者判，暗藏者不算（卡文指正面在场的角色）。",
            });
        }
    }
}
