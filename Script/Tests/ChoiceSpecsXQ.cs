using Script.Data.Effects;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【S07·2026-11-14】XQ 系的决策窗声明表 —— **只登记本轮结算会话批次点名的两张**。
    ///
    /// <para>为什么只两张：执行包 S07 要求"复用 ChoiceSpec 独立预期；**先精确绑定本单真实选择能力**，
    /// 旧表保留兼容读取"。本单（`RuleManagementSettlementTests`）点名的 XQ 卡是
    /// XQ044（检索）与 XQ021（指示物），它们的窗口此前**一条声明都没有**——XQ 系整包尚未建立声明表。
    /// 这里只把这两张的实测结论落下，**不宣称 XQ 全包已覆盖**：`ChoiceSpecAuditTests`
    /// 的"含决策句式的卡是否都登记"判据只扫 JC 目录，XQ 侧的覆盖度仍是未完成项。</para>
    ///
    /// <para>三条纪律与 `ChoiceSpecs` 相同：`Timing` 必须与卡数据一致（自审计机器校验）、
    /// `Kind` 不确定就留 `null` 并写 Note、`HasChoiceWindow=false` 也要写理由。</para>
    ///
    /// <para>本表的每一条 `Kind` 都由**真实卡在生产入栈路径下**实测得到（不是读代码猜的），
    /// 用例名写在 `VerifiedBy` 里。</para>
    /// </summary>
    public static class ChoiceSpecsXq
    {
        private static ChoiceExpectation E(string effectId, EffectTiming? timing, ChoiceRequest.Kind? kind,
            bool optional, string note)
            => new ChoiceExpectation
            {
                EffectId = effectId,
                Timing = timing,
                Kind = kind,
                Optional = optional,
                CloseReason = ChoiceCloseReason.Answered,
                Note = note,
            };

        private static ChoiceSpec S(string id, string name, string text, params ChoiceExpectation[] expectations)
            => new ChoiceSpec
            {
                CardId = id,
                CardName = name,
                CardText = text,
                HasChoiceWindow = true,
                Expectations = new System.Collections.Generic.List<ChoiceExpectation>(expectations),
            };

        /// <summary>【生成视图·2026-11-16】**不复制**卡名／卡文：文本由资源生成（见 `ChoiceSpecTextSource`）。
        /// 新登记的条目一律走这个重载，旧条目的手抄文本逐步退役。</summary>
        private static ChoiceSpec S(string id, params ChoiceExpectation[] expectations)
            => new ChoiceSpec
            {
                CardId = id,
                HasChoiceWindow = true,
                Expectations = new System.Collections.Generic.List<ChoiceExpectation>(expectations),
            };

        /// <summary>判读为"没有决策窗"：必须写理由（含"为什么不弹"）。</summary>
        private static ChoiceSpec NoWindow(string id, string reason)
            => new ChoiceSpec { CardId = id, HasChoiceWindow = false, NoWindowReason = reason };

        /// <summary>客户端"拖卡选目标"：服务端零请求，只核对卡数据的目标声明。</summary>
        private static ChoiceExpectation C(string effectId, EffectTiming? timing,
            Script.Enums.TargetKind clientTarget, bool optional, string note)
            => new ChoiceExpectation
            {
                EffectId = effectId,
                Timing = timing,
                Kind = null,
                Optional = optional,
                CloseReason = ChoiceCloseReason.Answered,
                Note = note,
                ClientTargetPick = true,
                ClientTarget = clientTarget,
            };

        private static ChoiceSpec Verified(this ChoiceSpec spec, string testName,
            ChoicePhase phase = ChoicePhase.Any, string note = null)
        {
            spec.VerifiedBy = testName;
            if (spec.Expectations != null && spec.Expectations.Count > 0)
            {
                var e = spec.Expectations[0];
                e.Phase = phase;
                if (!string.IsNullOrEmpty(note)) e.Note = (e.Note ?? "") + "｜实测：" + note;
            }
            return spec;
        }

        public static System.Collections.Generic.IEnumerable<ChoiceSpec> Build()
        {
            // 2026-11-18：真实死亡／进场路径装 ChoiceProbe 实测，原有终态断言一并保留。
            var blood = S("XQ012",
                E("XQ012_1_DiscardOnSelfDeath", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectPlayer,
                    false, "入栈前选择目标玩家，任意玩家；触发放弃属于全局触发编排"),
                E("XQ012_1_DiscardOnSelfDeath", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectHandCard,
                    false, "结算时由目标玩家从自己的手牌选弃一张"))
                .Verified("TestXQ012_自己死亡时目标玩家弃一张手牌");
            blood.Expectations[0].Phase = ChoicePhase.TurnManager;
            blood.Expectations[1].Phase = ChoicePhase.EffectEngine;
            yield return blood;
            yield return S("XQ017", E("XQ017_1_DrawThenDiscardOnSelfDeath", EffectTiming.OnCardDied,
                    ChoiceRequest.Kind.SelectHandCard, false, "抓牌完成后自选弃一张，不预先弃牌"))
                .Verified("TestXQ017_自己死亡时抓一张弃一张", ChoicePhase.EffectEngine);
            yield return S("XQ028", E("XQ028_1_SearchPracticeToDeckTop", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.SelectDeckCard, false, "检索本方修行牌，洗牌后展示置顶"))
                .Verified("TestXQ028_找到修行牌并置于牌库顶", ChoicePhase.EffectEngine);
            // 【S07 实测】真实卡生产入栈：`PlayCard` → 检索窗 `SelectDeckCard` 挂起
            //（会话 `AwaitingInput`、事务卡暂缓送墓），回包后封印到目标角色。
            yield return S("XQ044", "随风入梦",
                    "行动：从你的牌库中寻找一张梦境牌，将该牌封印在目标角色上，然后洗牌。",
                    E("XQ044_1_SearchDreamSealOnTarget", EffectTiming.OnSorceryCast,
                        ChoiceRequest.Kind.SelectDeckCard,
                        false, "检索窗：从牌库选一张【梦境】牌。**有候选时不可取消**（卡文没写『可以』⇒ 强制检索，"
                            + "`ForceChoice=true`；取消/非法回包按 fail-safe 取第一张匹配）。找不到候选时自然跳过。"
                            + "去向是『封印在目标角色上』，落地在回包之后"))
                .Verified("TestXQ044_检索窗挂起时未落地且事务卡暂缓送墓",
                    note: "挂起期间牌仍在牌库、目标无封印、事务卡留在堆叠区；回包后才封印并送墓");

            // 【S07 实测】真实卡生产入栈：额外费用＝牺牲一个角色；目标身上**两类**指示物 ⇒ `SelectCounter` 挂起。
            // 只有一类时不弹窗（`XQCardBatchMTests.TestXQ021_只有一种指示物不弹窗` 是对照）。
            yield return S("XQ021",
                    E("XQ021_A_CopySameKindCounter", EffectTiming.OnSorceryCast,
                        ChoiceRequest.Kind.SelectCounter,
                        false, "目标身上有**两类以上**指示物时才问『复制哪一种』；只有一类＝无歧义、不打扰玩家。"
                            + "**不可取消**（S07 用户裁定：效果开始结算后只有卡文写『可以』的才能取消；"
                            + "`ForceChoice=true`，取消/非法回包只兜异常客户端、不替玩家猜类别）"))
                .Verified("TestXQ021_指示物窗挂起时计数不变",
                    note: "两类指示物 ⇒ SelectCounter 真挂起，回包前两类计数都不动，回包只选中的那类 +1");

            // ==================== 【第三轮 §四.3】XQ 侧覆盖补齐（判据①已扩到 XQ） ====================
            // 下面 6 张是"含决策句式但此前一条声明都没有"的全部 XQ 卡。每条的判读都由
            // `XqChoiceWindowTests` 真跑一遍证明（装真网关，断言到底有没有请求下发），不是读代码猜的。

            // 真窗：牌库检索只有服务端知道顺序 ⇒ 必须发问；「至多三张」＝多选上限 3；「可以一张都不找」＝可零选。
            yield return S("XQ048",
                    E("XQ048_1_SearchInnocentOnEnter", EffectTiming.EnterTrigger,
                        ChoiceRequest.Kind.SelectDeckCard,
                        false, "进场检索『无知路人』：从牌库选，至多三张（SelectCount=3）；"
                            + "『可以一张都不找』＝多选窗空确认，窗本身不可取消（卡文无『可以取消』）"))
                .Verified("TestXQ048_进场检索窗至多三张且回包后进场",
                    note: "实测：挂起期间确实下发 SelectDeckCard/SelectCount=3/ForceChoice=false；回包后选中的牌进场到本卡所在地区");

            // 三个"看起来有决策词、其实没有窗"：
            yield return NoWindow("XQ013",
                "持续改写及未超限时无本卡效果内请求；道途超限时另有 PathRule 的全局规则性牺牲窗，"
                + "并非永不询问。见 TestXQ013_真实道途超限由控制者选择牺牲；原单道途夹具只证明未超限无窗");

            yield return NoWindow("XQ015",
                "持续类别改写（人类→吸血鬼、非人类→奴仆）：按所有者的牌库归属批量改写，"
                + "没有『选哪张/选哪个类别』的结算点。实测全程零请求");

            yield return NoWindow("XQ032",
                "「移除**至少**四个冥想标志」是**下限**且 `SelfOnly`（只能数本卡），实现为固定扣 4："
                + "玩家没有『选几个』的自由 ⇒ 不产生窗。标志不足则发动前就被拒（实测零请求）");

            // 两张"客户端拖卡选目标"：
            yield return S("XQ033",
                    C("XQ033_1_ShuffleBladeCharactersInTargetArea", EffectTiming.OnSorceryCast,
                        Script.Enums.TargetKind.Area, false,
                        "『选择目标地区』由**客户端拖卡**指定，打出意图携带 targetUid；服务端只收到意图，全程零请求"))
                .Verified("Test四张卡要么无窗要么客户端选目标",
                    note: "实测：Requests.Count=0，且该地区有黑刀图标的角色确实被洗回牌库");

            yield return S("XQ045",
                    C("XQ045_1_DestroyCharacterWithSeals", EffectTiming.OnSorceryCast,
                        Script.Enums.TargetKind.Character, false,
                        "『选择目标角色』同样由客户端拖卡指定；『有其他牌封印在其上』写成目标合法性"
                            + "（`TargetRestriction.HasSealedCards`），不是第二问"))
                .Verified("Test四张卡要么无窗要么客户端选目标",
                    note: "实测：Requests.Count=0，且身上有封印牌的目标确实被消灭");
        }
    }
}
