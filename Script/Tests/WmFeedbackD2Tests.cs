using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 对局反馈·D2】S03 决策窗取消的锁与终态收尾、S06 遏制"主动确认不完整"。
    ///
    /// 两条都是**共享门禁/共享出口**问题，不是某张卡的实现问题：
    ///  · S03：任何持原子锁的取消出口（发动选择 / 打出额外费用 / 结算内部选择）都必须
    ///    ① 只释放本层锁（计数式，不掀外层）、② 下发一份终态快照让客户端解除"决策中"状态。
    ///    缺 ② 的表现就是用户报的"点了取消没反应、界面卡住"——服务端其实已经收下取消。
    ///  · S06：遏制分配请求的**主动确认**（玩家真的按了确认）数量不足时，服务端不得代玩家补量
    ///    并扣除标志；超时/无客户端/取消才走确定性兜底。
    /// </summary>
    public class WmFeedbackD2Tests : TestRunner
    {
        private const string CurbAbility = "WM033_3_RemoveTimeToRecoverSpell";
        private const string CurbSource = "WM033_zhonglouguaike";

        private static GameInitializer NewGame(out PendingGateway gateway)
        {
            var game = JzWmFixture.Game();
            gateway = TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            return game;
        }

        private static int Marks(CardInstance card, string name)
            => card.Counters.TryGetValue(name, out int n) ? n : 0;

        /// <summary>
        /// 【S03】真实 WM033「钟楼怪客」的行動能力有两个选择类入参：移除 1 个时间标志（代价）＋
        /// 从本方墓地取回一张法术/灾难牌（目标）。分别取消这两个窗，验证：
        ///  · 卡状态零变化（时间标志还在、墓地牌还在墓地、能力次数未消耗）；
        ///  · 原子锁释放（`IsAtomicLocked == false`，且不是"外层锁被内层掀掉"——本例不套外层锁）；
        ///  · **下发终态快照**（`OnAsyncSettlementCompleted` 至少一次）——客户端靠它解除等待态；
        ///  · 取消之后仍能推进/建立资产（"下一合法意图"可达）。
        /// </summary>
        [Scenario("SCN-WM-S03-CANCEL-SELECTION-SETTLES")]
        public void TestS03_取消选择窗不扣代价且释放锁并下发终态()
        {
            var game = NewGame(out var gateway);
            var card = JzWmFixture.Field(game, JzWmFixture.Load("WM", CurbSource), 1, 0);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, Marks(card, "时间标志"), "先结算钟楼怪客的真实进场触发");
            BtFixture.Action(game);
            var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM007_tianguozhihuo"), 1);
            game.ZoneManager.MoveToGraveyard(spell, 1);

            Assert.IsTrue(game.StackManager.IsEmpty, "普通行动需要在空堆叠上发动");
            int settledCount = 0;
            game.TurnManager.OnAsyncSettlementCompleted += () => settledCount++;

            // ---------- ① 取消「墓地目标」窗 ----------
            int settledBefore = settledCount;
            var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, card.UID, CurbAbility, null, 1);

            // 走到"选墓地牌"这一步必然要问窗（代价是自指标志，可能不问）。逐个回答直到目标窗出现。
            bool sawTarget = false;
            for (int guard = 0; guard < 6 && gateway.PendingCount > 0 && !sawTarget; guard++)
            {
                var req = gateway.PendingRequestAt(0);
                if (req == null) break;
                Godot.GD.Print($"[S03-DIAG] 待答窗 kind={req.RequestKind} prompt={req.Prompt}");
                if (req.RequestKind == ChoiceRequest.Kind.SelectTarget)
                {
                    sawTarget = true;
                    Assert.IsTrue(req.OptionUids.Contains(spell.UID), "候选应含墓地里的真实法术牌");
                    Assert.IsTrue(game.TurnManager.IsAtomicLocked, "选择尚未回答时应持有原子锁");
                    gateway.CancelAt(0);
                    break;
                }
                gateway.AnswerAt(0, req.OptionUids?.FirstOrDefault() ?? "");
            }
            Assert.IsTrue(sawTarget, "★选择墓地牌必须走决策窗（真实 WM033 的第二个选择类入参）");
            Assert.IsTrue(activation.IsCompleted && !activation.GetAwaiter().GetResult(), "取消应结束本次发动");

            Assert.AreEqual(0, gateway.PendingCount, "取消后不得残留待答请求");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "★取消后原子锁必须释放（否则玩家整体卡死）");
            Assert.IsTrue(settledCount > settledBefore,
                "★取消也必须下发终态快照（`OnAsyncSettlementCompleted`）——客户端靠它解除「决策中」状态");
            Assert.AreEqual(1, Marks(card, "时间标志"), "★取消不得消耗时间标志（代价未支付）");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "★取消不得移动墓地牌");
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "来源仍在场");
            Assert.IsTrue(game.StackManager.IsEmpty, "★取消不得新增堆叠条目");

            // ---------- ② 取消后下一合法意图仍可达（标准行动：建立资产） ----------
            var asset = JzWmFixture.Probe("s03_asset");
            asset.CategoryFlag = CardCategory.Character;
            var assetCard = game.CardManager.CreateCardInstance(asset, 1);
            game.ZoneManager.MoveToHand(assetCard, 1);
            Assert.IsTrue(game.TurnManager.EstablishAsset(1, assetCard.UID),
                "★取消之后必须还能做标准行动（建立资产）——锁没被留死");
        }

        /// <summary>
        /// 【S06】主动确认不完整 ⇒ 拒绝落地，一个标志都不动；取消/超时仍走确定性兜底。
        ///
        /// 三段的区别只在**回包形状**：
        ///  · 空确认（`SelectedUids` 空、未取消）⇒ 拒绝；
        ///  · 少于 X（选了 1 个但 X=2）⇒ 拒绝（旧实现会补 1 个并真的扣掉）；
        ///  · 取消（`Cancelled=true`）⇒ 兜底（既有语义，不能卡死流程）。
        /// </summary>
        [Scenario("SCN-WM-S06-CURB-ACTIVE-INCOMPLETE-REJECTED")]
        public void TestS06_遏制主动空确认与不足确认都不扣标志()
        {
            // ①②：主动确认（空 / 不足）⇒ 标志原样不动
            foreach (var (assign, label) in new[]
                     {
                         (0, "空确认"),
                         (1, "不足确认（X=2 只给 1）"),
                     })
            {
                var game = new GameInitializer { DebugSeed = 53 };
                game.InitializeAll();
                game.StartMatch();
                game.PlayerActionService.SetupInitialAreas(2);
                var areas = game.AreaManager.GetOrderedAreaUids();
                var capture = new CapturingCurbGateway();
                game.SetInputGateway(capture);
                game.AreaManager.AddPowerMark(areas[0], 2, 2);
                game.AreaManager.AddPowerMark(areas[1], 2, 2);
                Assert.AreEqual(4, CurbRule.TotalMarks(game.AreaManager, 2), "前置：玩家2 共 4 个标记");

                capture.ConfirmCount = assign;
                CurbRule.ResolveForPlayerAsync(game.EffectEngine, 2, 2).GetAwaiter().GetResult();

                Assert.IsTrue(capture.SawCurbRequest, $"[{label}] 应下发遏制分配请求");
                Assert.AreEqual(4, CurbRule.TotalMarks(game.AreaManager, 2),
                    $"★[{label}]主动确认数量不足 ⇒ 一个标志都不许扣（旧实现会代玩家补量并落地）");
                Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[0], 2), $"[{label}] 地区1 原样");
                Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[1], 2), $"[{label}] 地区2 原样");
            }

            // ③：取消 ⇒ 保留确定性兜底（既有语义）
            {
                var game = new GameInitializer { DebugSeed = 53 };
                game.InitializeAll();
                game.StartMatch();
                game.PlayerActionService.SetupInitialAreas(2);
                var areas = game.AreaManager.GetOrderedAreaUids();
                var capture = new CapturingCurbGateway { Cancel = true };
                game.SetInputGateway(capture);
                game.AreaManager.AddPowerMark(areas[0], 2, 2);
                game.AreaManager.AddPowerMark(areas[1], 2, 2);

                CurbRule.ResolveForPlayerAsync(game.EffectEngine, 2, 2).GetAwaiter().GetResult();

                Assert.IsTrue(capture.SawCurbRequest);
                Assert.AreEqual(2, CurbRule.TotalMarks(game.AreaManager, 2),
                    "★取消（不是确认）仍按确定性兜底移除 X 个，流程不卡死");
            }

            // ④：正常满额 ⇒ 按回包移除
            {
                var game = new GameInitializer { DebugSeed = 53 };
                game.InitializeAll();
                game.StartMatch();
                game.PlayerActionService.SetupInitialAreas(2);
                var areas = game.AreaManager.GetOrderedAreaUids();
                var capture = new CapturingCurbGateway();
                game.SetInputGateway(capture);
                game.AreaManager.AddPowerMark(areas[0], 2, 2);
                game.AreaManager.AddPowerMark(areas[1], 2, 2);
                capture.ConfirmCount = 2;   // 两个地区各 1 个，合计正好 X

                CurbRule.ResolveForPlayerAsync(game.EffectEngine, 2, 2).GetAwaiter().GetResult();

                Assert.AreEqual(2, CurbRule.TotalMarks(game.AreaManager, 2),
                    "★满额确认 ⇒ 总共移除 X 个（按回包落地，不是兜底）");
                Assert.AreEqual(1, game.AreaManager.GetPowerMark(areas[0], 2), "地区1 按回包各移除 1");
                Assert.AreEqual(1, game.AreaManager.GetPowerMark(areas[1], 2), "地区2 按回包各移除 1");
            }
        }

        /// <summary>按脚本回答遏制分配的网关：`ConfirmCount` 决定回多少个地区、`ConfirmAreaIndex` 选哪个地区。</summary>
        private sealed class CapturingCurbGateway : Script.Net.IInputGateway
        {
            public bool SawCurbRequest { get; private set; }
            public bool Cancel;
            public int ConfirmCount;
            public int ConfirmAreaIndex;

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                if (req.RequestKind == ChoiceRequest.Kind.CurbMarks)
                {
                    SawCurbRequest = true;
                    if (Cancel)
                        return System.Threading.Tasks.Task.FromResult(
                            new ChoiceResult { RequestId = req.RequestId, Cancelled = true });

                    var r = new ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                    for (int i = 0; i < ConfirmCount && req.OptionUids != null; i++)
                    {
                        int idx = req.OptionUids.Count == 0 ? 0
                            : (ConfirmAreaIndex + i) % req.OptionUids.Count;
                        r.SelectedUids.Add(req.OptionUids[idx]);
                        r.SelectedAmounts.Add(1);
                    }
                    return System.Threading.Tasks.Task.FromResult(r);
                }
                if (req.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
                {
                    var r = new ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                    for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                    return System.Threading.Tasks.Task.FromResult(r);
                }
                return System.Threading.Tasks.Task.FromResult(new ChoiceResult { RequestId = req.RequestId, Cancelled = false });
            }
        }
    }
}
