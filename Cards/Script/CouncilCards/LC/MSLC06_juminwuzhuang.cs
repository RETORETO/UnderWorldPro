using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.LC
{
    /// <summary>
    /// MSLC06_juminwuzhuang（居民武装）—— 洛城（LC）秘社批次 2。
    ///
    /// 卡文（来源 Card.xml，`<set num="206">洛城`，`中立`）：
    ///   持续：构筑时你的牌组中只能包含【中立】派系的牌。
    ///   行动，1，横置：自你的牌库中寻找一张名为无知路人的牌，将该牌放置进场且位于目标城市地区，然后洗牌。
    ///   行动，2，横置：选择不具有魔法领域图标的目标本方人类角色，
    ///                 在该角色上放置一个［黑刀］或+1防御力能力图标标志。
    ///   初始手牌：6。
    ///
    /// 三条全部对战可用（无战役专用内容）：
    ///  · ①「行动1，横置 → 检索无知路人进场到**目标城市地区**」：
    ///    `Search` 筛选 **`名称:无知路人`**（完整卡名相等——`卡名:` 是 `Contains`，会把名字里只是**含有**
    ///    该串的卡一起捞出来，而卡文写的是"**名为**无知路人"；2026-11-16 起 XQ052 的卡名也改为「无知路人」，
    ///    与 JC125 同为合法候选）＋ 去向 `进场`；
    ///    落点由 `NeedsAreaTarget` 的 `targetAreaId` 给出（`ResolveSearchArea` 优先取它），
    ///    地区限定 `PlayAreaSubCategory = "城市"`；
    ///  · ②「行动2，横置 → 目标本方人类角色（无魔法领域）上放一个［黑刀］**或**+1防御力能力图标标志」：
    ///    目标＝`Character` ＋ `Friendly` ＋ `Filter = "子类别:人类;无领域"`；
    ///    两项用 `Modes` 二选一（"放置一个A**或**B" ⇒ 打出时选定，不可反悔）；
    ///    标志本身走 `PlaceCounter`（是**卡上的标志**，不是 `Gain` 授予属性/图标——卡文用了"标志"二字）。
    /// </summary>
    [GlobalClass]
    public partial class MSLC06_juminwuzhuang : CouncilCardData
    {
        /// <summary>［黑刀］能力图标标志的名称（放在角色卡上的指示物）。</summary>
        public const string BlackBladeMarker = GameMarkers.IconBlade;

        /// <summary>卡文中的 +1 防御力标志，每枚提供 +1 防御力。</summary>
        public const string DefenseMarker = GameMarkers.Defense;

        public MSLC06_juminwuzhuang()
        {
            // —— 选项1：行动1，横置；检索一张无知路人，正面进场到目标城市地区，然后洗牌 ——
            var opt1 = new CouncilActivationOption { OptionName = "横置·1费·检索无知路人进场到目标城市地区" };
            opt1.EffectDataList.Add(new EffectData
            {
                EffectId = "MSLC06_1_SearchInnocentIntoCity",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 1,
                Forced = false,
                NeedsAreaTarget = true,
                PlayAreaSubCategory = "城市",                 // 「目标**城市**地区」
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加, 范围(缺省整库), 谁(缺省自己), 可以?, 数量]
                        Args = new Array<string> { "名称:无知路人", "进场", "", "", "", "", "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只找**名为**『无知路人』的那一张（卡名完全相等，只是含有该串的后缀名不算），" +
                          "正面放进所选**城市**地区，然后洗牌。",
            });

            // —— 选项2：行动2，横置；目标本方人类角色（无魔法领域）上放［黑刀］或+1防御力能力图标标志 ——
            var opt2 = new CouncilActivationOption { OptionName = "横置·2费·给本方人类角色放［黑刀］或+1防御力图标标志" };
            opt2.EffectDataList.Add(new EffectData
            {
                EffectId = "MSLC06_2_PlaceIconMarker",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 2,
                Forced = false,
                Target = IconTarget(),
                Actions = new Array<EffectAction>
                {
                    // 缺省（未选模式）＝第一项，保证非模式路径也有确定行为
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { BlackBladeMarker, "1", "目标" },
                    },
                },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "放置一个［黑刀］能力图标标志",
                        CardText = "在该角色上放置一个［黑刀］能力图标标志。",
                        Target = IconTarget(),
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.PlaceCounter,
                                Args = new Array<string> { BlackBladeMarker, "1", "目标" },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "放置一个+1防御力能力图标标志",
                        CardText = "在该角色上放置一个+1防御力能力图标标志。",
                        Target = IconTarget(),
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.PlaceCounter,
                                Args = new Array<string> { DefenseMarker, "1", "目标" },
                            },
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "『不具有魔法领域图标』＝该角色没有任何魔法领域（心灵/神圣/星空/死亡/鲜血）；"
                          + "『［黑刀］或+1防御力』二选一，在发动时选定，入堆叠后不可更改。",
            });

            ActivationOptions.Add(opt1);
            ActivationOptions.Add(opt2);
        }

        /// <summary>两个模式共用的目标声明（本方人类角色、无魔法领域）。</summary>
        private static TargetSpec IconTarget() => new TargetSpec
        {
            Kind = TargetKind.Character,
            NeedsSelection = true,
            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
            StructuredFilter = true,
            Filter = "子类别:人类;无领域",
        };
    }
}
