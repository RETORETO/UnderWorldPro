using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC119 守秘人 效果（角色）。
    /// 卡文：现身触发：将你的一张手牌背面朝上封印在守秘人上。（你的对手不能检视该牌）
    ///      死亡触发：展示封印在守秘人上的所有牌，你可以打出其中一张牌，视作他具有【快速】且不需要支付其费用
    ///                （但仍需满足忠诚需求）。将不打出的牌移回其拥有者手上。
    /// 实现（两条都已交付）：
    ///  ① **现身触发**——P2 `ActionVerb.Seal` 的"手牌 → 自身"形态 + `背面朝上`；
    ///     "背面朝上"= 信息隔离（`CardInstance.IsSealedFaceDown` → 快照投影 → 非控制者只见占位，见《双端一致性》§六）。
    ///     取手牌由玩家自己选：走 `ChoiceRequest.Kind.SelectHandCard`（单机与联机同一请求）；
    ///  ② **死亡触发**（`RevealSealedAndQueueFreePlay`，K28）——公开展示 → 选一张 → **视作【快速】**、**免费用**
    ///     （但**仍需满足忠诚需求**）→ 登记免费打出，原子锁解除后走**正常打出流程**；不打出的牌留在手牌
    ///     （＝"移回其拥有者手上"天然成立）。行为用例见 `P4KeeperTests`（10 例）与
    ///     `JCBrownBatchTests.TestBrown_JC119_免费打出仍需满足忠诚`（忠诚这一条是卡文括号里的限制）。
    /// </summary>
    public static class JC119_shoumiren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC119_shoumiren", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC119_1_SealHandFaceDown",
                Timing = EffectTiming.UncoverTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { NeedsSelection = false },   // 取哪张手牌由玩家选（不需要"目标卡"）
                Actions = new Array<EffectAction>
                {
                    // [被封印者来源, 宿主, 附加]：取自手牌 → 封在自己身上，背面朝上
                    // 【S06·2026-11-14·J07】FAQ 早已写明"锁定本卡自身版本号"，但声明此前没启用 ⇒ 本条补上。
                    new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "手牌", "自身", "背面朝上" }, RequireSourceVersionUnchanged = true },
                },
                Duration = "瞬时",
                CardText = "现身触发：将你的一张手牌背面朝上封印在守秘人上。（你的对手不能检视该牌）",
                FaqNote = "现身时从手牌选一张背面朝上封印在守秘人上；对手不能检视该牌。"
                        + "\n【⑥-2 清单①：锁了谁】这是**移动类**效果（手牌 → 封印区）：锁定**本卡自身**（来源）的版本号；"
                        + "入栈后本卡离场/翻面 ⇒ 不结算（选中的手牌不会被塞进一个已经不在的封印区）。"
                        + "所选手牌在结算前离开手牌（被弃/被打出）⇒ 该候选失效，由选牌环节重新复检。"
                        + "\n【⑥-2 清单②：合法性中途变了怎么办】所选牌必须**仍在你的手上**（区域复检）；"
                        + "不满足 ⇒ `Illegal` 不结算。**获得屏障不刷版本号**，与本条无关。",
            });

            // ② 死亡触发：展示其上封印的所有牌 → 你可以打出其中一张（视作快速、不需付费，仍需忠诚）→ 其余回拥有者手牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC119_2_RevealSealedAndFreePlayOne",
                Timing = EffectTiming.OnCardDied,
                // 【F05·2026-11-13】卡文以**守秘人自己的死亡**为触发条件（"展示封印在**守秘人**上的所有牌"）
                // ⇒ 事件主体必须是本卡。`OnCardDied` **不在** `TriggerRegistry` 的自身语义时机表里，
                // 不声明这条门禁时"任意角色死亡"都会收集本效果（守秘人还活着就自曝封印牌）。
                EventCardMustBeSelf = true,
                Forced = false,                              // 卡文"你可以"
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 展示"刚由本卡封印回手"的全部牌 → 由控制者选一张 → 登记免费打出（原子锁解除后走正常打出流程）
                    new EffectAction { Verb = ActionVerb.RevealSealedAndQueueFreePlay },
                },
                Duration = "瞬时",
                CardText = "死亡触发：展示封印在守秘人上的所有牌，你可以打出其中一张牌，视作他具有【快速】且不需要支付其费用（但仍需满足忠诚需求）。将不打出的牌移回其拥有者手上。",
                FaqNote = "死亡触发：公开展示封印在守秘人上的所有牌（此刻它们已按封印规则回到你手牌）→ "
                        + "你可选一张**免费打出**（**视作【快速】**：不受行动阶段限制；**不需支付费用**，"
                        + "但**仍需满足忠诚需求**）→ 不打出的牌留在手牌（＝移回其拥有者手上）。",
            });
        }
    }
}
