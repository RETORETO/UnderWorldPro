using System.Threading.Tasks;

namespace Script.Net
{
    // 【2026-10-27 删除】原 `LocalInputGateway`（包装 （已删除的）IGameUIHooks 的"本地输入网关"）已移除。
    // 理由：全仓零引用——生产联机由 `MatchHost` 直接注入 `NetworkInputGateway`，测试注入
    // `AutoInputGateway` 或自建桩；该类 23 种 Kind 里只真实现 `PayOrTap`（且只返回占位结果），
    // 其余 22 种一律 `Cancelled=true`，从来不是任何一条真实链路的一环。
    // 详见 `文档/设计/UI/批0-交互能力差盘点.md` §3.3 与 `交互通道收敛评估.md` 批 4。

    /// <summary>
    /// 【C/S 化 P0-B】自动输入网关：测试用，直接返回预设/默认答案，无需 UI 或人工介入。
    /// 可配合测试场景构造"全程无弹窗"的对局，是 Headless 服务端雏形。
    /// </summary>
    public class AutoInputGateway : IInputGateway
    {
        /// <summary>PayOrTap 默认返回（true=支付，false=横置）。</summary>
        public bool DefaultPay = true;

        public Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
        {
            if (req.RequestKind == ChoiceRequest.Kind.PayOrTap)
                return Task.FromResult(new ChoiceResult { Pay = DefaultPay, Cancelled = false });
            // 【XQ 批M】卡名输入的候选同样在 `OptionLabels`（名字不是 UID）
            if (req.RequestKind == ChoiceRequest.Kind.TextInput)
                return Task.FromResult(req.OptionLabels != null && req.OptionLabels.Count > 0
                    ? new ChoiceResult { SelectedUid = req.OptionLabels[0], Cancelled = false }
                    : new ChoiceResult { Cancelled = true });
            // 【XQ 批M】指示物类别的候选在 `OptionLabels`（指示物没有 UID，不能走下面的 OptionUids 分支）
            if (req.RequestKind == ChoiceRequest.Kind.SelectCounter)
                return Task.FromResult(req.OptionLabels != null && req.OptionLabels.Count > 0
                    ? new ChoiceResult { SelectedUid = req.OptionLabels[0], Cancelled = false }
                    : new ChoiceResult { Cancelled = true });
            // 其他种类默认选中首个候选（若有），否则取消
            if (req.OptionUids.Count > 0)
                return Task.FromResult(new ChoiceResult { SelectedUid = req.OptionUids[0], Cancelled = false });
            return Task.FromResult(new ChoiceResult { Cancelled = true });
        }
    }
}
