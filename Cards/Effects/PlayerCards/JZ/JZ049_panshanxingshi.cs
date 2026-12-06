using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ049 蹒跚行尸 效果（角色 / 不死生物·食尸鬼，方碑序列，`Cost = 1`）。
    /// 卡文：**迟缓**（该角色横置进场） **进场触发：将目标玩家牌库顶的两张牌置于其墓地。**
    ///
    /// ① 「迟缓」＝持续关键字，本批新增原语：`KeywordEffects.Slow()` ＋ 判定 `SlowKeywordRule`。
    ///  卡面括注已经说明语义（"该角色横置进场"），落点唯一收口 `ZoneManager.MoveToArea`
    ///  （`FireMoved` 之后、`EnterTrigger` 之前，见该方法注释）。
    ///  **不是**本卡自己写"进场时横置自己"的动作——那样在"效果置入/衍生物生成"等非打出路径上会漏，
    ///  而且会与"进场触发看到的应是已横置"的时序打架。
    ///
    /// ② 进场触发：
    ///  · 目标 ＝ `Kind=Player` + `NeedsSelection`（"目标玩家"＝任意玩家，含自己；按 K24 入堆前选定锁定）；
    ///  · 动作 ＝ `MillTopToGraveyard{"2","目标玩家"}`——磨**那位玩家**的牌库、进**那位玩家**的墓地；
    ///    ⚠ 不能写成"自己"，卡文写的是"其墓地"；判据与 XQ038① 同一实现。
    /// </summary>
    public static class JZ049_panshanxingshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ049_panshanxingshi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 迟缓（该角色横置进场）
            var slow = KeywordEffects.Slow();
            slow.EffectId = "JZ049_1_Slow";
            slow.CardText = "迟缓（该角色横置进场）";
            data.EffectDataList.Add(slow);

            // ② 进场触发：目标玩家牌库顶两张 → 其墓地
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ049_2_MillTwoTargetPlayerOnEnter",
                CardText = "进场触发：将目标玩家牌库顶的两张牌置于其墓地。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    // 不加 Restrictions：卡文只写"目标玩家"＝任意玩家（含自己）
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MillTopToGraveyard,
                        Args = new Array<string> { "2", "目标玩家" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场时本角色已横置；指定一位玩家（任意，含自己），把该玩家牌库顶两张置入其墓地。",
            });
        }
    }
}
