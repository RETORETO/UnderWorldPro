using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.BQ
{
    /// <summary>
    /// MSBQ01_longzhihuanyan（龙之欢宴，“王座逆党”）—— BQ 秘社（`秘社-群体/吸血鬼`；蓝；王座会；初始手牌 6）。
    ///
    /// 卡文（来源 `MSBQ01_longzhihuanyan.tres`）：
    ///  · 持续：构筑时你的牌组中只能包含【蓝】，【绿】和【中立】派系的牌。名称为鲜血的牌，构筑时在牌组中的数量没有限制。
    ///  · 触发：在抓取起始手牌前，从你的牌库中寻找一张名为鲜血的牌，将其封印在龙之欢宴上，然后洗牌。
    ///  · 触发：每当一个本方角色离场时，若有名为鲜血的附属结附于其上，将该附属封印在龙之欢宴上，而非置于墓地。
    ///  · 初始手牌：6
    ///
    /// 落地要点（严格按 `MS-R01` 裁定 B）：
    ///  · ① 构筑限制：白名单【蓝】【绿】【中立】由 `.tres` `Restrictions` 承载；「名为鲜血的牌构筑不限量」经
    ///    `UnlimitedCopyCardNames.Add("鲜血")` 接入 `DeckCopyLimit`（`DeckBuilder` 与 `GameDeckValidator` 共用）；
    ///  · ② 抓取起始手牌前检索：`BeforeOpeningHandSearch` → `ActionVerb.Search{"名称:鲜血","封印","自身","牌库","","","1"}`，
    ///    由 `GameInitializer.DealOpeningHandsCoreAsync` → `EffectEngine.ResolveBeforeOpeningHandSearchAsync` 在发起始手牌前执行并洗牌；
    ///  · ③ 宿主离场鲜血回封（`MS-R01` 裁定 B＝常规入堆叠触发，非替代）：
    ///    `StaticEffectList` 挂 `EffectTiming.OnCardLeft`（`EventCardRelation="本方"` ＋ `EventCardRequiresFieldCharacter=true`
    ///    ＋ `RequireLeftWithAttachedBlood=true` ＋ `Forced=false`）：本方角色离场时先记录其上结附的「鲜血」实例，
    ///    「鲜血」先按正常规则进入墓地并更新入墓版本号；独立触发入堆叠结算执行 `ActionVerb.SealLeftAttachedBloodToSelf`，
    ///    仅将此刻仍在墓地且版本号严格匹配的对应「鲜血」移至龙之欢宴封印区（响应期间离墓或变版的对应鲜血逐张跳过）。
    /// </summary>
    [GlobalClass]
    public partial class MSBQ01_longzhihuanyan : CouncilCardData
    {
        public MSBQ01_longzhihuanyan()
        {
            // ① 构筑规则：名称为「鲜血」的牌，构筑时在牌组中的数量没有限制
            UnlimitedCopyCardNames.Add("鲜血");

            // ② 触发：在抓取起始手牌前，从你的牌库中寻找一张名为鲜血的牌，将其封印在龙之欢宴上，然后洗牌
            BeforeOpeningHandSearch = new EffectAction
            {
                Verb = ActionVerb.Search,
                // Args：[筛选, 去向(封印), 附加(自身), 范围(牌库), 谁(自己), 可选性, 数量(1)]
                Args = new Array<string> { "名称:鲜血", "封印", "自身", "牌库", "", "", "1" },
            };

            // ③ 触发（MS-R01 裁定 B 常规入堆叠触发）：每当一个本方角色离场时，若有名为鲜血的附属结附于其上，将该附属从墓地封印至龙之欢宴
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSBQ01_3_SealLeftBloodAttachments",
                CardText = "触发：每当一个本方角色离场时，若有名为鲜血的附属结附于其上，将该附属封印在龙之欢宴上，而非置于墓地。",
                Timing = EffectTiming.OnCardLeft,
                Scope = ZoneScope.CouncilZone,
                Forced = false,
                EventCardRelation = "本方",
                EventCardRequiresFieldCharacter = true,
                RequireLeftWithAttachedBlood = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.SealLeftAttachedBloodToSelf,
                        Args = new Array<string>(),
                    },
                },
                Duration = "瞬时",
                FaqNote = "按 MS-R01 裁定 B 为常规入堆叠触发（非离场替代）：本方角色离场时结附于其上的「鲜血」先按正常规则进入墓地并记录入墓版本号；"
                        + "本触发结算时仅将仍在墓地且版本号匹配的对应「鲜血」从墓地移至龙之欢宴封印区，响应期间已离墓或变版的鲜血跳过。",
            });
        }
    }
}
