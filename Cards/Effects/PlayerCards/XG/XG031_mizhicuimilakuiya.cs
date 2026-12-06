using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG031 谜之崔米拉奎亚 效果（角色）。
    /// 卡文：**灵体　混乱　【隐秘】撤回　额外费用：每有一个具有［黑眼］或［白眼］图标的敌方角色，
    ///        打出或翻面谜之崔米拉奎亚所需的费用减少1。　行动，横置：对目标具有［黑眼］或［白眼］
    ///        图标的角色造成1点创伤。**
    ///
    /// 本轮落地 ①②③④⑤：
    ///  ① 灵体（**无条件**——卡文前缀位没有【隐秘】，与 XG011 不同，别照抄那条门控）；
    ///  ② 混乱（`KeywordEffects.Confusion`）；
    ///  ③ 【隐秘】撤回（`KeywordEffects.Withdraw` ＋ `CouncilMark(隐秘,1)`；撤回不声明的 `Scope`
    ///     是刻意的，见该工厂注释：附属/角色各落在自己实际区域）；
    ///  ④ 额外费用（`NP60`）：「每有一个具有［黑眼］或［白眼］图标的敌方角色，打出**或翻面**的费用减1」＝
    ///     `ExtraCost{K=DynamicDiscount, DiscountExpr="计数:角色按图标:黑眼,白眼:敌方"}`。
    ///     ⚠ 卡文写"**或翻面**"，旧 `DynamicDiscount` 在 `instance.IsCovert` 时直接放行不减 ⇒
    ///     本轮补 `AppliesOnCovert=true`（缺省 false，JZ033 那种"只正面打出"的旧卡逐字不变）。
    ///  ⑤ 行动，横置（`NP60` 的另一消费点）：「对目标具有［黑眼］或［白眼］图标的角色造成1点创伤」＝
    ///     `ActivateWindow="行动"` ＋ `ActivateCondition="横置本角色"` ＋
    ///     目标 `Character` ＋ `Restrictions=[HasAbilityIcon]` ＋ `Param="黑眼,白眼"`（并集）＋ `DealDamage{1,创伤}`。
    ///     `HasAbilityIcon` 本轮同步扩容为**通用图标**（读印刷值＋授予账本，六种图标分开折属性），
    ///     故"运行期获得黑眼/白眼"的角色也能被选中。
    /// </summary>
    public static class XG031_mizhicuimilakuiya_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG031_mizhicuimilakuiya", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 灵体（无条件）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG031_1_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "灵体是无条件词条（卡文前缀位没有【隐秘】）。",
            });

            // ② 混乱
            var confusion = KeywordEffects.Confusion();
            confusion.EffectId = "XG031_2_Confusion";
            confusion.CardText = "混乱";
            data.EffectDataList.Add(confusion);

            // ③ 【隐秘】撤回
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "XG031_3_WithdrawIfSecret";
            withdraw.CardText = "【隐秘】撤回";
            withdraw.ContinuousPrereq = "本方秘社有【隐秘】标志";
            withdraw.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Secret,
                Amount = 1,
            };
            withdraw.FaqNote = "秘社上有【隐秘】标志时才撤回（地区被赢取时回手而不是回牌库底）。";
            data.EffectDataList.Add(withdraw);

            // ④ 额外费用：每有一个带［黑眼］或［白眼］的敌方角色，打出或翻面费用 -1（NP60）
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.DynamicDiscount,
                DiscountExpr = "计数:角色按图标:黑眼,白眼:敌方",
                AppliesOnCovert = true,   // 卡文写"打出**或翻面**"（JZ033 只写"正面打出"，故缺省 false）
            };

            // ⑤ 行动，横置：对目标具有［黑眼］或［白眼］图标的角色造成1点创伤
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG031_5_TraumaIconCharacter",
                CardText = "行动，横置：对目标具有［黑眼］或［白眼］图标的角色造成1点创伤。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.HasAbilityIcon },
                    Param = "黑眼,白眼",       // 并集：任一图标即可
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        Args = new Array<string> { "1", "创伤" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "图标按**当前实际**判定（印刷 ＋ 运行期授予），且不看先手图标；" +
                          "伤害类型是**创伤**（「防止伤害」拦不住）。",
            });
        }
    }
}
