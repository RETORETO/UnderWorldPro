using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM060 多情达莉娅（角色 / 人类·罪犯 / 费用 5 / 方碑序列 / 子卡名：夜之花）。
    ///
    /// 卡文（`WM060_duoqingdaliya.tres` 的 `Effects`，已补全、不再截断）：
    ///   【暴露】公开
    ///   现身触发：在本地区上放置X个本方势力标志。X等于本地区的其他本方罪犯数量之和。
    ///   触发：每当一个其他本方罪犯进场时，抓一张牌，然后弃一张牌，遏制2。
    ///
    /// 注意：卡面**只有上面三条**。此处历史上曾有一行「进场时，抓一张牌，然后弃一张牌，遏制2。」，
    ///   那是生成器断句 bug（`进场时` 被误当条目起点）从上一句里切出来的残句，卡面并不存在；
    ///   生成器已修（`工具/生成效果台账.py` 的 `CUT_RE`），该行也已从注释里删除。
    ///   同理 `EffectId` 从 `WM060_2` 直接跳到 `WM060_4` —— 中间那个 `WM060_3` 就是被删掉的假条目编号。
    ///   按接入门禁「已存在的 EffectId 不得改名」，`WM060_4` 保持原编号不动，**不是两条效果**。
    ///
    /// 落地：
    ///  · ①「【暴露】公开」＝**条件授予**（`PrereqSpec{CouncilMark,暴露,1}` ＋ `ContinuousGrants{公开}`）；
    ///    不能写成无条件 —— 没标志时也生效是最隐蔽的一类错（WM040 同款）。
    ///  · ②「X＝本地区的其他本方罪犯数量」＝`ValueExpr` 八段计数
    ///    `计数:区域:争夺区:角色:自己:罪犯:本地区:排除自身`
    ///    （`排除自身`＝「**其他**」；`本地区`＝对比来源卡所在地区；角色计数不含暗藏者），
    ///    动作参数写 `"$X"`（`SubstituteValueArgs` 在每条动作执行前替换；X=0 时该触发不收集）。
    ///  · ③「每当一个**其他本方罪犯**进场」＝`EnterTriggerOther` ＋ `EventCardRelation="本方"`
    ///    ＋ `EventCardFilter="类别:角色;子类别:罪犯"` ＋ `EventCardExcludeSelf`，
    ///    再依次抓一张 → **自己选**弃一张 → 遏制对手 2（后两步 `ThenDependent`）。
    ///    （早期台账把这一条记成"数据里被截断"，实际卡文早已补全，见 `SCN-WM060-OTHER-CRIMINAL-ENTER`。）
    /// </summary>
    public static class WM060_duoqingdaliya_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM060_duoqingdaliya", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】公开 —— 条件授予
            var pub = KeywordEffects.Public();
            pub.EffectId = "WM060_1_ExposedPublic";
            pub.CardText = "【暴露】公开";
            pub.ContinuousPrereq = "本方秘社有【暴露】标志";
            pub.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            pub.FaqNote = "本方秘社上有【暴露】标志时本卡才具有「公开」；标志被移除后立即失去（实时求值）。";
            data.EffectDataList.Add(pub);

            // ② 现身触发：放置 X 个本方势力标志（X＝本地区其他本方罪犯数）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM060_2_UncoverPlaceTokensByOtherCriminals",
                CardText = "现身触发：在本地区上放置X个本方势力标志。X等于本地区的其他本方罪犯数量之和。",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                ValueExpr = "计数:区域:争夺区:角色:自己:罪犯:本地区:排除自身",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        // [类型, 数量($X), 去重标签(空=不启用), 落点(缺省=来源所在地区)]
                        Args = new Array<string> { "势力标志", "$X" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只数**本地区**的**其他本方罪犯角色**（不含本卡自己，按 `排除自身`；角色计数不含暗藏者）。"
                        + "本地区没有其他本方罪犯时 X=0，本次触发不收集、不放标志。",
            });

            // 其他本方罪犯进场时：抓一张，然后弃一张，遏制2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM060_4_EnterDrawDiscardCurb",
                CardText = "触发：每当一个其他本方罪犯进场时，抓一张牌，然后弃一张牌，遏制2。",
                Timing = EffectTiming.EnterTriggerOther,
                Scope = ZoneScope.AreaZone,
                EventCardRelation = "本方",
                EventCardFilter = "类别:角色;子类别:罪犯",
                EventCardExcludeSelf = true,
                Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "自己", "自选" },
                        ThenDependent = true,      // 「然后」：抓牌后手牌必不为空，弃牌恒可完成
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Curb,
                        Args = new Array<string> { "2", "对手" },   // 被遏制者＝对手（写全，防误读）
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "抓牌 → **自己选**弃一张 → 遏制对手 2（对手按地区分配移除 2 个本方势力标志）。",
            });
        }
    }
}
