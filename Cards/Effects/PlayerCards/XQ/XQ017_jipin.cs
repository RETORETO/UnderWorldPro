using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ017 祭品 效果（角色，人类，鸣钟教派，费用 1）。
    /// 卡文：**死亡触发：抓一张牌，然后弃一张手牌。**
    ///
    /// 实现：
    ///  · 时机/门禁同 XQ012：`OnCardDied` + `EventCardMustBeSelf`（本卡自己死亡）。
    ///  · 动作链 ＝ `Draw{"1"}`（唯一抓牌收口，广播 `OnDraw`）→ `Discard{"1","自己","自选"}`
    ///    （唯一弃牌出口，广播 `OnDiscard`；由**弃牌者自己**选）。
    ///  · 卡文"**然后**弃一张手牌" ⇒ 从属段标 `ThenDependent`（与 JC130 深入研究同款）。
    ///    `Draw` 目前不在"做不成"时上报失败（牌库空＝抓到 0 张），故这条从属位实际不会误跳过；
    ///    标它是为了把卡文的从属关系在数据上钉住，后续若 `Draw` 上报失败位则自动生效。
    ///  · `Forced = false`：卡文只写"死亡触发："、没有"强制/必须"
    ///    ⇒ 可放弃（《卡文落地十问》§三-3；2026-11-09 XQ/LC 卡文核查修正）。
    /// </summary>
    public static class XQ017_jipin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ017_jipin", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ017_1_DrawThenDiscardOnSelfDeath",
                Timing = EffectTiming.OnCardDied,
                EventCardMustBeSelf = true,      // "死亡触发"＝本卡自己死亡
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                    // 卡文"然后弃一张手牌" ⇒ 从属段
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "自己", "自选" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "祭品死亡时：抓一张牌，然后弃一张手牌（自己选）。",
            });
        }
    }
}
