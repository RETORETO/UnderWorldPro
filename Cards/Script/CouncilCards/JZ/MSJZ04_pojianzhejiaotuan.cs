using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.JZ
{
    [GlobalClass]
    public partial class MSJZ04_pojianzhejiaotuan : CouncilCardData
    {
        private const string NightmareFilter = "类别:角色;子类别:梦魇";

        public MSJZ04_pojianzhejiaotuan()
        {
            BeforeOpeningHandSearch = new EffectAction
            {
                Verb = ActionVerb.Search,
                // 【2026-11-30】`Args[7]="不同名"` 显式打开按卡名去重（卡文「且他们的名称不能相同」）；
                // 该通道已不再默认去重（MSWM03「寻找一张黑市」需要同名候选照常可选）。
                Args = new Array<string> { NightmareFilter, "封印", "自身", "牌库", "", "", "至多5", "不同名" },
            };
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSJZ04_2_ConcealNightmare",
                CardText = "触发：当一个本方宿主角色死亡时，你可以支付1，然后将一张封印在破茧者教团上的梦魇角色牌以暗藏者状态置于该地区。",
                Timing = EffectTiming.OnCardDied, Scope = ZoneScope.CouncilZone, OptionalPayCost = 1,
                EventCardFilter = "子类别:宿主", EventCardRelation = "本方", EventCardRequiresFieldCharacter = true,
                Condition = new EffectCondition { Predicate = "封印区有", Param = NightmareFilter },
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.EachPlayerPick,
                        Args = new Array<string> { "自身封印区", NightmareFilter, "必须", "暗藏进场", "任意", "", "自身" } },
                },
            });
        }
    }
}
