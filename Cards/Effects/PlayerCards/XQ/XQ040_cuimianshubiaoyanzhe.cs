using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ040 催眠术表演者 效果（角色卡，子类别 人类/艺术家，费用 2，紫，防御 1）。
    /// 卡文：**行动2，横置：抓一张牌，然后将一张你的手牌封印在目标角色上。**
    ///
    /// 实现：
    ///  · 角色自身的激活能力 ⇒ `Timing = CharacterActivated`；「行动**2**」的 2 是**费用**（`Cost = 2`，
    ///    与 JC033/JC032/XQ047 同一口径）；`ActivateWindow = "行动"` ＝自己的行动步骤 + 堆叠为空。
    ///  · 「横置」＝横置本角色（`ActivateCondition = "横置本角色"`，入堆叠前支付）。
    ///  · 目标＝**角色**（卡文「目标角色」，不限阵营/地区），在入堆叠时锁定。
    ///  · 动作链两条、**顺序敏感**：先 `Draw{"1"}`（抓到的牌进手牌后才会成为"你的手牌"的候选），
    ///    再 `Seal{"手牌","目标"}`（把**自己选的**一张手牌封印到目标角色上）。
    ///    无 UI/网关时 `ResolveSeal` 走确定性兜底（取手牌第一张），联机走 `SelectHandCard` 请求。
    /// </summary>
    public static class XQ040_cuimianshubiaoyanzhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ040_cuimianshubiaoyanzhe", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ040_1_DrawThenSealHandOnTarget",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 2,                       // 「行动**2**」的 2 就是费用
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    // 卡文「目标角色」没写"另一个/其他" ⇒ 可指定自身（把牌封在自己身上是合法的）。
                    // 缺省 `CanTargetSelf=false` 会静默把这半个选项砍掉（审计㉕ 在 XQ 首跑时报出）。
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    // ① 先抓牌（否则"你的手牌"里还没有这次的收益，顺序反了会少一个候选）
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                    // ② 把一张自己的手牌封印到目标角色上
                    //    卡文「**然后**将一张你的手牌封印…」⇒ 从属段：①没做成（牌库空抓不到）就不封。
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "手牌", "目标" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "行动2，横置：抓一张牌，然后把你的**一张手牌**封印在目标角色上（由你自己选择封哪张）。",
            });
        }
    }
}
