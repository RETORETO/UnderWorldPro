using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM027 阴影之道（附属 / 道途·吸血鬼 / 费用 1）。
    ///
    /// 卡文：
    ///   [前缀] 结附于本方秘社 你只能操控至多一个道途。
    ///   触发：当你赢得隐秘对抗时，若你操控吸血鬼角色或本方秘社上有【隐秘】，你可以从敌方玩家牌库顶的
    ///         十张牌中寻找一张牌，将该牌封印在其拥有者的秘社上，然后将其余的牌洗回其牌库。
    ///
    /// 落地要点：
    ///  · 前缀「结附于本方秘社」＝`TargetRules = Council + Friendly`（`.tres` 不带目标规则，缺了整张卡打不出）；
    ///    「你只能操控至多一个道途」＝`StaticKind.UniquePathAtMostOne`（`Timing=Static`，消费点 `PathRule`，
    ///    与 JC034／XQ013 同款）。
    ///  · 条件「赢得隐秘对抗 **且**（操控吸血鬼角色 **或** 本方秘社有【隐秘】）」：
    ///    条件语法只有 `A&B` 与 `A||B`（`&` 结合更紧、没有括号），故写成
    ///    `赢 & 吸血鬼 || 赢 & 隐秘` —— 两条 OR 分支各自带"赢"，语义与卡文一致。
    ///  · 「从敌方玩家牌库顶的十张牌中寻找一张牌」＝`Search` 的 `范围="牌库顶:10"` ＋ `谁="对手"`
    ///    （**先切前十张再筛**，不是先筛再截断，见 `CollectSearchMatches`）；
    ///    筛选为空串＝任意牌（本卡不限制类别）。`Args[5]="可以"` ⇒ 卡文写「你可以」，检索窗可取消。
    ///  · 【2026-12-01·作答者修正】`Args[7]="发动者"`：卡文的主语是「**你**可以从敌方玩家牌库顶的十张牌中
    ///    寻找」⇒ 牌库虽属对手，**挑牌的仍是发动者**。旧行为只靠 `Args[4]="对手"` 把检索窗发给牌库拥有者，
    ///    等于让对手替赢家挑牌（且赢家看不到那十张，效果形同不存在）。`Args[4]` 现在只决定"翻谁的牌库"，
    ///    作答者由 `Args[7]` 显式指定（缺省仍＝牌库拥有者，其它卡零变化）；
    ///    摘牌与"其余洗回其牌库"仍按牌库拥有者收尾。
    ///  · 「封印在**其**拥有者的秘社上」＝新宿主取值 `其拥有者的秘社`（`card.OwnerId` 的秘社；
    ///    不是发动者的秘社，也不是目标卡的拥有者）。
    ///  · 「其余洗回其牌库」＝检索通道收尾对 `searcher`（＝对手）洗牌，本卡不需要再写 `Shuffle`。
    /// </summary>
    public static class WM027_yinyingzhidao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM027_yinyingzhidao", Build);

        private static void Build(PlayerCardData data)
        {
            // 前缀：结附于本方秘社
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // 前缀：你只能操控至多一个道途
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM027_1_UniquePathAtMostOne",
                CardText = "[前缀] 结附于本方秘社 你只能操控至多一个道途。",
                Timing = EffectTiming.Static,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.UniquePathAtMostOne },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "同一玩家至多操控 1 个道途；超出上限时立刻由该玩家选择一个牺牲"
                        + "（规则性结算，不入堆叠，与 JC034／XQ013 同款）。",
            });

            // 触发：赢得隐秘对抗后，从敌方牌库顶十张里找一张封印到其拥有者的秘社
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM027_2_WinDuelSealEnemyTopCard",
                CardText = "触发：当你赢得隐秘对抗时，若你操控吸血鬼角色或本方秘社上有【隐秘】，"
                         + "你可以从敌方玩家牌库顶的十张牌中寻找一张牌，将该牌封印在其拥有者的秘社上，"
                         + "然后将其余的牌洗回其牌库。",
                Timing = EffectTiming.OnSecretDuelWon,   // 平手不广播 ⇒ "赢得"天然成立
                Scope = ZoneScope.AttachTarget,          // 本卡结附在秘社上
                Forced = false,                          // 卡文写「你可以」⇒ 排序窗可放弃（8.3.3）
                // OR 两分支各自带「赢」——条件语法没有括号，`&` 比 `||` 紧，这样写才等价于 赢&（吸血鬼 或 隐秘）。
                Condition = new EffectCondition
                {
                    Predicate = "WinnerIsSelf&操控子类别角色|吸血鬼||WinnerIsSelf&CouncilMarkAtLeast|隐秘,1",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // Args：[筛选(任意牌), 去向(封印), 附加(宿主＝被封印牌的拥有者的秘社),
                        //        范围(敌方牌库顶 10 张), 谁(对手＝翻谁的牌库), 可选性(可以),
                        //        张数(缺省 1 张), 作答者(发动者)]
                        Args = new Array<string>
                        {
                            "", "封印", "其拥有者的秘社", "牌库顶:10", "对手", "可以", "", "发动者",
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "前十张是**先切再筛**：只在那十张里挑；挑不出（或放弃）也照样洗回。"
                        + "封印宿主＝**那张牌自己的拥有者**的秘社（即对手的秘社）。",
            });
        }
    }
}
