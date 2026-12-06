using System.Collections.Generic;
using System.Text;
using Godot;
using Script.Data.Effects;
using Script.Enums;
using Script.Interfaces;
using Script.Manager;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【JZ 批 8 条报障的正式守门·2026-11-22】
    ///
    /// 与本批临时探针（已删）的分工：探针只验证"现象是否变了"，本套件锁住"以后不许变回去"。
    /// 另有一条独立套件 `CounterLifetimeTests`（指示物生命周期与图标标志命名）。
    ///
    /// 逐条对应（用户报障原话 → 守门用例）：
    ///  · JZ034 主祭伊兹帕帕洛特「在地区居中的位置显示文字，如果同时有势力标记则显示在势力标记下方」
    ///      ⇒ `TestJZ034_毁灭角标居中且有势力时下移`
    ///  · JZ032 癫狂的先知「在毁灭的地区没有获得声望」
    ///      ⇒ `TestJZ032_已毁灭地区获得声望且在势力对抗后放标志`
    ///  · JZ027 哈达莎「翻面也算离场，自己翻面需要使效果失效」
    ///      ⇒ `TestJZ027_来源翻面即归还控制权`
    ///  · JZ009 指挥官谢尔盖「每回合只能进行一次需要参考XQ005（原话写「XQ05」），角色版本号更新可以再次使用」
    ///      ⇒ `TestJZ009_与XQ005同款次数口径且不挂来源版本锁`
    ///  · JZ010 伯劳「两段触发是正确的」（2026-11-23 用户纠正，推翻 11-22 的「一个效果的连续」口径）
    ///      ⇒ `TestJZ010_两段触发各占一个排序窗`
    ///
    /// 反向验证（手动做过、记录在此，勿凭"用例是绿的"当已验）：
    ///  · 把 `TriggerRegistry` 里 `HasUnconditionalInherentKeyword` 改回 `HasInherentKeyword`
    ///    ⇒ JZ032 用例红在"声望未触发/势力标志没加"；
    ///  · 删掉 `ZoneManager.EmitCardLeftForFlip` 里的 `ClearSourceBoundControlAfterFlip(card)`
    ///    ⇒ JZ027 用例红在"控制权未归还"；
    ///  · 给 JZ009_2 加回 `RequireSourceVersionUnchanged = true` ⇒ 该用例红在结构断言（第一段）；
    ///  · 把 JZ010_2 合并进 JZ010_1 的动作链（或给它任何跳过排序窗的开关）
    ///    ⇒ JZ010 用例红在"致死之后没再开第二个排序窗"。
    /// </summary>
    public class JzBatch8FixTests : TestRunner
    {
        // ==================== ① JZ034 毁灭角标（UI） ====================

        /// <summary>
        /// 用户口径：「毁灭的效果是在地区放置一个毁灭标记，有毁灭标记的地区是被毁灭的地区，
        /// UI 上需要表现，**在地区居中的位置显示文字，如果同时有势力标记则显示在势力标记下方**」。
        ///
        /// 三个判别面：
        ///  · 文案＝「已毁灭」，无势力时**居中**（纵向 `-11..11`）；
        ///  · 有势力时**让位到势力角标下方**（`13..35`）——势力角标本身是 `-11..11`；
        ///  · 背面不显示（地区卡翻到背面时角标一律隐藏，与势力角标同一条 `_isFaceUp` 判据）。
        ///
        /// 为什么不用"有没有子节点"当判据：角标只创建一次、之后靠 `Visible` 开关
        /// ⇒ 看 `Visible` 才是真的"显示/不显示"。
        /// </summary>
        public void TestJZ034_毁灭角标居中且有势力时下移()
        {
            var ui = new AreaCardUI { Name = "AreaUI" };
            try
            {
                ui.UpdateDestroyed(true);
                Assert.IsTrue(ui.DestroyBadgeVisible, "★有毁灭标志的地区必须显示毁灭文字");
                Assert.AreEqual("已毁灭", ui.DestroyBadgeText, "文案固定为「已毁灭」");
                Assert.AreEqual(-11f, ui.DestroyBadgeOffsetTop.Y,
                    "★无势力标记时居中（纵向 -11..11，与本地区卡中心对齐）");

                ui.UpdateInfluence(3, 0);   // 红方有势力
                Assert.AreEqual(13f, ui.DestroyBadgeOffsetTop.Y,
                    "★同时有势力标记 ⇒ 毁灭文字下移到势力角标下方（纵向 13..35）");
                Assert.IsTrue(ui.DestroyBadgeVisible, "让位不等于隐藏");

                ui.UpdateInfluence(0, 0);   // 势力清空 ⇒ 回中央
                Assert.AreEqual(-11f, ui.DestroyBadgeOffsetTop.Y, "势力消失后必须回到居中，不能停在下方");

                ui.UpdateDestroyed(false);
                Assert.IsFalse(ui.DestroyBadgeVisible, "★标志被移除（地区不再毁灭）⇒ 文字消失");
                Assert.AreEqual("", ui.DestroyBadgeText, "文案同步清空，不留残字");

                ui.UpdateDestroyed(true);
                ui.SetFace(false);
                Assert.IsFalse(ui.DestroyBadgeVisible, "★地区卡翻到背面 ⇒ 与势力角标同一条判据，一并隐藏");
                ui.SetFace(true);
                Assert.IsTrue(ui.DestroyBadgeVisible, "翻回正面 ⇒ 恢复显示（不能丢状态）");
            }
            finally
            {
                ui.Free();
            }
        }

        // ==================== ② JZ032 声望 ====================

        /// <summary>
        /// 用户报障原话：「JZ032 癫狂的先知　**在毁灭的地区没有获得声望**」。
        ///
        /// 根因不是卡写错了，是**两条通道都没接上**（规范已覆盖、接入漏了一处）：
        /// JZ032 的「声望」是**带前提的自我持续授予**（`PrereqKind.SelfAreaDestroyed`），
        /// 它天然没有对应的 `EffectData`（不是 `Renown()` 那种卡面固有词条）；
        /// `TriggerRegistry` 的运行期授予合成通道用 `HasInherentKeyword` 判"是不是卡面固有"，
        /// 而后者**只看 `ContinuousGrants`、完全不看 `PrereqSpec`** ⇒ 误判成"已由上方扫描收集"
        /// ⇒ 上方扫描又因"没有该 timing 的 EffectData"不收 ⇒ **两头落空**。
        ///
        /// 断言分三段，缺一段就测不出"到底哪一步断"：
        ///  1. 地区未毁灭 ⇒ 无声望（前提真的在管，不是无条件授予）；
        ///  2. 放毁灭标志＋重算 ⇒ 声望生效（`PrereqKind.SelfAreaDestroyed` 接上了）；
        ///  3. 势力对抗结束 ⇒ 真的多一枚势力标志（**这才是用户看到的现象**；只看第 2 段会假绿）。
        /// </summary>
        [Scenario("SCN-JZ032-ADMISSION-DESTROYED-AREA-FAME", "DESTROYED_AREA_FAME")]
        public void TestJZ032_已毁灭地区获得声望且在势力对抗后放标志()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game);
            var prophet = JzWmFixture.Field(game, JzWmFixture.Load("JZ", "JZ032_diankuangdexianzhi"), 1);

            Assert.IsFalse(prophet.HasActiveKeyword("声望"), "前置：地区未毁灭 ⇒ 不该有声望");
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(area), "前置：地区未毁灭");

            // 真实 JZ032 为受测对象，毁灭由生产动作执行，测试不主动重算。
            var destroyArea = new EffectData
            {
                EffectId = "T_JZ032_destroy_here",
                Timing = EffectTiming.OnSorceryCast,
                Actions = { new EffectAction { Verb = ActionVerb.DestroyArea, Args = { "本地区" } } },
            };
            game.EffectEngine.ResolveEffect(destroyArea, prophet, null, area);
            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(area), "前置：毁灭标志已落到地区卡上");

            Assert.IsTrue(prophet.HasActiveKeyword("声望"), "★已毁灭地区 ⇒ 癫狂的先知获得声望（前提接上了）");
            // 图标授予走的是 `ContinuousGrants` 的 `Icon`（存在性/展示），**不写 `Counters`**
            // ⇒ 判据是 `HasIcon`，不是 `IconMarkCount`（后者只认"放上去的标志"）。
            Assert.IsTrue(prophet.HasIcon("黑星"), "前置：同时获得［黑星］图标（与势力+2 是两个通道）");
            Assert.AreEqual(2, prophet.GetAttribute("势力"), "毁灭前提同时控制两个黑星对应的势力");

            int before = game.AreaManager.GetPowerMark(area, 1);
            game.TurnManager.EmitPowerCombatEnded(area);
            JzWmFixture.Settle(game);

            Assert.AreEqual(before + 1, game.AreaManager.GetPowerMark(area, 1),
                "★声望必须在势力对抗结束时放一枚势力标志"
                + "（这条曾因 `TriggerRegistry` 用 `HasInherentKeyword` 误跳过而永不触发）");

            string normalArea = JzWmFixture.Area(game, 1);
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(normalArea));
            game.ZoneManager.MoveToArea(prophet, normalArea, 1);
            Assert.AreEqual(normalArea, prophet.ZoneDetailId);
            Assert.IsFalse(prophet.HasActiveKeyword("声望"), "移离已毁灭地区自动撤销声望");
            Assert.IsFalse(prophet.HasIcon("黑星"), "移离后同时撤销黑星图标");
            Assert.AreEqual(0, prophet.GetAttribute("势力"), "移离后同时撤销势力贡献");
            int normalBefore = game.AreaManager.GetPowerMark(normalArea, 1);
            game.TurnManager.EmitPowerCombatEnded(normalArea);
            JzWmFixture.Settle(game);
            Assert.AreEqual(normalBefore, game.AreaManager.GetPowerMark(normalArea, 1), "撤销后不再放置势力标志");
        }

        // ==================== ③ JZ027 翻面＝离场 ====================

        /// <summary>
        /// 用户口径：「**翻面也算离场**，JZ027 自己翻面需要使效果失效」。
        ///
        /// JZ027 的夺控是"租约式"：`GainControl` 的 `直到来源离场` 走
        /// `EffectEngine.GainControlUntilSourceLeaves` → `_sourceBoundControl`。
        /// 原本只有 `ZoneManager.FireMoved` 会清账（`ClearSourceBoundControlAfterMove`），
        /// **翻面不走移动** ⇒ 来源翻成暗藏者之后，被夺的角色仍然挂着"奴仆"、控制权还在别人手上。
        /// A13 已经裁定"场上正面→背面也是离场"（`OnCardLeft` 已按此广播），本用例把这一定义
        /// 钉到控制权租约这条路径上。
        ///
        /// ⚠ 断言必须**两个**：只查 `ControllerId` 会漏掉"类别没撤"（两个副作用是分两条路写的）。
        /// </summary>
        public void TestJZ027_来源翻面即归还控制权()
        {
            var game = JzWmFixture.Game();
            var had = JzWmFixture.Field(game, JzWmFixture.Load("JZ", "JZ027_hadashaaifuluode"), 1);
            var victim = JzWmFixture.Field(game, JzWmFixture.Probe("jz027-human", "人类"), 2);
            Assert.AreEqual(had.ZoneDetailId, victim.ZoneDetailId, "前置：同地区（卡文『本地区』）");

            var e = BtFixture.Effect(had, "JZ027_1_ControlHumanUntilLeave");
            Assert.IsNotNull(e, "JZ027① 必须已落地");
            game.EffectEngine.ResolveEffect(e, had, victim, had.ZoneDetailId);
            Assert.AreEqual(1, victim.ControllerId, "前置：控制权已被夺走");
            Assert.IsTrue(victim.HasSubCategory("奴仆"), "前置：已额外获得奴仆类别");

            had.SetCovert(true);
            Assert.AreEqual(2, victim.ControllerId,
                "★来源翻面＝离场（A13）⇒ 控制权立刻归还原控制者");
            Assert.IsFalse(victim.HasSubCategory("奴仆"),
                "★『额外获得奴仆类别』与夺控同生共死，必须一起撤销（漏了会留下『孤儿奴仆』）");
        }

        // ==================== ④ JZ009 次数 vs 来源版本锁 ====================

        /// <summary>
        /// 用户口径：「JZ009 指挥官谢尔盖　每回合只能进行一次**需要参考 XQ005**（用户原话写「XQ05」），
        /// 角色版本号更新**可以再次使用**」。
        ///
        /// 这两句话在引擎里是**两条互斥的机制**，混用会出现"按钮亮着、点下去没反应（费用已付）"：
        ///  · `MaxUsesPerTurn = 1`＝次数计数，翻面/换区走 `BumpVersion()` 时被
        ///    `ResetAbilityUsesThisTurn()` 清零 ⇒ **下一回合（以及版本号更新后）重新可用**；
        ///  · `RequireSourceVersionUnchanged = true`＝**结算时**若来源版本号变了就跳过 ⇒ 与
        ///    "版本号更新可以再次使用"**正好相反**。
        ///
        /// 第一段是结构断言（与 XQ005 同款组合），第二段是行为断言（计数真的会被版本号更新清零）。
        /// 只做第二段会漏掉"结构上又加回了那条锁"；只做第一段会漏掉"BumpVersion 没清计数"。
        /// </summary>
        public void TestJZ009_与XQ005同款次数口径且不挂来源版本锁()
        {
            var jz = JzWmFixture.Load("JZ", "JZ009_zhihuiguanxieergaiyousun");
            var xq = JzWmFixture.Load("XQ", "XQ005_tianhuodejieliewa");
            var serg = Effect(jz, "JZ009_2_RecruitRaptor");
            var reference = Effect(xq, "XQ005_1_AllyMageEnterTapCharacter");
            Assert.IsNotNull(serg, "JZ009② 必须已落地");
            Assert.IsNotNull(reference, "XQ005① 必须已落地");

            // --- 结构：与 XQ005 同款 ---
            Assert.AreEqual(1, serg.MaxUsesPerTurn, "「该能力每回合只能发动一次」＝MaxUsesPerTurn");
            Assert.AreEqual(reference.MaxUsesPerTurn, serg.MaxUsesPerTurn,
                "参考 XQ005：次数口径必须一致");
            Assert.IsFalse(serg.RequireSourceVersionUnchanged,
                "★不得挂 RequireSourceVersionUnchanged —— 它的语义是『结算时版本号变了就跳过』，"
                + "与用户口径『版本号更新可以再次使用』相反");
            Assert.IsFalse(reference.RequireSourceVersionUnchanged,
                "参考侧（XQ005）本来就没挂，本卡对齐它");

            // --- 行为：计数会被版本号更新清零 ---
            var game = JzWmFixture.Game();
            var card = JzWmFixture.Field(game, jz, 1);
            const string id = "JZ009_2_RecruitRaptor";
            Assert.IsFalse(card.IsAbilityLimitReached(id, 1), "前置：本回合还没用过");
            card.MarkAbilityUsedThisTurn(id);
            Assert.IsTrue(card.IsAbilityLimitReached(id, 1), "前置：用过一次 ⇒ 达到上限");
            card.BumpVersion();
            Assert.IsFalse(card.IsAbilityLimitReached(id, 1),
                "★版本号更新（翻面/离场/换区）⇒ 计数清零、能力重新可用（`BumpVersion` 的既有语义）");
        }

        // ==================== ⑤ JZ010 两段触发（各占一个排序窗） ====================

        /// <summary>
        /// 2026-11-23 用户纠正：「**两段触发是正确的**」——推翻 11-22 那次「不是两个触发效果，
        /// 是一个效果的连续」的裁定（那版实现为 `EffectData.SilentTrigger`，已整条回退）。
        ///
        /// 卡文自述："**触发**：若有角色因「伯劳」的袭击能力而死亡，你可以将「伯劳」移动到
        /// 另一个地区并潜伏。" —— 带「触发」前缀、自带时机（`OnCardDied`）与条件（本卡袭击致死），
        /// 是一个**独立触发条目**，与上面的创伤袭击各占一次触发排序窗。
        ///
        /// 三个判别面：
        ///  · 结构：`JZ010_2` 是独立 `EffectData`、时机 `OnCardDied`（不是挂在袭击那条的 `Actions` 里）；
        ///  · 行为：袭击致死之后**必须再开一个排序窗**（玩家要能分别决定两段是否触发）；
        ///  · 落点：排序窗之后才开「选地区」窗，迁移与潜伏真的发生。
        ///
        /// ⚠ 不要为了"少点一次触发"把它改成就地推入堆叠：那条路在 `DealDamage` 的同步体内，
        /// 绕过了入栈前的选目标（`EnsureTargetThenPush`）⇒ 堆叠里有条目、地区窗一次都不弹、
        /// `Move` 没有落点（实测废版）。「经过堆叠生效」这一面由末两条断言守住。
        /// </summary>
        public void TestJZ010_两段触发各占一个排序窗()
        {
            // —— 结构面：独立条目 + 自带时机 ——
            var template = JzWmFixture.Load("JZ", "JZ010_bolao");
            var strike = Effect(template, "JZ010_1_TraumaStrike1");
            var follow = Effect(template, "JZ010_2_MoveAndLatentAfterStrike");
            Assert.IsNotNull(strike, "JZ010 ①创伤袭击必须已落地");
            Assert.IsNotNull(follow, "★JZ010 ②必须是**独立**的 EffectData 条目（不是袭击那条里的动作）");
            Assert.AreEqual(EffectTiming.OnCardDied, follow.Timing,
                "★第二段是伤害致死后的独立触发时机，不是袭击结算体内的动作");
            bool strikeEmbedsMove = false;
            if (strike.Actions != null)
                foreach (var a in strike.Actions)
                    if (a != null && a.Verb == ActionVerb.Move) strikeEmbedsMove = true;
            Assert.IsFalse(strikeEmbedsMove,
                "★袭击那条不得内嵌『移动并潜伏』（内嵌＝一个效果，与本口径相反）");

            // —— 行为面：致死后再开一个排序窗 ——
            var game = BtFixture.Game();
            var victimTemplate = JzWmFixture.Probe("strike-victim");
            victimTemplate.Defense = 1;
            var victim = JzWmFixture.Field(game, victimTemplate, 2);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var source = game.CardManager.CreateCardInstance(template, 1);
            source.SetCovert(true);
            game.ZoneManager.MoveToArea(source, victim.ZoneDetailId, 1);

            game.CardManager.RevealCard(source);          // 现身 ⇒ 创伤袭击收集（第 1 个排序窗）
            int windowsAfterReveal = OrderWindows(gateway);
            Assert.AreEqual(1, windowsAfterReveal,
                "前置：袭击本身是普通触发 ⇒ 恰好 1 个排序窗（第 1 段）");

            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind,
                "袭击要选目标角色");
            gateway.AnswerAt(0, victim.UID);
            JzWmFixture.Invoke(game, "ResolveStackTop");   // 结算袭击：打死 → 收集第二段
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "前置：角色已被袭击打死");

            Assert.AreEqual(windowsAfterReveal + 1, OrderWindows(gateway),
                "★『两段触发』⇒ 致死之后必须**再开一个**排序窗（JZ010_2 独立收集、独立询问，"
                + "与 11-22 那次『跳过排序窗』的作废口径相反）");

            // —— 落点面：排序窗之后才是选地区，迁移与潜伏真的发生 ——
            var relocate = gateway.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, relocate?.RequestKind,
                "★排序窗之后仍要开『选地区』窗（入栈前的 `EnsureTargetThenPush`）");
            Assert.IsNotNull(relocate.OptionUids, "选地区窗必须有候选");
            string destination = relocate.OptionUids[0];
            gateway.AnswerAt(0, destination);
            JzWmFixture.Invoke(game, "ResolveStackTop");

            Assert.AreEqual(destination, source.ZoneDetailId, "★『经过堆叠生效』⇒ 迁移真的发生（绕开入栈前选目标会落到这里）");
            Assert.IsTrue(source.IsCovert, "★『并潜伏』⇒ 移动后是暗藏形态");
        }

        /// <summary>从已注入效果的模板里按 `EffectId` 取一条（不建游戏实例就够，结构断言不需要局面）。</summary>
        private static Script.Data.Effects.EffectData Effect(
            Script.Data.Cards.PlayerCardData template, string effectId)
        {
            if (template?.EffectDataList == null) return null;
            foreach (var e in template.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>
        /// 触发排序窗在**网关侧**的表示（`ChoiceRequest.Kind.SelectTriggerOrder`）。
        ///
        /// 为什么不数 `ITriggerView`：装了输入网关时单机走的是 `RunTriggerPhaseAsync`
        /// （联机同一条），排序窗以 `ChoiceRequest` 形式发给网关，`_view` **整条路径都不参与**
        /// ⇒ 用视图计数会得到 0，得出"没有排序窗"的假结论。
        /// </summary>
        private static int OrderWindows(PendingGateway gateway)
        {
            int n = 0;
            foreach (var q in gateway.Requests)
                if (q != null && q.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTriggerOrder) n++;
            return n;
        }
    }
}
