using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【批5⑤·真实卡表驱动】把「已登记决策窗」的卡真的摆上场、真的发动一次，再拿
    /// `ChoiceSpecAssert.Verify` 验收——补的就是 `ChoiceRealCardCoverageTests` 打印的那张缺口清单。
    ///
    /// 为什么必须"真跑"而不是只读声明：声明只能证明"作者认为它问 SelectTarget"，
    /// 证明不了「该点场上高亮角色，却开了通用弹窗」（腾讯文档 B-JC043/046/062/064/108/110 那一族）
    /// 和「候选集为空也照样弹窗」（B-JC043-2）。只有让引擎真的发一次请求，探针才拿得到 Kind 与候选数。
    ///
    /// 装配口径（沿用 `JCBugfixBatch4Tests` 的**富棋盘**）：
    ///   · 双方各若干资产（付得起费）、本方/敌方角色各一、本方角色上挂一个附属、
    ///     本方墓地一张角色、牌库顶一张、手牌两张 —— 一张棋盘喂饱绝大多数"选角色/选地区/选附属/
    ///     从墓地取/从牌库检索/每位玩家牺牲"的卡；
    ///   · 触发走 `直接入栈触发视图`（既有测试口径）：跳过触发排序窗，只留**卡自己**的决策窗，
    ///     避免把"排序窗弹没弹"混进来干扰归因；
    ///   · 一律经 `PlayerActionService.PlayCard` 打出（**正式打出路径**），不直接调 `ResolveEffect`——
    ///     后者会绕过费用、目标槽与入堆栈阶段，正是 `ChoiceProbe` 归因不到的那条路。
    ///
    /// 一批一批扩：本批覆盖 **17 张 `OnSorceryCast`**（发动型事务卡，占缺口的一半）。
    /// 缺口清单由 `ChoiceRealCardCoverageTests` 打印，覆盖数只许升。
    /// </summary>
    public class JCRealCardTableTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        // ==================== 装配 ====================

        private sealed class Rig
        {
            public GameInitializer Game;
            public ChoiceProbe Probe;
            public List<string> Areas;
            public string MyArea, EnemyArea;
            public CardInstance MyChar, EnemyChar, EnemyCovert, MyAttachment, GraveyardChar, DeckTop;
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261029 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new DirectStackTriggerView());
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();   // 与 `GameInitializer` / 既有卡用例同一入口（全局命名空间 `Cards`）
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            Assert.IsNotNull(tmpl, $"应能加载真实卡模板 {fileName}");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>探针卡模板（只用于搭场：资产/附属/墓地/牌库顶/填充手牌）。</summary>
        private static PlayerCardData Probe(string uid, int defense = 2,
            CardCategory category = CardCategory.Character, int cost = 0)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = category,
                Defense = defense,
            };
            tmpl.SubCategories.Add("人类");
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var inst = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(inst, area, playerId);
            return inst;
        }

        /// <summary>给某玩家资产：**九种颜色各 `perColor` 张**——费用与**颜色忠诚**都得满足，
        /// 只给单一颜色会得到"忠诚不足，无法打出"的假失败（首批实测踩到）。
        /// 资产张数不用精打细算：一张资产既提供 1 点费用，也提供该颜色的忠诚。</summary>
        private static void GiveAssets(GameInitializer game, int playerId, int perColor)
        {
            int n = 0;
            foreach (CardColor color in System.Enum.GetValues<CardColor>())
            {
                for (int i = 0; i < perColor; i++)
                {
                    var tmpl = Probe($"TS_rt_asset_{playerId}_{n++}", defense: -1, category: CardCategory.Attachment);
                    tmpl.Colors.Add(color);
                    var asset = game.CardManager.CreateCardInstance(tmpl, playerId);
                    game.ZoneManager.MoveToAsset(asset, playerId);
                }
            }
        }

        /// <summary>自答：一律"选第一个/全收/支付"，目的只是不挂死，**不做判据**——
        /// 判据全在 `ChoiceSpecAssert.Verify` 读的 `Records` 上。</summary>
        private static ChoiceResult AutoAnswer(ChoiceRequest req)
        {
            var res = new ChoiceResult { RequestId = req.RequestId };
            var opts = req.OptionUids ?? new List<string>();
            switch (req.RequestKind)
            {
                case ChoiceRequest.Kind.SelectTriggerOrder:
                    for (int i = 0; i < opts.Count; i++) res.SelectedIndices.Add(i);
                    break;
                case ChoiceRequest.Kind.SelectTarget:
                case ChoiceRequest.Kind.SelectHandCard:
                case ChoiceRequest.Kind.SelectDeckCard:
                case ChoiceRequest.Kind.SelectZoneCard:
                case ChoiceRequest.Kind.MultiTargetSlot:
                case ChoiceRequest.Kind.ForceChoice:
                    res.SelectedUid = opts.Count > 0 ? opts[0] : null;
                    if (string.IsNullOrEmpty(res.SelectedUid) && req.RequestKind != ChoiceRequest.Kind.MultiTargetSlot)
                        res.Cancelled = true;
                    break;
                case ChoiceRequest.Kind.SelectPlayer:
                    res.SelectedPlayerId = 2;
                    break;
                case ChoiceRequest.Kind.FieldMultiPick:
                    for (int i = 0; i < opts.Count; i++) res.SelectedUids.Add(opts[i]);
                    if (req.OptionAreaUids != null && req.OptionAreaUids.Count > 0)
                        res.SelectedAreaUids.Add(req.OptionAreaUids[0]);
                    break;
                case ChoiceRequest.Kind.Prediction:
                    for (int i = 0; i < opts.Count && i < 2; i++) res.SelectedUids.Add(opts[i]);
                    break;
                case ChoiceRequest.Kind.NumberInput:
                    res.SelectedAmounts.Add(req.NumberDefault);
                    break;
                case ChoiceRequest.Kind.PayOrTap:
                    res.Pay = true;
                    break;
                case ChoiceRequest.Kind.ConfirmTargets:
                    res.Confirmed = true;
                    break;
                default:
                    res.Cancelled = true;
                    break;
            }
            return res;
        }

        /// <summary>富棋盘：一张棋盘喂饱绝大多数目标类需求。</summary>
        private Rig NewRig(int areas = 2)
        {
            var rig = new Rig { Game = NewGame(areas) };
            var game = rig.Game;
            rig.Areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(rig.Areas.Count >= areas, $"应建立 {areas} 个地区（实际 {rig.Areas.Count}）");
            rig.MyArea = rig.Areas[0];
            rig.EnemyArea = rig.Areas[1];

            GiveAssets(game, 1, 2);
            GiveAssets(game, 2, 2);

            rig.MyChar = OnField(game, Probe("TS_rt_mychar", defense: 3, cost: 1), 1, rig.MyArea);
            rig.EnemyChar = OnField(game, Probe("TS_rt_enemychar", defense: 3, cost: 2), 2, rig.EnemyArea);
            rig.EnemyCovert = OnField(game, Probe("TS_rt_enemycovert", defense: 2, cost: 1), 2, rig.MyArea);
            rig.EnemyCovert.SetCovert(true);   // JC062/JC065 要的是**真暗藏者**，普通角色不算

            // 本方角色上的附属（JC005/JC135 的靶子）
            var att = game.CardManager.CreateCardInstance(
                Probe("TS_rt_attachment", defense: -1, category: CardCategory.Attachment, cost: 1), 1);
            game.ZoneManager.MoveToArea(att, rig.MyArea, 1);
            game.ZoneManager.AttachAndRegister(att, rig.MyChar);
            rig.MyAttachment = att;

            // 墓地角色（JC092/JC133）
            rig.GraveyardChar = game.CardManager.CreateCardInstance(Probe("TS_rt_gravechar", defense: 3, cost: 1), 1);
            game.ZoneManager.MoveToGraveyard(rig.GraveyardChar, 1);

            // 牌库顶（JC131 检索）
            rig.DeckTop = game.CardManager.CreateCardInstance(Probe("TS_rt_decktop", defense: 2, cost: 1), 1);
            game.ZoneManager.MoveToDeckTop(rig.DeckTop, 1);

            // 两张填充手牌（JC130 抽二弃一之后手上有东西可弃）
            for (int i = 0; i < 2; i++)
            {
                var filler = game.CardManager.CreateCardInstance(Probe($"TS_rt_filler_{i}", defense: 2, cost: 1), 1);
                game.ZoneManager.MoveToHand(filler, 1);
            }

            rig.Probe = new ChoiceProbe(null, game.EffectEngine) { Answer = AutoAnswer };
            game.SetInputGateway(rig.Probe);
            return rig;
        }

        private static void Drain(GameInitializer game)
        {
            for (int i = 0; i < 80 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>推进到自己（P1）的行动步骤且持优先权（打出类卡的前置）。</summary>
        private static void AdvanceToMyActionStep(GameInitializer game, int playerId = 1, int maxPasses = 160)
        {
            for (int i = 0; i < maxPasses; i++)
            {
                bool ready = (game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionFirst
                              || game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionSecond)
                             && game.TurnManager.PriorityPlayerId == playerId
                             && game.StackManager.IsEmpty;
                if (ready) return;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            }
        }

        /// <summary>
        /// 正式打出这张事务卡并验收。
        ///
        /// **顺序很关键**：先**不传目标**打一次，让引擎自己发问（只有"没有现成目标"时才会弹决策窗）；
        /// 打不出去才退回"显式指定目标"。
        /// 首批实测教训：一开始全部显式传目标，结果是"卡打出去了、窗一个都没有"——
        /// 因为引擎拿到目标就直接结算，`ResolveSorcery` 走的是"有目标"分支，**根本不会问玩家**。
        /// 这类"绿得没意义"的写法（只验了"卡能打出"）正是本套件要避免的。
        ///
        /// `targetUid` 传地区/卡 UID（`PlayCard` 第 3 参），`targetCardUid` 传卡目标（第 4 参）。
        /// </summary>
        private void CastAndVerify(Rig rig, string cardId, string file,
            string targetUid = null, string targetCardUid = null)
        {
            var game = rig.Game;
            var tmpl = Load(file);
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(spell, 1);

            AdvanceToMyActionStep(game);

            // **先显式传目标**——这才是客户端真实流程（拖卡到目标上）。"选目标"类卡不传目标的后果是
            // 效果拿到 null 目标、相关步骤被静默跳过（JC065 的"对手牺牲"就这么消失过）。
            // 只有不传目标才打得出的卡（如 JC130/JC131 本身无目标）才走无目标路径。
            bool haveTarget = targetUid != null || targetCardUid != null;
            string path = haveTarget ? "显式目标" : "无目标";
            bool played = haveTarget
                ? game.PlayerActionService.PlayCard(1, spell.UID, targetUid, targetCardUid)
                : game.PlayerActionService.PlayCard(1, spell.UID);
            if (!played && haveTarget)
            {
                path = "显式目标→无目标";
                played = game.PlayerActionService.PlayCard(1, spell.UID);
            }
            Assert.IsTrue(played,
                $"{cardId}（{file}）应能打出（两种打法都失败）："
                + $"阶段={game.TurnManager.CurrentPhase} 优先权={game.TurnManager.PriorityPlayerId} "
                + $"堆叠空={game.StackManager.IsEmpty} 所在区={spell.CurrentZone}");
            Drain(game);

            Godot.GD.Print($"[{cardId}·真实卡探针·{path}] {rig.Probe}");
        }

        /// <summary>
        /// 多目标槽 / 一次性多选（JC021/JC062/JC092/JC133）：必须走 `PlayMultiTargetCardAsync`——
        /// 这条**服务端驱动**的流程才会逐槽下发 `MultiTargetSlot`（或一整窗 `FieldMultiPick`），
        /// 最后 `ConfirmTargets` 确认后才入堆叠。直接 `PlayCard` 因为缺 `multiChoices` 会被拒
        /// （首批实测：这 4 张全部"两种打法都失败"）。
        /// </summary>
        private void CastAndVerifyMulti(Rig rig, string cardId, string file)
        {
            var game = rig.Game;
            var tmpl = Load(file);
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(spell, 1);

            AdvanceToMyActionStep(game);
            var task = game.TurnManager.PlayMultiTargetCardAsync(1, spell.UID);
            // 探针自答是已完成的 Task ⇒ 整条 async 链同步跑完；真挂起时再等（有上限，绝不挂死）。
            if (!task.IsCompleted) task.Wait(System.TimeSpan.FromSeconds(5));
            Assert.IsTrue(task.IsCompleted, $"{cardId}：多目标打出流程 5 秒内未结束（卡住了？）");
            Assert.IsTrue(task.Result,
                $"{cardId}（{file}）多目标打出应成功：阶段={game.TurnManager.CurrentPhase} "
                + $"优先权={game.TurnManager.PriorityPlayerId} 所在区={spell.CurrentZone}");
            Drain(game);

            Godot.GD.Print($"[{cardId}·真实卡探针·多槽] {rig.Probe}");
        }

        private sealed class DirectStackTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId, List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                onEnterStack?.Invoke(triggers);
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked) => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<StackEffectInstance> entries) { }
        }

        // ==================== 逐张：选目标类（单一目标） ====================

        /// <summary>JC008 灵能激发：选目标角色获得 +1 防御与［黑刀］。</summary>
        public void TestRT_JC008_选目标角色()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC008", "JC008_lingnengjifa", targetCardUid: rig.MyChar.UID);
            ChoiceSpecAssert.Verify(rig.Probe, "JC008");
        }

        /// <summary>JC129 操控心智：获得目标**敌方**角色控制权（必须指敌方的，指自己不算验到）。</summary>
        public void TestRT_JC129_选目标敌方角色()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC129", "JC129_caokongxinzhi", targetCardUid: rig.EnemyChar.UID);
            ChoiceSpecAssert.Verify(rig.Probe, "JC129");
        }

        /// <summary>JC005 裂解术：消灭目标结附于角色的附属（棋盘上有挂在本方角色上的附属）。</summary>
        public void TestRT_JC005_选目标附属()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC005", "JC005_liejieshu", targetCardUid: rig.MyAttachment.UID);
            ChoiceSpecAssert.Verify(rig.Probe, "JC005");
        }

        // ==================== 逐张：选地区类 ====================

        /// <summary>JC050 丧钟回响：选地区，消灭该地区所有角色与暗藏者。</summary>
        public void TestRT_JC050_选地区()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC050", "JC050_sangzhonghuixiang", targetUid: rig.MyArea);
            ChoiceSpecAssert.Verify(rig.Probe, "JC050");
        }

        /// <summary>JC127 终局：选地区，清势力标志（然后若三个时间标志则群体消灭）。</summary>
        public void TestRT_JC127_选地区()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC127", "JC127_zhongju", targetUid: rig.MyArea);
            ChoiceSpecAssert.Verify(rig.Probe, "JC127");
        }

        /// <summary>JC132 构筑静态障壁：选地区，横置该地区所有角色。</summary>
        public void TestRT_JC132_选地区()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC132", "JC132_gouzhujingtaizhangbi", targetUid: rig.MyArea);
            ChoiceSpecAssert.Verify(rig.Probe, "JC132");
        }

        /// <summary>JC118 停战协议：只能在行动阶段打出；选地区，本回合该地区略过对抗。</summary>
        public void TestRT_JC118_选地区()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC118", "JC118_tingzhanxieyi", targetUid: rig.EnemyArea);
            ChoiceSpecAssert.Verify(rig.Probe, "JC118");
        }

        /// <summary>JC065 审问嫌疑人：第一步选地区，第二步由**对手**牺牲该地区暗藏者（两步各一窗）。</summary>
        public void TestRT_JC065_选地区后对手牺牲()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC065", "JC065_shenwenxianyiren", targetUid: rig.MyArea);
            ChoiceSpecAssert.Verify(rig.Probe, "JC065");
        }

        // ==================== 逐张：自己人身上取（不指定目标） ====================

        /// <summary>JC130 深入研究：抓两张，然后弃一张手牌（弃牌者自选）。</summary>
        public void TestRT_JC130_弃手牌()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC130", "JC130_shenruyanjiu");
            ChoiceSpecAssert.Verify(rig.Probe, "JC130");
        }

        /// <summary>JC131 空投物资：从牌库检索一张置入手牌（可放弃）。</summary>
        public void TestRT_JC131_检索牌库()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC131", "JC131_kongtouwuzi");
            ChoiceSpecAssert.Verify(rig.Probe, "JC131");
        }

        /// <summary>JC062 调查档案：检视至多两个暗藏者（可零个），然后抓一张。</summary>
        public void TestRT_JC062_至多两个暗藏者()
        {
            var rig = NewRig();
            CastAndVerifyMulti(rig, "JC062", "JC062_diaochadangan");
            ChoiceSpecAssert.Verify(rig.Probe, "JC062");
        }

        /// <summary>JC134 审判：每位玩家牺牲一个资产（两个窗，各发给对应玩家）。</summary>
        public void TestRT_JC134_每位玩家牺牲资产()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC134", "JC134_shenpan");
            ChoiceSpecAssert.Verify(rig.Probe, "JC134");
        }

        // ==================== 逐张：多目标槽 / 多选 ====================

        /// <summary>JC021 狭路相逢：一个窗多选（角色＋地区），把角色移到目标地区。</summary>
        public void TestRT_JC021_多选角色与地区()
        {
            var rig = NewRig();
            CastAndVerifyMulti(rig, "JC021", "JC021_xialuxiangfeng");
            ChoiceSpecAssert.Verify(rig.Probe, "JC021");
        }

        /// <summary>JC092 死灵召唤：地区槽 ＋ 墓地角色卡槽（两次请求，同一 `OrderContextId`）。</summary>
        public void TestRT_JC092_地区加墓地角色()
        {
            var rig = NewRig();
            CastAndVerifyMulti(rig, "JC092", "JC092_silingzhaohuan");
            ChoiceSpecAssert.Verify(rig.Probe, "JC092");
        }

        /// <summary>JC133 操控死尸：与 JC092 同构，只是正面进场（第二个序列号 2 的那条同名卡）。</summary>
        public void TestRT_JC133_地区加墓地角色()
        {
            var rig = NewRig();
            CastAndVerifyMulti(rig, "JC133", "JC133_caokongsishi");
            ChoiceSpecAssert.Verify(rig.Probe, "JC133");
        }

        /// <summary>JC128 替罪羊：选目标敌方玩家，然后他移除三标志或牺牲一个角色。</summary>
        public void TestRT_JC128_选敌方玩家()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC128", "JC128_tizuiyang", targetUid: "2");
            ChoiceSpecAssert.Verify(rig.Probe, "JC128");
        }

        /// <summary>JC135 余震：额外费用支付 X，消灭印刷费用为 X 的附属。</summary>
        public void TestRT_JC135_X费选附属()
        {
            var rig = NewRig();
            CastAndVerify(rig, "JC135", "JC135_yuzhen", targetCardUid: rig.MyAttachment.UID);
            ChoiceSpecAssert.Verify(rig.Probe, "JC135");
        }
    }
}
