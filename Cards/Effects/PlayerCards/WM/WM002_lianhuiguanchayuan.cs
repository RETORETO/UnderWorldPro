using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM002 联会观察员 效果（角色 / 人类·法师·雇员，费用 2，势力 1，防御 1）。
    /// 卡文：**【暴露】隐匿 撤回 进场触发：进行一次隐秘对抗。**
    ///
    /// 切句（判据㉑：按前缀词切）：
    ///  · 「【暴露】隐匿」＝关键词段①：**只有本方秘社有【暴露】标志时**本角色才具有「隐匿」；
    ///  · 「撤回」＝关键词段②：无条件；
    ///  · 「进场触发：…」＝效果段③：进场时进行一次隐秘对抗。
    ///
    /// 实现要点：
    ///  · 【暴露】前缀 ⇒ `KeywordEffects.Stealth()` 的 `PrereqSpec = CouncilMark(暴露)`。
    ///    用户口径（`PrereqKind.CouncilMark` 注释）：`【暴露】公开` / `【隐秘】屏障` 这类前缀位关键词，
    ///    语义＝"秘社上有该标志时关键词才生效"；标志增减由 `CardManager` 触发 `ReevaluatePrereqs`，
    ///    卡脚本**不需要**自己刷新。
    ///  · 「隐匿」≠「潜行」的另一种写法：本项目 `KeywordEffects.Stealth()` 授予的就是 `Keyword="隐匿"`，
    ///    语义＝该角色不能从手牌付费正面打出到争夺区（`TurnManager.PlayCard` 消费）。
    ///  · 「撤回」用 `KeywordEffects.Withdraw()`，无参、无前提。
    ///    **用户 2026-11-09 裁定**（原话）：「【暴露】隐匿是只有秘社上有【暴露】标志的时候才生效的隐匿，
    ///    撤回就是撤回，没有单独修饰」⇒ 【暴露】**只修饰紧邻的「隐匿」**，撤回**没有**前提。
    ///    （已结案，不再列为待确认。）
    ///  · 「进行一次隐秘对抗」＝`ActionVerb.SecretDuel`（一个动作组合，不需要预选目标）。
    ///    无 UI/headless 时走确定性兜底（取双方牌库顶一张置入手牌 → 各取第一张合法手牌展示），
    ///    不会挂死，也不会替玩家掷随机。
    /// </summary>
    public static class WM002_lianhuiguanchayuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM002_lianhuiguanchayuan", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- 关键词①：【暴露】隐匿 ----
            var stealth = KeywordEffects.Stealth();
            stealth.EffectId = "WM002_1_StealthWhenExposed";
            stealth.CardText = "【暴露】隐匿";
            stealth.ContinuousEffect = "【暴露】关键字：隐匿（本方秘社有【暴露】标志时生效）";
            stealth.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            data.EffectDataList.Add(stealth);

            // ---- 关键词②：撤回 ----
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "WM002_2_Withdraw";
            withdraw.CardText = "撤回";
            data.EffectDataList.Add(withdraw);

            // ---- 效果③：进场触发：进行一次隐秘对抗 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM002_3_EnterSecretDuel",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                CardText = "进场触发：进行一次隐秘对抗。",
                FaqNote = "进场即强制进行一次隐秘对抗（双方各取牌库顶一张置入手牌、各秘密展示一张、"
                        + "比印刷费用＋隐秘值，胜者给自己秘社放【隐秘】或给对手秘社放【暴露】）；"
                        + "任何一方在取牌后仍无手牌 ⇒ 本次对抗跳过、不结算。",
            });
        }
    }
}
