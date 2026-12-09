using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 十问 §6.4／规则书 8.3.3 常驻审计】**普通触发默认可放弃**。
    ///
    /// 判据：触发时机（不是持续/静止/激活/事务结算）且卡面**没有**「强制」字样的声明，`Forced` 必须是 false。
    /// 反向同样要守：卡面明示「强制触发」的声明必须 `Forced=true`，且必须登记在
    /// <see cref="ForcedByCardText"/> 里——否则新增一条强制触发会静默通过。
    ///
    /// 为什么要有这条门禁：2026-11-30 的整包扫描发现 11 条普通触发被误标 `Forced=true`
    /// （`WM整包逐能力模态扫描-2026-11-30.md`），根因是早期写法把「卡文没有『可以』⇒ 强制」当成判据，
    /// 与现行触发规则相反。单卡用例只验自己的结果，抓不到这一类全局偏移。
    ///
    /// 白名单只放**卡面明示**「强制触发」的条目（逐卡对着 `.tres` 原文核过）。
    /// ⚠ WM071 的两个转生入口是**用户 2026-11-30 裁定**的强制触发（转生＝规则性处理，不弹"是否发动"），
    /// 不是"待裁定"的临时挂靠；改白名单就要同步改声明，二者必须一致。
    /// </summary>
    public sealed class WmModalityAuditTests : TestRunner
    {
        /// <summary>卡面明示「强制触发」⇒ 允许 `Forced=true` ＋ WM071 转生（用户 2026-11-30 裁定：强制）。</summary>
        private static readonly HashSet<string> ForcedByCardText = new()
        {
            "WM010_4_Advance2PutCost3OnDeckTop",          // 强制触发：达成推进2时…
            "WM022_1_UncoverSecretDuel",                  // 现身**强制**触发：进行一次隐秘对抗
            "WM028_1_PrepareSecretDuelIfFirstPlayer",     // 准备步骤强制触发
            "WM031_3_FirstCounterTraumaEachPlayer",       // 第一个标志 ⇒ 强制触发
            "WM033_1_TimeMarker",                         // 时间标志1（关键词强制）
            "WM034_1b_Marker",                            // 时间标志1
            "WM034_3_SacrificeWithoutTimeMarkers",        // 准备步骤强制触发
            "WM041_4_ExposedOnPublicCharacterPlay",       // 强制触发
            "WM045_4_Advance3LatentAll",                  // 强制触发：达成推进3时…
            "WM046_4_Advance2SacrificeDrawX",             // 强制触发：达成推进2时…
            "WM047_4_Advance5DestroyMagicDomain",         // 强制触发：达成推进5时…
            "WM049_2_UncoverSecretDuelPlus1",             // 现身**强制**触发
            "WM076_1_OpponentTakesControl",               // 进场强制触发
            "WM077_1_TimeMarker1",                        // 时间标志1（关键词强制）
            "WM080_3_PrepareTraumaIfSealed",              // 准备步骤强制触发
            "WM098_3_SealEnemyFamousFromGraveyard",       // 敌方传闻牌弃置或牌库入墓
            "WM071_3_RebirthFromGraveyard",               // 转生（用户 2026-11-30 裁定：强制触发）
            "WM071_3b_RebirthFromSealed",                 // 转生（同上）
        };

        /// <summary>2026-11-30 整包扫描点出的 11 条误强制（修完后必须全部 false）。</summary>
        private static readonly string[] MisforcedBeforeFix =
        {
            "WM001_4_EnterDrawThenDiscard",
            "WM002_3_EnterSecretDuel",
            "WM012_2_EnterGrantBarrier",
            "WM025_3_PowerMarkPerVampireArea",
            "WM032_1_PowerMarkOnDestroyedAreas",
            "WM040_3_EnterRemoveExposedThenCurb",
            "WM058_1_EnemyPlayTax",
            "WM060_2_UncoverPlaceTokensByOtherCriminals",
            "WM060_4_EnterDrawDiscardCurb",
            "WM069_2_BlankSealedHost",
            "WM082_2_DrawInMatchingArea",
        };

        /// <summary>非触发时机：不入排序窗，`Forced` 无模态含义。</summary>
        private static bool IsTriggerTiming(EffectTiming t)
            => t != EffectTiming.Continuous
               && t != EffectTiming.Static
               && t != EffectTiming.CharacterActivated
               && t != EffectTiming.AttachmentActivated
               && t != EffectTiming.OnSorceryCast;

        private static IEnumerable<(PlayerCardData Tmpl, EffectData Effect)> WmEffects()
        {
            // 工厂必须先注册：`EnsureEffects` 只按已注册的 Build 注入，否则 `EffectDataList` 是空的
            // （判据会因此"扫到 0 条"而假绿/假红）。
            Cards.Effects.AllEffects.RegisterAll();
            foreach (string path in ResourceDirScan.TresRecursive("res://Cards/Data/PlayerCards/WM"))
            {
                var tmpl = CardTemplateLookup.LoadPlayerByPath(path);
                if (tmpl?.EffectDataList == null) continue;
                foreach (var e in tmpl.EffectDataList)
                    if (e != null && !string.IsNullOrEmpty(e.EffectId)) yield return (tmpl, e);
            }
        }

        [Scenario("SCN-WM-MODALITY-AUDIT")]
        public void TestWM全包_普通触发不得标强制()
        {
            var bad = new List<string>();
            int triggerCount = 0;
            foreach (var (tmpl, e) in WmEffects())
            {
                if (!IsTriggerTiming(e.Timing)) continue;
                triggerCount++;
                if (e.Forced && !ForcedByCardText.Contains(e.EffectId))
                    bad.Add($"{tmpl.UID}/{e.EffectId}（{e.Timing}）");
            }
            Assert.IsTrue(triggerCount > 60, $"前置：WM 包应扫到 60 条以上触发声明，实际 {triggerCount}");
            Assert.AreEqual(0, bad.Count,
                "普通触发默认可放弃（规则书 8.3.3／十问 §6.4）：下列声明 Forced=true，但卡面没有「强制」字样，"
                + "也没有登记进 ForcedByCardText —— " + string.Join("；", bad));
        }

        [Scenario("SCN-WM-MODALITY-AUDIT")]
        public void TestWM全包_卡面明示强制的必须强制且登记在案()
        {
            var seen = new HashSet<string>();
            foreach (var (_, e) in WmEffects()) seen.Add(e.EffectId);
            Assert.AreEqual(0, ForcedByCardText.Count(id => !seen.Contains(id)),
                "白名单里有卡片已经不存在的 ID（声明被删／改名）——白名单要同步收缩："
                + string.Join("；", ForcedByCardText.Where(id => !seen.Contains(id))));

            foreach (var (tmpl, e) in WmEffects())
            {
                if (!ForcedByCardText.Contains(e.EffectId)) continue;
                Assert.IsTrue(e.Forced, $"{tmpl.UID}/{e.EffectId}：卡面写「强制」⇒ Forced 必须为 true");
            }
        }

        [Scenario("SCN-WM-MODALITY-AUDIT")]
        public void TestWM误强制十一条_修复后全部可放弃()
        {
            var found = new Dictionary<string, EffectData>();
            foreach (var (_, e) in WmEffects())
                if (MisforcedBeforeFix.Contains(e.EffectId)) found[e.EffectId] = e;

            foreach (string id in MisforcedBeforeFix)
            {
                Assert.IsTrue(found.TryGetValue(id, out var e), $"{id}：声明应仍在（本条只改模态，不删能力）");
                Assert.IsFalse(e.Forced, $"{id}：普通触发 ⇒ 排序窗可放弃（规则书 8.3.3；卡文无「强制」）");
            }
        }

        [Scenario("SCN-WM-MODALITY-AUDIT")]
        public void TestWM046_引文与卡面一致包含强制()
        {
            var tmpl = CardTemplateLookup.ResolveByUid("WM046_jihuatianyan") as PlayerCardData;
            Assert.IsNotNull(tmpl, "WM046 模板应能按 UID 解析");
            var e = tmpl.EffectDataList.FirstOrDefault(x => x?.EffectId == "WM046_4_Advance2SacrificeDrawX");
            Assert.IsNotNull(e, "WM046-4 声明应存在");
            Assert.IsTrue(e.CardText != null && e.CardText.StartsWith("强制触发"),
                $"脚本引文必须与卡面「强制触发：达成推进2时…」一致，实际『{e.CardText}』");
            Assert.IsTrue(e.Forced, "卡面「强制触发」⇒ Forced=true");
        }
    }
}
