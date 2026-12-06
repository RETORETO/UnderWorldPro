using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ012 暴躁血仆 效果（角色，吸血鬼/奴仆，王座会，费用 2）。
    /// 卡文：**死亡触发：目标玩家弃一张手牌。**
    ///
    /// 实现：
    ///  · 时机 ＝ `OnCardDied`（死亡行为时、卡离场之前广播；触点 `CardManager.ResolveDeath`）。
    ///  · 门禁 ＝ `EventCardMustBeSelf`（本批新增）——「死亡触发」是"**本卡自己**死亡"，
    ///    而 `OnCardDied` 的收集会扫全场卡（"每当**另一个**本方角色死亡时…"这类旁观效果需要它）。
    ///    缺这道门禁任何一张卡死亡都会触发全场带「死亡触发」的卡。
    ///  · 目标玩家 ＝ `Kind=Player` + `NeedsSelection`（K24：入堆叠前经独立窗口选定，锁定到 `_currentTargetPlayerId`）；
    ///    按项目口径「目标玩家」＝**任意玩家（含自己）** ⇒ 不加 `Restrictions`。
    ///  · 弃牌 ＝ `Discard{"1","目标玩家","自选"}`（`ResolvePlayerSide` 解析为本次锁定的目标玩家；
    ///    由**该玩家自己**选弃哪张，与 JC031/JC038 同款）。
    ///  · `Forced = false`：卡文只写"死亡触发："、没有"强制/必须"
    ///    ⇒ 可放弃（《卡文落地十问》§三-3；2026-11-09 XQ/LC 卡文核查修正）。
    /// </summary>
    public static class XQ012_baozaoxuepu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ012_baozaoxuepu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ012_1_DiscardOnSelfDeath",
                Timing = EffectTiming.OnCardDied,
                EventCardMustBeSelf = true,      // "死亡触发"＝本卡自己死亡
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    // 不加 Restrictions：卡文只写"目标玩家"，按裁定＝任意玩家（含自己）
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "目标玩家", "自选" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "暴躁血仆死亡时，由你指定一位玩家（任意，含自己），该玩家自己选一张手牌弃掉。",
            });
        }
    }
}
