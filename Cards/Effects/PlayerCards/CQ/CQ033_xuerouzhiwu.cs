using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ033 血肉之屋（角色·梦魇，副卡名"心智吞噬者"；费用 5 ＋ 紫忠诚 1 ＋ 领域【死亡】2，
    /// 防御 2，势力 1，先手调查 1）。
    ///
    /// 卡文（两段都是**每回合重复**的强制触发，不是一次性）：
    ///   准备步骤强制触发：每位玩家各选择一个其所操控的角色或附属并将其封印在血肉之屋上。
    ///                    （不能选择血肉之屋自身）
    ///   结束步骤强制触发：若你的隐秘等级高于敌方玩家，且有七张或更多牌封印在血肉之屋上，
    ///                    你赢得本地区。
    ///
    /// 两条效果、两个新原语（不新增动词）：
    ///  ① `EachPlayerPick` 的第 6 种处置＝`封印`（NP73）＋候选修饰 `含附属;排除自身`。
    ///     · 卡文「角色**或**附属」不能写成 `类别:角色;类别:附属`：`DeckSearchFilter.Matches` 是
    ///       **段间 AND**，那样写永久零候选；并集由 `含附属` 驱动**两个桶**（争夺区角色 ∪ 附属区附属）。
    ///     · 卡文「不能选择血肉之屋自身」＝`排除自身`。**必须**有：`SealCard` 遇 `sealing == host`
    ///       是静默 `false`，漏了这条的表现不是报错，而是"该玩家白选一次、什么都没发生"。
    ///     · 强制（`必须`）⇒ 无网关时有确定性兜底（取首候选），与 WM031 同款，便于无头测试。
    ///  ② `ActionVerb.Win`（NP74）＝"**赢得本地区**"，不是判局胜利：
    ///     动作只登记请求，由 `AreaManager` 在堆叠清空后的收尾点入 `AreaWon` 条目走完整流程
    ///     （广播赢取触发 → 计分 → 区内卡归位 → 换新地区）。结算期堆叠非空 ⇒ 直接调会被静默丢弃。
    ///     门禁＝`隐秘等级高于敌方玩家&封印数至少|7`（两半都是既有谓词，`&` 是既有多谓词 AND）。
    ///
    /// ⚠ 规则侧已知后果（非缺陷）：本卡被赢走/离场时 `SealCard` 建立的封印关系按既有连带规则处理——
    ///   封印牌回各自 OWNER 手牌。卡文没写去向，故不另造规则。
    /// </summary>
    public static class CQ033_xuerouzhiwu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ033_xuerouzhiwu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 准备步骤：每位玩家各选一个自己操控的角色或附属 → 封印在本卡上（不能选本卡）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ033_1_SealEachPlayerPick",
                CardText = "准备步骤强制触发：每位玩家各选择一个其所操控的角色或附属并将其封印在血肉之屋上。"
                         + "（不能选择血肉之屋自身）",
                Timing = EffectTiming.OnTurnStarted,     // 准备步骤（先例 CQ034④ / JC055）
                Forced = true,                           // 卡文「强制触发」⇒ 不问是否发动
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.EachPlayerPick,
                        // Args[5]＝候选修饰：并集（含附属）＋剔除来源卡自身。缺省空＝既有四张卡行为不变。
                        Args = new Array<string> { "争夺区", "类别:角色", "必须", "封印", "任意", "含附属;排除自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "先手优先，双方各自选一个自己操控的角色或附属，选定即封印在本卡上（后选者能看到先选者的结果）。" +
                          "血肉之屋自己不能被选；某方没有可选项时该方跳过（不付出任何东西）。" +
                          "封印是状态、不是死亡：不进墓地、不触发死亡时机，但宿主离场时按既有规则回各自手牌。",
            });

            // ② 结束步骤：隐秘等级高于敌方 且 其上封印 ≥7 ⇒ 赢得本地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ033_2_WinAreaIfSecretAndSevenSealed",
                CardText = "结束步骤强制触发：若你的隐秘等级高于敌方玩家，且有七张或更多牌封印在血肉之屋上，"
                         + "你赢得本地区。",
                Timing = EffectTiming.OnTurnEnded,       // 结束步骤
                Forced = true,
                // 两半都是既有谓词：`隐秘等级高于敌方玩家`（CouncilMarks.SecretLevelHigher，严格高于）
                // ＋ `封印数至少|7`（本卡 `SealedCards.Count`）。`&` 是既有多谓词 AND。
                Condition = new EffectCondition
                {
                    Predicate = "隐秘等级高于敌方玩家&封印数至少|7",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // "你赢得本地区"＝走 AreaManager 的完整赢取流程（不是改归属字段，也不是判局胜利）
                    new EffectAction { Verb = ActionVerb.Win },
                },
                Duration = "瞬时",
                FaqNote = "条件不满足时整条不收集（不问、不入堆叠）。" +
                          "满足则走规则书的赢取地区流程：第 1 步优先权窗口（双方可快速行动）→ 地区进你的计分区 → " +
                          "区内卡归各自牌库底 → 翻新地区；其上封印的牌在宿主离场时回各自手牌。",
            });
        }
    }
}
