using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ032 癫狂的先知 效果（角色 / 人类·邪教徒，`Cost = 3`，鸣钟教派，`Defense = 1`）。
    /// 卡文：持续：若位于已毁灭的地区，则癫狂的先知获得［黑星］［黑星］和声望。
    ///       行动1，牺牲癫狂的先知：将一张名为诅咒沙漏的牌从本方墓地中放置进场，并结附于本地区。
    ///
    /// 本轮交付 **① 持续**：
    ///  · 「**若位于已毁灭的地区**」＝持续前提 `PrereqKind.SelfAreaDestroyed`（本批新增）——
    ///    判据唯一收口 `AreaManager.IsAreaDestroyed`（毁灭标志在地区卡实例的 `Counters["毁灭标志"]` 上，
    ///    与 `EffectData.AreaTargetDestroyedOnly` 同一个判据）；来源不在任何地区 ⇒ 不满足；
    ///  · 「获得［黑星］［黑星］」＝**两个通道都要写**：`Icon:黑星 Amount=2`（图标存在性/展示）
    ///    ＋ `Attribute:势力 Amount=2`（数值）。只写 Icon 会"图标在、势力没加"（JC045 踩过）；
    ///  · 「和声望」＝`Keyword:声望`。**只授予关键字本身**：声望的触发形态由引擎的
    ///    "运行期授予关键字 → `RuntimeTriggerTemplates` 合成触发"通道自动产生
    ///    （JC011 之所以要显式补一条 `Renown()`，是因为那是**卡面固有**关键字、不会被合成；
    ///    本卡是**运行期授予**，合成通道会接管）。前提失效 ⇒ 授予撤销 ⇒ 触发也自动消失。
    ///
    /// **② 「行动1，牺牲癫狂的先知：将一张名为诅咒沙漏的牌从本方墓地中放置进场，并结附于本地区」**
    /// （2026-11-11 用户裁定"可以扩写搜索区域"后补上）：
    ///  · 代价「牺牲癫狂的先知」＝`ActivateCondition = "牺牲本角色"`（与 JC013 貘、XQ007 圣水同一收口，
    ///    `EffectEngine.PushActivationToStack` 3.5 步在**入堆叠之前**付清；牺牲＝死亡、死亡时机照常触发）；
    ///  · 「从**本方墓地**中」＝`Search` 的 `Args[3]` 范围写 `"本方墓地"`（本轮新增的墓地范围，
    ///    见 `SearchScopeIsGraveyard`：池子换墓地、不摘牌库、**不洗牌**）；
    ///  · 「名为诅咒沙漏的牌」＝筛选 `"名称:诅咒沙漏"`（**完全相等**；`卡名:` 是包含匹配，
    ///    会把「诅咒沙漏（女）」一并命中，卡文写的是"名为"）；
    ///  · 「放置进场，并结附于本地区」＝去向 `"结附"` ＋ `Args[2] = "地区"`
    ///    （`ApplySearchDestination` 的"结附·地区"分支：宿主为 null、落点取来源所在地区）。
    ///    ⚠ 来源卡在这一步**已因代价进墓地**（`ZoneDetailId` 为空），落点由入堆叠时快照的
    ///    `targetAreaId`（"触发时所在地区"）兜住——这正是该快照存在的理由之一。
    /// </summary>
    public static class JZ032_diankuangdexianzhi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ032_diankuangdexianzhi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ032_1_BlackStarsIfAreaRuined",
                CardText = "持续：若位于已毁灭的地区，则癫狂的先知获得［黑星］［黑星］和声望。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本卡所在地区已毁灭",
                // 「若位于已毁灭的地区」＝结构前提：判据唯一收口 `AreaManager.IsAreaDestroyed`。
                // 缺了这条 ⇒ 无条件授予（负例实测：地区未毁灭也照样给 2 个黑星）。
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.SelfAreaDestroyed },
                ContinuousEffect = "［黑星］［黑星］和声望",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 2 },
                    new EffectGrant { Kind = "Attribute", Value = "势力", Amount = 2 },
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "所在地区有毁灭标志时，本卡获得两个［黑星］（图标＋势力+2）与「声望」；"
                        + "地区标志一旦存在就不会自行消失，故该状态在本局内持续成立。",
            });

            // ---- ② 行动1，牺牲自身：从本方墓地取「诅咒沙漏」进场并结附于本地区 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ032_2_SacrificeSelfFetchHourglassAttachArea",
                CardText = "行动1，牺牲癫狂的先知：将一张名为诅咒沙漏的牌从本方墓地中放置进场，并结附于本地区。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",              // 卡文"行动1"＝自己的行动步骤
                ActivateCondition = "牺牲本角色",      // "牺牲癫狂的先知"＝发动代价（入堆叠前付清）
                Cost = 1,                             // "行动**1**"
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加, 范围]
                        //  · 筛选 `名称:` ＝**卡名完全相等**（卡文"名为…的牌"；`卡名:` 是包含匹配）
                        //  · 去向 `结附` ＋ 附加 `地区` ＝不绑宿主卡，结附到来源所在地区
                        //  · 范围 `本方墓地` ＝池子换墓地、不摘牌库、不洗牌
                        Args = new Array<string> { "名称:诅咒沙漏", "结附", "地区", "本方墓地" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "代价＝牺牲这张卡自己（入堆叠前付清，牺牲＝死亡、死亡触发照常）。"
                        + "墓地里有「诅咒沙漏」就把一张放进场并结附于**本地区**；没有则什么都不发生（检索落空不是失败）。"
                        + "「本地区」按发动时所在地区定（此时本卡已进墓地，不能读它的当前位置）。",
            });
        }
    }
}
