using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC120 庄严圣像 效果（附属卡）。
    /// 卡文：结附于目标地区 触发：当你赢取本地区时，将庄严圣像置入你的资产区，令其成为一个资产。
    ///
    /// 实现（**触发**，用户口径 2026-10-21）：
    ///  · 打出目标＝**地区**（`TargetRules = Area`，结附于目标地区，落在附属区）；
    ///  · `Timing = EffectTiming.OnAreaWon`——发点＝`AreaManager.TryStartAreaWin` 判定出"可赢取"之后、
    ///    把"赢取地区"条目入栈**之前** ⇒ 触发窗在"计分/卡归位"之前弹出，触发结算完才继续赢取地区流程；
    ///  · 结算动作 `MoveToZone{"自身","资产区"}`：此刻庄严圣像**仍结附在该地区**（归位尚未跑），
    ///    故能正面置入赢取者的资产区、成为一个资产；随后归位扫描已扫不到它；
    ///  · `Condition = WinnerIsSelfInSameArea`（① 本卡控制者＝赢取方 ② 本卡所在地区＝被赢取地区）
    ///    ＝卡文"当你赢取**本地区**时 … 置入你的资产区"；`RequireSourceVersionUnchanged = true`
    ///    ＝入栈后来源卡状态变了（离场/翻面…）就不结算。
    /// </summary>
    public static class JC120_zhuangyanshengxiang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC120_zhuangyanshengxiang", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标＝地区（"结附于目标地区"）
            data.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC120_A_WinAreaToAsset",
                Timing = EffectTiming.OnAreaWon,            // 触发：赢取本地区（流程第1步广播，触发先于赢取流程结算）
                RequireSourceVersionUnchanged = true,       // 结算前校验来源卡版本号（入栈后状态变了则不结算）
                Condition = new EffectCondition { Predicate = "WinnerIsSelfInSameArea" },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MoveToZone, Args = new Array<string> { "自身", "资产区" } },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "瞬时",
                // 【2026-11·堆叠区精确卡文】赢取触发入堆叠时显示卡面原句
                CardText = "当你赢取本地区时，将庄严圣像置入你的资产区，令其成为一个资产。",
                FaqNote = "本方赢取庄严圣像所结附的地区时，庄严圣像正面置入赢取者的资产区并成为一个资产，"
                        + "而非送回拥有者牌库底；敌方赢取该地区时照常回拥有者牌库底。"
                        + "\n【⑥-2 清单①：锁了谁】这是**移动类**效果（附属区 → 资产区）：锁定**本卡自身**的版本号"
                        + "（`RequireSourceVersionUnchanged`）；入栈后本卡离场/翻面/换控制者 ⇒ 本次不结算。"
                        + "宿主（结附的那个地区）此刻正被赢取，不参与身份锁——它不换身份，只是被赢取。"
                        + "\n【⑥-2 清单②：合法性中途变了怎么办】本效果不取卡目标，故没有『目标不合法』这一侧；"
                        + "唯一的合法性复检是**赢取方是不是本卡控制者、被赢取的是不是本卡所在地区**"
                        + "（`WinnerIsSelfInSameArea`），该判定在结算入口重算。",
            });
        }
    }
}
