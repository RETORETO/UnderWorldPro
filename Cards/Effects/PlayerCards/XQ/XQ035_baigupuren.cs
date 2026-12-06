using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ035 白骨仆人 效果（角色，不死生物/骷髅/奴仆，方碑序列，费用「—」；能力图标/防御力＝［黑刀］/1）。
    /// 卡文：**白骨仆人不能正面打出或付费现身。
    ///       墓地行动1，将你墓地中的另一张角色牌封印在本方秘社上：将白骨仆人从你的墓地移回场上并横置，
    ///       且置于地区一。该能力每回合只能发动一次。**
    ///       FAQ：◆白骨仆人可作为暗藏者被秘密派遣。
    ///
    /// 实现（**一个新字段、其余全是既有原语**）：
    ///  · 「**不能正面打出或付费现身**」＝ **卡数据级** `PlayerCardData.CannotBePlayedNormally = true`
    ///    （写在 `.tres`，效果脚本不重复声明）。不做 `StaticKind`：静止规则要求"来源卡在场才生效"，
    ///    而本限制恰恰在卡**不在场上**（手牌）时成立（XQ019 熵力化身同款，XQ 批J 已落地）。
    ///    拦两处玩家主动上桌入口：`TurnManager.PlayCard` / `TurnManager.RevealCovert`。
    ///    FAQ「可作为暗藏者被秘密派遣」不受影响 —— 秘密派遣走的是另一条通道，本字段不拦。
    ///  · 「**墓地行动1**」＝ `Timing = CharacterActivated` ＋ `Scope = ZoneScope.Graveyard`
    ///    ＋ `ActivateWindow = "行动"` ＋ `Cost = 1`（LC026 莫洛托夫鸡尾酒的墓地行动同款通道）。
    ///  · 「将你墓地中的**另一张**角色牌封印在本方秘社上」＝ `CardCostSpec{FromZone="墓地", HostSelf=false,
    ///    Filter="类别:角色", ExcludeSource=true}` ＋ `CostAction = Seal{"目标","本方秘社"}`
    ///    （代价动作的对象一律写 `"目标"`＝选中的那张牌，写 `"自身"` 会把来源卡自己封印掉）。
    ///    `ExcludeSource` 是本批新增字段：来源卡此刻**就在同一片墓地**里，不排除会出现"封印自己"。
    ///  · 「将白骨仆人从你的墓地移回场上**并横置，且置于地区一**」＝
    ///    `MoveToZone{"自身","争夺区","正面","","地区一"}`（第 5 参＝本批沿用的**地区落点**通道，
    ///    来源卡此刻在墓地、`ZoneDetailId` 为空，不写落点会"推不出落点就跳过"＝静默失败）
    ///    ＋ `Tap{"自身"}`（标 `ThenDependent`：没回到场就无从横置）。
    ///  · 「该能力每回合只能发动一次」＝ `MaxUsesPerTurn = 1`。
    /// </summary>
    public static class XQ035_baigupuren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ035_baigupuren", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ035_2_GraveyardActionSealThenReturn",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.Graveyard,          // 「**墓地**行动」：来源卡在墓地时生效
                ActivateWindow = "行动",
                Cost = 1,                             // "墓地行动**1**"
                MaxUsesPerTurn = 1,                   // "该能力每回合只能发动一次"
                Forced = false,
                CardCost = new CardCostSpec
                {
                    FromZone = "墓地",                // 候选按来源控制者的墓地收 ⇒ 天然"你墓地中的"
                    HostSelf = false,
                    Count = 1,
                    Mandatory = true,                 // "将…封印"是必须支付的代价（没有候选就不能发动）
                    Filter = "类别:角色",             // "另一张**角色牌**"
                    ExcludeSource = true,             // "**另一张**"：排除白骨仆人自己
                    CostAction = new EffectAction
                    {
                        // 对象写 "目标"＝选中的那张牌；宿主 "本方秘社"＝来源卡控制者的秘社
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "目标", "本方秘社" },
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // "从你的墓地移回场上…且置于地区一"
                    // 【P03·2026-11-13】两条动作动的是**来源卡自己** ⇒ 绑定"入堆叠时的来源版本"
                    // （封印代价付清后才捕获）。入堆叠后若对手用「葬礼」把它从墓地移去牌库，
                    // 结算时不得再从**新区域**把它复活上场。
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "自身", "争夺区", "正面", "", "地区一" },
                        RequireSourceVersionUnchanged = true,
                    },
                    // "…并横置"（回到场之后才谈得上横置）
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        Args = new Array<string> { "自身" },
                        ThenDependent = true,
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                CardText = "墓地行动1，将你墓地中的另一张角色牌封印在本方秘社上：将白骨仆人从你的墓地移回场上并横置，且置于地区一。该能力每回合只能发动一次。",
                FaqNote = "白骨仆人不能正面打出／付费现身，但**可以**作为暗藏者被秘密派遣（FAQ）。"
                        + "墓地行动必须付得出代价（墓地里有另一张角色牌），否则不可发动；"
                        + "回场时是**横置**状态、落在**地区一**。",
            });
        }
    }
}
