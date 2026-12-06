using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ014 盖罗涅的召令 效果（事务 / 法术·异界，费用 3，忠诚【红】2，鸣钟教派）。
    /// 卡文：**持续：若你操控名为盖罗涅的角色，你可以从墓地中打出盖罗涅的召令，如同其在你手中一样，
    ///       但需要弃一张【红】牌作为额外费用。**
    ///       **行动：在至多三个目标地区上生成至多三个邪教徒角色指示物，令这些角色横置进场。**
    ///
    /// 两条能力（① NP75 / ② NP79，2026-11-21）：
    ///  · ① 墓地自许可：`Scope = Graveyard`（本卡在墓地时这条持续效果生效）
    ///    ＋ `PlayPermissionZone = "墓地"` ＋ `PlayPermissionSelfOnly = true`
    ///    ＋ `PrereqSpec = ControlsNamedCharacter("盖罗涅")`。
    ///    为什么不用 `PlayerCardData.PlayableFromGraveyard`：那是**无条件 bool**，
    ///    表达不了"**若**你操控名为盖罗涅的角色"；而 `PlayPermissionZone` 三件套
    ///    本来就是"条件式异区打出"的既有通道（JZ063 封印区自许可、WM086 资产区自许可）。
    ///    【CQ-F08·2026-11-30】前提种类＝`ControlsUniqueCharacter`（比 `UniqueField`），
    ///    不是 `ControlsNamedCharacter`（比完整 `CardName`）：真实 CQ012 全名「深渊**惧影**盖罗涅」，
    ///    独有字段才是「盖罗涅」；按全名等值判定会静默永不命中（旧用例用同名探针才显得"能打出"）。
    ///  · 额外费用（模板级 `ExtraCost`，不是效果代价）：`DiscardColored("红")`
    ///    ＋ `OnlyWhenSourceZone = "墓地"`（从**手牌**正常打出**不弃**，卡文只对墓地打出提这条费用）。
    ///    口径（用户 2026-11-21 裁定 Q2）：**手牌 · 按颜色 · 不展示**——"弃掉的自然是红的"。
    ///  · ② 行动：`GenerateToken{"TK008_xiejiaotu", "3", "分配地区", "角色", "横置进场"}`
    ///    ＋ 新决策请求 `ChoiceRequest.Kind.AreaAllocation`（场上高亮地区 + 左键 +1 / 右键 −1 + 确认）。
    ///    「至多三个地区」不需要单独参数：每地区至少 1 个、合计 ≤3 ⇒ 地区数 ≤3 自动成立。
    /// </summary>
    public static class CQ014_gailuoniedezhaoling_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ014_gailuoniedezhaoling", Build);

        private static void Build(PlayerCardData data)
        {
            // 额外费用：弃一张【红】牌（只在**从墓地打出**时收，手牌打出不收）
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.DiscardColored,
                DiscardColor = "红",
                Mandatory = true,
                OnlyWhenSourceZone = "墓地",
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ014_1_PlayFromGraveyardIfGailuonie",
                Timing = EffectTiming.Continuous,
                // 本卡在墓地时生效（`IsEffectActiveInZone` 按效果粒度判 `Scope`）
                Scope = ZoneScope.Graveyard,
                ContinuousPrereq = "若你操控名为盖罗涅的角色",
                ContinuousEffect = "你可以从墓地中打出盖罗涅的召令（需弃一张【红】牌）",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    // 「名为盖罗涅」＝**独有身份**（CQ012 的 `UniqueField`），不是完整卡名
                    Kind = PrereqKind.ControlsUniqueCharacter,
                    Param = "盖罗涅",
                    Amount = 1,
                },
                // 允许的来源区＝墓地；只许可**本卡自己**（不是"所有卡都能从墓地打出"）
                PlayPermissionZone = "墓地",
                PlayPermissionSelfOnly = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "在场上有名为盖罗涅的角色时，本卡可从墓地打出（费用与忠诚照常支付，另需弃一张【红】手牌）；"
                        + "前提消失则不能从墓地打出。从手牌正常打出时不需要弃牌。",
            });

            // ---- ② 行动：在至多三个目标地区上生成至多三个邪教徒角色指示物，令这些角色横置进场 ----
            // 【NP79·2026-11-21】「至多三个目标地区」＋「至多三个指示物」由**一个分配窗**表达：
            // 玩家在场上点地区左键 +1 / 右键 −1，合计 ≤3；每地区至少 1 个 ⇒ 地区数 ≤3 **自动成立**
            // （3 个指示物最多铺 3 个地区），因此不需要另造"地区数上限"参数位（0 张禁止预留）。
            // 为什么不是"3 个可留空的地区目标槽"（NP08-A）：卡文里"目标地区"只是生成落点，
            // 没有"对每个目标地区各做一遍"之类的目标语义；分成"先选 3 个地区 → 再分配 3 个"两步
            // 反而是同一件事问两遍。真正的多地区**目标**语义（"每个目标地区…"）仍属 NP08-A，未做。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ014_2_TokensAcrossAreas",
                CardText = "行动：在至多三个目标地区上生成至多三个邪教徒角色指示物，令这些角色横置进场。",
                Timing = EffectTiming.OnSorceryCast,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        // [模板 UID] ; [数量＝合计**上限**] ; [落点＝分配地区（地区由玩家在分配窗里选）]
                        // ; [落点方式＝角色（卡文写明"邪教徒**角色**指示物"）] ; [标志＝横置进场]
                        Args = new Array<string>
                        {
                            CQ011_baoluanshandongzhe_Effects.CultistTokenUid, "3", "分配地区", "角色", "横置进场",
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "生成哪些地区、各生成几个由你在打出时分配：合计**至多 3 个**、每个地区至多 3 个"
                        + "（都在同一地区也合法），且**至少生成 1 个**（卡文没有「可以」，不能空过）。"
                        + "指示物都是横置状态进场（回合开始的重置步骤会竖置回来）。",
            });
        }
    }
}
