using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ030 阿瓦隆岛的迷雾 效果（附属卡 / 结界，费用 2，组织【圣贤】）。
    /// 卡文：**结附于本方秘社**
    ///       持续：所有本方角色获得 +1 防御力，并失去所有［黑刀］和［白刀］能力图标。
    ///       快速行动 4，牺牲阿瓦隆岛的迷雾：将所有**本回合中死亡**的【圣贤】角色从墓地移回其**拥有者**的手中。
    ///
    /// ① 打出目标＝本方秘社（`TargetRules = Council + Friendly`）。
    ///    ⚠ 卡数据原为 `CategoryFlag = 1`（角色），但卡库 5 张含「结界」的卡里其余 4 张都是 **4（附属）**，
    ///    且本卡 `Defense = -1`、卡文写"结附于本方秘社" —— 2026-11-04 用户确认按**数据笔误**修正为附属(4)。
    ///    若保留"角色"类别，引擎会按"角色进场"结算（双类别卡按角色処理），根本走不到结附分支。
    ///
    /// ② 持续（两条，同一条 `EffectData` 上声明）：
    ///    · **+1 防御**：`IsAura=true` ＋ `ContinuousGrants{Attribute:"防御",1}`。
    ///      **不写 `AuraLocalZoneOnly`** ＝ 作用到该玩家**所有地区**的本方角色（卡文没有"本地区"限定）；
    ///      光环的目标集合本来就取"来源控制者的争夺区卡"（即本方全部角色），天然不含敌方。
    ///    · **失去［黑刀］［白刀］**：`IconSuppression{Icons:["黑刀","白刀"], AllyOnly:true}`。
    ///      `AllyOnly` 是本批新增（缺省 false ＝ JC123 的"全场"旧行为逐字不变）。
    ///    ⚠ 两条都必须 `Timing = Continuous`：写 `Static` 只会 `AddStaticFlag`，登记表恒空、规则静默失效。
    ///    ⚠ 源卡是"结附于秘社的附属" ⇒ 引擎侧两处"源卡须在争夺区"的旧判定本批放宽为"在场上任一区"
    ///      （光环 `ReevaluateAuras` / 图标抑制 `ReapplyIconSuppressions`），否则本卡两条持续全部不生效。
    ///
    /// ③ 快速行动 4，牺牲本卡（`AttachmentActivated` ＋ `ActivateWindow="快速行动"` ＋ `Cost=4`
    ///    ＋ `ActivateCondition="牺牲本卡"`）：代价在**入堆叠之前**支付（牺牲＝死亡，照常广播死亡时机）；
    ///    效果＝新动词 `ReturnDiedThisTurnToHand{"圣贤"}`（本回合死亡时间戳 `CardInstance.DiedTurn`）。
    /// </summary>
    public static class XQ030_awalongdaodemiwu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ030_awalongdaodemiwu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 结附于本方秘社
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ② 持续：+1 防御 ＋ 失去［黑刀］［白刀］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ030_A_AllyDefenseAndIconLoss",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有本方角色获得 +1 防御力，并失去所有［黑刀］和［白刀］能力图标",
                IsAura = true,
                AuraTargetsFaceUpAreaCharacters = true,
                // 不设 AuraLocalZoneOnly：卡文没有"本地区"限定 ⇒ 本方**所有地区**的角色
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                IconSuppression = new IconSuppressionSpec
                {
                    Icons = new Array<string> { "黑刀", "白刀" },
                    AllyOnly = true,
                    FaceUpAreaCharactersOnly = true,
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：所有本方角色获得+1防御力，并失去所有［黑刀］和［白刀］能力图标。",
                FaqNote = "只影响本方角色（按控制者判），敌方角色不受影响；覆盖本方**所有地区**，不限本地区。"
                        + "失去［黑刀］［白刀］＝抹掉这两类图标带来的能力值贡献（不是改卡面印刷）。",
            });

            // ③ 快速行动 4，牺牲本卡：本回合死亡的【圣贤】角色从墓地回拥有者手中
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ030_B_ReturnDiedSagesToHand",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速",             // 卡文"快速行动"；数据侧主流写法是"快速"（含"快速"即快速档）
                ActivateCondition = "牺牲本卡",     // 发动代价：牺牲阿瓦隆岛的迷雾（入堆叠前）
                Cost = 4,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.ReturnDiedThisTurnToHand,
                        // 【FIX04·2026-11-14】卡文【圣贤】是**组织**（Organization），不是子类别：
                        // 真实 LC007 先人魂魄（幽灵/僧侣）、LC014 米达伦（天使/异界）都是 Organization=圣贤。
                        // Args[1]＝筛选维度，缺省「子类别」保持旧语义；本卡显式传「组织」。
                        Args = new Array<string> { "圣贤", "组织" },
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动4，牺牲阿瓦隆岛的迷雾：将所有本回合中死亡的【圣贤】角色从墓地移回其拥有者的手中。",
                FaqNote = "只回收本回合死亡后仍在该次入墓身份的圣贤角色，含牺牲。离墓后重新弃入或磨入墓地的不取。"
                        + "回到**拥有者**手中（被夺控过的角色也回原主手里），不是回到控制者手中。",
            });
        }
    }
}
