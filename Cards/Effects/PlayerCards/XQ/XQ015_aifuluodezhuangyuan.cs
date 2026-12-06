using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ015 爱弗罗德庄园 效果（附属卡 / 领地，费用 2）。
    /// 卡文：**结附于本方秘社**　持续：所有**你所拥有**的人类角色牌，其人类类别改为吸血鬼类别。
    ///       所有**你所拥有**的非人类且非吸血鬼角色牌，额外具有**奴仆**类别。
    ///       （"拥有"是指所有在游戏开始时位于你牌库中的牌）
    /// FAQ：◆在爱弗洛德庄园成功结附进场后，寻找吸血鬼角色牌（如血族长老、家族传承）的能力
    ///        可直接选择牌库中的人类角色牌。
    ///
    /// 实现（用户 2026-11-04 口径：「不改印刷类别，只改实例类别。但是卡不管在哪都受到这个效果影响，
    /// 并且这个效果根据 owner 影响卡」＋「所有读实例类别的地方统一读有效类别，参考 JC036 初拥」）：
    ///  · **不改印刷类别**：`HasStaticSubCategory`（读模板 SubCategories）不受影响——所以
    ///    "印刷类别为人类"类判定（如 JC036 的打出目标）仍然成立，而"人类角色"类判定不再成立；
    ///  · **改实例类别**：与 JC036 同语义（抹掉"人类"、追加"吸血鬼"），但作用面不同——
    ///    初拥只改**结附的那一张**，本卡改**该玩家拥有的每一张角色牌，不管它在哪个区域**；
    ///  · 实现路径＝**常驻规则 + 读侧改写**（`OwnedSubCategoryRuleSpec` ＋
    ///    `CardInstance.HasSubCategory` / `EffectiveSubCategories` 的钩子）：
    ///    牌库/手牌/墓地里的实例可能还没 `Initialize`，离场又会 `ResetToBaseState` 清账，
    ///    逐实例写授予账本必然漏（这正是"卡不管在哪都受影响"必须走读侧的原因）；
    ///  · **归属按 `OwnerId`**（"拥有"），不是控制者；"你"＝本卡控制者（结附于本方秘社，二者一致）。
    ///  · 判定基准一律**印刷类别**：两条规则才不会互相污染（否则被改成吸血鬼的人类牌会多拿一个奴仆）。
    /// </summary>
    public static class XQ015_aifuluodezhuangyuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ015_aifuluodezhuangyuan", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标：本方秘社（"结附于本方秘社"）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ015_A_RewriteOwnedCharacterSubCategories",
                Timing = EffectTiming.Continuous,          // 常驻规则；`Static` 分支不会登记（会静默失效）
                Scope = ZoneScope.AttachTarget,            // 结附于秘社期间生效
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有你所拥有的人类角色牌类别改为吸血鬼；非人类且非吸血鬼角色牌额外具有奴仆类别",
                OwnedSubCategoryRule = new OwnedSubCategoryRuleSpec
                {
                    ReplaceFrom = "人类",
                    ReplaceTo = "吸血鬼",
                    ExtraSub = "奴仆",
                    ExtraExcludeSubs = new Array<string> { "人类", "吸血鬼" },
                    CharactersOnly = true,
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：所有你所拥有的人类角色牌，其人类类别改为吸血鬼类别。"
                         + "所有你所拥有的非人类且非吸血鬼角色牌，额外具有奴仆类别。",
                FaqNote = "「拥有」＝开局时位于你牌库中的牌 ⇒ 按**拥有者**判，被对手夺控的角色照样受影响；"
                        + "作用范围覆盖牌库/手牌/墓地/场上等**所有区域**（所以检索『吸血鬼角色牌』时"
                        + "能选牌库里的人类角色牌）。印刷类别不变：『印刷类别为人类』类判定仍成立。",
            });
        }
    }
}
