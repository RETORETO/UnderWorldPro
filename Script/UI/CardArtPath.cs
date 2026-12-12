using Godot;
using Script.Data.Cards;
using Script.Game.Entities;

namespace Script.UI
{
    /// <summary>
    /// 【卡图路径·唯一真源】把"这张卡/这个模板对应哪张 jpg"收在一处。
    ///
    /// 为什么需要它（2026-10-20 用户实测两起"看不到卡图"）：
    ///  1. **秘社卡没有 `PlayerTemplate`**。历史上所有卡图解析都是"取 `PlayerTemplate.UID` →
    ///     按 UID 前缀拼 `PlayerCards/{前缀}/{uid}.jpg`"，秘社卡走到这里恒为 null ⇒
    ///     触发排序窗的行、堆叠区的效果条目、联机快照驱动的堆叠区**全都取不到卡图**。
    ///  2. **秘社卡图不按 UID 前缀归档**。秘社数据在 `Data/CouncilCards/JC/`、卡图在
    ///     `Image/CouncilCards/JC/`，但 UID 前缀是 `MSJC`（MSJC016_songwangzhe）⇒
    ///     按前缀拼出来的是 `CouncilCards/MSJC/...`，磁盘上根本没有这个目录
    ///     （实测日志：`Resource file not found: res://Cards/Image/CouncilCards/MSJC/MSJC016_songwangzhe.jpg`）。
    ///
    /// 因此秘社卡一律以 `CouncilCardData.CardImagePath`（卡表里写死的完整路径）为**第一真源**；
    /// 只有在拿不到模板对象、只有 UID 的场合（联机快照）才退回目录约定，
    /// 而联机快照另外还会带 `SourceArtPath` 精确路径（见 `StackEntrySnap.SourceArtPath`）。
    ///
    /// 纪律：本类只做字符串拼接与**存在性判定**（`ForPlayerForm` 用它决定"本面独立资源 vs 基础面"），
    /// 绝不 `Load`/解码纹理（保持纯函数便于单测与客户端复用；取图仍只走 `CardArtStore`）。
    /// </summary>
    public static class CardArtPath
    {
        /// <summary>
        /// 【A-1·2026-11-07；A-1b·2026-11-08】卡图扩展名**唯一真源**。原图 508MB（`Cards/Image` 的
        /// PlayerCards 单目录就 506MB，单张 300KB~2MB），Web 端首屏扛不住 ⇒ 全部转成 WebP。
        /// 规格：长边 ≤640、q=86（A-1 首版是 512/q78，真机复验报清晰度下降后回补；
        /// 实测 508.6MB → 43.9MB）。🔴 卡图分辨率与 `.import` 的 `process/size_limit`
        /// **必须一致**，否则导入会二次缩放，转大了也白转。
        /// 拼路径一律引用本常量，禁止再写字面量 `.jpg`（写死的字面量正是这次要清理的东西）。
        /// </summary>
        public const string Ext = ".webp";
        public const string CardBack = "res://Assets/CardBacks/card_back.jpg";
        public const string PublicCovertUid = "__public_covert";

        /// <summary>玩家卡图根目录（目录名 = UID 的开头连续 ASCII 字母）。</summary>
        public const string PlayerRoot = "res://Cards/Image/PlayerCards/";

        /// <summary>秘社卡图根目录。</summary>
        public const string CouncilRoot = "res://Cards/Image/CouncilCards/";

        /// <summary>
        /// 秘社卡图的**兜底**子目录：目前 17 张秘社卡图全部在 `CouncilCards/JC/` 下。
        ///
        /// 注意这里**不能**用 UID 前缀（会得到 `MSJC`，那是"秘社卡"的编号前缀，不是目录名）。
        /// 一旦新增了别的组织，正确做法是让服务端通过 `CardImagePath` / 快照的
        /// `SourceArtPath` 下发精确路径，而不是往这里加常量。
        /// </summary>
        public const string CouncilFolderFallback = "JC";

        /// <summary>玩家卡：`PlayerCards/{UID 前缀}/{uid}.webp`（与 `CardUI` / `TriggerEntryUI` 同款约定）。</summary>
        public static string ForPlayer(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return null;
            // 对手公开视图里的暗藏占位符没有正面图，不能向 Web 图库请求模板。
            if (uid == PublicCovertUid) return CardBack;
            return PlayerRoot + PlayerFolder(uid) + "/" + uid + Ext;
        }

        /// <summary>
        /// 【形态卡·2026-11-26】玩家卡图**目录名**（UID 开头的连续字母）。
        ///
        /// 例外：`ZH…` 形态卡（全库仅 4 张：ZHBH005/ZHJZ065/ZHWM026/ZHWM048，均带 `AlternateForm*`）
        /// 的卡图与基础面**放在同一个目录**里（`PlayerCards/JZ/` 下同时有
        /// `JZ065_….webp` 与 `ZHJZ065_….webp`），故目录名按**去掉 ZH 前缀**后的字母取。
        /// 为什么这样做：库里从来没有 `PlayerCards/ZHJZ/` 这种目录，而卡图归档惯例是"按卡包"，
        /// 转变面属于同一个卡包 ⇒ 跟基础面同目录，不去新造一层只为两面分家。
        ///
        /// ⚠ 判据是"ZH + 至少两位 ASCII 字母"——将来若真出现以 ZH 开头的普通卡号，必须改这里
        /// （现在的全库 UID 已核：以 ZH 开头的一律是形态卡）。
        /// </summary>
        public static string PlayerFolder(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return "JC";
            // 【2026-10-12 Web 修复】char.IsLetter 走 Unicode 类别表（全球化路径），Web 上会 abort；
            // 改用共享的 ASCII 前缀判定（卡号 UID 均为 ASCII，行为一致）。
            if (uid.Length > 3 && uid[0] == 'Z' && uid[1] == 'H')
            {
                string baseFolder = Script.IO.WebSafeText.LeadingAsciiLetters(uid.Substring(2), "");
                if (!string.IsNullOrEmpty(baseFolder)) return baseFolder;
            }
            return Script.IO.WebSafeText.LeadingAsciiLetters(uid, "JC");
        }

        /// <summary>
        /// 【2026-11·赢取触发卡图】地区卡：卡表里的 `CardImagePath` 是唯一真源
        /// （地区卡图是 560×400 横卡，不按 UID 前缀归档，也不走玩家卡目录约定）。
        /// 为空时返回 null，调用方隐藏卡图。
        /// </summary>
        public static string ForArea(AreaCardData data)
        {
            if (data == null) return null;
            if (!string.IsNullOrEmpty(data.CardImagePath)) return data.CardImagePath;
            return (data.Category & Script.Enums.CardCategory.Quest) != 0 ? ForPlayer(data.UID) : null;
        }

        /// <summary>
        /// 【2026-11-11·地区赢取触发卡图兜底】只有地区卡 **模板 UID** 时直接拼卡图路径。
        ///
        /// 实测 `Cards/Data/AreaCards/*.tres` 全 29 张：`UID` 与 `Cards/Image/AreaCards/` 下
        /// 的文件名（去扩展名）**逐张完全一致**（如 `DQ001_chenmodefeixu` → `DQ001_chenmodefeixu.webp`），
        /// UID 前缀一律 `DQ`。用于「地区赢取触发」那种地区已被 `UnregisterArea` 注销、
        /// 客户端拿不到 `AreaCardData` 模板对象、只剩 UID 的场合。
        ///
        /// 只认 `DQ` 前缀：玩家卡/秘社卡 UID 绝不落这里，避免拼出一条不存在的地区路径。
        /// 纯字符串拼接，不碰 `ResourceLoader`（与本类纪律一致）。
        /// </summary>
        public static string ForAreaUid(string uid)
        {
            if (string.IsNullOrEmpty(uid) || uid.Length < 2 || uid[0] != 'D' || uid[1] != 'Q') return null;
            return "res://Cards/Image/AreaCards/" + uid + Ext;
        }

        /// <summary>秘社卡：优先卡表里写死的 `CardImagePath`，拿不到模板时才退回目录约定。</summary>
        public static string ForCouncil(CouncilCardData data, string uid)
        {
            if (data != null && !string.IsNullOrEmpty(data.CardImagePath)) return data.CardImagePath;
            if (string.IsNullOrEmpty(uid)) return null;
            return CouncilRoot + CouncilFolderFallback + "/" + uid + Ext;
        }

        /// <summary>没有实例时，直接按秘社模板识别双面印刷图的倒置面。</summary>
        public static bool IsInvertedCouncilForm(CouncilCardData data)
            => data != null && BaseUid(data.UID) != data.UID;

        /// <summary>按模板对象（Player / Council）取卡图路径；模板为 null 时返回 null。</summary>
        public static string ForTemplate(object template, string uid)
        {
            if (template is CouncilCardData council) return ForCouncil(council, uid);
            // 【2026-11-11】与 `ForInstance` 对齐：地区卡模板也必须能取到卡图，
            // 否则"有模板对象却只有 UID"的调用方（排序窗）仍会静默无图。
            if (template is AreaCardData area) return ForArea(area);
            if (template is PlayerCardData player)
                return string.IsNullOrEmpty(player.UID) ? ForPlayer(uid) : ForPlayerForm(player);
            return null;
        }

        /// <summary>
        /// 【JZ065·2026-11-24／2026-11-27】**形态卡（双面卡的另一面）的卡图路径**：
        /// **恒用基础面，不加载 ZH 独立资源**。
        ///
        /// 历史三层：
        ///  ① 2026-11-24 库里一张 ZH 形态卡图都没有，转变后场上一片空白（"JZ065 转变后卡图消失"）
        ///     ⇒ 定为"基础面顶上，靠倒置表达"；
        ///  ② 2026-11-26 用户补了 4 张形态卡图（ZHBH005/ZHJZ065/ZHWM026/ZHWM048，并入基础面目录）
        ///     ⇒ 次序改成"本面优先"；
        ///  ③ 2026-11-27 用户线上口径修正：**"ZH 卡资源和原有的卡完全一致，只是中心旋转"** ——
        ///     那 4 张图就是基础图整体转 180° 的同一张。既然卡图节点已经会转 180°（`CardUI` 的
        ///     `ApplyArtInvertedPose`），再加载"本身已经倒着的 ZH 图"就是**两处叠加 ⇒ 转回正立**，
        ///     玩家看到的正是"转变后外观没变"。故回到单一来源：恒返回基础面路径。
        ///
        /// 由此带来的直接好处：转变前后 `Texture` 不变（不会闪一下重贴图）、Web 端少下载 4 张图。
        /// 唯一表达转变的视觉手段＝卡图节点的 180°（场上）与 `FlipH+FlipV`（悬浮预览），两者同源。
        /// </summary>
        public static string ForPlayerForm(PlayerCardData data)
        {
            if (data == null || string.IsNullOrEmpty(data.UID)) return null;

            // 「ZH…」＝另一面；去掉前缀即基础面（JZ065 ↔ ZHJZ065、WM026 ↔ ZHWM026、BH005 ↔ ZHBH005）。
            // 非形态卡原样取自身路径。
            return ForPlayer(BaseUid(data.UID));
        }

        /// <summary>
        /// 【转变·2026-11-27】形态卡 UID → 基础面 UID（`ZHJZ065_…` → `JZ065_…`）。非 ZH 原样返回。
        ///
        /// 唯一真源：卡图路径（`ForPlayerForm`）与卡面贴图解析（`CardUI.ResolveCardImagePath`）
        /// 都必须先过这一层，否则同一次转变里"预览用基础图、场上用 ZH 图"会各贴一张。
        /// 判据与 `PlayerFolder` 同源（`ZH` + 至少两位 ASCII 字母；全库以 ZH 开头的一律形态卡）。
        /// </summary>
        public static string BaseUid(string uid)
        {
            if (string.IsNullOrEmpty(uid) || uid.Length <= 3) return uid;
            if (uid[0] != 'Z' || uid[1] != 'H') return uid;
            string rest = uid.Substring(2);
            return string.IsNullOrEmpty(Script.IO.WebSafeText.LeadingAsciiLetters(rest, "")) ? uid : rest;
        }

        /// <summary>
        /// 按卡实例取卡图路径（秘社优先）。实例为 null（客户端没有投影 / 来源卡已离场）时返回 null，
        /// 调用方据此隐藏卡图，不得抛异常。
        /// </summary>
        public static string ForInstance(CardInstance inst)
        {
            if (inst == null) return null;
            var council = inst.CouncilTemplate;
            if (council != null)
            {
                string tmplUid = string.IsNullOrEmpty(council.UID) ? null : council.UID;
                return ForCouncil(council, tmplUid);
            }
            // 【2026-11·赢取触发卡图】地区卡实例既没有 PlayerTemplate 也没有 CouncilTemplate，
            // 旧实现直接落到 return null ⇒ "赢取触发（AreaWinTrigger）进堆叠没有卡图"。
            var area = inst.AreaTemplate;
            if (area != null) return ForArea(area);
            // 【JZ065·2026-11-24】必须走形态解析：转变后 `PlayerTemplate` 已是另一面（ZH…），
            // 直接 `ForPlayer(uid)` 会拼出根本不存在的目录 ⇒ 转变后卡图消失。
            var player = inst.PlayerTemplate;
            if (player != null) return ForPlayerForm(player);
            return null;
        }
    }
}
