using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ048 街头演说家 效果（角色，人类/政治家，费用 4；前缀「公开」「声望」）。
    /// 卡文：**公开 声望 进场触发：自你的牌库中寻找至多三张名为无知路人的牌，将他们放置进场且置于
    ///      街头演说家所在的地区，然后洗牌。**
    ///
    /// 实现：
    ///  · 前缀 `公开` / `声望` **必须由本脚本显式装载**（`HasInherentKeyword` 只读 `EffectDataList`，
    ///    没有"按卡面文本自动装载"的机制；JC059/JC070/JC079/JC080/JC098 都踩过"漏装载"）：
    ///    `KeywordEffects.Public()`（手牌不可派遣暗藏）＋ `RenownKeyword()`（供声望角色计数）
    ///    ＋ `Renown()`（声望规则本体＝每次势力对抗结算后触发）。
    ///  · 进场触发 `Search`：
    ///    － 筛选 `名称:无知路人`——**完整卡名相等**。`卡名:` 是 `Contains`，会把名字里只是**含有**
    ///      「无知路人」的其它卡一起命中（如「无知路人（男）」这类后缀名），而卡文写的是"**名为**无知路人"；
    ///      ⚠ 2026-11-16：XQ052「无知路人（女）」的卡图印名就是**无知路人**（数据卡名原先带后缀，已按卡图改正）
    ///      ⇒ 它与 JC125 同为合法候选，不是排除项；
    ///    － 去向 `进场`：落点由 `ResolveSearchArea` 推出＝来源卡（＝街头演说家）所在地区，
    ///      与卡文"置于街头演说家所在的地区"一致；进场走 `CardManager.MoveCardToArea`，
    ///      被放进来的角色**照常广播进场触发**（放进来的是真角色，不是"无触发的置入"）；
    ///    － `Args[6]="至多3"`：上限 3、下限 0（可少取），走本批新增的多选检索分支；
    ///    － `Args[3]` 范围缺省＝整库（卡文"自你的牌库中"）；`Args[4]` 缺省＝自己；
    ///    － 结尾洗牌由 `Search` 统一收尾（取到 / 取不到 / 一张不取都洗，卡文"然后洗牌"无条件）。
    ///  · 「无知路人」在构筑上**同名不限张**（JC125 自己的持续效果），所以"至多三张"是真上限，
    ///    不能简化成"把牌库里所有同名牌都拿出来"。
    /// </summary>
    public static class XQ048_jietouyanshuojia_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ048_jietouyanshuojia", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- 前缀：公开 + 声望（关键字 + 规则本体）----
            var publicKw = KeywordEffects.Public();
            publicKw.EffectId = "XQ048_0_Public";
            data.EffectDataList.Add(publicKw);

            var renownKw = KeywordEffects.RenownKeyword();
            renownKw.EffectId = "XQ048_0_RenownKeyword";
            data.EffectDataList.Add(renownKw);

            var renown = KeywordEffects.Renown();
            renown.EffectId = "XQ048_0_Renown";
            data.EffectDataList.Add(renown);

            // ---- 进场触发：检索至多三张「无知路人」正面进场到本地区 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ048_1_SearchInnocentOnEnter",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加, 范围(缺省整库), 谁(缺省自己), 可以?, 数量]
                        Args = new Array<string> { "名称:无知路人", "进场", "", "", "", "", "至多3" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "至多找三张**名为『无知路人』**的牌（卡名完全相等；只含这几个字的后缀名不算），" +
                          "正面放进街头演说家所在地区，然后洗牌；找几张由你决定，可以一张都不找。",
            });
        }
    }
}
