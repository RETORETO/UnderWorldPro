# 隐秘世界 · 对战音效来源

2026-12-20 核对。下列六项基于作者在 Freesound 发布的实录音频（作品页均标记 [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)）剪辑或再处理制作，导出为 48 kHz、16 位、单声道 WAV。

| 文件 | 原作 | 本项目处理 |
|---|---|---|
| card_play.wav | MTJohnson 的 [Sliding Envelope.wav](https://freesound.org/people/MTJohnson/sounds/444431/) | 截取 363–557 ms 的纸面滑动声，合并声道、滤波、淡入淡出、调整峰值（保留原版清爽听感） |
| phase_advance.wav | ParadoxTheSock 的 [Fast swipe.wav](https://freesound.org/people/ParadoxTheSock/sounds/412595/) | 取自原始滑动录音，剪辑、重采样、柔化高频并淡入淡出，仅保留滑动录音，与 600 ms 阶段横幅同步（保留原版清爽听感） |
| card_draw.wav | MTJohnson 的 [Sliding Envelope.wav](https://freesound.org/people/MTJohnson/sounds/444431/) + Kodack 的 [Riffle Card Shuffle](https://freesound.org/people/Kodack/sounds/256508/) | 裁去慢起音、加快纸滑并压制 5–10 kHz 齿擦噪，叠加低八度厚纸纤维体量与轻微牌边起手纹理，导出 156 ms 轻快抽牌声 |
| card_shuffle.wav | Kodack 的 [Riffle Card Shuffle](https://freesound.org/people/Kodack/sounds/256508/) + MTJohnson 的 [Sliding Envelope.wav](https://freesound.org/people/MTJohnson/sounds/444431/) | 补足电平与中低频厚卡体量、平滑中段空隙，并衔接柔和的收牌拢齐尾音，导出 348 ms 完整交错洗牌声 |
| stack_add.wav | ParadoxTheSock 的 [Fast swipe.wav](https://freesound.org/people/ParadoxTheSock/sounds/412595/) + 原创幽烛闷扣气声与轻烟余嘶 | 以柔和向内收束气流衔接绒面烛罩闷扣气声与冷却青烟余嘶，叠合暗色书房混响，导出 560 ms 纯有机效果入堆叠音效（无金属尖刺与电子音） |
| stack_resolve.wav | 由 `stack_add.wav` 降调处理制作 | 将 `stack_add.wav` 高精度三次插值降调至 ×0.74（约低纯四度）并修剪底尾与低频杂散，导出 650 ms 沉稳收束的效果结算音效 |

[EDOPro 音效鸣谢](https://github.com/ProjectIgnis/Distribution/blob/master/sound/CREDITS.md)用于定位原作。其 draw.wav 标注为 CC BY 3.0，保留此出处说明以便区分。本项目未提取 EDOPro 或 YGOPRO 客户端中的成品音频。

mouse_click.wav（34 ms）为本项目原创合成的哑光木键微击音效，无玻璃尾音。
