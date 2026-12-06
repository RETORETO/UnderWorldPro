using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM049 灯塔看护人（角色 / 人类·学者 / 费用见卡数据 / 分值1 / 唯一）。
    ///
    /// 卡文：唯一　【暴露】公开　1分值　现身强制触发：进行一次隐秘对抗，本次对抗中你获得+1。
    ///       准备步骤触发：若本方秘社上有【隐秘】【隐秘】【隐秘】，将灯塔看护人置入你的计分区。
    ///
    /// 落地十问要点：
    ///  · 「唯一」「1分值」是**卡数据**：`.tres` 里 `IsUnique = true`、`Score = 1`（已核对），
    ///    不写在效果里——`EffectData` 没有分值字段，写进效果会完全失效。
    ///  · 「【暴露】公开」＝本方秘社有【暴露】标志时才获得「公开」（先例 WM041/WM050）。
    ///  · 「本次对抗中你获得+1」＝`SecretDuel{加成|自己||+1}`，随本次对抗一起结束。
    ///  · 「准备步骤触发」＝`OnTurnStarted`；条件 `CouncilMarkAtLeast{隐秘,3}`；卡文无「强制」⇒ 可选。
    ///  · 「置入你的计分区」＝`MoveToZone{"自身","计分区"}`（该卡的分值随卡进计分区计入总分）。
    /// </summary>
    public static class WM049_dengtakanhuren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM049_dengtakanhuren", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】公开
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM049_1_ExposedPublic",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【暴露】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
                ContinuousEffect = "【暴露】公开",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "公开", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【暴露】公开",
                FaqNote = "本方秘社上有【暴露】标志时，本角色视为公开。",
            });

            // ② 现身强制触发：进行一次隐秘对抗，本次对抗中你获得+1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM049_2_UncoverSecretDuelPlus1",
                CardText = "现身强制触发：进行一次隐秘对抗，本次对抗中你获得+1。",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = true,                               // 卡文「强制触发」
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.SecretDuel,
                        Args = new Array<string> { "加成|自己||+1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "翻面时强制执行一次隐秘对抗，本次对抗中你方总值 +1（仅本次，对抗结束即失效）。",
            });

            // ③ 准备步骤触发：本方秘社【隐秘】×3 ⇒ 置入计分区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM049_3_PrepToScoreIfTripleSecret",
                RequireSourceVersionUnchanged = true,
                CardText = "准备步骤触发：若本方秘社上有【隐秘】【隐秘】【隐秘】，将灯塔看护人置入你的计分区。",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AreaZone,
                Forced = false,                              // 卡文无「强制」
                Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,3" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "自身", "计分区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "准备步骤开始时：本方秘社若有三个及以上【隐秘】标志，可将本角色置入自己计分区（分值计入总分）。",
            });
        }
    }
}
