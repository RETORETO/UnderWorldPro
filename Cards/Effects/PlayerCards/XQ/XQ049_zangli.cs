using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ049 葬礼 效果（事务卡，子类别 仪式，费用 1）。
    /// 卡文：**快速行动：将任一玩家墓地中的目标牌置于其拥有者的牌库底，然后抓一张牌。**
    ///       FAQ：◆若无法完成将任一玩家墓地中的目标牌置于其牌库底的行动，则无法抓一张牌。
    ///
    /// 实现：
    ///  · 事务卡打出即结算 ＝ `OnSorceryCast`；「**快速**行动」＝ `PlayTiming.Response`
    ///    （有优先权即可打出，含响应窗口/堆叠非空，与 JC005/JC049 同款）。
    ///  · 目标 ＝ `TargetKind.Graveyard`，**不加 `Restrictions`**（"**任一玩家**墓地"＝双方墓地都算，
    ///    `TargetZonePool.Collect` 按 P1→P2 顺序并集）。
    ///  · 去向 ＝ `MoveToZone{"目标","牌库底","正面","拥有者"}`——"其**拥有者**的牌库底"，
    ///    `Args[3]` 显式写 `拥有者`（缺省值即此，写出来是为了让后来者一眼看到"不是你的牌库"）。
    ///  · 「然后抓一张牌」＋ FAQ ⇒ `Draw{"1"}` 标 `ThenDependent`（卡文"然后"），两层防线：
    ///    ① **主闸＝结算入口的 D16**："需要目标但目标已丢失 → 不结算"——两端墓地本来就都空（玩家没得选）
    ///       或目标在结算前离场，整条效果在这一步就不结算，抓牌自然也不会发生；
    ///    ② **第二层＝`MoveToZone` 的失败上报**（本批补 `MarkActionIneffective`）：目标为空时置"前段未完成"位，
    ///       从属段的 `Draw` 被跳过。
    ///    写两层是纪律不是冗余：`ThenDependent` 若无动词上报失败位就是**纯注释**，卡文的从属关系必须两侧都对上。
    /// </summary>
    public static class XQ049_zangli_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ049_zangli", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ049_1_GraveyardToDeckBottomThenDraw",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,          // 「快速行动」
                Forced = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,           // 任一玩家的墓地（不加 Restrictions）
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "牌库底", "正面", "拥有者" },
                    },
                    // 卡文"然后抓一张牌"＋FAQ ⇒ 从属段
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "把任一玩家墓地中的一张牌放回其拥有者牌库底，然后抓一张牌；"
                        + "若那张牌放不回去（墓地没有合法目标／目标已离场），则不抓牌。",
            });
        }
    }
}
