using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ020 湖中夫人 效果（角色，费用 3 ＋ 白忠诚 1；副名 赐剑者；化身/女巫；星空；圣贤）。
    /// 卡文：**非资产　【隐秘】传闻
    ///        额外费用：若你操控名为阿瓦隆隐士的角色，则湖中夫人的费用减少2。
    ///        行动0：在另一个目标角色上放置一个［黑眼］、［黑刀］或［黑星］能力图标标志，该能力每回合只能发动一次。**
    ///
    /// 已落地：
    ///  ① 非资产（手牌期词条，`KeywordEffects.NonAsset`）；
    ///  ② 【隐秘】传闻（先例 WM016：持续授予关键词"传闻"＋前提"本方秘社有【隐秘】"）；
    ///  ③ 条件减费（**NP06-B 方案 A**）＝`ExtraCostSpec.ConditionKind=ControlsNamedCharacter`：
    ///     判"控制者是否操控名为阿瓦隆隐士的正面角色"，成立减 2、不成立按全价 —— **永不阻塞打出**。
    ///     ⚠ 卡文写在「额外费用：」抬头下，但语义是**费用减少**（没有可支付项），不得实现成"必须付 2"。
    ///     ⚠ 现卡池有两张「阿瓦隆隐士」（JC071 / LC012），按卡名完全相等判定 ⇒ 两张都算（符合卡文）。
    ///
    /// 暂缓：无。④ 于 2026-11-19 复核后落地（激活链路本来就有模式窗，见该条注释）。
    /// </summary>
    public static class CQ020_huzhongfuren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ020_huzhongfuren", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "CQ020_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 【隐秘】传闻（先例 WM016）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ020_2_FamousIfSecret",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【隐秘】传闻",
                FaqNote = "本方秘社有【隐秘】标志时本卡才具有传闻；传闻触发＝被从手牌/牌库置入墓地时封印到目标角色上。",
            });

            // ③ 额外费用：若你操控名为阿瓦隆隐士的角色，费用 -2（方案 A：条件种类＝按卡名查场上角色）
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.ConditionalDiscount,
                Mandatory = false,                                   // 「若…则减」；不满足＝全价打出，永不阻塞
                ConditionKind = ExtraCostDiscountCondition.ControlsNamedCharacter,
                ConditionParam = "阿瓦隆隐士",
                DiscountAmount = 2,
            };
            data.ExtraCostDescription = "若你操控名为阿瓦隆隐士的角色，则湖中夫人的费用减少2";
            data.IsExtraCostMandatory = false;

            // ④ 行动0：在**另一个**目标角色上放一个［黑眼］/［黑刀］/［黑星］能力图标标志（每回合一次）
            //
            // 【2026-11-19 复核纠错】原注释写"激活能力的三选一没有交互通道"——**已推翻**：
            // 激活链路同样有模式窗（`EnsureTriggerModeThenPush` 写 `StackEntry.ModeIndex`，
            // 结算走 `ActionsFor(modeIndex)`），先例 XQ022（`CharacterActivated` ＋ 两个 Modes）、JC110、DQ008。
            // 当时只查了 `ActivateAbility` 的入参签名，没跟到它调用的 `EnsureTriggerMode*`。
            //
            // 形态要点：
            //  · 「行动0」＝行动窗口＋费用 0（`ActivateWindow="行动"`、`Cost=0`）；
            //  · 「**另一个**目标角色」⇒ `CanTargetSelf=false`（JZ012 同款）；卡文没写阵营 ⇒ 双方角色都可选；
            //  · 「该能力每回合只能发动一次」⇒ `MaxUsesPerTurn=1`（按实例，A/NP71 裁定）；
            //  · 三个选项各放**标志**（卡文有「标志」二字）⇒ `PlaceCounter`，不是 `Gain`。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ020_4_PlaceIconMarker",
                CardText = "行动0：在另一个目标角色上放置一个［黑眼］、［黑刀］或［黑星］能力图标标志，"
                         + "该能力每回合只能发动一次。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 0,
                Forced = false,
                MaxUsesPerTurn = 1,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = false,          // 「另一个」
                },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "放置一个［黑眼］能力图标标志（+1 调查）",
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.PlaceCounter,
                                Args = new Array<string> { "黑眼", "1", "目标" },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "放置一个［黑刀］能力图标标志（+1 战斗）",
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.PlaceCounter,
                                Args = new Array<string> { "黑刀", "1", "目标" },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "放置一个［黑星］能力图标标志（+1 势力）",
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.PlaceCounter,
                                Args = new Array<string> { "黑星", "1", "目标" },
                            },
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "三个选项只能选一个（模式窗）；每回合只能发动一次。"
                        + "放的是**标志**（可被复制/搬移，每个提供 +1 对应能力图标）。",
            });
        }
    }
}
