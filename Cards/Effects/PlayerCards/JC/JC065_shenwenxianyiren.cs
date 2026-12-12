using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC065 审问嫌疑人 效果（事务卡；`Cost = 1`，子类别「策略」）。
    /// 卡文：快速行动：选择目标地区，然后目标对手牺牲一个位于该地区的暗藏者。遏制1。
    ///      （目标玩家选择并移除一个他所拥有的势力标志）
    /// 实现（口径 A11/A12）：
    ///  · 打出时拖拽指定地区，同时锁定目标对手。响应获得屏障时只跳过牺牲，遏制照常。
    ///  · ① `SacrificeChoice{"暗藏者","目标玩家","目标地区"}` —— **由对手自己选择**牺牲哪个**位于该地区**的暗藏者
    ///    （无合法候选 → 该玩家跳过、什么都不付出）；牺牲＝死亡，走死亡时机；
    ///  · ② `Curb{"1"}`（遏制1：被遏制者＝缺省＝施术者对手，由他选择并移除一个自己拥有的势力标志，`CurbRule`）。
    /// </summary>
    public static class JC065_shenwenxianyiren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC065_shenwenxianyiren", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),        // "选择目标地区"
            };
            // 【2026-09 修复·用户口径】卡文**快速行动** ⇒ 取 **C 档**（`PlayTiming.Response`）：
            // 任意有优先权时均可打出（含响应窗口 / 堆叠非空 / 非行动阶段），**不限行动阶段**。
            // 用户实测："JC065 的门禁疑似错误，现在不能在非行动阶段发动"——
            // 根因是原先写成 `LimitToActionPhaseOnly=true`（B 档＝只允许行动阶段）＋ `PlayTiming.MainPhase`。
            // 与 JC049 的同类修复（"卡文『快速』⇒ 快速（响应）档：可插队响应打出"）以及
            // JC062/JC008/JC106/JC135 的既有口径完全一致。

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC065_A_OpponentSacrificesCovertInArea",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,        // 快速行动：有优先权即可打出（C 档，不限行动阶段）
                Condition = new EffectCondition { Predicate = "Always" },
                NeedsAreaTarget = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player, NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                },
                ContinueWithoutLostTarget = true,
                Actions = new Array<EffectAction>
                {
                    // 卡文"选择目标地区，**然后**目标对手牺牲一个位于该地区的暗藏者。遏制1。"：
                    //  · "然后"连接的是**目标地区槽**与牺牲动作（槽丢失＝整条不结算，走 D16，不是动作级传导）；
                    //  · 遏制1 是**独立动作**（新句子，未标 `ThenDependent`）⇒ 即使场上没有暗藏者、
                    //    牺牲什么也没发生，遏制1 照常结算（FAQ："即使场上没有暗藏者，你也可以仅仅为了遏制1 打出"）。
                    new EffectAction
                    {
                        Verb = ActionVerb.SacrificeChoice,
                        Args = new Array<string> { "暗藏者", "目标玩家", "目标地区" },
                    },
                    new EffectAction { Verb = ActionVerb.Curb, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "选择目标地区和目标对手：由该对手自己选择并牺牲一个位于该地区的暗藏者（没有或对手响应获得屏障时不牺牲）；随后遏制1"
                        + "（对手选择并移除一个自己拥有的势力标志）。",
            });
        }
    }
}
