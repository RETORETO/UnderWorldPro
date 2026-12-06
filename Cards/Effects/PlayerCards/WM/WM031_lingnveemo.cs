using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM031 凌虐恶魔（角色）。
    ///
    /// 卡文：
    ///   创伤1
    ///   【暴露】混乱
    ///   强制触发：本回合中当首次有指示物标志置于凌虐恶魔上时，每位玩家各选择一个其所操控的角色，凌虐恶魔对这些角色各造成1点创伤。
    ///
    /// 三条效果全部在本文件：
    ///  · ③「强制触发：本回合中当首次有指示物标志置于凌虐恶魔上时…」＝`OnMarkerPlaced`
    ///    ＋ `EventCardMustBeSelf`（`OnMarkerPlaced` 的 `ContextCard` 就是**收到标志的那张卡**，
    ///    故"置于凌虐恶魔上"由这个开关精确表达，不会因为别的卡放标志而误触发）
    ///    ＋ `MaxUsesPerTurn = 1`（每回合首次；计数在重置步骤清零）。
    ///    「每位玩家各选择一个其所操控的角色」＝`EachPlayerPick{"争夺区","类别:角色","必须","创伤:1"}`
    ///    ——该动词已支持 `创伤:N` 处置（逐玩家选定即落地，伤害来源＝本卡）。
    /// </summary>
    public static class WM031_lingnveemo_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM031_lingnveemo", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 创伤1
            var e1 = KeywordEffects.Trauma(1);
            e1.EffectId = "WM031_1_Trauma1";
            e1.CardText = "创伤1";
            e1.FaqNote = "参与战斗对抗并获胜时，可把最多 1 点战斗伤害改为创伤。";
            data.EffectDataList.Add(e1);

            // ② 【暴露】混乱
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM031_2_ConfusionIfExposed",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【暴露】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
                ContinuousEffect = "【暴露】混乱",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "混乱", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【暴露】混乱",
                FaqNote = "本方秘社有【暴露】标志时，本角色进入地区改为随机决定落点。",
            });

            // ③ 强制触发：本回合首次有指示物标志置于本卡上 ⇒ 每位玩家各选一个自己的角色，各受1点创伤
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM031_3_FirstCounterTraumaEachPlayer",
                CardText = "强制触发：本回合中当首次有指示物标志置于凌虐恶魔上时，每位玩家各选择一个其所操控的角色，"
                         + "凌虐恶魔对这些角色各造成1点创伤。",
                Timing = EffectTiming.OnMarkerPlaced,
                Scope = ZoneScope.AreaZone,
                Forced = true,                              // 卡文「强制触发」
                EventCardMustBeSelf = true,                 // 事件卡＝收到标志的那张卡；必须是本卡
                MaxUsesPerTurn = 1,
                FirstMarkerThisTurnOnly = true,                         // 「本回合中首次」
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.EachPlayerPick,
                        Args = new Array<string> { "争夺区", "类别:角色", "必须", "创伤:1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "本回合第一次有指示物/标志放到凌虐恶魔上时：按先手顺序，每位玩家各选一个自己操控的角色，"
                        + "凌虐恶魔对这些角色各造成1点创伤（同一回合第二次放标志不再触发）。",
            });
        }
    }
}
