using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ040 蚀刻头骨 效果（附属，`Cost = 4`，法器）。
    /// 卡文：**结附于目标地区** 行动，牺牲蚀刻头骨：在目标角色或附属上放置一个时间标志，
    ///       然后**若该地区有四个或更多时间标志**，则毁灭该地区。
    ///
    /// · 结附目标 ＝ `TargetRule.Make(TargetKind.Area)`（"结附于目标地区"）；
    /// · 激活 ＝ `AttachmentActivated` + `ActivateWindow="行动"` + `ActivateCondition="牺牲本卡"`
    ///   （"牺牲蚀刻头骨"＝入堆叠**之前**牺牲本附属，与 XQ007 圣水同款）；卡文无"行动N"⇒ 不收费用；
    /// · 目标 ＝ "目标角色**或**附属"：`Kind=Character` + `KindAlt=Attachment`（大类 OR 只能用 `KindAlt`）；
    /// · 动作① ＝ `PlaceCounter{"时间标志","1","目标"}`；
    /// · 动作② ＝ "**然后若**该地区有四个或更多时间标志，则毁灭该地区"：
    ///   「然后」＝`ThenDependent`（唯一的传导通道），「若…」＝**动作级** `RequirePredicate`
    ///   （`ThenDependent` 的语义是"前一段失败则整段跳过"，与条件不满足不是同一件事）；
    ///   「**该地区**」＝**目标卡所在地区**（不是来源所在地区——头骨结附在 A 地区，
    ///   却可能给 B 地区的角色放标志，此时要判/毁的是 B）⇒ 谓词 `目标所在地区标志至少`，
    ///   落点 `DestroyArea{"目标所在地区"}`，两条共用 `AreaUidOfTarget`（同一实现，口径不分叉）；
    ///   `RequireParam = "时间标志,4"`（含刚放下的那一个）。
    /// ⚠ 未写"耗时顺序"上的额外假设：标志放完立即判数，因此第 4 个标志落地的**当次**就会毁灭地区。
    /// </summary>
    public static class JZ040_shiketougu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ040_shiketougu", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附目标＝任意地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea",
                CardText = "结附于目标地区 行动，牺牲蚀刻头骨：在目标角色或附属上放置一个时间标志，" +
                           "然后若该地区有四个或更多时间标志，则毁灭该地区。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "牺牲本卡",        // "牺牲蚀刻头骨"＝牺牲本附属（入堆叠前付）
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,   // "角色**或**附属"
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "时间标志", "1", "目标" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.DestroyArea,
                        Args = new Array<string> { "目标所在地区" },   // 「该地区」＝目标卡所在地区
                        ThenDependent = true,                        // 卡文"然后"
                        RequirePredicate = "目标所在地区标志至少",     // 卡文"若该地区有四个或更多时间标志"
                        RequireParam = "时间标志,4",
                    },
                },
                Duration = "瞬时",
                FaqNote = "牺牲本卡发动（不收费用）；给目标角色或附属放 1 个时间标志后，" +
                          "**该目标所在地区**上若有 4 个或更多时间标志则毁灭该地区（含刚放下的这一个）。",
            });
        }
    }
}
