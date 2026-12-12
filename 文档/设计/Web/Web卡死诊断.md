# Web 卡死诊断

## 取出记录

1. 出现卡死时记下大致时间。页面完全无响应时可直接刷新。
2. 用原来的浏览器和站点，点游戏右上角「诊断」或按 F8。默认选中上次打开页面的记录。若已刷新多次，按页面打开时间选中对应记录。
3. 点「导出 JSON」保存文件。也可用「复制日志」。分享时附上操作步骤、卡名和卡死时间。
4. 若游戏一启动就卡住，在同一目录打开 `diagnostics.html`，无需启动游戏。该页只读，不会占用新的记录名额。

日志保存在同一浏览器、用户配置和站点来源的 localStorage，按页面保留最近 6 次。清除站点存储、更换协议或端口、退出无痕会话后可能读不到。浏览器拒绝写入时会显示提示，请在刷新前导出。记录包含自己操作的卡牌编号、目标实例、出牌和效果请求编号，不收集登录凭据、原始报文或完整控制台，也不自动上传。

## 排查顺序

面板使用浏览器本地时间。JSON 中 `started`、`at`、`pulse.browser`、`pulse.game` 为 Unix 毫秒，`build` 为导出时的 UTC 时间。每页保留最近约 200 条事件，另留最多 48 条更早的关键操作和错误。序号有间隔表示部分旧事件已淘汰。

- 先看 `wasm.abort`、`wasm.unreachable`、`memory`、`webgl.lost`、`frame.error` 和 `frame.slow.ms`。最后一步可能只留下调用前的事件。
- 正常战场每 2 秒记录一次心跳。前台超过 6 秒无战场心跳，浏览器仍在运行时标记 `game.heartbeat.missing`。若两者同时停止，只能查看最后的时间和事件。结合 `page.hidden`、`page.hide` 和 `browser.gap.ms` 排除后台限速等干扰。
- 按 `hand.drop → play.submit → intent.send → play.preview.done` 追踪本地操作。用 `id` 匹配 `intent.result`。快照可能早于回执到达，检查 `snapshot.receive → snapshot.project → ui.dequeue → ui.rebuild → ui.applied` 或 `ui.unchanged`。心跳中的 `rxAgeMs` 是距客户端最近一次收到消息的毫秒数，包含时钟消息。
- 查看 `flight.start/land`、`stack.depart/arrive` 和 `badge.open`。结合心跳中的 `flights`、`predictions`、`deferred` 检查动画和快照等待。
- 按 `choice.receive → choice.queue → choice.present → choice.reply → choice.ack` 追踪选择窗，触发排序另有 `trigger.open/ready`。结合 `queued`、`unanswered`、`busy`、`notice`、`target` 和 `phaseLock` 判断输入限制。缺少某个事件只能缩小排查范围。

## 发布与测试

用工程 Web 预设导出，保留生成的 `web-diagnostics.js` 和 `diagnostics.html`，与 `index.html` 放在同级。若发布流程按文件白名单同步，需包含这两个文件。沿用站点原有跨源隔离响应头、卡图和版本更新流程。若启用了预压缩和 Service Worker，请一并更新压缩文件和缓存版本。可用 `node --test 工具/Web/web-diagnostics.test.mjs` 验证记录保留、限长、异常分类和存储降级。
