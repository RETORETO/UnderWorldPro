using Script.Enums;
using Script.Game.Entities;
using Script.Net;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-03·M0】卡面朝向的**唯一真相源**：给定"某张卡 + 某个观看视角"，它是正面朝上还是背面朝上。
    ///
    /// 存在的理由：在此之前"这张卡该正面还是背面"散落在 12 个文件、20 余处 `SetFace(...)` 里
    /// （`CardUI.Setup(null)` / `ArenaOl:6971/4073` / `GraveyardZone` / `DeckZone` / `StackEntryUI` /
    /// `CouncilCardUI` / `AreaCardUI` / `CardBadgePeek` / 三个选择窗……），全是就地判断、没有统一口径。
    /// 后果有两个：
    ///  ① 做不了翻面动画 —— 动画需要 `fromFace` / `toFace` 两个值，而"该是什么面"没有可调用的函数；
    ///  ② 两套说法漂移时无人发现（例如"隐藏占位"与"暗藏"是两条互不相识的规则）。
    ///
    /// 🔴 **方向必须按"本视角"判定，不是按卡的真实状态。**
    /// 同一笔"手牌 → 派遣暗藏"：
    ///  · 本方视角：手牌正面 → 场上暗藏背面 ⇒ 正→背 ⇒ **播翻面**；
    ///  · 对手视角：手牌是 `IsHidden` 占位（背面）→ 场上暗藏（背面）⇒ 背→背 ⇒ **一路背面，不翻**。
    /// 两者由本规则自然分流，调用方**不需要任何特判**。
    /// 也正因如此，**禁止用"`IsCovert` 字段变了"当翻面触发条件** —— 那会让对手视角也翻；
    /// 而对手手里那张是 `Setup(null)` 的占位实例，`_frontface.Texture` 从未赋值（`CardUI.Setup` 的
    /// null 分支直接 return），翻过来就是一整片空白。
    ///
    /// 纯函数、不依赖场景树 ⇒ 可 headless 单测（见 `Script/Tests/CardFlipAnimTests.cs`）。
    /// 两个重载都转发到 `IsFaceUpCore`，**改判定只改那一个地方**。
    /// </summary>
    public static class CardFaceRule
    {
        /// <summary>
        /// 判定核心（纯原始值入参，便于逐行断言）。两个 `IsFaceUp` 重载都转发到这里。
        /// </summary>
        /// <param name="isHidden">客户端是否只拿到"隐藏占位"（无身份、无正面卡图）。</param>
        /// <param name="zone">卡当前所在区域。</param>
        /// <param name="isCovert">是否暗藏（背面朝上）。</param>
        /// <param name="isSealedFaceDown">是否背面朝上的封印（JC119）。</param>
        /// <param name="controllerId">当前控制者；与 `viewerSeat` 比较决定背面封印对谁不可见。</param>
        /// <param name="viewerSeat">观看者座位；`&lt;= 0` 表示"不过滤"（服务端自省/测试取全量真相）。</param>
        public static bool IsFaceUpCore(bool isHidden, CardZone zone, bool isCovert,
            bool isSealedFaceDown, int controllerId, int viewerSeat, bool isPlanFaceDown = false)
        {
            if (isHidden) return false;                              // 隐藏占位 ⇒ 只有卡背
            if (zone == CardZone.Deck) return false;                  // 牌库对双方恒背
            if (isCovert) return false;                               // 暗藏
            // 【P2】背面朝上封印：只有封印者本人看得见牌面，其他人只该看到卡背
            if (zone == CardZone.SealedZone && isSealedFaceDown
                && viewerSeat > 0 && controllerId != viewerSeat) return false;
            // 【秘密计划·用户 2026-11-10 口径变更】**常态下双方一律只画卡背**（含控制者本人）。
            //
            // 用户原话：「秘密态UI上对双方玩家都不可见，但是控制者鼠标悬浮在卡上可以看到正面UI，
            //          对手不行，和暗藏者类似。」
            //
            // 旧口径（2026-11-09）是"对手看不见 / 控制者常驻可见正面"，本行据此写成
            // `controllerId != viewerSeat` —— 那是**旧口径**，已被用户推翻，不要再加回去。
            //
            // 🔴 两个通道必须分清，别把它们合并：
            //   · **本规则**＝"常态画面画哪一面" ⇒ 双方都是背面；
            //   · **悬浮预览**＝`CardPreviewBus` → `CovertInspectRule.CanViewerSeeCardFace`
            //     ⇒ 只有控制者/拥有者为 true，才弹得出正面卡图。
            // 也正因为"常态背面 + 悬浮正面"是两回事，`SnapshotFilter.IsHiddenFor` **仍把控制者算可见**
            // （他必须拿到模板/卡图数据，悬浮才画得出正面）——三处同源指的是同一判据源
            // （`IsPlanFaceDown` ＋ 视角），不是"三处返回同一个 bool"。
            if (isPlanFaceDown) return false;
            return true;
        }

        /// <summary>客户端模型侧的判定（`CardInstance`）。</summary>
        public static bool IsFaceUp(CardInstance inst, int viewerSeat)
        {
            if (inst == null) return false;
            return IsFaceUpCore(inst.IsHidden, inst.CurrentZone, inst.IsCovert,
                inst.IsSealedFaceDown, inst.ControllerId, viewerSeat, inst.IsPlanFaceDown);
        }

        /// <summary>快照引用侧的判定（`ZoneCardRef`，与服务端 `SnapshotFilter` 同口径）。</summary>
        public static bool IsFaceUp(ZoneCardRef r, int viewerSeat)
        {
            if (r == null) return false;
            return IsFaceUpCore(r.IsHidden, r.Zone, r.IsCovert,
                r.IsSealedFaceDown, r.ControllerId, viewerSeat, r.IsPlanFaceDown);
        }
    }
}
