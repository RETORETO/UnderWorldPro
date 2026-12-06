using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.LC
{
    /// <summary>
    /// MSLC03_jingchaju（洛杉矶警察局）—— 洛城（LC）秘社批次 2。
    ///
    /// 卡文（来源 Card.xml，`<set num="203">洛城`，`灰·国家机构`）：
    ///   持续：构筑时你的牌组中只能包含【灰】和【中立】派系的牌。
    ///   触发：在每局游戏开始时，你获得1【名誉点】。当你放弃一局游戏时，你失去1【名誉点】。
    ///   行动1，横置：将支援牌库洗牌。
    ///   行动，支付2【名誉点】或3，横置：选择目标城市地区，若该地区没有本方角色，
    ///                                     则在该地区生成一个警察指示物角色。
    ///   初始手牌：6。
    ///
    /// 【2026-11-08 用户口径变更】原按官方 FAQ「名誉点、支援牌库为战役模式专用 ⇒ 对战中无法生效」
    /// 整张挂起。用户新口径："**名誉点后续改为了对战可以使用的资源，当做一种放置在秘社上的指示物**"
    /// ＋"所有秘社对战都可使用；**对战中无法使用的效果跳过**"。逐条重判：
    ///  · ✅ 构筑限制（灰＋中立）；
    ///  · ✅「每局游戏开始时，你获得 1 名誉点」——名誉点已是对战资源 ⇒ `OpeningEffectList`
    ///    （`GameInitializer.StartMatch` 在秘社就位后执行一次）；
    ///  · ⏭「当你**放弃一局**游戏时，你失去 1 名誉点」——**跳过**：对战一局即整场，没有"放弃一局"
    ///    这个动作（战役里是"打多局中的某一局"）。缺的是动作而不是资源，故不属于新口径的覆盖范围；
    ///  · ⏭「行动1，横置：将**支援牌库**洗牌」——**跳过**：支援牌库是战役模式专属牌堆，对战没有；
    ///  · ✅「行动，支付 2 名誉点**或** 3，横置 → 目标城市地区无本方角色 ⇒ 生成警察指示物角色」。
    ///
    /// 实现要点：
    ///  · 二选一费用＝`Cost = 3` ＋ `RenownAltCost = 2`（缺省先试名誉点、不够则扣 3 费用；
    ///    门禁 `ActivateEligibility` 与实扣 `EffectEngine.ActivateAbility` **同源**判 `HasRenown`）；
    ///  · 目标城市地区＝`NeedsAreaTarget = true` ＋ `PlayAreaSubCategory = "城市"`
    ///    （地区子类别来自地区模板 `SubCategory`，见 `AreaManager.AreaHasSubCategory`）；
    ///  · 「若该地区没有本方角色」＝**动作级** `RequirePredicate = "地区无本方角色"`：
    ///    卡文是"选择…，若…则生成"——**选地区本身不受条件约束**，只有"生成"这一步受约束。
    ///    挂到 `EffectData.Condition` 会让"地区已有本方角色"时**根本不能发动**（与卡面相反）；
    ///  · 「生成一个警察指示物角色」＝`GenerateToken{"TK003_jingcha", 1, "目标地区"}`。
    ///    指示物先有 `TK003 警察` 的 `.tres` 定义（规则书 2.1：指示物"规则未定义"、
    ///    `14_标志和状态.md` 只说"通用指示物｜卡/角色｜**逐卡定义**"），再由原语实例化进场。
    /// </summary>
    [GlobalClass]
    public partial class MSLC03_jingchaju : CouncilCardData
    {
        /// <summary>警察指示物角色＝`Cards/Data/PlayerCards/TK/TK003_jingcha.tres`（公开、人类/警察）。</summary>
        public const string PoliceTokenUid = "TK003_jingcha";

        public MSLC03_jingchaju()
        {
            // —— 开局一次：你获得 1 名誉点（放在本方秘社上的指示物） ——
            OpeningEffectList.Add(new EffectData
            {
                EffectId = "MSLC03_1_GainRenownAtGameStart",
                Timing = EffectTiming.Continuous,      // 开局效果由 StartMatch 直接结算，不走事件总线
                ContinuousEffect = "每局游戏开始时获得一个名誉点指示物（放在本方秘社上）",
                Forced = true,
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        // 开局效果的来源就是**本方秘社实例** ⇒ 对象写"自身"，落点即秘社卡
                        Args = new Array<string> { global::Script.Manager.EffectEngine.RenownMarker, "1", "自身" },
                    },
                },
                Duration = "常驻",
                FaqNote = "『每局游戏开始时获得 1 名誉点』＝开局效果（`OpeningEffectList`，每局只跑一次）。"
                          + "『放弃一局游戏时失去 1 名誉点』为战役多局流程专用，对战中无此动作 ⇒ 不实现。",
            });

            // —— 选项1：行动，支付 2 名誉点或 3，横置；目标城市地区无本方角色则生成警察指示物角色 ——
            var opt1 = new CouncilActivationOption { OptionName = "横置·2名誉点或3费·城市地区无本方角色则生成警察指示物" };
            opt1.EffectDataList.Add(new EffectData
            {
                EffectId = "MSLC03_2_GeneratePoliceToken",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 3,
                RenownAltCost = 2,
                Forced = false,
                NeedsAreaTarget = true,                     // 「选择目标城市地区」
                PlayAreaSubCategory = "城市",                // …而且是**城市**地区
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        // [模板UID, 数量, 落点]
                        Args = new Array<string> { PoliceTokenUid, "1", "目标地区" },
                        // 「若该地区没有本方角色」——只约束"生成"这一步
                        RequirePredicate = "地区无本方角色",
                    },
                },
                Duration = "瞬时",
                FaqNote = "『支付 2【名誉点】或 3』：能付名誉点就扣名誉点（不再扣费用），否则扣 3 费用。"
                          + "地区上已有任何本方角色时，能力仍可发动（照样横置、照样付费），只是不生成指示物。",
            });

            ActivationOptions.Add(opt1);
        }
    }
}
