using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ027 骨根灵主（植物/仙灵/超能力者；仙灵；费用 5）。
    /// 卡文：**【暴露】非资产　混乱　不能移动
    ///        准备步骤触发：将你墓地中的一张角色牌置于你的牌库底，然后在本地区生成一个行尸指示物角色。
    ///        墓地行动，牺牲三个角色：将骨根灵主从墓地放置进场。**
    ///
    /// 本轮落地「混乱」「不能移动」「【暴露】非资产」三条词条；其余两处**不声明**（各有明确缺口，见下）：
    ///  ① 混乱 → `KeywordEffects.Confusion()`（引擎侧 `ConfusionEntryRule` 负责落点随机化）。
    ///  ② 不能移动 → `StaticKind.CannotMoveWhileUnattached`＋`Scope=AreaZone`（与 JZ062 同一写法；
    ///     消费点 `CardManager.MoveCardToArea` 是机动/效果移动/置换的唯一收口，且卡不在场时不拦）。
    ///  ③ 【暴露】非资产 → `KeywordEffects.NonAsset()` ＋ `PrereqSpec=CouncilMark(暴露,1)`。
    ///     用户 2026-11-17 裁定 `A11`：「`【X】` **只管紧邻词条**」⇒ 本卡的"非资产"要有【暴露】才成立
    ///     （同批 CQ034「非资产 【隐秘】传闻」里的"非资产"无前缀 ⇒ 无条件）。
    ///
    ///  ④ 准备步骤触发（`OnTurnStarted`，先例 CQ034/JC055）：
    ///     `MoveToZone{"我方墓地:类别:角色", "牌库底", "正面", "自己"}` → `GenerateToken{TK001_xingshi,1,本地区}`（`ThenDependent`）。
    ///     · 前半段的"从我方墓地挑一张"走 `Args[0]` 的**集合短语**（NP51 落地），挑选复用 `UnsealToArea`
    ///       同一套通道（有网关 → `SelectZoneCard`；无网关 → 确定性兜底取第一张）；
    ///     · `Args[3]="自己"` ＝落在**来源控制者**的牌库底（卡文"**你的**牌库底"），缺省是"拥有者"；
    ///     · 后半段标 `ThenDependent`：前半段在墓地找不到角色牌 ⇒ **不生成空头指示物**（卡文"**然后**"）。
    ///  ⑤ 墓地行动（`Timing=CharacterActivated` ＋ `Scope=Graveyard`，先例 LC026）：
    ///     `SacrificeManyCost{Count=3}` 作发动代价，效果＝`MoveToZone{"自身","争夺区"}`。
    ///     · 牺牲是**代价**：入堆叠之前付、不合法/不足三个 ⇒ 整次发动被拒且无副作用（NP48）；
    ///     · 落点：卡文只说"放置进场"、未写地区 ⇒ 声明 `NeedsAreaTarget`，由发动者对**一个争夺区**做选择
    ///       （来源卡此刻在墓地、没有"本地区"可用；若落到固定地区，卡文会像 XQ010 那样写明"置于地区一"）。
    /// </summary>
    public static class CQ027_gugenlingzhu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ027_gugenlingzhu", Build);

        private static void Build(PlayerCardData data)
        {
            // 混乱
            var confusion = KeywordEffects.Confusion();
            confusion.EffectId = "CQ027_1_Confusion";
            confusion.CardText = "混乱";
            confusion.FaqNote = "进入地区时由 `ConfusionEntryRule` 随机决定落点（有概率仍是原本的地区）。";
            data.EffectDataList.Add(confusion);

            // 不能移动
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ027_2_CannotMove",
                CardText = "不能移动",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "不能移动",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.CannotMoveWhileUnattached },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "在争夺区时不能被移动（机动/效果移动/置换一律不生效）；从墓地/手牌放置进场不算「移动」，照常放行。",
            });

            // 【暴露】非资产（前缀只修饰紧邻词条 ⇒ 要有【暴露】标志才是非资产）
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "CQ027_3_NonAssetIfExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.ContinuousPrereq = "本方秘社有【暴露】标志";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            nonAsset.FaqNote = "A11 裁定：`【暴露】` 只修饰紧邻的「非资产」；标志撤掉即恢复可用于建立资产。";
            data.EffectDataList.Add(nonAsset);

            // ④ 准备步骤触发：墓地角色牌 → 你的牌库底；然后本地区生成一个行尸指示物角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ027_4_PrepareStepGraveCardToDeckBottom",
                Timing = EffectTiming.OnTurnStarted,      // 准备步骤（先例 CQ034 / JC055）
                Forced = false,                           // 卡文未以「强制触发」起头 ⇒ 可选（规则书 8.3.3）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 前半段：从我方墓地挑一张**角色牌** → 我的**牌库底**（不是牌库顶）
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        // [对象＝我方墓地集合短语] [目的区＝牌库底] [朝向＝正面] [牌库归属＝自己]
                        Args = new Array<string> { "我方墓地:类别:角色", "牌库底", "正面", "自己" },
                    },
                    // 后半段：本地区生成一个行尸指示物角色（"**然后**"⇒ 从属段）
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        Args = new Array<string> { "TK001_xingshi", "1", "本地区" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                CardText = "准备步骤触发：将你墓地中的一张角色牌置于你的牌库底，然后在本地区生成一个行尸指示物角色。",
                FaqNote = "两句是**从属**关系：墓地里没有角色牌 ⇒ 前半段不生效，后半段也不生成（不会凭空多个行尸）。" +
                          "落到**牌库底**不是牌库顶；「你的」＝本卡控制者的牌库，不是牌的拥有者。",
            });

            // ⑤ 墓地行动，牺牲三个角色：将骨根灵主从墓地放置进场
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ027_5_GraveyardActionSacrificeThree",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.Graveyard,              // 「**墓地**行动」：来源卡在墓地时生效（先例 LC026）
                ActivateWindow = "行动",
                Forced = false,
                Cost = 0,
                // 【NP48】牺牲三个角色 = 发动代价（入堆叠之前付；不足三个 ⇒ 整次发动被拒且无副作用）
                SacrificeManyCost = new SacrificeManyCostSpec { Count = 3 },
                // 卡文只说"放置进场"、没写地区 ⇒ 由发动者选一个争夺区（来源在墓地，没有"本地区"）
                NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 从墓地放进争夺区（`card = 来源自身`；落点＝NeedsAreaTarget 选定的地区）
                    // 【十问 §4.6 / CQ-F11 同口径】锁定登记的墓地身份：入栈后若离墓/变版，旧条目不从新区域拉回场上。
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        RequireSourceVersionUnchanged = true,
                        Args = new Array<string> { "自身", "争夺区", "正面", "", "", "锁定墓地对象" },
                    },
                },
                Duration = "瞬时",
                CardText = "墓地行动，牺牲三个角色：将骨根灵主从墓地放置进场。",
                FaqNote = "牺牲是**代价**（不是效果步骤）：代价付清后才入堆叠；三个角色由发动者自己选，不得重复同一张；" +
                          "牺牲＝死亡，死亡时机照常各触发一次。" +
                          "「放置进场」的地区卡文未指定 ⇒ 由发动者选择一个争夺区。",
            });
        }
    }
}
