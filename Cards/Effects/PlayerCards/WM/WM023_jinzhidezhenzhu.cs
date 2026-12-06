using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM023 庄园仆役（角色 / 人类·奴仆 / 费用 4 / 战力0 / 防御1）。
    ///
    /// 卡文：【暴露】公开　迟缓　行动1，横置：选择目标地区，将一张法师或吸血鬼独有角色牌从你的手中
    ///       放置进场并位于该地区。
    ///
    /// 落地十问要点：
    ///  · 第 2 问（关键词）：「【暴露】公开」＝**有条件**授予（先例 WM041/WM050）：本方秘社有【暴露】标志时
    ///    才获得「公开」；「迟缓」无条件（`KeywordEffects.Slow()`，进场即横置）。
    ///    ⚠ 不能把「公开」写成无条件——那会让"不能被秘密派遣"的门禁在无暴露时也生效。
    ///  · 第 3/5 问（时机与费用）：「行动1，横置」＝`CharacterActivated` ＋ `ActivateWindow="行动"`
    ///    ＋ `Cost = 1`（费用）＋ `ActivateCondition="横置本角色"`（代价，已横置则不可发动）。
    ///  · 第 4 问（目标）：「选择目标地区」＝`NeedsAreaTarget`，落点写 `Args[2]="目标地区"`。
    ///  · 第 7 问（从手牌放置）：「从你的手中放置进场」＝`PlaceHandCardToArea`
    ///    （候选＝该控制者手牌中命中的牌，先展示再正面进场，照常广播进场触发）。
    ///  · 筛选口径：「法师或吸血鬼独有角色牌」＝`类别:角色;子类别:法师,吸血鬼`
    ///    （`子类别:` 段是**逗号＝或**，与 `;` 段的"且"不同）；「独有」在此按"该子类专属"读，
    ///    不叠加 `独有`（那是 `UniqueField` 非空的另一层含义），避免把非独有法师牌误排除。
    /// </summary>
    public static class WM023_jinzhidezhenzhu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM023_jinzhidezhenzhu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】公开
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM023_1_ExposedPublic",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【暴露】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
                ContinuousEffect = "【暴露】公开",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "公开", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【暴露】公开",
                FaqNote = "本方秘社上有【暴露】标志时，本角色视为公开（不能被秘密派遣为暗藏者）。",
            });

            // ② 迟缓
            var slow = KeywordEffects.Slow();
            slow.EffectId = "WM023_2_Slow";
            slow.CardText = "迟缓";
            data.EffectDataList.Add(slow);

            // ③ 行动1，横置：从手牌放置法师或吸血鬼角色进场于目标地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM023_3_ActionPlayFromHand",
                CardText = "行动1，横置：选择目标地区，将一张法师或吸血鬼独有角色牌从你的手中放置进场并位于该地区。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 1,
                NeedsAreaTarget = true,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceHandCardToArea,
                        Args = new Array<string> { "类别:角色;独有;子类别:法师,吸血鬼", "正面", "目标地区", "展示" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付1并横置本角色：从手中展示一张独有的法师或吸血鬼角色牌，正面放进所选地区"
                        + "（不支付其费用、不检查忠诚）。手牌无合法候选时该能力不可发动。",
            });
        }
    }
}
