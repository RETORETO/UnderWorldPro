using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM048 凛冬之风·英迪拉（角色 / 人类·法师 / 易形者正面 / 费用 2 / 防御1）。
    ///
    /// 卡文：【隐秘】声望　快速行动1：转变。
    ///
    /// 落地十问要点：
    ///  · 「【隐秘】声望」＝**有条件**授予（先例 CQ020/CQ025/WM016）：本方秘社有【隐秘】标志时才有「声望」。
    ///  · 「快速行动1」＝`CharacterActivated` ＋ `ActivateWindow="快速"` ＋ `Cost = 1`
    ///    （不限行动阶段、有优先权即可发动，含响应窗口）；**不横置**（卡文没有"横置"）。
    ///  · 「转变」＝`TransformCard{"自身"}`：同一实例变为背面 `ZHWM048`，卡上标志/结附关系保留。
    /// </summary>
    public static class WM048_lindongzhifengyingdila_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM048_lindongzhifengyingdila", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】声望
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM048_1_StealthRenown",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】声望",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【隐秘】声望",
                FaqNote = "本方秘社上有【隐秘】标志时，本角色具有「声望」（战斗对抗结束后另一方…见规则书）。",
            });

            // ② 快速行动1：转变
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM048_2_QuickTransform",
                RequireSourceVersionUnchanged = true,
                CardText = "快速行动1：转变。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                Cost = 1,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.TransformCard,
                        Args = new Array<string> { "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付1（不横置）：本卡转变为背面 ZHWM048（同一实例，标志与结附关系保留）。",
            });
        }
    }
}
