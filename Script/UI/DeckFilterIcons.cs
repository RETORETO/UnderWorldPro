using Godot;
using System.Collections.Generic;
using Script.Enums;

/// <summary>
/// 【2026-11-20】构筑界面（DeckBuilder）的图标统一入口。
///
/// 把「枚举 → 图元路径」「组织中文名 → Inline 拼音」的映射集中一处，避免五处显示点各写一份字典：
///   1. 秘社详情颜色、卡组统计条颜色 → <see cref="ColorIcon"/>
///   2. 高级筛选领域下拉、忠诚条件行领域 → <see cref="DomainIcon"/>
///   3. 高级筛选颜色下拉、忠诚条件行颜色 → <see cref="ColorIcon"/>
///   4. 七个属性标签（调查/战斗/势力/防御/先手×3）→ <see cref="AttrIcon"/>
///   5. 高级筛选组织下拉 → <see cref="OrgIcon"/>（Inline 图元）
///   6. 卡组构成费用统计 → <see cref="CostIcon"/>（`Cost/` 白圆数字）
///
/// 【路径来源】全部指向 `res://Assets/Icons/`，与卡图区 `Cards/Image/` 严格分离（见 Assets/README.md）。
/// 【反色】2026-12-01 起 Inline 源文件已统一白色系，运行时不再二次反色；其余各类一律原样。
/// 【Brown/中立】`Color/` 有 9 色图元（2026-12-01 补 `brown.webp`）：8 色用于忠诚，`brown` 用于
///   卡面/筛选/统计条的**中立表现**（不产生忠诚需求 ⇒ `ArenaTexts.LoyaltyItems` 显式跳过它）。
///   `ColorIcon(Brown)` 现在**有图元**，调用点的文字兜底只保留给"图元缺失"这一种情况。
/// </summary>
public static class DeckFilterIcons
{
    private const string Root = "res://Assets/Icons/";

    /// <summary>
    /// 【2026-11-20 尺寸统一】图标**共同显示边长**（下拉 / 卡组构成 / 忠诚条 / 属性标签）。
    /// 初版 20px（比正文 16 略大），用户反馈偏小后统一 ×1.5 → 30px。
    /// 源图是 128×128，下拉若直接 AddIconItem(原图) 会按 128px 原生尺寸撑爆行高；必须走 SizedIcon 缩放。
    /// 所有调用点共用这一个真源，保证"所有位置一样大"。
    /// </summary>
    public const int DisplayPixels = 30;
    /// <summary>配套文字边长：图标 30px 的 0.8 倍 ≈ 24px（正文 16px ×1.5），比图标略小。</summary>
    public const int TextPixels = 24;

    private static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();
    private static readonly Dictionary<ulong, Texture2D> SizedCache = new Dictionary<ulong, Texture2D>();

    /// <summary>颜色枚举 → 图元文件基名（全小写，对齐 `Assets/Icons/Color/`）。
    /// 【2026-12-01】棕（中立）补齐图元 ⇒ 9 色全部有图元，不再有"返回 null 走文字"的颜色。</summary>
    public static string ColorName(CardColor c)
    {
        switch (c)
        {
            case CardColor.Brown: return "brown";
            case CardColor.Yellow: return "yellow";
            case CardColor.White: return "white";
            case CardColor.Green: return "green";
            case CardColor.Gray: return "gray";
            case CardColor.Purple: return "purple";
            case CardColor.Blue: return "blue";
            case CardColor.Black: return "black";
            case CardColor.Red: return "red";
            default: return null;
        }
    }

    /// <summary>领域枚举 → 图元文件基名（对齐 `Assets/Icons/Domain/`）。</summary>
    public static string DomainName(MagicDomain d)
    {
        switch (d)
        {
            case MagicDomain.Mind: return "mind";
            case MagicDomain.Divine: return "divine";
            case MagicDomain.Star: return "star";
            case MagicDomain.Death: return "death";
            case MagicDomain.Blood: return "blood";
            default: return null;
        }
    }

    /// <summary>
    /// 属性下标（DeckFilterModel.Attr*）→ 图元相对路径。
    /// 调查/战斗/势力/防御与先手三兄弟**全部取 `Ability/`**（2026-12-01 用户口径：防御改用
    /// `Ability/defense.webp`「黑盾 1」，与其余能力图标同一套视觉；`Symbol/defense_modifier`
    /// 是"防御力修正"符号，语义不同，不再用于属性标签）。
    /// </summary>
    public static string AttrPath(int attrIndex)
    {
        switch (attrIndex)
        {
            case 0: return "Ability/investigation.webp";             // 调查
            case 1: return "Ability/strength.webp";                  // 战斗
            case 2: return "Ability/power.webp";                     // 势力
            case 3: return "Ability/defense.webp";                   // 防御
            case 4: return "Ability/first_strike_investigation.webp";// 先手调查
            case 5: return "Ability/first_strike_strength.webp";     // 先手战斗
            case 6: return "Ability/first_strike_power.webp";        // 先手势力
            default: return null;
        }
    }

    /// <summary>
    /// 费用数字 → `Cost/` 文件基名（卡组构成统计条用）。`Cost = -1` 不可直接打出，返回 null。
    /// 费用**筛选档位**的图元走 <see cref="CostSlotIconName"/>（负费用取 `x.webp`，是另一套语义）。
    /// </summary>
    public static string CostName(int cost)
        => cost < 0 ? null : cost.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// 费用**档位值** → `Cost/` 图元基名：负值（无费用 / 不可直接打出）＝ `x`（圆圈叉），
    /// 其余即数值。与 <see cref="CostName"/> 的区别只有负值分支：统计条把"不可打出"当文字，
    /// 筛选项需要一个能和 0..19 并排的图元。
    /// </summary>
    public static string CostSlotIconName(int slotValue)
        => slotValue < 0 ? "x" : slotValue.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// 组织中文名 → `Faction/Inline/` 文件基名。
    /// 卡表所有非空组织取值均有专属图元（2026-12-01 补齐 4 个）；空值返回 neutral。
    /// </summary>
    public static string OrgName(string orgCn)
    {
        if (string.IsNullOrWhiteSpace(orgCn)) return "neutral";
        switch (orgCn.Trim())
        {
            case "帷幕守望": return "weimushouwang";
            case "猎魔人": return "liemoren";
            case "王座会": return "wangzuohui";
            case "鸣钟教派": return "mingzhongjiaopai";
            case "国家机构": return "guojiajigou";
            case "圣贤": return "shengxian";
            case "方碑序列": return "fangbeixulie";
            case "梦境行者": return "mengjingxingzhe";
            case "仙灵": return "xianling";
            case "破茧者": return "pojianzhe";
            case "炼金师学会": return "lianjinjixuehui";
            case "昆仑": return "kunlun";
            default: return "neutral";   // 空
        }
    }

    /// <summary>
    /// 该组织是否有专属 Inline 图元（卡表全部非空组织取值均有；2026-12-01 补齐 4 个）。
    /// 【2026-11-20 用户口径】没图元的组织**不要**再拿 neutral 顶上充数，直接显示中文名；
    /// 下拉构建与守门都走这里，别在调用点另抄一份白名单。
    /// </summary>
    public static bool HasOrgIcon(string orgCn)
    {
        if (string.IsNullOrWhiteSpace(orgCn)) return false;
        switch (orgCn.Trim())
        {
            case "帷幕守望":
            case "猎魔人":
            case "王座会":
            case "鸣钟教派":
            case "国家机构":
            case "圣贤":
            case "方碑序列":
            case "梦境行者":
            case "仙灵":
            case "破茧者":
            case "炼金师学会":
            case "昆仑":
                return true;
            default:
                return false;   // 空组织 —— 无图元，调用方用中文名
        }
    }

    public static Texture2D ColorIcon(CardColor c)
    {
        string n = ColorName(c);
        return n == null ? null : Load("Color/" + n + ".webp");
    }

    public static Texture2D DomainIcon(MagicDomain d)
    {
        string n = DomainName(d);
        return n == null ? null : Load("Domain/" + n + ".webp");
    }

    public static Texture2D CostIcon(int cost)
    {
        string n = CostName(cost);
        return n == null ? null : Load("Cost/" + n + ".webp");
    }

    /// <summary>费用**筛选档位**图元（负值＝`x` 圆圈叉，其余为数字圆）。</summary>
    public static Texture2D CostSlotIcon(int slotValue)
        => Load("Cost/" + CostSlotIconName(slotValue) + ".webp");

    /// <summary>
    /// 费用档位按钮专用小图：`CostSlotIcon` 原图 128×128，直接塞进按钮会把整行撑爆；
    /// 统一缩到 <see cref="TextPixels"/>（24px，比通用 30px 小一档，适配紧凑的 Toggle 行）。
    /// 图元缺失返回 null，调用方回落文字，不静默丢信息。
    /// </summary>
    public static Texture2D CostSlotButtonIcon(int slotValue)
        => SizedIcon(CostSlotIcon(slotValue), TextPixels);

    public static Texture2D AttrIcon(int attrIndex)
    {
        string p = AttrPath(attrIndex);
        return p == null ? null : Load(p);
    }

    /// <summary>组织下拉专用：直接取 Inline 图元（源文件已统一白色系，不再运行时反色）。</summary>
    public static Texture2D OrgIcon(string orgCn)
        => Load("Faction/Inline/" + OrgName(orgCn) + ".webp");

    /// <summary>中立组织（「不限」项）的图元。</summary>
    public static Texture2D NeutralOrgIcon() => Load("Faction/Inline/neutral.webp");

    /// <summary>
    /// 【2026-11-20 尺寸统一】把原图缩到 <paramref name="size"/>（默认 <see cref="DisplayPixels"/>），
    /// 供 OptionButton.AddIconItem / 按钮图元使用。
    /// 下拉项图标按纹理原生尺寸绘制，128×128 原图会把整个下拉撑成巨行；必须传入小纹理。
    /// 结果按「纹理实例 ID + 尺寸」缓存，避免每次刷新下拉都重新缩放。
    /// 【Web 安全】Image.Resize 是引擎 C++ 侧缩放，不碰 ICU/数字格式化；GetImage 可写引用先 Duplicate。
    /// </summary>
    public static Texture2D SizedIcon(Texture2D tex, int size = DisplayPixels)
    {
        if (tex == null) return null;
        if (size <= 0) size = DisplayPixels;
        ulong key = ((ulong)tex.GetInstanceId() << 8) | (uint)size;
        if (SizedCache.TryGetValue(key, out var hit) && GodotObject.IsInstanceValid(hit)) return hit;

        Image src = tex.GetImage();
        if (src == null) return null;
        Image img = (Image)src.Duplicate();           // 不污染源纹理（同一 res:// 缓存被其它点复用）
        if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
        img.Resize(size, size, Image.Interpolation.Lanczos);
        var sized = ImageTexture.CreateFromImage(img);
        if (sized != null) SizedCache[key] = sized;
        return sized;
    }

    // ---------------- 加载 / 反色 ----------------

    private static Texture2D Load(string rel)
    {
        if (Cache.TryGetValue(rel, out var tex) && GodotObject.IsInstanceValid(tex)) return tex;
        string path = Root + rel;
        if (!ResourceLoader.Exists(path)) return null;
        tex = ResourceLoader.Load<Texture2D>(path);
        if (tex != null) Cache[rel] = tex;
        return tex;
    }

    // ---------------- 控件工厂 ----------------

    /// <summary>定尺寸图标控件：不吃鼠标事件（避免遮挡下拉/按钮命中）。默认边长走统一真源 DisplayPixels。</summary>
    public static TextureRect MakeRect(Texture2D tex, int size = DisplayPixels)
    {
        var rect = new TextureRect
        {
            Texture = tex,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(size, size),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        return rect;
    }
}
