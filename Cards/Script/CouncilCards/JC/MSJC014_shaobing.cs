using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.JC
{
    /// <summary>
    /// MSJC014_shaobing （哨兵）—— 用户 2026-09 口径落地。
    ///
    /// 卡文（来源 Card.xml）：
    ///   持续：构筑时你的牌组中只能包含【灰】和【中立】派系的牌，以及其他派系不具有魔法领域图标的牌。
    ///   行动，3，横置：在目标敌方暗藏者上放置一个锁定标志。
    ///   行动，3，横置：选择目标本方角色，将其移动到目标具有锁定标志的角色或暗藏者所在的地区。
    ///   初始手牌：6
    ///
    /// FAQ：① 需先选角色或暗藏者；结算时若指定的暗藏者已响应翻面为角色（反之亦然），**该能力因目标不合法而失效**
    ///      ⇒ 由既有 D16 版本号机制承担（`SetCovert` 会 `BumpVersion`，结算比对不一致即判目标丢失、整条不结算）。
    ///
    /// 实现要点：
    ///  · 构筑限制＝`.tres` 白名单（`AllowedColors = {灰, 中立}` + 例外 `RequireNoDomain`＝不具有魔法领域图标）；
    ///  · ① 目标＝**敌方暗藏者**（`Kind=Covert` + `Enemy`，`AllAreas=true`）＋ `PlaceCounter{"锁定标志","1","目标"}`；
    ///  · ② 目标＝**两个卡目标槽**（`TargetSlots`），因为卡文有两个"目标"：
    ///    槽① "选择目标**本方角色**"（`Character` + `Friendly`）；槽② "**目标**具有锁定标志的角色或暗藏者"
    ///    （`Character` + `IncludeCovert` + `HasCounter("锁定标志")`，`ReferenceOnly = true`＝只作目的地参照）。
    ///    ⇒ 两槽都在**入堆叠前**逐槽由服务端询问（`TurnManager` ①-c），结果写进 `StackEntry.TargetCardUids`；
    ///    ⇒ 目的地用 `Move{"目标","目标2所在地区"}`：**结算时**按槽②暗藏者**当前**所在地区动态解析——
    ///      玩家选谁就去谁那儿；槽②暗藏者翻面/离场 ⇒ 版本号变动 ⇒ `PruneLostMultiTargets` 剔除 ⇒
    ///      目的地为空 ⇒ 移动不发生＝**效果丢失**（用户口径：以暗藏者为目标，不是以地区为目标）。
    ///  · 两种目标都是争夺区卡（cat-1）⇒ 客户端按 `CardPickChannel.Decide` 给"场上高亮 + 左键点选"，
    ///    **不**弹卡面网格窗（用户口径："应当弹出 CAT1"）。
    /// </summary>
    [GlobalClass]
    public partial class MSJC014_shaobing : CouncilCardData
    {
        public MSJC014_shaobing()
        {
            // —— 选项1：行动3，横置；在目标敌方暗藏者上放置一个锁定标志 ——
            var opt1 = new CouncilActivationOption { OptionName = "横置·3费·目标敌方暗藏者上放置锁定标志" };
            opt1.EffectDataList.Add(new EffectData
            {
                EffectId = "MSJC014_1_LockEnemyCovert",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 3,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,                        // "敌方**暗藏者**"
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                    AllAreas = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "锁定标志", "1", "目标" } },
                },
                Duration = "瞬时",
                FaqNote = "结算时若该暗藏者已翻面为角色，则目标不合法（D16 版本号）→ 整条能力失效，标志不放置。",
            });

            // —— 选项2：行动3，横置；选目标本方角色，移动到"具有锁定标志的角色或暗藏者"所在地区 ——
            //
            // 【2026-11-01 用户口径·批次六】"移动角色**并不是以有暗藏者角色的地区为目标，是以暗藏者为目标**，
            // 移动时进入这个暗藏者所在的地区，并且会因为这个暗藏者版本号变动效果丢失"。
            //  ⇒ 两个**卡目标槽**（都是争夺区角色/暗藏者 ＝ cat-1 ⇒ 场上高亮 + 点选）：
            //     槽① 要移动的本方角色；槽② 目标暗藏者/角色（`ReferenceOnly`＝目的地参照）。
            //  ⇒ "锁定者"在**入堆叠之前**由玩家选定（`TurnManager` ①-c 逐槽问、写进 `TargetCardUids`）。
            //  ⇒ 目的地用 `Move{"目标","目标2所在地区"}`：与 JC069 的 `Move{"自身","目标所在地区"}` 同族，
            //    只是"被移动者"是槽①（`目标`）、目的地参照是槽②（`目标2`）——复用同一套 Move 语义，无需新机制。
            var opt2 = new CouncilActivationOption { OptionName = "横置·3费·移动目标本方角色到具锁定标志者所在地区" };
            opt2.EffectDataList.Add(new EffectData
            {
                EffectId = "MSJC014_2_MoveToLockedArea",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 3,
                Forced = false,
                Target = null,                                   // 目标由 TargetSlots 表达（A57 防呆）
                TargetSlots = new Array<TargetSlot>
                {
                    // 槽①：被移动者＝"选择目标本方角色"
                    new TargetSlot
                    {
                        Spec = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                            AllAreas = true,
                        },
                        Optional = false,
                        Label = "要移动的本方角色",
                        Hint = "选一个本方角色，它会被移动到锁定者所在地区",
                    },
                    // 槽②：目的地参照＝"目标具有锁定标志的角色或暗藏者"
                    new TargetSlot
                    {
                        Spec = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            IncludeCovert = true,                   // 角色**或暗藏者**
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.HasCounter },
                            Param = "锁定标志",
                            AllAreas = true,
                        },
                        Optional = false,
                        Label = "具有锁定标志的角色或暗藏者",
                        Hint = "角色会移动到这张牌所在的地区",
                        // 只作**目的地参照**：被移动的只有槽①那个角色，不能对锁定者也跑一遍 Move。
                        ReferenceOnly = true,
                    },
                },
                Actions = new Array<EffectAction>
                {
                    // 【2026-11-01·哨兵② 用户口径】"移动角色**以暗藏者为目标**，移动时进入这个暗藏者所在的地区，
                    // 并且会因为这个暗藏者版本号变动效果丢失"。
                    //  ⇒ 目的地写 `"目标2所在地区"`＝**结算时**按槽②暗藏者（`ReferenceOnly`）**当前**所在地区动态解析，
                    //    不是入堆叠时的静态地区快照；槽②暗藏者翻面/离场 ⇒ `PruneLostMultiTargets` 剔除 ⇒ 读到 null
                    //    ⇒ 目的地为空 ⇒ 移动不发生＝效果丢失（D16）。
                    //  ⇒ 与 JC069 的 `Move{"自身","目标所在地区"}` 同族：警犬移动自身到目标所在地区，
                    //    哨兵移动槽①（`目标`）到槽②（`目标2`）所在地区——复用同一套 Move 语义，不扩写新机制。
                    new EffectAction { Verb = ActionVerb.Move, Args = new Array<string> { "目标", "目标2所在地区" } },
                },
                Duration = "瞬时",
                FaqNote = "结算时若指定的暗藏者已响应翻面为角色（反之亦然），该能力因目标不合法而失效（D16 版本号）。",
            });

            ActivationOptions.Add(opt1);
            ActivationOptions.Add(opt2);
        }
    }
}
