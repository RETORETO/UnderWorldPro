using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.WM
{
    /// <summary>
    /// MSWM01_manniujiazu（曼纽家族）—— `秘社-家族/吸血鬼`，组织「王座会」，初始手牌 6。
    ///
    /// 卡文（来源 `MSWM01_manniujiazu.tres` 的 `CardText`，逐行）：
    ///  ① 持续：构筑时你的牌组中只能包含【蓝】【黄】【中立】派系的牌，以及其他派系的吸血鬼或阴魂牌。
    ///  ② 持续：在进行隐秘对抗时，你所展示的阴魂牌获得+1。
    ///  ③ 行动4，横置：本局游戏中，所有你拥有的吸血鬼和法师角色牌，额外具有阴魂类别。
    ///  ④ 行动，横置，横置一个本方阴魂角色：若本方秘社上没有【暴露】，抓一张牌。
    ///  初始手牌：6
    ///
    /// 落地要点：
    ///  · ① 构筑白名单＝`.tres` 的 `Restrictions`（白名单 {蓝,黄,中立} ＋ 例外子类别 {吸血鬼, 阴魂}），
    ///    构筑期校验不在本文件，与其它秘社同款；
    ///  · ② `StaticEffectList` 的持续条目：`SecretDuelShownBonus=1` ＋ 筛选 `子类别:阴魂`
    ///    （消费点 `EffectEngine.PersistentDuelBonus`；秘社卡的持续效果**不在** `CardInstance.EffectiveEffects`
    ///     里，故那里单开了一条秘社扫描）；
    ///  · ③ 在结算时登记本局授予。查询按拥有者筛各区域的吸血鬼或法师角色牌。
    ///  · ④ 入栈前横置秘社和所选阴魂角色。暴露条件由抓牌动作在结算时读取。
    /// </summary>
    [GlobalClass]
    public partial class MSWM01_manniujiazu : CouncilCardData
    {
        public MSWM01_manniujiazu()
        {
            // ② 持续：隐秘对抗中你所展示的阴魂牌获得 +1
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSWM01_S_ShownSpiritPlus1",
                Timing = EffectTiming.Continuous,
                ContinuousEffect = "进行隐秘对抗时，你所展示的阴魂牌获得+1",
                SecretDuelShownBonus = 1,
                SecretDuelShownBonusFilter = "子类别:阴魂",
                Target = null,
                Duration = "常驻",
                FaqNote = "只看**你展示的那张牌**是不是阴魂：是 ⇒ 本次对抗点数 +1；不是 ⇒ 不加。"
                        + "秘社不在场（被替换）时该修正一并失效。",
            });

            // ③ 行动4，横置：本局游戏中，所有你拥有的吸血鬼和法师角色牌额外具有阴魂类别
            var opt3 = new CouncilActivationOption { OptionName = "横置·4费·本方吸血鬼与法师角色获得阴魂类别（本局）" };
            opt3.EffectDataList.Add(new EffectData
            {
                EffectId = "MSWM01_3_GrantSpiritToVampireAndMage",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 4,
                Forced = false,
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GrantSubCategoryToOwned,
                        Args = new Array<string> { "阴魂", "吸血鬼,法师" },
                    },
                },
                Duration = "本局游戏",
                FaqNote = "本局授予从结算起作用，按拥有者查询各区域的牌。",
            });
            ActivationOptions.Add(opt3);

            // ④ 行动，横置，横置一个本方阴魂角色：若本方秘社上没有【暴露】，抓一张牌
            var opt4 = new CouncilActivationOption { OptionName = "横置·横置一个本方阴魂角色·无【暴露】时抓一张" };
            opt4.EffectDataList.Add(new EffectData
            {
                EffectId = "MSWM01_4_DrawIfNoExposed",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Forced = false,
                Target = null,
                TapCharacterCostFilter = "子类别:阴魂",
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        RequirePredicate = "CouncilMarkEquals",
                        RequireParam = "暴露,0",
                    },
                },
                Duration = "瞬时",
                FaqNote = "横置所选阴魂是发动代价。结算时本方秘社没有暴露才抓牌。",
            });
            ActivationOptions.Add(opt4);


        }
    }
}
