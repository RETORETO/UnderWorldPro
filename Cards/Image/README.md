# `Cards/Image/` —— 只放卡图

> 2026-11-20 起本目录**只允许**三棵卡图子树（外加本说明与少量文档）：

```
Cards/Image/
├── PlayerCards/{套系}/   {UID}.webp   玩家卡   （套系＝UID 前缀：JC/BQ/WM/JZ/BH/CQ/XQ/LC/TK/XG/DQ/LCP）
├── CouncilCards/{套系}/  {UID}.webp   秘社卡
└── AreaCards/            {UID}.webp   地区卡
```

**卡图**＝每张卡一张、按卡号归档、Web 端外置按需拉取（`CardArtPath` → `CardArtStore`）、
**不进 pck**。三个约束是一体的：Web 导出把这三棵子树排除出 `index.pck`，`导出Web版.ps1` 的
5.5 步再把它们复制到 `art/`，运行时用 HTTP 取。

所以**背景/卡背/图标/皮革纹理一律不要放这里**——它们会被当成卡图一起排除，Web 端表现为
"首页没背景、卡背变白"，而且一句报错都没有。共享图元与界面贴图放 `Assets/`（见 `Assets/README.md`）。

格式：一律 `.webp`，长边 640 / q86，`.import` 的 `process/size_limit=0`（详见
`工具/卡图转WebP.py` 与 `CardArtWebpTests`）。目录边界由 `CardArtWebpTests.TestCardImageRootHoldsOnlyCardArt` 守着。
