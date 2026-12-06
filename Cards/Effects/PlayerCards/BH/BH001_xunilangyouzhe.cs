using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH001 虚拟浪游者（角色 / 人类·工程师 / 帷幕守望 / 费用 3 / 蓝忠诚 2 / 先手调查 1 / 势力 1 / 防御 1）。
    ///
    /// 卡文：**智谋　进场触发：在本地区生成一个网站指示物附属。**
    ///
    /// 落地十问要点：
    ///  · ①「智谋」＝ 无条件持续关键字声明（`BH001_1a_ZhiMouKeyword`，供 `HasUnconditionalInherentKeyword` /
    ///    `HasActiveKeyword` / `关键字:智谋` 读取）＋ `KeywordEffects.ZhiMou()`（`BH001_1b_ZhiMou`，
    ///    调查对抗获胜后在本地区放 1 枚本方势力标志，须未横置、广播窗口去重、非强制；
    ///    `TriggerRegistry` 对无条件固有关键字跳过运行期合成，不会双触发）；
    ///  · ②「进场触发：在本地区生成一个网站指示物附属。」＝ `EnterTrigger`（`Forced = false`）＋
    ///    `GenerateToken{"TK012_wangzhan", "1", "本地区", "结附"}`（网站为指示物附属 `CategoryFlag=36`，
    ///    经 `ZoneManager.AttachAndRegister(token, null, areaUid)` 结附于本地区）。
    /// </summary>
    public static class BH001_xunilangyouzhe_Effects
    {
        /// <summary>网站指示物附属的模板 UID（`Cards/Data/PlayerCards/TK/TK012_wangzhan.tres`）。</summary>
        public const string WebsiteTokenUid = "TK012_wangzhan";

        public static void Register()
            => CardEffectFactory.Register("BH001_xunilangyouzhe", Build);

        private static void Build(PlayerCardData data)
        {
            // ①-a 智谋（固有关键字声明，供关键字查询/筛选与防双触）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH001_1a_ZhiMouKeyword",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：智谋（调查对抗获胜后在本地区放置一个本方势力标志）",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "智谋", Amount = 1 },
                },
                CardText = "智谋",
                FaqNote = "固有智谋关键字声明；触发本体由 BH001_1b_ZhiMou 承担，`TriggerRegistry` 不重复合成。",
            });

            // ①-b 智谋（调查对抗获胜触发本体）
            var zhiMou = KeywordEffects.ZhiMou();
            zhiMou.EffectId = "BH001_1b_ZhiMou";
            data.EffectDataList.Add(zhiMou);

            // ② 进场触发：在本地区生成一个网站指示物附属
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH001_2_EnterSpawnWebsite",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        Args = new Array<string> { WebsiteTokenUid, "1", "本地区", "结附" },
                    },
                },
                Duration = "瞬时",
                CardText = "进场触发：在本地区生成一个网站指示物附属。",
                FaqNote = "进场时在本卡所在地区生成 1 个网站（TK012_wangzhan）指示物附属，经统一结附单点结附于本地区。",
            });
        }
    }
}
