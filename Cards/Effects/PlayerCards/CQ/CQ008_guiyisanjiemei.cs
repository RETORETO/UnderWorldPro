using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ008 诡异三姐妹（吸血鬼；王座会；费用 4；红色忠诚 1）。
    /// 卡文：**现身触发：从你的牌库中寻找一张名为诡异三姐妹的牌，展示后将该牌以暗藏者状态置于本地区，然后洗牌。
    ///        准备步骤触发：若你操控三个名为诡异三姐妹的角色，你可以从你的牌库中寻找一张独有吸血鬼角色牌，
    ///        将该牌放置进场并位于目标地区，然后洗牌。同名角色该能力每回合只能触发一次。**
    ///
    /// 两条：
    ///  ① 现身触发 → `Search{卡名:诡异三姐妹, 暗藏进场, 展示, 牌库}`。
    ///     · 时机 `UncoverTrigger`（现身触发，C 组），卡文无「强制触发」⇒ `Forced=false`；
    ///     · 「以暗藏者状态置于**本地区**」＝去向 `暗藏进场`：`ApplySearchDestination` 会**先** `SetCovert(true)`
    ///       再进场（与 `TurnManager` 派遣暗藏者同序），落点由 `ResolveSearchArea` 推＝来源所在地区；
    ///       ⚠ **不要**声明 `NeedsAreaTarget`/目标地区 —— 那会变成"玩家自选地区"，与卡文"本地区"不符；
    ///     · 「**展示后**」＝`Args[2]` 写 `展示`：`ResolveSearchFor` 的 `HasArg(action,"展示")` 会在落位后
    ///       `RevealCardPublicly`（先例 JC007/JC025「展示该牌后置于你的手中」）；
    ///     · 「然后洗牌」是检索的**内置收尾**，不要另加 `Shuffle` 动作（会把刚放上场的牌洗回去）。
    ///  ② 准备步骤触发 → 条件 `操控同名角色`（new：`诡异三姐妹,3`）＋ `Search{独有;类别:角色;子类别:吸血鬼, 进场, …}`。
    ///     · 时机 `OnTurnStarted`（准备步骤，先例 CQ034/JC055/CQ027）；
    ///     · 「**你可以**…寻找」⇒ `Args[5]="可以"`（A53：只有卡文写"可以寻找"时才放开"不找"）；
    ///     · 落点「**位于目标地区**」⇒ 声明 `Target.Kind=Area`，检索去向 `进场` 会**优先取 targetAreaId**
    ///       （`ResolveSearchArea`："本次结算显式给定的目标地区优先"）；
    ///     · 「同名角色该能力每回合只能触发一次」⇒ **两条一起**（NP71 用户裁定 2026-11-19）：
    ///       `MaxUsesPerTurn=1` 按**实例**计次（"全部可触发，按实例各算各的"）＋
    ///       `SameNameOncePerTurn=true` 按**卡名**去重（"同名角色发动一样的效果只会生效一次"）。
    ///       ⚠ 只写 `MaxUsesPerTurn` 时三张同名会各触发一次（与卡文不符，此前登记为 NP71）；
    ///     · 「独有吸血鬼角色牌」＝`独有;类别:角色;子类别:吸血鬼`（`;`＝AND；`独有` 判 `UniqueField` 非空，
    ///       A57 用户口径"UniqueField 不为空就是独有卡"）。
    /// </summary>
    public static class CQ008_guiyisanjiemei_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ008_guiyisanjiemei", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 现身触发：从牌库找另一张「诡异三姐妹」→ 展示 → 以暗藏者状态置于本地区 → 洗牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ008_1_UncoverSearchSisterCovert",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,                            // 卡文无「强制触发」起头 ⇒ 可选（8.3.3）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // [筛选＝卡名] [去向＝暗藏进场（先翻面再进场）] [附加＝展示] [范围＝整个牌库]
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "卡名:诡异三姐妹", "暗藏进场", "展示", "牌库" },
                    },
                },
                Duration = "瞬时",
                CardText = "现身触发：从你的牌库中寻找一张名为诡异三姐妹的牌，展示后将该牌以暗藏者状态置于本地区，然后洗牌。",
                FaqNote = "「本地区」＝**本卡现身时所在地区**（不是由玩家另选）。找到的牌**先翻面成暗藏者再进场**，" +
                          "所以它不会触发自己的「进场触发」，只会在之后被翻面时触发「现身触发」。" +
                          "牌库里没有同名牌时检索**照样洗牌**（卡文的「然后洗牌」是必做收尾，不是「找不到就不洗」）。",
            });

            // ② 准备步骤触发：操控三个同名牌 ⇒ 可检索一张独有吸血鬼角色牌放进目标地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ008_2_PrepareStepSearchUniqueVampire",
                Timing = EffectTiming.OnTurnStarted,       // 准备步骤（先例 CQ034 / JC055 / CQ027）
                Forced = false,                            // 「你可以」⇒ 可选
                MaxUsesPerTurn = 1,                        // 按实例计次：三张同名**都能触发**（NP71 裁定）
                SameNameOncePerTurn = true,                // 按卡名去重：同名同效果每回合只**生效**一次
                Condition = new EffectCondition
                {
                    Predicate = "操控同名角色",
                    Param = "诡异三姐妹,3",
                },
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    // [筛选] [去向＝进场（落在本次结算的目标地区）] [附加＝无] [范围＝牌库] [谁＝自己] [可以寻找]
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string>
                        {
                            "独有;类别:角色;子类别:吸血鬼", "进场", "", "牌库", "自己", "可以",
                        },
                    },
                },
                Duration = "瞬时",
                CardText = "准备步骤触发：若你操控三个名为诡异三姐妹的角色，你可以从你的牌库中寻找一张独有吸血鬼角色牌，" +
                           "将该牌放置进场并位于目标地区，然后洗牌。同名角色该能力每回合只能触发一次。",
                FaqNote = "「操控三个」只数**正面**角色：暗藏者（例如①刚放进来的那张）**不算**，" +
                          "本卡自身在场上时算一个。「该能力每回合只能触发一次」＝按**能力**计次，三张同名在场也只触发一次。" +
                          "找出来的牌**正面进场**（与①的暗藏进场不同），会触发它自己的进场触发。",
            });
        }
    }
}
