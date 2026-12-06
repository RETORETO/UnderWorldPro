using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM039 P．S．C．精神分析师（角色 / 人类·特工）。
    ///
    /// 卡文：
    ///   机动
    ///   行动1：从本方秘社上移除一个【暴露】标志，P．S．C．精神分析师获得［黑眼］直到本回合结束。
    ///           该能力每回合只能发动一次。
    ///
    /// 落地十问要点：
    ///  · 「机动」＝ `KeywordEffects.Maneuver()`（对抗阶段开始的优先权窗口，可选）。
    ///  · 「从本方秘社上移除一个【暴露】标志」：秘社标志走 `RemoveCounter{"暴露","1","己方秘社"}`
    ///    ——秘社不是可"选一个"的目标（每方恒一张，且 `MassTargetPool` 只枚举争夺区），
    ///    引擎为这类卡文专门留了秘社集合写法（`IsCouncilSetSubject`：所有秘社/己方秘社/对手秘社）。
    ///  · 「获得［黑眼］直到本回合结束」：`Gain{"黑眼"}` 已是**双通道**（图标存在性 ＋ `Attribute:调查`），
    ///    不要再补一条 `Gain{"调查"}` —— 那会变成调查 +2（`ApplyGain` 的 `attrName` 分支已同时写两条）。
    ///  · 「每回合只能发动一次」＝ `MaxUsesPerTurn = 1`。
    ///  · 移除和授予是独立动作。没有【暴露】可移除时，发动时的角色仍获得黑眼。
    /// </summary>
    public static class WM039_PSCjingshenfenxishi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM039_PSCjingshenfenxishi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 机动（关键词＝一条触发型效果，不是"提示文本"）
            var maneuver = KeywordEffects.Maneuver();
            maneuver.EffectId = "WM039_1_Maneuver";
            data.EffectDataList.Add(maneuver);

            // ② 行动1：移除本方秘社一个【暴露】→ 本卡获得［黑眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM039_2_RemoveExposedGainBlackEye",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 1,
                MaxUsesPerTurn = 1,
                // 【TURN_INSTANCE_LIMIT·2026-12-01】能力卡文照抄 `.tres` 的原句（`Effects` 第 1 条）。
                // 「该能力每回合只能发动一次」这句在**能力**上，结构门禁的 `printed` 侧也从这里读；
                // 不写 CardText 就只有 `Cards/Cost` 上的卡面副本有这句 ⇒ 报 printed=1/declared=0。
                CardText = "行动1：从本方秘社上移除一个【暴露】标志，P．S．C．精神分析师获得［黑眼］直到本回合结束。"
                         + "该能力每回合只能发动一次。",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveCounter,
                        Args = new Array<string> { "暴露", "1", "己方秘社" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "黑眼", "1", "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "行动1，每回合一次：移除本方秘社 1 个【暴露】标志，本卡获得［黑眼］（调查 +1）直到回合结束。"
                        + "即使没有【暴露】可移除，发动时的角色仍获得［黑眼］。",
            });
        }
    }
}
