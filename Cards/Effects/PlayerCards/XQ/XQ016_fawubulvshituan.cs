using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ016 法务部律师团 效果（角色，王座会，费用 2；前缀「公开」）。
    /// 卡文：**公开 进场触发：将另一个目标本方角色翻面为暗藏者。**
    ///
    /// 实现：
    ///  · 前缀 `公开` **必须由本脚本显式装载**（`HasInherentKeyword` 只读 `EffectDataList`，
    ///    没有"按卡面文本自动装载"的机制；JC059/JC070/XQ048 都踩过"漏装载"）。
    ///  · 时机 ＝ `EnterTrigger`（本卡进场；引擎既有自身语义，不收 `selfOnlyTiming` 之外的门禁）。
    ///  · 目标 ＝ `Kind=Character` + `Restrictions=[Friendly]`（"本方角色"）；
    ///    卡文的"**另一个**"由 `CanTargetSelf` 缺省 `false` 实现（候选与结算复检两处都排除来源自身，
    ///    见 `CardManager.GetLocalZoneTargets` / `TargetValidity.Check`）——**不要**改 `CanTargetSelf`。
    ///    `IncludeCovert` 保持 false：已经是暗藏者的角色没什么可翻的，放进候选只会让玩家白选一次。
    ///  · 动作 ＝ `Latent{"目标"}`（翻面为暗藏者＝`SetCovert(true)`，走 `Latent` 唯一实现：
    ///    含"不在场上/已暗藏/被锁定标记封翻面"三类护栏，并顺带做 `DetachHostRelations` 与图标重算）。
    ///  · `Forced = false`：卡文只写"进场触发："、没有"强制/必须"
    ///    ⇒ 可放弃（《卡文落地十问》§三-3；2026-11-09 XQ/LC 卡文核查修正）。
    ///
    /// ⚠ **不触发的两种情况都正常**（2026-11-08 用户报障「进场触发不触发」的实测结论）：
    ///  ① 同地区有**未横置**的 XQ001 联会禁音使 —— 卡文「所有本地区的角色不能发动触发能力」**含己方**
    ///     ⇒ 本卡的进场触发**根本不收集**（`TriggerRegistry` 在收集期就拦掉，`扫描=0`）。
    ///     现场日志只有 `⊘ 能力封锁登记` + `扫描=0`；现已补 `⛔ … 跳过效果 XQ016_1_…：本地区「触发」能力被『联会禁音使』封锁`
    ///     一行留痕。守门见 `XQCardBatchJTests.TestXQ016_同地区未横置的禁音使封掉本方进场触发`。
    ///  ② 场上没有**另一个**本方角色（候选为空）—— 卡文的"另一个"由 `CanTargetSelf=false` 实现，
    ///     无候选则不收集（日志会打「⏹ 无合法目标」）。
    ///  以上都是规则正确，**不要**通过放开 XQ001 的封锁范围或改 `CanTargetSelf` 来"修"。
    /// </summary>
    public static class XQ016_fawubulvshituan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ016_fawubulvshituan", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- 前缀：公开 ----
            var publicKw = KeywordEffects.Public();
            publicKw.EffectId = "XQ016_0_Public";
            data.EffectDataList.Add(publicKw);

            // ---- 进场触发：另一个目标本方角色翻面为暗藏者 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ016_1_LatentOtherFriendlyOnEnter",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    NeedsSelection = true,
                    // CanTargetSelf 缺省 false ＝ 卡文的"另一个"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Latent,
                        Args = new Array<string> { "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只能选本方**其他**角色（不能选自己）；已经是暗藏者的角色不能再次翻面，故不在候选内。",
            });
        }
    }
}
