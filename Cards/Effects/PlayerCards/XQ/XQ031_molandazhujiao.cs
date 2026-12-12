using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ031 莫兰大主教 效果（角色，圣贤，费用 5；前缀「领袖」「公开」「声望」）。
    /// 卡文：**领袖 公开 声望 持续：所有本方声望角色获得 +1 防御力和屏障。**
    ///
    /// 实现（**零新原语**，全靠 P3·E 的光环筛选）：
    ///  · 三条前缀各自显式装载：`Leader()` / `Public()` / `RenownKeyword() + Renown()`
    ///    （`HasInherentKeyword` 只读 `EffectDataList`，没有"按卡面文本自动装载"）。
    ///  · 「持续：所有本方声望角色获得…」＝**光环**（`IsAura = true`）：
    ///    － `AuraFilterKeyword = "声望"`：只对**当前具有【声望】**的本方角色生效
    ///      （`HasActiveKeyword`：压制层 ∪ 运行期授予 ∪ 卡面固有，S04 统一；"失去声望"后加成立即撤回）；
    ///    － 范围＝**来源控制者的全部争夺区**（不是"本地区"——卡文没写地区限定）；
    ///    － 只对**正面朝上**的角色生效（`IsAuraTargetEligible` 的既有语义：暗藏者不受光环）。
    ///  · **自身那一份**：`IsAura` 的缺省语义是"**只给他者**"（JC105「所有**其他**本方灵体角色」）；
    ///    本卡卡文是「所有本方声望角色」、莫兰大主教自己有【声望】⇒ 必须显式
    ///    `AuraIncludesSelf = true`（2026-11-02 为它新增，缺省 false ＝旧行为不变）。
    ///    ⚠ **不要**改成"再写一条自授予效果"：光环已经会给他者授予，自授予再写一条会让**自己**拿双份 +1 防御
    ///    （`AuraIncludesSelf` 的自我那一份与 `ApplyAura` 的他者那一份互斥，不会重复）。
    ///  · 授予内容两条：`Attribute/防御 +1`（走属性账本，可被重算正确重建）＋ `Keyword/屏障`
    ///    （屏障判定收口在 `TargetValidity.IsBarrierBlocking`，它读 `HasActiveKeyword("屏障")`，
    ///    与 `KeywordEffects.Barrier()` 同一通道——**不要**改用 `SetGuard`，那是另一条不会被光环撤销的账）。
    /// </summary>
    public static class XQ031_molandazhujiao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ031_molandazhujiao", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- 前缀：领袖 + 公开 + 声望 ----
            var leader = KeywordEffects.Leader();
            leader.EffectId = "XQ031_0_Leader";
            data.EffectDataList.Add(leader);

            var publicKw = KeywordEffects.Public();
            publicKw.EffectId = "XQ031_0_Public";
            data.EffectDataList.Add(publicKw);

            var renownKw = KeywordEffects.RenownKeyword();
            renownKw.EffectId = "XQ031_0_RenownKeyword";
            data.EffectDataList.Add(renownKw);

            var renown = KeywordEffects.Renown();
            renown.EffectId = "XQ031_0_Renown";
            data.EffectDataList.Add(renown);

            // ---- 持续光环：本方声望角色 +1 防御、获得屏障 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ031_1_AuraDefenseAndBarrierToRenown",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraFilterKeyword = "声望",
                AuraTargetsFaceUpAreaCharacters = true,
                // 卡文是「所有本方声望角色」（**没有"其他"**），莫兰大主教自己有【声望】⇒ 它也要拿这一份。
                // `IsAura` 的缺省语义是"只给他者"（JC105「所有**其他**本方灵体角色」），故必须显式打开本开关；
                // 不要改成"再写一条自授予效果"——那会变成双份 +1 防御。
                AuraIncludesSelf = true,
                ContinuousEffect = "所有本方声望角色获得 +1 防御力和屏障",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                    new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "受影响的只有本方**具【声望】**的**正面**角色（暗藏者不受光环）；" +
                          "莫兰大主教自己有【声望】，因此它自己也享受这一份（由光环的自我授予路径给出，不需另写）。",
            });        }
    }
}
