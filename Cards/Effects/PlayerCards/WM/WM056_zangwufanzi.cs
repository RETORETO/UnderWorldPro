using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM056 赃物贩子（角色 / 人类·罪犯·商人 / 方碑序列 / 费用1 / 战力1）。
    ///
    /// 卡文：
    ///   行动2：将**相邻地区**上的一个本方势力标志移动到**本地区**。
    ///   该能力每回合只能发动一次。
    ///
    /// 落地十问要点：
    ///  · 「行动2」＝`CharacterActivated` ＋ `ActivateWindow="行动"` ＋ `Cost=2`（JC032 同款）；
    ///    **卡文没写"横置"** ⇒ 不设 `ActivateCondition`（横置会让本角色无法再攻击/阻挡，属实质代价）。
    ///  · 「每回合只能发动一次」＝`MaxUsesPerTurn=1`（K23；按**卡实例**计，版本号变动时重置）。
    ///  · 「相邻地区」＝`NeedsAreaTarget` ＋ `AreaTargetAdjacentOnly`（DQ018 加州一号公路建立的口径：
    ///    线性槽位 ±1、且不含来源自身所在地区）。**候选枚举与权威门禁共用**
    ///    `EffectEngine.GetLegalAreaTargets`，故不会出现"选了也白选"。
    ///  · 「相邻地区上的一个本方势力标志」＝`RemoveToken{势力标志, 1, 自己, 目标地区}`；
    ///    「移动到本地区」＝`PlaceToken{…, 自身}`——缺省落点就是 `source.ZoneDetailId`（本地区）。
    ///  · 🔴 数量必须走 `$X`（`ValueExpr="上一条动作数量"`），**不能写死 1**：
    ///    相邻地区若没有本方标志，`RemoveToken` 登记 0，而写死 1 会让 `PlaceToken` **凭空造一枚标志**。
    ///    `RemoveToken` 自 2026-11-09 起即使移除 0 也登记动作结果（正是为这类"等量搬运"服务）。
    /// </summary>
    public static class WM056_zangwufanzi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM056_zangwufanzi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM056_1_MoveAdjacentPowerMark",
                CardText = "行动2：将相邻地区上的一个本方势力标志移动到本地区。该能力每回合只能发动一次。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 2,
                MaxUsesPerTurn = 1,
                Forced = false,
                NeedsAreaTarget = true,
                AreaTargetAdjacentOnly = true,
                ValueExpr = "上一条动作数量",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveToken,
                        // [类型, 数量, 归属, 地区]；地区＝本次选定的"相邻地区"
                        Args = new Array<string> { "势力标志", "1", "自己", "目标地区" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        // [类型, 数量, 去重标签(空＝不去重), 落点]；落点"自身"＝本卡所在地区（本地区）
                        Args = new Array<string> { "势力标志", "$X", "", "自身" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "行动2（每回合一次）：从**相邻地区**（槽位 ±1，不含本地区）取一枚本方势力标志放到本地区；"
                        + "相邻地区没有本方标志时什么也不发生（不会凭空生成标志）。",
            });
        }
    }
}
