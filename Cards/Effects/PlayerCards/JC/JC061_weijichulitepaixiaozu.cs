using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC061 危机处理特派小组 效果（角色）。
    /// 卡文：**机动** 触发：当危机处理特派小组**进入一个地区**时，你可以支付1，若你如此做，消灭**位于该地区**的目标暗藏者。
    ///
    /// 实现：
    ///  · **[前缀] 机动** ＝ `KeywordEffects.Maneuver()`（`EffectId="JC061_0_Maneuver"`）：对抗前优先权窗口
    ///    （`ManeuverTrigger`）选择另一地区并移动过去。**卡面关键词必须由卡脚本登记**（`.tres` 只放文本，
    ///    不参与装配）——2026-09 用户实测"机动效果没有触发"的根因就是它原先**完全没登记**。
    ///  · **「进入一个地区」需要两条时机各挂一份，且互斥**（2026-11 用户实测：
    ///    "现在打出 JC061 的时候没有触发；在 JC061 符合常规进场触发效果触发的场合也要能触发"）：
    ///      ① `EnterTrigger`（`JC061_1_…OnEnter`）：**进场**语义。`ZoneManager.MoveToArea` 在
    ///         "非场地区（手牌/堆叠/封印区/墓地/资产区）→ 争夺区"时广播；`CardManager.RevealCard`
    ///         也复用这条链 ⇒ **暗藏者潜伏后被翻正**同样成立（这正是原实现漏掉的场合：
    ///         现身只发 `EnterTrigger`/`UncoverTrigger`，**不发** `OnMove`）。
    ///      ② `OnMove`（`JC061_2_…OnMove`，带 `OnMoveFromAreaOnly=true`）：**地区间移动**语义
    ///         （争夺区→争夺区的**机动**/夺控）。
    ///    ⚠ 为什么必须互斥：`MoveToArea` 对"手牌→争夺区"会**同时**发 `EnterTrigger`（第 551 行）
    ///    与 `OnMove`（第 568 行，判据是"来源不是争夺区"）⇒ 若两条都无条件生效，**打出一次会触发两次**
    ///    （两次"是否支付 1"、两次取目标）。`OnMoveFromAreaOnly` 让 `OnMove` 变体只在
    ///    `TriggerContext.ExtraString`（＝来源地区 UID）非空时成立，进场型移动交给 ① 独有的那一份。
    ///  · **目标** `Kind=Covert` + `IsLocalZone=true` ⇒ 候选＝**该地区**（进场=新进入的地区；
    ///    移动=移动后的地区）的暗藏者。
    ///  · **费用＝`OptionalPayCost=1`（可选固定费用，2026-09 用户口径）**：这是"**额外费用**"性质——
    ///    在**触发入堆叠之前**问一次"**是否支付 1**"（**只有是/否两个选项，不需要输入金额**，选"是"就付 1）；
    ///    **不支付 ⇒ 该触发不入堆叠**（整条效果不结算，也不扣费）；放弃整条效果请用**触发排序窗**
    ///    （该费用窗不提供"取消"）。收口＝`TurnManager.EnsureOptionalPayThenPush` / `...Async`，
    ///    位置在**取目标之后、`PushTriggerToStack` 之前**（选目标阶段取消不会白扣费）。
    ///    不再使用 `PayOptional`（那是"结算时弹数值输入框"，用户实测口径："用错了选择弹窗"）。
    /// </summary>
    public static class JC061_weijichulitepaixiaozu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC061_weijichulitepaixiaozu", Build);

        private static void Build(PlayerCardData data)
        {
            // ==================== 【2026-09 修复】[前缀] 机动 ====================
            // 用户实测："JC061 的机动效果没有触发"——根因是**卡面 [前缀] 的『机动』从未登记**：
            // `.tres` 不承载关键词（关键词一律由卡脚本写进 `EffectDataList`，见 JC014/JC023 同款），
            // 而本卡原先只写了下面那条 `OnMove` 触发 ⇒ 对抗前窗口（`ManeuverTrigger`）收集不到任何
            // 本卡效果，玩家根本没有"机动过去"这个动作可用，自然"机动不触发"。
            var maneuver = KeywordEffects.Maneuver();
            maneuver.EffectId = "JC061_0_Maneuver";
            data.EffectDataList.Add(maneuver);

            // ① 进场（含暗藏者翻正）：手牌/堆叠/封印区/墓地/资产区 → 争夺区
            data.EffectDataList.Add(BuildPayToDestroyCovertInCurrentArea(
                "JC061_1_PayToDestroyCovertOnEnter", EffectTiming.EnterTrigger));

            // ② 地区间移动（机动/夺控）：只在"从另一个地区移动而来"时成立（避免与 ① 双触发）
            data.EffectDataList.Add(BuildPayToDestroyCovertInCurrentArea(
                "JC061_2_PayToDestroyCovertOnMove", EffectTiming.OnMove));
        }

        /// <summary>构造"你可以支付1 → 消灭**该地区**（＝本卡此刻所在地区）的目标暗藏者"这一条触发。</summary>
        private static EffectData BuildPayToDestroyCovertInCurrentArea(string effectId, EffectTiming timing)
        {
            return new EffectData
            {
                EffectId = effectId,
                // 自身语义由引擎保证：`TriggerRegistry` 把 `EnterTrigger`/`OnMove` 列入"只对事件主体卡成立"的
                // 时机白名单（与 UncoverTrigger/OnLatent 同款），故无需写"事件主体＝本卡"的条件。
                Timing = timing,
                // 【2026-11】OnMove 变体只承接"地区间移动"，进场交给 EnterTrigger 变体（详见类注释 ⚠）
                OnMoveFromAreaOnly = timing == EffectTiming.OnMove,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,      // 目标暗藏者
                    NeedsSelection = true,
                    IsLocalZone = true,            // 位于"该地区"（进场=新进入的地区；移动=移动后的地区）
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy },
                },
                // 【2026-09 用户口径】"支付1"＝**额外费用**：入堆叠前问"是否支付1"（是/否两选项、不输入金额）；
                // 不支付 ⇒ 该触发不入堆叠（整条效果不结算）。
                OptionalPayCost = 1,
                Duration = "瞬时",
                // 【2026-11·精确卡文】两条（进场 / 地区间移动）印刷卡文同一句，故在工厂里统一给。
                CardText = "触发：当危机处理特派小组进入一个地区时，你可以支付1，若你如此做，消灭位于该地区的目标暗藏者。",
                FaqNote = "进入地区时可以支付 1（入堆叠前询问『是否支付 1』，两个选项）→ 支付后消灭**该地区"
                        + "（＝本卡当前所在地区，故用 IsLocalZone）**的目标暗藏者；"
                        + "不支付则该触发不结算（放弃整条效果请用触发排序窗）。",
            };
        }
    }
}
