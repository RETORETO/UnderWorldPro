using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM067 尖鸣突变体（角色 / 梦魇 / 费用 2 / 防御 1 / 梦境行者）。
    ///
    /// 卡文：**【隐秘】创伤1
    ///        持续：只要尖鸣突变体未横置，双方卡牌上的隐秘能力框视作空白。
    ///        快速行动，横置：将尖鸣突变体封印在目标具有［黑眼］或［白眼］能力图标的角色上。
    ///        若本方秘社上有【隐秘】，则你可以横置该角色，然后抓一张牌。**
    ///
    /// 落地：①「【隐秘】创伤1」（2026-11-19）＋ ②③（2026-11-30）。
    ///
    /// 落地要点：「【隐秘】X」是**条件授予**（`PrereqSpec{CouncilMark, 隐秘, 1}` + 授予本身），
    /// **不能写成无条件授予**——本方秘社没有【隐秘】标志时也生效，是最隐蔽的一类错。
    /// 授予体走 `KeywordEffects.Trauma(1)`（属性通道 `Attribute="创伤"`，不是"创伤伤害"）。
    ///
    /// 本批（2026-11-30）补齐 ②③：
    ///  · ② 「隐秘能力框视作空白」＝ `StaticKind.BlankSecretAbilityBox`（**Continuous** ＋ `Scope=AreaZone`
    ///    ＋ `PrereqSpec{SelfUntapped}`）。**用户 2026-11-30 裁定＝"两者都封"**：
    ///    隐秘对抗计分里的「隐秘」值（含条件隐秘值）按 0 算；凡以「本方秘社有【隐秘】标志」为前提的
    ///    持续授予（含本卡自己的【隐秘】创伤1）也不成立。
    ///    判据唯一：`EffectEngine.IsSecretBoxBlanked()`（带递归护栏——它自身要扫 `ActiveDeclarations`，
    ///    而那条路径又会回到 `EvaluatePrereq`）。
    ///  · ③ 「快速行动，横置：将本卡封印在目标具［黑眼］或［白眼］图标的角色上」＝
    ///    `CharacterActivated` ＋ `ActivateWindow="快速行动"` ＋ `ActivateCondition="横置本角色"` ＋ `Cost=0`；
    ///    目标 `TargetKind.Character` ＋ `Filter="图标:黑眼,白眼"`（图标＝印刷值/授予值 > 0，见 `DeckSearchFilter`）；
    ///    动作 `Seal{自身, 目标}`。「然后**你可以**横置该角色，然后抓一张牌」＝两条可选后续动作：
    ///    `Tap{目标}`（`Optional`＝"你可以"）＋ `Draw{1}`（`ThenDependent`＝"然后"），
    ///    两者都用 `RequirePredicate="CouncilMarkAtLeast"` ＋ `RequireParam="隐秘,1"` 表达
    ///    「若本方秘社上有【隐秘】」——条件不满足时整段跳过，不弹询问。
    /// </summary>
    public static class WM067_jianmingtubianti_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM067_jianmingtubianti", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】创伤1 —— 条件授予（不是无条件）
            var trauma = KeywordEffects.Trauma(1);
            trauma.EffectId = "WM067_1_SecretTrauma1";
            trauma.CardText = "【隐秘】创伤1";
            trauma.ContinuousPrereq = "本方秘社有【隐秘】标志";
            trauma.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Secret,
                Amount = 1,
            };
            trauma.FaqNote = "本方秘社上有【隐秘】标志时才具有「创伤1」；标志被移除后立即失去（实时求值），"
                           + "不是无条件授予。";
            data.EffectDataList.Add(trauma);

            // ② 只要本卡未横置，双方卡牌上的隐秘能力框视作空白（计分 0 ＋ 【隐秘】授予失效）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM067_2_BlankSecretBox",
                CardText = "持续：只要尖鸣突变体未横置，双方卡牌上的隐秘能力框视作空白。",
                Timing = EffectTiming.Continuous,          // 登记表类规则：写 Static 会静默失效
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本卡未横置",
                ContinuousEffect = "双方卡牌上的隐秘能力框视作空白（隐秘值按 0 计，【隐秘】前提的授予不成立）",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.SelfUntapped },
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.BlankSecretAbilityBox },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "「双方」含本方：本卡自己的「【隐秘】创伤1」在此期间也不成立。"
                        + "横置（含作为代价横置）即恢复，重置步骤后再次生效。",
            });

            // ③ 快速行动，横置：封印本卡到具［黑眼］或［白眼］图标的角色上；有【隐秘】则可横置该角色并抓一张
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM067_3_QuickSealOntoIconCharacter",
                CardText = "快速行动，横置：将尖鸣突变体封印在目标具有［黑眼］或［白眼］能力图标的角色上。"
                         + "若本方秘社上有【隐秘】，则你可以横置该角色，然后抓一张牌。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速行动",
                ActivateCondition = "横置本角色",            // 代价：横置自己（入堆叠前支付）
                Cost = 0,                                  // 「快速行动」后没有数字 ⇒ 无额外费用
                Target = new TargetSpec { Kind = TargetKind.Character, Filter = "图标:黑眼,白眼" },
                Actions = new Array<EffectAction>
                {
                    // 把自己封印到刚选定的那个角色上（宿主＝目标卡，版本号在 `ResolveSeal` 里复核）
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "自身", "目标" },
                    },
                    // 「若本方秘社上有【隐秘】」⇒ 动作级条件；「你可以」⇒ Optional
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        Args = new Array<string> { "目标" },
                        Optional = true,
                        RequirePredicate = "CouncilMarkAtLeast",
                        RequireParam = "隐秘,1",
                    },
                    // 「然后抓一张牌」——从属段：横置那一步没做（玩家选"不"）就不抓
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        ThenDependent = true,
                        RequirePredicate = "CouncilMarkAtLeast",
                        RequireParam = "隐秘,1",
                    },
                },
                Duration = "瞬时",
                FaqNote = "「快速行动」＝优先权即可发动（不是只有自己行动步骤）；「横置」是代价，"
                        + "入堆叠前支付且不可被响应。横置目标角色与抓牌都是**你可以**，"
                        + "秘社没有【隐秘】时根本不问。",
            });
        }
    }
}
