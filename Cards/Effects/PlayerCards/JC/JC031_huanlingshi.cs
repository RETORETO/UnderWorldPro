using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC031 唤灵师 效果（角色，吸血鬼/法师，王座会）。
    /// 卡文：触发：每当另一个本方角色死亡时，你可以令目标玩家弃一张手牌。
    ///      若死亡的是吸血鬼角色，则改为可以令目标玩家随机弃一张手牌。该能力每回合只能发动一次。
    ///
    /// 实现（全部复用既有原语 + 本轮补齐"门禁 + 分支"双条件）：
    ///  · **触发时机** ＝ `OnCardDied`（死亡行为时、卡离场之前广播；P1 已接）；
    ///  · **门禁条件** ＝ `DiedAllyCharacter`（"另一个本方角色"：是角色 ∧ 控制者＝来源控制者 ∧ **非来源自身**）；
    ///  · **分支条件** ＝ `DiedVampireCharacter`（**新增谓词**：死亡卡当前实际子类别含「吸血鬼」，
    ///    与 `TargetRestriction.CurrentSubCategory` 同口径，含运行期授予）→ 满足走 `Actions`（随机弃），
    ///    不满足走 `ElseBranch`（弃牌者自选）；
    ///  · **目标玩家** ＝ K24（`Kind=Player`）：触发入堆叠前可选任意合法玩家，包括自己；
    ///  · **弃牌** ＝ `Discard{1, "目标玩家", 随机/自选}`（`ResolvePlayerSide` 支持"目标玩家"）；
    ///  · **每回合只能发动一次** ＝ `MaxUsesPerTurn = 1`（成功入栈即登记，放弃不计）；
    ///  · **"你可以"** ＝ `Forced = false`（非强制触发，玩家可在触发排序窗放弃；也可在选择目标玩家时取消）。
    /// </summary>
    public static class JC031_huanlingshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC031_huanlingshi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC031_1_DiscardOnAllyDeath",
                Timing = EffectTiming.OnCardDied,
                MaxUsesPerTurn = 1,
                CountTriggerUseOnPush = true,
                Forced = false,          // "你可以" → 非强制
                Condition = new EffectCondition
                {
                    Predicate = "DiedAllyCharacter",          // 门禁：另一个本方角色死亡
                    BranchPredicate = "DiedVampireCharacter", // 分支：若死亡的是吸血鬼角色
                    // 【2026-09·用户口径】卡文"则**可以**改为…"的那个"可以"＝死亡者是吸血鬼时，
                    // **弹选择框让发动效果的玩家选**"是否要求随机弃"：
                    //  · 选「是」→ `Actions`（随机弃）；选「否」→ `ElseBranch`（对手按原来的逻辑自己选）。
                    // 用户拍板时机＝**结算时问**（选完目标玩家、真正弃牌之前）。
                    // 非吸血鬼死亡时不弹框（门禁/分支判定不满足 → 直接走 ElseBranch）。
                    AskBranch = true,
                    AskPrompt = "死亡的是吸血鬼角色：是否改为令目标玩家**随机**弃一张手牌？（选『否』＝由该玩家自己选一张弃）",
                    AskYesLabel = "要求随机弃牌",
                    AskNoLabel = "由目标玩家自选弃牌",
                    ElseBranch = new Array<EffectAction>
                    {
                        // 非吸血鬼（或发动者选"否"）：由**目标玩家自己**选一张弃（自选）
                        new EffectAction { Verb = ActionVerb.Discard, Args = new Array<string> { "1", "目标玩家", "自选" } },
                    },
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    // 【2026-09 用户裁定】**"目标玩家"＝任意玩家（含自己）** ⇒ **不加** `Restrictions`
                    // （空＝任意；`Enemy`＝对手 / `Friendly`＝本方）。原先写 `Enemy` 属收窄，已按裁定移除。
                },
                Actions = new Array<EffectAction>
                {
                    // 吸血鬼：改为**随机**弃一张（不由该玩家挑选）
                    new EffectAction { Verb = ActionVerb.Discard, Args = new Array<string> { "1", "目标玩家", "随机" } },
                },
                Duration = "瞬时",
                CardText = "每当另一个本方角色死亡时，你可以令目标玩家弃一张手牌。若死亡的是吸血鬼角色，则改为可以令目标玩家随机弃一张手牌。",
                FaqNote = "另一个本方角色死亡时，可指定任一合法玩家（包括自己）自选弃一张手牌。若死亡的是吸血鬼角色，你可以改为令该玩家随机弃一张。每回合一次。",
            });
        }
    }
}
