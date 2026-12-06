using System.Threading.Tasks;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【C/S 化 P2 端到端内核验证】验证 NetworkInputGateway + LoopbackTransport 能真正代替
    /// AutoInputGateway 跑通 *Async 链路（服务端下发请求→客户端回包→服务端续算）。
    /// 仍非自动对战：用固定脚本构造一次 PrepareUpkeep 结算 + 模拟客户端自动回 Pay。
    /// </summary>
    public class NetP2Tests : TestRunner
    {
        private CardInstance NewAttached(string uid, int ctrl = 1, CardZone zone = CardZone.AttachedZone)
        {
            var tmpl = new CouncilCardData { CardName = "P2验证卡" };
            var inst = new CardInstance(tmpl, uid);
            inst.OwnerId = ctrl;
            inst.ControllerId = ctrl;
            inst.CurrentZone = zone;
            inst.IsAttached = zone == CardZone.AttachedZone;
            return inst;
        }

        public void TestNetworkGatewayEndToEnd()
        {
            // 批次 1：传输层改为会话寻址；本测试用"座位 1 ↔ 会话 p1"的回环辅助（断言不变）。
            var loop = new PlayerIdLoopback();
            var transport = loop.Transport;
            transport.Start();

            // 模拟"玩家1客户端"：收到任何请求都回 Pay=true（等价于自动付费）
            // Phase B：请求/回包均带类型信封 v2（NetEnvelope），此处按真实客户端行为解包/包裹。
            loop.RegisterClient(1, serverMsg =>
            {
                var req = ChoiceSerializer.DeserializeRequest(NetEnvelope.UnwrapPayload(serverMsg));
                if (req != null)
                {
                    var result = new ChoiceResult { RequestId = req.RequestId, Pay = true, Cancelled = false };
                    loop.ClientReply(1, NetEnvelope.Wrap(NetEnvelope.Types.ChoiceResult,
                        ChoiceSerializer.SerializeResult(result)));
                }
            });

            var gateway = new NetworkInputGateway(transport);
            // 统一分发方：服务端收到客户端上行 ChoiceResult 后，显式转发给网关完成挂起请求。
            // （NetworkInputGateway 设计为不自行订阅会话消息，避免与传输其他订阅者互相覆盖。）
            transport.OnSessionMessage((sessionId, msg) => gateway.TryHandleResult(msg));

            var ee = new Script.Manager.EffectEngine();
            ee.InputGateway = gateway;

            var eff = new EffectData
            {
                EffectId = "P2_TEST_PrepareUpkeep",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PrepareUpkeep, Args = new Array<string> { "1" } }
                },
                Duration = "强制",
            };
            var src = NewAttached("src", 1);

            // 经网络网关的异步结算：服务端下发→客户端回包→续算
            var task = ee.ResolveEffectAsync(eff, src, null);
            var completed = task.Wait(5000);

            Assert.IsTrue(completed, "经网络网关的 ResolveEffectAsync 应在客户端回包后完成（无 UI 阻塞）");
            Assert.IsFalse(task.IsFaulted, "经网络网关不应抛异常");

            transport.Stop();
        }

        /// <summary>
        /// 【R37·2026-12-01 用户裁定】等待玩家作答期间掉线：**挂起，重连补发同一请求**。
        ///
        /// 裁定原文：「挂起，重连补发同一请求」。落地含义：
        ///  · 堆叠不推进、原子锁保持，其余玩家等待（服务端不得替掉线者作答）；
        ///  · 重连后重发**同一个** `RequestId`（幂等），不重新收集/重建请求——
        ///    重建会让客户端弹出的窗口与掉落前的那个不是同一个（候选、SelectCount 全变）；
        ///  · 不得把断线当成"该玩家放弃该项"（与 `EXP-WM084-EACH-PLAYER-ITEMS` 的
        ///    "系统不得代选"一致，故该承诺不需要开断线例外）。超时兜底另行规定。
        ///
        /// 本用例在**网关层**验（不建对局）：`NetworkInputGateway` 的 `seatOnline` 判定器
        /// 就是这条行为的唯一开关，对局层重连时由 `LobbyServer` 调 `ResendPendingChoices`。
        /// </summary>
        public void TestR37_掉线挂起不代选_重连补发同一请求()
        {
            var loop = new PlayerIdLoopback();
            var transport = loop.Transport;
            transport.Start();

            bool online = true;
            bool clientReplies = false;              // 掉线期间"人不在"，不回包
            var received = new System.Collections.Generic.List<ChoiceRequest>();
            System.Action<string> clientHandler = serverMsg =>
            {
                var req = ChoiceSerializer.DeserializeRequest(NetEnvelope.UnwrapPayload(serverMsg));
                if (req == null) return;
                received.Add(req);
                if (!clientReplies) return;
                loop.ClientReply(1, NetEnvelope.Wrap(NetEnvelope.Types.ChoiceResult,
                    ChoiceSerializer.SerializeResult(new ChoiceResult
                    {
                        RequestId = req.RequestId, SelectedUid = "t1", Cancelled = false,
                    })));
            };
            loop.RegisterClient(1, clientHandler);

            NetworkInputGateway gateway = null;
            gateway = new NetworkInputGateway(transport, seat => "p" + seat, seat => online);
            transport.OnSessionMessage((sessionId, msg) => gateway.TryHandleResult(msg));

            var req = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectTarget, Prompt = "选一个目标" };
            req.OptionUids.Add("t1");
            req.OptionLabels.Add("目标一");
            req.ForceChoice = true;
            var task = gateway.RequestChoice(1, req);

            Assert.AreEqual(1, received.Count, "请求应已下发到座位 1");
            string firstId = received[0].RequestId;
            Assert.IsFalse(string.IsNullOrEmpty(firstId), "下发的请求必须带 RequestId（回包/重发都靠它对齐）");

            // ---- 掉线 ----
            online = false;
            Assert.IsFalse(task.IsCompleted,
                "★掉线期间不得替玩家作答（挂起：既不按取消收尾，也不推进堆叠）");

            // ---- 重连 ----
            online = true;
            clientReplies = true;
            int resent = gateway.ResendPendingToSeat(1);
            Assert.AreEqual(1, resent, "重连应重发 1 条挂起请求");
            Assert.AreEqual(2, received.Count, "客户端应再次收到请求（重发）");
            Assert.AreEqual(firstId, received[1].RequestId,
                "★重发必须是**同一个** RequestId（幂等：不重新收集、不重建请求）");

            Assert.IsTrue(task.Wait(3000), "重连回包后挂起请求应完成");
            Assert.IsFalse(task.Result.Cancelled, "按玩家自己的选择完成，而不是被系统按掉线取消");
            Assert.AreEqual("t1", task.Result.SelectedUid, "回包内容就是玩家选的那一项");

            transport.Stop();
        }
    }
}
