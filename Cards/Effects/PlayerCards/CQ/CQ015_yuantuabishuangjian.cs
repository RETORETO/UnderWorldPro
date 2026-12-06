using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ015 元屠、阿鼻双剑 效果（附属 / 武器·装备·圣物，费用 6，领域【鲜血】4）。
    /// 卡文：**结附于目标角色**
    ///       持续：受此结附的角色获得［黑刀］［黑刀］和创伤2，并获得"**行动，横置，将元屠、阿鼻双剑
    ///       移回其拥有者手中：消灭目标角色，然后从其操控者的牌库、手牌和墓地中寻找至多三张同名的
    ///       角色牌，将这些牌封印在本方秘社上，然后令该玩家洗牌。**"的能力。
    ///
    /// 实现（NP76/NP77/NP78，三个原语一个批次）：
    ///  · 打出目标＝角色（"结附于目标角色"，`TargetKind.Character`）；
    ///  · 持续授予落点＝**宿主**：`GrantToHost = true` ＋ `Scope = AttachTarget`；
    ///    ［黑刀］**两条通道都写**（`Icon:黑刀 ×2` 管存在性/展示、`Attribute:战斗 ×2` 管战力数值），
    ///    创伤2 走 `Attribute:创伤 ×2`（与 LC025 白银匕首逐字同款；创伤在战斗获胜时可作伤害转换）；
    ///  · **授予整条激活能力**：`GrantedAbility`（K13 通道，先例 JC019）——
    ///      - `ActivateCondition = "横置本角色;移回拥有者手中"`：
    ///        「横置」作用**宿主**（K13 既定语义），「移回拥有者手中」作用**授予源**（本卡自身），
    ///        由 `ActivateCostSubject = "授予源"` 指定（NP76；缺了它会把宿主移回手牌，灾难性错人）；
    ///      - 门禁：宿主已横置 ⇒ 不能发动（`ActivateCondition` 含"横置本角色"，既有实现）；
    ///        代价对象已离场 ⇒ 不能发动（NP76 新增前置校验）；
    ///      - 动作链：`Destroy{目标}` → `Search{类别:角色;同名 → 封印到本方秘社，三区，上一条动作卡控制者，至多3}`；
    ///      - 检索的"同名"参照＝**刚被消灭的那个角色**（用户 2026-11-21 裁定 Q3），
    ///        由 `DeckSearchFilter` 的 `同名` 段 ＋ `_lastActionCard` 实现（NP77）；
    ///      - 封印张数：宿主固定的去向（"本方秘社"）不再被压成 1 张（NP78）；
    ///      - "然后令该玩家洗牌"：`Search` 收尾按检索者洗牌，检索者＝被消灭角色的控制者 ⇒ 无需另写 Shuffle。
    ///
    /// ⚠ 联机边界：检索交互走 `SelectDeckCard`（牌库候选）。三区并集里落在手牌/墓地的候选
    ///   在联机面板上不会出现（那两块对"检索者"本人可见、对对手不可见，但当前协议只下发牌库候选）。
    ///   单机（含 headless 测试）路径按完整三区取。此边界记入工作台「待复验及限制」。
    /// </summary>
    public static class CQ015_yuantuabishuangjian_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ015_yuantuabishuangjian", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标＝角色（"结附于目标角色"）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ015_2_GrantBladesAndAbility",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,          // 附属：结附于角色时生效
                ContinuousPrereq = "常驻",
                ContinuousEffect = "受此结附的角色获得［黑刀］［黑刀］和创伤2，并获得『行动，横置，将元屠、阿鼻双剑移回其拥有者手中：…』的能力",
                GrantToHost = true,                      // 授予落点＝宿主（结附的角色）
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 2 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 2 },
                    new EffectGrant { Kind = "Attribute", Value = "创伤", Amount = 2 },
                },
                // 【K13】运行期授予的激活能力（以**宿主**为来源；「横置」横置的是宿主）
                GrantedAbility = new EffectData
                {
                    EffectId = "CQ015_G_HostActivatedSlayAndSeal",
                    CardText = "行动，横置，将元屠、阿鼻双剑移回其拥有者手中：消灭目标角色，然后从其操控者的牌库、手牌和墓地中寻找至多三张同名的角色牌，将这些牌封印在本方秘社上，然后令该玩家洗牌。",
                    Timing = EffectTiming.CharacterActivated,
                    ActivateWindow = "行动",
                    // 两段代价：横置宿主（K13 既定）＋ 把**授予源**移回手牌（NP76）
                    ActivateCondition = "横置本角色;移回拥有者手中",
                    ActivateCostSubject = "授予源",
                    Forced = false,
                    Condition = new EffectCondition { Predicate = "Always" },
                    Target = new TargetSpec
                    {
                        Kind = TargetKind.Character,
                        CanTargetSelf = true,    // 十问 §4.4：卡文未写「其他」，宿主可指定自身
                        NeedsSelection = true,
                    },
                    Actions = new Array<EffectAction>
                    {
                        new EffectAction { Verb = ActionVerb.Destroy, Args = new Array<string> { "目标" } },
                        new EffectAction
                        {
                            Verb = ActionVerb.Search,
                            // 【CQ-F09】卡文「消灭目标角色，**然后**从其操控者的牌库、手牌和墓地中寻找…」⇒ 从属段：
                            // 消灭被阻止或目标失效时不检索、不洗牌；检索对象读消灭前操控者快照。
                            ThenDependent = true,
                            // Args: [筛选, 去向, 附加, 范围, 谁, 可选性, 数量]
                            //  · 筛选 `类别:角色;同名`——`同名` 的参照由运行期给（NP77），不能写成字面 `名称:`
                            //  · 附加 `本方秘社`——用户 Q4：本方＝发动者的秘社（NP78 新增落点）
                            //  · 范围 `牌库,手牌,墓地`——三区并集（NP77）
                            //  · 谁 `上一条动作卡控制者`——被消灭角色的死前控制者（NP77 + CQ-F09）
                            //  · `必须`＋`至多3`——"至多三张"是上限，允许少取
                            Args = new Array<string>
                            {
                                "类别:角色;同名", "封印", "本方秘社", "牌库,手牌,墓地",
                                "上一条动作卡控制者", "必须", "至多3",
                            },
                        },
                    },
                    Duration = "瞬时",
                    FaqNote = "代价：横置受此结附的角色，并将元屠、阿鼻双剑移回其拥有者手中。"
                            + "效果：消灭目标角色，再从**该角色的操控者**的牌库/手牌/墓地中找至多三张**与其同名**的角色牌，"
                            + "封印在**发动者的**秘社上，然后令该玩家洗牌。",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "结附期间：宿主获得［黑刀］［黑刀］和创伤2，并获得一条『行动，横置，把双剑移回手中：…』的能力；"
                        + "武器离场或解附即收回（能力与两条授予一起消失）。",
            });
        }
    }
}
