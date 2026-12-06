using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC079 圣婴 效果（角色 / 人类·圣者 / 圣贤；前缀"公开"、"1分值"）。
    /// 卡文：公开（该角色不能被秘密派遣为暗藏者）1分值 触发：当你赢取本地区时，将圣婴置入你的计分区，
    ///      而非置入其拥有者的牌库底。
    ///
    /// 实现（**触发**，用户口径 2026-10-21）：
    ///  · `Timing = EffectTiming.OnAreaWon`——发点＝`AreaManager.TryStartAreaWin` 判定出"可赢取"之后、
    ///    把"赢取地区"条目入栈**之前**。故正确时序为：
    ///    **赢取触发进入流程 → 马上弹出"赢取地区触发"的效果窗口 → 结算触发 → 后续赢取地区流程**
    ///    （赢取条目入栈 → 优先权 → 计分 → 区内卡归位）；
    ///  · 结算动作 `MoveToZone{"自身","计分区"}`：此时圣婴**还在争夺区**（卡归位尚未跑），
    ///    故本效果能把卡真正落地到赢取者的计分区，随后归位扫描已扫不到它；
    ///  · `Condition = WinnerIsSelfInSameArea`＝"**你**赢取**本地区**时"；`RequireSourceVersionUnchanged = true`
    ///    ＝入栈后来源卡状态变了（离场/翻面…）就不结算；
    ///  · 数据修正：该卡文写"**1分值**"，但卡数据与导出 JSON 里 `Score` 都是 0 → 已把
    ///    `JC079_shengying.tres` 的 `Score` 置为 1（否则"置入计分区"不产生任何分数，效果无意义）。
    ///
    /// 【2026-09 整体复查·修复】前缀"公开"**必须显式装载**（`KeywordEffects.Public()`）：旧注释写的
    /// "由既有词条通道承担（`HasPublicKeyword`）"是**错的**——`HasInherentKeyword` 只读 `EffectDataList`，
    /// 没有按卡面文本自动装载关键字的机制 ⇒ 不声明则"不能被秘密派遣为暗藏者"门禁失效。
    /// </summary>
    public static class JC079_shengying_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC079_shengying", Build);

        private static void Build(PlayerCardData data)
        {
            var publicKw = KeywordEffects.Public();
            publicKw.EffectId = "JC079_0_Public";
            data.EffectDataList.Add(publicKw);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC079_A_WinAreaToScorePile",
                Timing = EffectTiming.OnAreaWon,            // 触发：赢取本地区（流程第1步广播，触发先于赢取流程结算）
                Scope = ZoneScope.AreaZone,                 // 角色在争夺区时适用
                RequireSourceVersionUnchanged = true,       // 结算前校验来源卡版本号（入栈后状态变了则不结算）
                Condition = new EffectCondition { Predicate = "WinnerIsSelfInSameArea" },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MoveToZone, Args = new Array<string> { "自身", "计分区" } },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "瞬时",
                // 【2026-11·堆叠区精确卡文】赢取触发入堆叠时显示卡面原句（不再显示"圣婴·效果"占位）
                CardText = "当你赢取本地区时，将圣婴置入你的计分区，而非置入其拥有者的牌库底。",
                FaqNote = "本方赢取圣婴所在地区时，圣婴置入赢取者的计分区（1 分值即时计入总分），而非送回拥有者牌库底；"
                        + "敌方赢取该地区时照常回拥有者牌库底。",
            });
        }
    }
}
