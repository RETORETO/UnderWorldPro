namespace Script.Net
{
    /// <summary>
    /// 【无决策 UI 时的兜底回包】客户端**没有决策订阅者**（headless 会话 / 战场页尚未挂载 / 纯 Bot 客户端）
    /// 时，该怎么回一条 `ChoiceRequest`。
    ///
    /// 为什么要单独抽出来：原先两处（`ClientMatchView` / `NetworkMatchLauncher`）都是**一律回"取消"**，
    /// 这对**可选**请求没问题，对**强制**请求是错的 —— 取消不是合法答案，服务端既不能当玩家答了，
    /// 也不能替玩家选（弃牌是纯损失，确定性兜底会凭空改写游戏状态），只能重新下发同一请求。
    ///
    /// 实测后果（2026-11-06）：恢复步骤「手牌上限弃牌」（`ForceChoice` + `NumberMin==NumberMax`）
    /// 在没有决策 UI 的座位上被取消 → 手牌仍超上限 → 循环重新询问 → 请求风暴
    /// （日志里 `SelectHandCards(req_1)…(req_400+)` 全"取消"），整局完全停滞，
    /// 表现成"双方都不动、只看得到快照在刷"。
    ///
    /// 纪律：**只对强制请求给最小值**，可选请求仍然回"取消"（保持旧行为，不擅自替玩家花钱/弃牌）。
    /// 真正的策略仍由有 UI 的一方（人类 / `SmartBotClient`）决定，这里只是"没有决策者时别让规则卡死"。
    /// </summary>
    public static class ChoiceFallback
    {
        /// <summary>构造兜底回包。可选请求 → 取消；强制请求 → 按最小合法数量取前 N 个候选。</summary>
        public static ChoiceResult Build(ChoiceRequest req)
        {
            var r = new ChoiceResult { RequestId = req?.RequestId };
            if (req == null) { r.Cancelled = true; return r; }

            if (!req.ForceChoice)
            {
                // 可选：保持旧行为（不擅自替玩家决定"要不要付/要不要选"）。
                r.Cancelled = true;
                return r;
            }

            switch (req.RequestKind)
            {
                case ChoiceRequest.Kind.SelectPlayer:
                    if (req.OptionPlayerIds != null && req.OptionPlayerIds.Count > 0)
                    {
                        r.SelectedPlayerId = req.OptionPlayerIds[0];
                        r.Cancelled = false;
                    }
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.NumberInput:
                    r.SelectedAmounts.Add(req.NumberMin > 0 ? req.NumberMin : 0);
                    r.Cancelled = false;
                    return r;
            }

            // 其余强制请求都是"从候选里选够张数"：以 NumberMin 为准（0 表示未声明 ⇒ 1 张）。
            int want = req.NumberMin > 0 ? req.NumberMin : 1;
            if (req.OptionUids != null && req.OptionUids.Count > 0)
            {
                foreach (var uid in req.OptionUids)
                {
                    if (r.SelectedUids.Count >= want) break;
                    if (!string.IsNullOrEmpty(uid)) r.SelectedUids.Add(uid);
                }
            }
            if (r.SelectedUids.Count > 0)
            {
                r.SelectedUid = r.SelectedUids[0];   // 单选类请求只看这个字段
                r.Cancelled = false;
            }
            else r.Cancelled = true;
            return r;
        }
    }
}
