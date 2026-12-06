using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC001 西比尔 效果（角色 / 人类·法师，费用 5，战力 2，防 4）。
    /// 卡文：**持续：你可以随时检视你的牌库顶牌。**
    ///
    /// 落地口径（**一条静态可见性授权**，零效果结算、零状态改变）：
    ///  · 「持续」＝ `EffectTiming.Static` ＋ `StaticKind.AllowInspectOwnDeckTop`（本批新增的静态类别）。
    ///    与 JC057「随时检视本地区任一暗藏者」（`AllowInspectLocalCovert`）是同一套范式：
    ///    判定实现为**静态纯函数** `DeckTopInspectRule`（读卡面印刷规则 ＋ 实例态），
    ///    单机 / 联机客户端 / 服务端同解，不依赖 `EffectEngine` 实例。
    ///  · **用户 2026-11-08 口径**："lc001 在场的时候控制者鼠标悬浮在卡组可以查看顶卡 ui"
    ///    ⇒ 数据侧由 `SnapshotFilter` 按座位把**该玩家自己的牌库顶**作为 `GameSnapshot.DeckTopReveal`
    ///    单独下发（牌库其余条目仍是占位，不泄露顺序）；表现侧是 `OnlineDeckZone` 的悬浮预览。
    ///  · 暗藏者（背面朝上）**不提供**持续规则 ⇒ 翻面前不授权（与 `RegisterPersistent` 的暗藏门禁同口径，
    ///    `DeckTopInspectRule` 里另按印刷规则复检一次）。
    /// </summary>
    public static class LC001_xibier_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC001_xibier", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC001_1_InspectOwnDeckTopAnyTime",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AreaZone,          // 正面在争夺区期间生效
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.AllowInspectOwnDeckTop, Param = "" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：你可以随时检视你的牌库顶牌。",
                FaqNote = "只对自己的牌库顶生效，且只在西比尔**正面**在场上时成立（暗藏者不提供持续规则）；"
                        + "牌库顺序对其余人仍不可见。",
            });
        }
    }
}
