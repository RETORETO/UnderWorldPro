using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM025 安哥拉·曼纽（角色）。
    ///
    /// 卡文：
    ///   领袖
    ///   【隐秘】屏障
    ///   触发：当你赢得隐秘对抗时，在每个有本方吸血鬼角色的地区上放置一个本方势力标志。
    ///   持续：所有本方吸血鬼角色的现身费用减少X，X等于本方秘社上【隐秘】的数量。
    ///
    /// 本文件承载四条：
    ///  · WM025-3「在每个有本方吸血鬼角色的地区上放置一个本方势力标志」＝`PlaceToken` 的
    ///    **集合落点** `Args[3]="本方角色所在地区"` ＋ `Args[4]="吸血鬼"`（2026-11-17 批K 新增，
    ///    按"逐地区各放一次"执行；空集合＝零次，不回落成来源地区）。
    ///  · WM025-4「所有本方吸血鬼现身费用减少 X，X＝本方秘社【隐秘】数」＝
    ///    `ContinuousCostMod{AmountExpr="计数:秘社标志:隐秘:自己", Filter="子类别:吸血鬼",
    ///    CostScope="现身", PerTurn=false}`——**动态**改费（查询时实时求值），
    ///    与 JC033 的定值版共用同一条"现身"付费通道；`PerTurn` 必须 false（动态路径只服务整回合口径）。
    /// </summary>
    public static class WM025_angelamanniu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM025_angelamanniu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 领袖
            var e1 = KeywordEffects.Leader();
            e1.EffectId = "WM025_1_Leader";
            e1.CardText = "领袖";
            data.EffectDataList.Add(e1);

            // ② 【隐秘】屏障
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM025_2_BarrierIfSecret",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】屏障",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【隐秘】屏障",
                FaqNote = "本方秘社有【隐秘】标志时不能被敌方卡牌或能力指定为目标。",
            });

            // ③ 触发：当你赢得隐秘对抗时，在每个有本方吸血鬼角色的地区上放置一个本方势力标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM025_3_PowerMarkPerVampireArea",
                CardText = "触发：当你赢得隐秘对抗时，在每个有本方吸血鬼角色的地区上放置一个本方势力标志。",
                Timing = EffectTiming.OnSecretDuelWon,   // 平手不广播；「本次」由参与者列表锁定
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        // Args[3]＝集合落点（每个有本方吸血鬼角色的地区各放一次）；
                        // Args[4]＝子类别过滤，判定口径与 `计数:区域:争夺区:角色:自己:吸血鬼` 逐字一致。
                        Args = new Array<string> { "势力标志", "1", "", "本方角色所在地区", "吸血鬼" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢得隐秘对抗（平手不算）后，本方吸血鬼角色所在的**每个**地区各放 1 枚本方势力标志；"
                        + "一个吸血鬼都没有时什么都不放（不是回落到本卡所在地区）。",
            });

            // ③ 持续：所有本方吸血鬼角色的现身费用减少 X，X＝本方秘社上【隐秘】的数量
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM025_4_VampireRevealCostMinusSecretMarks",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "本方吸血鬼角色的现身费用减少 X（X＝本方秘社【隐秘】数）",
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    // 动态减费：查询现身费用时按**当下**秘社【隐秘】数实时求值（不登记定值）
                    AmountExpr = "计数:秘社标志:隐秘:自己",
                    Filter = "子类别:吸血鬼",   // 「所有本方**吸血鬼**角色」；本方由"现身通道"本身保证
                    CostScope = "现身",         // 只减付费翻面（现身），不影响打出
                    PerTurn = false,            // 动态路径只服务"整回合、不限张数"
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：所有本方吸血鬼角色的现身费用减少X，X等于本方秘社上【隐秘】的数量。",
                FaqNote = "本方秘社【隐秘】标志每有 1 个，本方吸血鬼角色的付费翻面费用 -1；标志增减即时生效，"
                        + "减免后仍需支付至少 0 点。不影响正常打出。",
            });
        }
    }
}
