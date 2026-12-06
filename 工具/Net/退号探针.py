"""退号端到端探针（一次性脚本，验证线上「退出登录」真的退回游客）。

用法：python 工具/Net/退号探针.py [host] [port]
判定：登录后 account.hasPassword == true；退号后 hasPassword == false 且 accountId 变了；
      再用同一设备密钥新开一条连接 Hello，必须仍是那个游客号（不能又登回原账号）。

【格式要点（踩过的坑）】
  - 信封是 `V2:<type>|<json>`，type 是**小写下划线**：请求 `lobby_req`、应答 `lobby_res`
    （`NetEnvelope.Types` 里定义的常量值，不是类名 "LobbyRequest"）。
  - Godot 的 WebSocketMultiplayerPeer 连上后，服务端队列里会先冒出一条 4 字节裸二进制帧，
    它不是 `V2:` 报文，必须跳过；否则解码/解析都会崩。
  - 字段是 camelCase（`LobbySerializer` 设置 `PropertyNamingPolicy = CamelCase`），枚举可传名字。
"""
import asyncio
import base64
import json
import secrets
import sys

HOST = sys.argv[1] if len(sys.argv) > 1 else "120.76.248.92"
PORT = int(sys.argv[2]) if len(sys.argv) > 2 else 28950
ACCOUNT = "e2eprobe01"
PASSWORD = "probepass1"

REQ_TYPE = "lobby_req"
RES_TYPE = "lobby_res"


def envelope(payload):
    return "V2:" + REQ_TYPE + "|" + json.dumps(payload, ensure_ascii=False, separators=(",", ":"))


def unwrap(message):
    if not message.startswith("V2:"):
        return None, message
    body = message[3:]
    sep = body.find("|")
    if sep < 0:
        return None, message
    return body[:sep], body[sep + 1:]


async def send(ws, payload, timeout=20):
    await ws.send(envelope(payload))
    while True:
        raw = await asyncio.wait_for(ws.recv(), timeout=timeout)
        if isinstance(raw, (bytes, bytearray)):
            try:
                raw = raw.decode("utf-8")
            except UnicodeDecodeError:
                continue                      # 裸二进制帧（握手/会话帧），跳过
        kind, body = unwrap(raw)
        if kind != RES_TYPE:
            continue                          # 服务端通知等其他类型
        try:
            res = json.loads(body)
        except json.JSONDecodeError:
            continue
        if res.get("requestId") != payload.get("requestId"):
            continue
        return res


async def open_guest(guest_key, name, rid):
    import websockets
    ws = await websockets.connect(f"ws://{HOST}:{PORT}", max_size=None)
    res = await send(ws, {
        "kind": "Hello", "protocolVersion": 1, "playerName": name,
        "guestKey": guest_key, "requestId": rid,
    })
    return ws, res


async def main():
    guest_key = base64.urlsafe_b64encode(secrets.token_bytes(32)).decode().rstrip("=")
    created = []

    ws, hello = await open_guest(guest_key, "E2E退号探针", "c1")
    print("Hello  ok=", hello.get("ok"), "accountId=", (hello.get("account") or {}).get("accountId"),
          "hasPassword=", (hello.get("account") or {}).get("hasPassword"))
    if not hello.get("ok"):
        print("!! Hello 失败：", hello.get("errorText"))
        await ws.close()
        return 1
    guest_id = hello["account"]["accountId"]
    created.append(guest_id)

    login = await send(ws, {
        "kind": "Login", "accountName": ACCOUNT, "password": PASSWORD,
        "guestKey": guest_key, "requestId": "c2",
    })
    print("Login  ok=", login.get("ok"), "err=", login.get("errorText"))
    acc = login.get("account") or {}
    if not login.get("ok") or not acc.get("hasPassword"):
        print("!! 登录未成功，探针中止（若因密码不符，请换 ACCOUNT/PASSWORD）")
        await ws.close()
        return 1
    formal_id = acc["accountId"]
    if formal_id != guest_id:
        created.append(formal_id)
    print("       登录后 accountId=", formal_id, "hasPassword=", acc.get("hasPassword"))

    out = await send(ws, {"kind": "Logout", "guestKey": guest_key, "requestId": "c3"})
    acc2 = out.get("account") or {}
    print("Logout ok=", out.get("ok"), "accountId=", acc2.get("accountId"),
          "hasPassword=", acc2.get("hasPassword"), "err=", out.get("errorText"))
    # 客户端靠这个字段决定本地令牌怎么落：退号应答若不回新令牌，本地就会留着"上一任"的令牌，
    # 下次 Hello 带旧令牌 ⇒ 服务端按令牌认回原账号 ⇒ 按钮又变"退出登录"。必须确认它非空。
    print("       Logout 回的新令牌长度=", len(out.get("authToken") or ""),
          "（loginName=", repr(acc2.get("loginName")), "）")
    after_id = acc2.get("accountId")
    if after_id and after_id not in created:
        created.append(after_id)
    await ws.close()

    # 关键：同一设备密钥重新 Hello —— 必须还是游客，不能又登回 formal_id
    ws2, hello2 = await open_guest(guest_key, "E2E退号探针", "c4")
    acc3 = hello2.get("account") or {}
    print("重新 Hello accountId=", acc3.get("accountId"), "hasPassword=", acc3.get("hasPassword"))
    await ws2.close()

    ok = (bool(out.get("ok"))
          and acc2.get("hasPassword") is False
          and after_id != formal_id
          and acc3.get("hasPassword") is False
          and acc3.get("accountId") == after_id)
    print("判定：", "通过" if ok else "失败")
    print("本次创建/涉及的账号：", ",".join(created))
    return 0 if ok else 1


sys.exit(asyncio.run(main()))
