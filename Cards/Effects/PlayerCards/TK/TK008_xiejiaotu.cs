using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK008 邪教徒 效果（**指示物角色** `CategoryFlag = 33`，`Cost = -1`；人类／邪教徒；鸣钟教派）。
    /// 卡文：**行动：牺牲三个邪教徒角色：毁灭目标地区。**
    ///
    /// 三段拆解——每一段都用既有原语，零新引擎改动：
    ///  · 「行动」＝`CharacterActivated` ＋ `ActivateWindow = "行动"`（自己的行动步骤、堆叠为空）。
    ///    ⚠ 卡文**没有**「行动N」⇒ 不写 `Cost`（缺省 0）；不收费用，收的是下面的牺牲代价。
    ///  · 「牺牲三个邪教徒角色」在**冒号之前** ⇒ 是**发动代价**，不是效果动作，也不是 `ExtraCost`
    ///    （`ExtraCost` 只在"打出"时收）。用 `SacrificeManyCost`（NP48，与 CQ027「牺牲三个角色」同源）：
    ///    `Count = 3` ＋ `Detail.SubCategories = ["邪教徒"]`（候选口径复用 `IsLegalSacrifice`，
    ///    暗藏者默认不可牺牲、含**自身**（本卡就是邪教徒，卡文没写"另一个"））。
    ///    候选不足 3 个 ⇒ `ActivateEligibility` 直接拒绝发动，不产生任何副作用。
    ///  · 「毁灭目标地区」＝**发动时选定一个地区**（`NeedsAreaTarget`）＋ `DestroyArea{ "目标地区" }`。
    ///    ⚠ 这里**不能**写 `Target.Kind = Area`：`TargetKind.Area` 表达的是"地区**槽位**"，
    ///    目标实例必须是 `CardZone.AreaZone` 里的卡，而地区卡实例不在那个区
    ///    （`TargetValidity.CheckZoneAndFace` 直接判 `LeftZone`）⇒ 激活路径会以"目标不合法"拒绝，
    ///    表现为"能力永远点不动"。`NeedsAreaTarget` 才是"由发动者另选一个地区"的正确通道
    ///    （与 CQ027「落点由发动者选地区」同一写法）。
    /// </summary>
    public static class TK008_xiejiaotu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("TK008_xiejiaotu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "TK008_1_SacrificeThreeDestroyArea",
                CardText = "行动：牺牲三个邪教徒角色：毁灭目标地区。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Forced = false,                       // 激活能力由玩家主动发动（`Forced` 只影响触发的排序窗）
                SacrificeManyCost = new SacrificeManyCostSpec
                {
                    Count = 3,
                    Detail = new SacrificeCostSpec { SubCategories = new Array<string> { "邪教徒" } },
                },
                NeedsAreaTarget = true,               // 「目标地区」由发动者在入堆叠前选定
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DestroyArea, Args = new Array<string> { "目标地区" } },
                },
                Duration = "瞬时",
                FaqNote = "代价在入堆叠前支付（不可被响应）：牺牲**三个**具「邪教徒」子类别的本方正面角色，"
                    + "可以包含本卡自身；候选不足三个则根本无法发动。之后毁灭所选地区（已毁灭地区再毁灭无效）。",
            });
        }
    }
}
