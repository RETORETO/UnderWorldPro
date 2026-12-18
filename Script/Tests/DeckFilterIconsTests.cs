using Godot;
using System.Collections.Generic;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-20】构筑界面图标接入契约。
    ///
    /// 五处显示点（秘社详情颜色 / 统计条颜色 / 高级筛选领域·颜色·忠诚 / 7 属性 / 组织下拉）
    /// 全走 <see cref="DeckFilterIcons"/> 的映射。本套件钉死三件事，防"改了枚举/卡表却漏改映射"：
    ///   1. 每个 Color（含 2026-12-01 补齐的中立棕）/ Domain / 属性 / 卡表组织 → 图元路径**存在**；
    ///   2. 组织映射覆盖卡表全部取值（全部派系都有专属 Inline 图元）；
    ///   3. 2026-12-01 起 Inline 源图已统一白色系，运行时不再二次反色；其余图元一律原样 Load。
    /// 费用筛选档位图元（含无费用 x）与防御能力图元（Ability/defense）也在本套件守门。
    /// </summary>
    public class DeckFilterIconsTests : TestRunner
    {
        public void Test护盾图集裁切保留像素与底板白点()
        {
            using var source = Image.CreateEmpty(400, 560, false, Image.Format.Rgb8);
            source.Fill(Colors.Black);
            source.SetPixel(39, 515, Colors.Red);
            using var texture = BattleCardPlate.BuildIcons();
            using var atlas = texture.GetImage();
            var icon = BattleCardPlate.IconRegion(7);
            using var before = atlas.GetRegion(icon);
            BattleCardPlate.CopyShield(source, atlas);
            using var after = atlas.GetRegion(icon);
            Assert.IsTrue(System.Linq.Enumerable.SequenceEqual(before.GetData(), after.GetData()));
            Assert.AreEqual(Colors.Red, atlas.GetPixel(39, 297));
            Assert.AreEqual(Colors.White, atlas.GetPixel(90, 266));
        }

        public void Test战场图集八个区域与原图逐像素相同()
        {
            using var texture = BattleCardPlate.BuildIcons();
            Assert.IsNotNull(texture);
            using var atlas = texture.GetImage();
            for (int i = 0; i < 8; i++)
            {
                using var expected = (i < 3 ? DeckFilterIcons.AttrIcon(i) :
                    DeckFilterIcons.DomainIcon((MagicDomain)(i - 3))).GetImage();
                if (expected.GetFormat() != Image.Format.Rgba8) expected.Convert(Image.Format.Rgba8);
                using var actual = atlas.GetRegion(BattleCardPlate.IconRegion(i));
                Assert.IsTrue(System.Linq.Enumerable.SequenceEqual(expected.GetData(), actual.GetData()), $"图集区域 {i}");
            }
        }

        private const string Root = "res://Assets/Icons/";

        /// <summary>【2026-12-01】TK 新补的 3 张卡图必须是 WebP（原 PNG 不保留），且能被 Godot 导入成纹理。</summary>
        public void TestTK新补卡图已转WebP()
        {
            string[] uids = { "TK004_lianjinjuxiang", "TK010_chushou", "TK013_yelang" };
            foreach (var uid in uids)
            {
                string p = CardUI.ResolveCardImagePath(uid);
                Assert.IsTrue(p.EndsWith(".webp", System.StringComparison.Ordinal), "卡图路径应为 WebP：" + p);
                Assert.IsTrue(ResourceLoader.Exists(p), "卡图资源应存在：" + p);
                var tex = ResourceLoader.Load<Texture2D>(p);
                Assert.IsNotNull(tex, "卡图应能加载为纹理：" + p);
                Assert.IsTrue(tex.GetWidth() > 0 && tex.GetHeight() > 0, "卡图尺寸应有效：" + p);
                Assert.IsFalse(ResourceLoader.Exists(p.Substring(0, p.Length - 5) + ".png"),
                    "原 PNG 不应保留：" + p);
            }
        }

        public void TestAllColorDomainAttrPathsResolve()
        {
            var missing = new List<string>();
            // 2026-12-01：9 色全有图元（中立棕补齐），不再跳过任何颜色
            foreach (CardColor c in System.Enum.GetValues(typeof(CardColor)))
            {
                string name = DeckFilterIcons.ColorName(c);
                if (name == null || !ResourceLoader.Exists(Root + "Color/" + name + ".webp"))
                    missing.Add("Color/" + c);
            }
            Assert.AreEqual("brown", DeckFilterIcons.ColorName(CardColor.Brown), "中立棕必须映射到 brown.webp");
            foreach (MagicDomain d in System.Enum.GetValues(typeof(MagicDomain)))
            {
                string name = DeckFilterIcons.DomainName(d);
                if (name == null || !ResourceLoader.Exists(Root + "Domain/" + name + ".webp"))
                    missing.Add("Domain/" + d);
            }
            for (int ai = 0; ai < 7; ai++)
            {
                string path = DeckFilterIcons.AttrPath(ai);
                if (path == null || !ResourceLoader.Exists(Root + path)) missing.Add("Attr/" + ai);
            }
            // 筛选和构成条共用费用图元，圈叉表示无费用。
            for (int cost = 0; cost <= 19; cost++)
            {
                string name = DeckFilterIcons.CostName(cost);
                if (name == null || !ResourceLoader.Exists(Root + "Cost/" + name + ".webp"))
                    missing.Add("Cost/" + cost);
            }
            if (!ResourceLoader.Exists(Root + "Cost/x.webp")) missing.Add("Cost/x");
            Assert.AreEqual("x", DeckFilterIcons.CostName(-1), "无费用档位应取 x 圆圈叉");
            for (int i = 0; i < DeckFilterModel.CostSlotCount; i++)
            {
                int value = DeckFilterModel.CostSlotValue(i);
                string name = DeckFilterIcons.CostName(value);
                if (name == null || !ResourceLoader.Exists(Root + "Cost/" + name + ".webp"))
                    missing.Add("CostSlot/" + DeckFilterModel.CostSlotLabel(i));
            }
            // 防御能力图元改为 Ability/defense.webp（Symbol/defense_modifier 是"防御力修正"，语义不同）
            Assert.AreEqual("Ability/defense.webp", DeckFilterIcons.AttrPath(3), "防御属性应取 Ability/defense.webp");
            if (!ResourceLoader.Exists(Root + "Ability/defense.webp")) missing.Add("Ability/defense");
            Assert.AreEqual(0, missing.Count,
                "颜色/领域/属性/费用图元路径缺失（枚举改了但图元没跟上）：" + string.Join(" | ", missing));
        }

        /// <summary>
        /// 【2026-11-20 资源迁移回归】路径存在 <see cref="ResourceLoader.Exists"/> 只查 .import 伴生文件，
        /// 查不出 `.godot/imported/*.ctex` 缺失——远程提交改路径后拉取方没重导入时，
        /// Exists 全绿但 Load 全失败（背景退化、图标全空，一句测试红都没有）。
        /// 这里对每一类图元真正 Load 并校验非空+有尺寸，钉死"能取到纹理"而非"文件在"。
        /// 仓库侧靠 工具/build-and-test.sh 与 导出Web版.ps1 的 --import 重建 ctex；本例守住结果。
        /// </summary>
        public void TestAllIconsActuallyLoadAsTexture()
        {
            var bad = new List<string>();
            foreach (CardColor c in System.Enum.GetValues(typeof(CardColor)))
            {
                var tex = ResourceLoader.Load<Texture2D>(Root + "Color/" + DeckFilterIcons.ColorName(c) + ".webp");
                if (tex == null || tex.GetWidth() <= 0 || tex.GetHeight() <= 0) bad.Add("Color/" + c);
            }
            foreach (MagicDomain d in System.Enum.GetValues(typeof(MagicDomain)))
            {
                var tex = ResourceLoader.Load<Texture2D>(Root + "Domain/" + DeckFilterIcons.DomainName(d) + ".webp");
                if (tex == null || tex.GetWidth() <= 0 || tex.GetHeight() <= 0) bad.Add("Domain/" + d);
            }
            for (int ai = 0; ai < 7; ai++)
            {
                var tex = ResourceLoader.Load<Texture2D>(Root + DeckFilterIcons.AttrPath(ai));
                if (tex == null || tex.GetWidth() <= 0 || tex.GetHeight() <= 0) bad.Add("Attr/" + ai);
            }
            foreach (string org in new[] { "猎魔人", "王座会", "国家机构", "无" })
            {
                var tex = DeckFilterIcons.OrgIcon(org);
                if (tex == null || tex.GetWidth() <= 0 || tex.GetHeight() <= 0) bad.Add("Org/" + org);
            }
            Assert.AreEqual(0, bad.Count,
                "图元取不到纹理（.godot/imported 缓存缺失？跑一次 --import 重建）：" + string.Join(" | ", bad));
        }

        public void TestOrganizationMappingCoversCardIndex()
        {
            Assert.IsTrue(CardSearchIndex.EnsureLoaded(), "卡池索引必须可加载（Cards/card_index.json）");
            var cards = CardSearchIndex.Cards;
            Assert.IsNotNull(cards, "卡池索引条目列表为空");

            var orgs = new HashSet<string>();
            foreach (var card in cards)
            {
                string org = card.Organization == null ? "" : card.Organization.Trim();
                if (org.Length > 0) orgs.Add(org);
            }
            Assert.IsTrue(orgs.Count >= 8, $"卡表组织数异常（预期 ≥8，实际 {orgs.Count}）");

            var missing = new List<string>();
            foreach (string org in orgs)
            {
                string name = DeckFilterIcons.OrgName(org);
                if (string.IsNullOrEmpty(name) || !ResourceLoader.Exists(Root + "Faction/Inline/" + name + ".webp"))
                    missing.Add(org + "→" + name);
            }
            Assert.AreEqual(0, missing.Count,
                "卡表组织的 Inline 图元映射缺失（新增派系漏加映射目录会静默缺图标）：" + string.Join(" | ", missing));
        }

        public void TestOnlyOrganizationIconIsInverted()
        {
            // 2026-12-01 口径变更：Inline 源文件统一为白色系，运行时不再二次反色。
            // 守门改为：原图本身够亮，且 OrgIcon 与直读同一纹理（防有人恢复 CPU 反色把白图变黑）。
            var orig = ResourceLoader.Load<Texture2D>(Root + "Faction/Inline/liemoren.webp");
            var inv = DeckFilterIcons.OrgIcon("猎魔人");
            Assert.IsNotNull(orig, "猎魔人 Inline 原图不存在");
            Assert.IsNotNull(inv, "猎魔人组织图元加载失败");

            float lum = AverageLuma(orig);
            Assert.IsTrue(lum > 150f,
                $"Inline 源文件必须为白色系：猎魔人亮度仅 {lum:0.0}（深色源文件会被下拉误当反色前版本）");
            Assert.IsTrue(orig == inv, "组织图元不得在运行时二次反色/复制，必须与直接加载同一纹理");

            // 非组织图元保持原样：ColorIcon 直接等于 ResourceLoader.Load 的纹理（同一引用）
            var red = ResourceLoader.Load<Texture2D>(Root + "Color/red.webp");
            var viaTool = DeckFilterIcons.ColorIcon(CardColor.Red);
            Assert.IsTrue(red == viaTool, "颜色图元不应被反色/复制，必须与直接加载同一纹理");

            var domain = ResourceLoader.Load<Texture2D>(Root + "Domain/mind.webp");
            Assert.IsTrue(domain == DeckFilterIcons.DomainIcon(MagicDomain.Mind),
                "领域图元不应被反色/复制");
        }

        /// <summary>
        /// 【2026-11-20 尺寸统一】下拉图标与卡组构成图标必须同尺寸、比正文略大，且卡组构成不折行。
        /// 下拉按纹理原生尺寸绘制，128 原图直接 AddIconItem 会撑爆行高，必须经 SizedIcon 缩放；
        /// 卡组构成原默认 16px 与正文同大、且用 HFlowContainer 折行，改 DisplayPixels + HBoxContainer。
        /// </summary>
        public void TestDropdownAndStatsIconsUseUnifiedSize()
        {
            var raw = ResourceLoader.Load<Texture2D>(Root + "Color/yellow.webp");
            Assert.IsNotNull(raw, "黄色原图必须能加载");
            Assert.IsTrue(raw.GetWidth() > DeckFilterIcons.DisplayPixels,
                "原图须明显大于显示尺寸，否则缩放守门无约束力");

            var sized = DeckFilterIcons.SizedIcon(raw);
            Assert.IsNotNull(sized, "SizedIcon 必须产出纹理");
            Assert.AreEqual(DeckFilterIcons.DisplayPixels, sized.GetWidth(),
                "缩放后宽度必须等于统一显示尺寸");
            Assert.AreEqual(DeckFilterIcons.DisplayPixels, sized.GetHeight(),
                "缩放后高度必须等于统一显示尺寸");
            Assert.IsTrue(raw.GetWidth() > DeckFilterIcons.DisplayPixels,
                "SizedIcon 不得污染源纹理");
            // 2026-11-20 用户反馈偏小后统一 ×1.5：30px 图标 / 24px 文字（正文 16 的 1.5 倍）
            Assert.AreEqual(30, DeckFilterIcons.DisplayPixels, "图标边长应为正文 16 的约 1.5 倍（30px）");
            Assert.AreEqual(24, DeckFilterIcons.TextPixels, "配套文字边长应为 24px");
            Assert.IsTrue(DeckFilterIcons.DisplayPixels > DeckFilterIcons.TextPixels,
                "图标应比文字略大");

            // 源码契约：先剔整行注释（注释里也提到 HFlowContainer/SizedIcon，不剔会假红）
            string src = StripWholeLineComments(ReadDeckBuilderSource());
            Assert.IsTrue(!src.Contains("_statsColorFlow = new HFlowContainer", System.StringComparison.Ordinal),
                "卡组构成图标行不得用 HFlowContainer（多色时会折行）");
            Assert.IsTrue(src.Contains("_statsColorFlow = new HBoxContainer", System.StringComparison.Ordinal),
                "卡组构成图标行必须用 HBoxContainer 强制单行");
            Assert.IsTrue(src.Contains("MakeRect(tex, DeckFilterIcons.DisplayPixels)", System.StringComparison.Ordinal),
                "卡组构成图标必须走统一显示尺寸");
            // 左对齐：StatsLabel 不得 ExpandFill（否则把图标顶到最右）
            Assert.IsTrue(src.Contains("_statsLabel.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin",
                    System.StringComparison.Ordinal),
                "卡组构成图标须贴在费用右侧：StatsLabel 不能 ExpandFill");

            // 编辑器的七处下拉与共用卡组颜色下拉都必须缩放图标。
            int allItems = CountSubstr(src, "AddIconItem(");
            int scaledItems = CountSubstr(src, "AddIconItem(DeckFilterIcons.SizedIcon(");
            Assert.AreEqual(7, allItems, "玩家卡与秘社的颜色、组织，以及领域和两类忠诚均有图标项");
            Assert.AreEqual(allItems, scaledItems,
                $"全部 {allItems} 处下拉图标必须经 SizedIcon 缩放（当前 {scaledItems} 处）");
            var picker = new SavedDeckFilters(() => { });
            try
            {
                for (int i = 1; i < picker.Color.ItemCount; i++)
                    Assert.AreEqual(DeckFilterIcons.DisplayPixels, picker.Color.GetItemIcon(i)?.GetWidth(),
                        $"共用卡组颜色下拉第 {i} 项应显示统一尺寸的颜色图标");
            }
            finally { picker.Bar.Free(); }
            // 忠诚弹窗下拉必须有图标，且领域项不得残留"（领域）"括号文字
            Assert.IsTrue(src.Contains("_loyaltyTargetOption.AddIconItem", System.StringComparison.Ordinal),
                "忠诚弹窗下拉必须显示图标");
            Assert.IsTrue(!src.Contains("DomainCn[(MagicDomain)i] + \"（领域）\"", System.StringComparison.Ordinal),
                "忠诚弹窗领域项不得带（领域）括号文字");
        }

        /// <summary>
        /// 【2026-12-01 用户口径】费用筛选档位：无费用在最前，每个真实费用一档（10~18 卡池无卡不设档）；
        /// 数字文字换成 Cost/ 图元并缩到 24px（128 原图直接塞按钮会撑爆整行）；
        /// 界面放不下时从最高费用端裁档，裁掉的档位同步退出筛选。
        /// </summary>
        public void TestCostSlotBarUsesSizedIconsAndTrimsHighEnd()
        {
            var values = DeckFilterModel.CostSlotValues;
            Assert.AreEqual(-1, values[0], "无费用档必须排最前");
            Assert.AreEqual(19, values[values.Length - 1], "最后一档应是 19 费");
            for (int cost = 10; cost <= 18; cost++)
                Assert.IsFalse(System.Array.IndexOf(values, cost) >= 0,
                    "10~18 卡池没有该费用的卡，不应设档");

            for (int i = 0; i < values.Length; i++)
            {
                var sized = DeckFilterIcons.CostSlotButtonIcon(values[i]);
                Assert.IsNotNull(sized, "档位「" + DeckFilterModel.CostSlotLabel(i) + "」图元应能加载");
                Assert.AreEqual(DeckFilterIcons.TextPixels, sized.GetWidth(), "费用档位图元宽应为 24px");
                Assert.AreEqual(DeckFilterIcons.TextPixels, sized.GetHeight(), "费用档位图元高应为 24px");
            }

            string src = StripWholeLineComments(ReadDeckBuilderSource());
            Assert.IsTrue(src.Contains("Icon = tex,", System.StringComparison.Ordinal),
                "费用档位按钮必须用图元替代数字文字");
            Assert.IsTrue(src.Contains("FitCostBar(costAvail);", System.StringComparison.Ordinal),
                "面板宽度变化时必须重算可见档位数");
            Assert.IsTrue(src.Contains("_costButtons[i].Visible = i < fit;", System.StringComparison.Ordinal),
                "裁档必须从最高费用端开始（可见档位为低→高的连续前缀）");
            Assert.IsTrue(src.Contains("_filter.ActiveCostSlotCount = fit", System.StringComparison.Ordinal),
                "裁掉的档位必须同步退出筛选（生效档位数跟随可见数）");
        }

        /// <summary>
        /// 【2026-11-20】游戏内忠诚显示：**一行**「忠诚：」+ 图标数字单元，图标与数字必须同处一个 HBox
        /// （= 换行只发生在单元之间，绝不会把图标和它的数字拆到两行）。
        ///
        /// 演进背景：先是两行中文（超框）→ 改 [img] BBCode（TextServer 会在图标与数字之间断行）
        /// → 本轮改 HFlowContainer＋每单元一个 HBox。这里直接反射调用 `ArenaOl.RefreshLoyaltyIcons`
        /// 造一个 120px 宽的窄容器，断言：① 行首只有一次「忠诚：」；② 每单元恰 2 个子（图元+数字）；
        /// ③ 单元数＝有值项数；④ 窄宽度下确实折行（否则这条原子性约束没有被真正施加压力）。
        /// </summary>
        public void TestInGameLoyaltyFlowKeepsIconWithNumber()
        {
            // 9 色（中立棕不产生忠诚需求，应被跳过）+ 全部 5 个领域：极端情况，必然折行
            var colors = new Dictionary<CardColor, int>();
            foreach (CardColor c in System.Enum.GetValues(typeof(CardColor))) colors[c] = (int)c + 1;
            var domains = new Dictionary<MagicDomain, int>();
            foreach (MagicDomain d in System.Enum.GetValues(typeof(MagicDomain))) domains[d] = 2;

            // ① 纯数据口径：先颜色（枚举序、跳过棕）后领域；前缀只两个字「忠诚」
            Assert.AreEqual("忠诚：", ArenaTexts.LoyaltyPrefix, "行首文案应只有「忠诚」两个字");
            var items = ArenaTexts.LoyaltyItems(colors, domains);
            int expectCount = colors.Count - 1 + domains.Count;   // 棕无图元被跳过
            Assert.AreEqual(expectCount, items.Count, "显示项数应＝非中立颜色数＋领域数");
            for (int i = 0; i < items.Count; i++)
            {
                Assert.IsTrue(items[i].Count > 0, "只应有正值项");
                if (i < colors.Count - 1) Assert.IsTrue(items[i].IsColor, $"前 {colors.Count - 1} 项应全是颜色");
                else Assert.IsTrue(!items[i].IsColor, "颜色之后应全是领域");
                Assert.IsFalse(items[i].IsColor && items[i].Value == (int)CardColor.Brown,
                    "中立棕不产生忠诚需求（虽已有图元），不得出现在忠诚显示里");
            }

            // ② 真造节点：窄父容器 + 反射调 ArenaOl.RefreshLoyaltyIcons
            var host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance : (Engine.GetMainLoop() as SceneTree)?.Root;
            var parent = new Control { Name = "LoyaltyTestHost" };
            host.AddChild(parent);
            var label = new Label { Name = "AssetLabel" };
            label.OffsetLeft = 0f;
            label.OffsetTop = 100f;
            label.Size = new Vector2(120f, 30f);
            parent.AddChild(label);

            try
            {
                var m = typeof(ArenaOl).GetMethod("RefreshLoyaltyIcons",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                Assert.IsTrue(m != null, "ArenaOl.RefreshLoyaltyIcons 应存在");
                m.Invoke(null, new object[] { label, colors, domains });

                var flow = parent.GetNodeOrNull<HFlowContainer>("LoyaltyFlow");
                Assert.IsTrue(flow != null, "忠诚应挂在 HFlowContainer（不是 RichTextLabel）里");
                Assert.IsTrue(flow.GetChildCount() >= 2, "至少应有行首标签 + 若干单元");

                var title = flow.GetChild(0) as Label;
                Assert.IsTrue(title != null && title.Text == ArenaTexts.LoyaltyPrefix,
                    "第一个子节点必须是唯一的「忠诚：」标签");
                Assert.AreEqual(items.Count, flow.GetChildCount() - 1, "单元数应＝显示项数");

                float totalW = 0f;
                for (int i = 1; i < flow.GetChildCount(); i++)
                {
                    var cell = flow.GetChild(i) as HBoxContainer;
                    Assert.IsTrue(cell != null, $"第 {i} 个单元必须是 HBoxContainer（图标+数字不可被折行拆开）");
                    Assert.AreEqual(2, cell.GetChildCount(), $"第 {i} 个单元应恰为「图元 + 数字」两个子节点");
                    Assert.IsTrue(cell.GetChild(0) is TextureRect, $"第 {i} 个单元首子应是图元");
                    var num = cell.GetChild(1) as Label;
                    Assert.IsTrue(num != null && num.Text.Length > 0, $"第 {i} 个单元次子应是数字标签");

                    float w = cell.GetCombinedMinimumSize().X;
                    Assert.IsTrue(w <= 120f + 1f,
                        $"单元 {i} 宽 {w:0.#}px 超过容器宽度（说明单元本身会被二次压缩，原子性失效）");
                    totalW += w;
                }
                // 折行确实发生：所有单元 + 行首加起来远超 120 ⇒ 至少两行（否则测不到"换行不拆单元"）
                totalW += title.GetCombinedMinimumSize().X;
                Assert.IsTrue(totalW > 120f * 2f,
                    $"窄容器下应明显折行（总宽 {totalW:0.#}px），否则本用例的原子性约束没有压力");
            }
            finally
            {
                if (parent.GetParent() == host) host.RemoveChild(parent);
                parent.QueueFree();
            }

            // ③ 源码契约：不得残留 BBCode 版（它会把图标与数字断到两行）与「颜色/领域忠诚」前缀
            using var f = Godot.FileAccess.Open("res://Script/UI/ArenaOl.cs", Godot.FileAccess.ModeFlags.Read);
            Assert.IsTrue(f != null, "应能读到 ArenaOl.cs");
            string arena = StripWholeLineComments(f.GetAsText());
            Assert.IsTrue(arena.Contains("RefreshLoyaltyIcons(", System.StringComparison.Ordinal),
                "游戏内忠诚必须走图标化刷新入口");
            Assert.IsTrue(arena.Contains("LoyaltyFlow", System.StringComparison.Ordinal),
                "游戏内忠诚必须用 HFlowContainer 单元布局");
            Assert.IsTrue(arena.Contains("label.Text = firstLine", System.StringComparison.Ordinal),
                "费用 Label 只应显示费用首行（忠诚另起一行节点）");

            using var fa = Godot.FileAccess.Open("res://Script/UI/ArenaTexts.cs", Godot.FileAccess.ModeFlags.Read);
            Assert.IsTrue(fa != null, "应能读到 ArenaTexts.cs");
            string texts = StripWholeLineComments(fa.GetAsText());
            Assert.IsTrue(!texts.Contains("颜色忠诚", System.StringComparison.Ordinal)
                          && !texts.Contains("领域忠诚", System.StringComparison.Ordinal),
                "两行合并成一行后不得再拼「颜色忠诚 / 领域忠诚」前缀");
        }

        /// <summary>
        /// 【2026-11-20 报障】四个筛选下拉＝两字宽、有图元的项只留图标、领域「无领域」改「无」、
        /// 卡组构成费用不得因 `clip_text`+`ShrinkBegin` 被压成 0 宽、返回按钮靠右、游戏内忠诚不再用逗号。
        /// </summary>
        public void TestFilterDropdownsNarrowIconOnly()
        {
            string src = StripWholeLineComments(ReadDeckBuilderSource());

            // ① 玩家卡五个下拉与秘社三个下拉统一使用同一宽度
            Assert.AreEqual(8, CountSubstr(src, "MkOption(FilterOptionWidth)"),
                "玩家卡和秘社的八个下拉必须统一走两字宽（FilterOptionWidth）");
            int widen = CountSubstr(src, "_fCategoryOption.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill")
                      + CountSubstr(src, "_fDomainOption.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill")
                      + CountSubstr(src, "_fColorOption.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill")
                      + CountSubstr(src, "_fOrgOption.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill")
                      + CountSubstr(src, "_fPackOption.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill");
            Assert.AreEqual(0, widen, "五个下拉不得 ExpandFill（否则被撑宽，用户要的是正好两字宽）");

            // ②【2026-12-01 用户口径】下拉撤销 11-29 的纯文字改动，恢复图标；
            //   凡放图元必须经 SizedIcon 缩放（30px），避免历史版 128px 原图撑爆弹窗。
            Assert.IsTrue(src.Contains("_fDomainOption.AddIconItem(DeckFilterIcons.SizedIcon(dtex)", System.StringComparison.Ordinal),
                "领域下拉应恢复图元项（经 SizedIcon 缩放）");
            Assert.IsTrue(src.Contains("_fColorOption.AddIconItem(DeckFilterIcons.SizedIcon(ctex)", System.StringComparison.Ordinal),
                "颜色下拉应恢复图元项（经 SizedIcon 缩放）");
            Assert.IsTrue(src.Contains("_fOrgOption.AddIconItem(DeckFilterIcons.SizedIcon(otex)", System.StringComparison.Ordinal),
                "组织下拉应恢复图元项（经 SizedIcon 缩放）");

            // ③ 领域「无领域」→「无」
            Assert.IsTrue(src.Contains("\"不限\", \"无\", \"心灵\"", System.StringComparison.Ordinal),
                "领域下拉第二项应为「无」（原「无领域」过长会溢出两字宽）");
            Assert.IsTrue(!src.Contains("无领域", System.StringComparison.Ordinal),
                "不得残留「无领域」字样");

            // ④ 卡组构成费用不得被压成 0 宽：Label 开 clip_text 时最小宽度算 0，配 ShrinkBegin 会整段消失
            Assert.IsTrue(src.Contains("_statsLabel.ClipText = false", System.StringComparison.Ordinal),
                "费用 Label 必须关掉 clip_text，否则 ShrinkBegin 下会被压成 0 宽、费用完全不显示");
            // 光靠 min-size 还不够（裁剪模式可能仍报 0/1）：必须按字体实测把宽度写回 CustomMinimumSize
            Assert.IsTrue(CountSubstr(src, "FitStatsLabelWidth()") >= 3,
                "费用宽度必须实测后写回 CustomMinimumSize（1 处定义 + 2 处调用）");

            // ⑤ 返回按钮靠右：靠一个可扩张占位，不动 stats 组自身对齐
            Assert.IsTrue(src.Contains("BottomSpacer", System.StringComparison.Ordinal),
                "返回按钮右侧对齐须用可扩张占位（BottomSpacer）");

            // ⑥ 游戏内忠诚：一行、无逗号、行首只有「忠诚」
            var colors = new Dictionary<CardColor, int> { { CardColor.Yellow, 5 }, { CardColor.Blue, 3 } };
            var domains = new Dictionary<MagicDomain, int> { { MagicDomain.Mind, 2 } };
            var items = ArenaTexts.LoyaltyItems(colors, domains);
            Assert.AreEqual(3, items.Count, "黄5/蓝3/心灵2 ⇒ 三个显示项");
            Assert.AreEqual(0, CountSubstr(ArenaTexts.LoyaltyPrefix, "，"),
                "游戏内忠诚行首不得带任何分隔符（只有「忠诚：」）");
            Assert.AreEqual("忠诚：", ArenaTexts.LoyaltyPrefix, "行首只保留「忠诚」两个字（颜色/领域已删）");
        }

        /// <summary>
        /// 【2026-11-20】组织下拉：① 第二项是「无组织」（哨兵值，命中 Organization 为空的卡）；
        /// ② 没有专属图元的派系**直接显示中文名**，不再拿 neutral 图元冒充；
        /// ③ 【2026-11-21】昆仑恢复筛选：与仙灵等一样按中文名列出，不得再有黑名单。
        /// </summary>
        public void TestOrgDropdownNoneOptionAndNamedFallback()
        {
            var e = new DeckSearchIndexEntry { UID = "X1", Organization = "" };
            var m = new DeckFilterModel { OrganizationQuery = DeckFilterModel.OrganizationNone };
            Assert.IsTrue(m.PrepAndMatches(e), "「无组织」应命中组织为空的卡");

            var withOrg = new DeckSearchIndexEntry { UID = "X2", Organization = "帷幕守望" };
            Assert.IsFalse(m.PrepAndMatches(withOrg), "「无组织」不得命中有组织的卡");
            Assert.IsTrue(new DeckFilterModel { OrganizationQuery = "帷幕守望" }.PrepAndMatches(withOrg),
                "具体派系仍应精确命中");

            // 图元映射：2026-12-01 起全部非空组织都有专属 Inline 图元
            Assert.IsTrue(DeckFilterIcons.HasOrgIcon("猎魔人"), "猎魔人有专属 Inline 图元");
            Assert.IsTrue(DeckFilterIcons.HasOrgIcon("仙灵"), "仙灵已有专属 Inline 图元");
            Assert.IsTrue(DeckFilterIcons.HasOrgIcon("破茧者"), "破茧者已有专属 Inline 图元");
            Assert.IsTrue(DeckFilterIcons.HasOrgIcon("炼金师学会"), "炼金师学会已有专属 Inline 图元");
            Assert.IsTrue(DeckFilterIcons.HasOrgIcon("昆仑"), "昆仑已有专属 Inline 图元");
            Assert.IsFalse(DeckFilterIcons.HasOrgIcon(""), "空组织不是派系");

            // 源码契约：没有任何组织黑名单；有图元的组织走 AddIconItem(SizedIcon(...))
            string src = StripWholeLineComments(ReadDeckBuilderSource());
            Assert.IsFalse(src.Contains("FilterOrgHidden", System.StringComparison.Ordinal),
                "昆仑已恢复参与筛选，不得再把组织写进黑名单");
            Assert.IsFalse(src.Contains("IsOrgFilterHidden(", System.StringComparison.Ordinal),
                "建组织项时不得过滤任何派系取值");
            Assert.IsTrue(src.Contains("_fOrgOption.AddIconItem(DeckFilterIcons.SizedIcon(otex), set[i])", System.StringComparison.Ordinal),
                "组织下拉应恢复 Inline 图标（2026-12-01 口径，撤销 11-29 的纯文字改动）");
            Assert.IsTrue(src.Contains("var otex = DeckFilterIcons.OrgIcon(set[i])", System.StringComparison.Ordinal),
                "组织下拉必须从 OrgIcon 取图元（纯文字 fallback 只允许图元缺失时兜底）");
            Assert.IsTrue(src.Contains("_fDomainOption.AddIconItem", System.StringComparison.Ordinal)
                          && src.Contains("_fColorOption.AddIconItem", System.StringComparison.Ordinal),
                "领域/颜色下拉应恢复图元项");
            Assert.IsTrue(src.Contains("_orgOptions.Add(DeckFilterModel.OrganizationNone)", System.StringComparison.Ordinal),
                "组织下拉必须有「无组织」项（值为哨兵）");
        }

        /// <summary>
        /// 【2026-11-21 修正】卡组构成条的魔法领域合计＝卡**自身** MagicDomains × 份数，
        /// 不是 DomainLoyaltyRequirements（打出所需忠诚）。用同一张卡两种字段取值相反来守门：
        /// 一旦误取需求口径，下面断言立刻红。同卡重复领域只计一次，越界/null/0 份都跳过。
        /// </summary>
        public void TestDeckStatsCardDomainSum()
        {
            var data = new PlayerCardData
            {
                MagicDomains = new Godot.Collections.Array<MagicDomain>
                {
                    MagicDomain.Mind, MagicDomain.Star,
                },
                // 需求点数故意写在别的领域：若误取需求口径，Mind/Star 断言必红
                DomainLoyaltyRequirements = new Godot.Collections.Array<DomainLoyaltyRequirement>
                {
                    new DomainLoyaltyRequirement { Domain = MagicDomain.Blood, Amount = 7 },
                },
            };
            var counts = new int[5];
            DeckBuilder.AccumulateCardDomains(data, 3, counts);
            Assert.AreEqual(3, counts[(int)MagicDomain.Mind], "心灵：3 份卡各有该领域 = 3");
            Assert.AreEqual(3, counts[(int)MagicDomain.Star], "星空：3 份卡各有该领域 = 3");
            Assert.AreEqual(0, counts[(int)MagicDomain.Blood], "领域忠诚需求 7 点不得计入构成条");
            Assert.AreEqual(0, counts[(int)MagicDomain.Divine], "未出现的领域应为 0");

            // 同卡重复字段 + 哨兵 -1（合法枚举值外）不得多算
            var dup = new PlayerCardData
            {
                MagicDomains = new Godot.Collections.Array<MagicDomain>
                {
                    MagicDomain.Mind, MagicDomain.Mind, (MagicDomain)(-1),
                },
            };
            var dupCounts = new int[5];
            DeckBuilder.AccumulateCardDomains(dup, 4, dupCounts);
            Assert.AreEqual(4, dupCounts[(int)MagicDomain.Mind], "同卡重复领域只计一次");

            var safe = new int[5];
            DeckBuilder.AccumulateCardDomains(null, 5, safe);
            DeckBuilder.AccumulateCardDomains(data, 0, safe);
            DeckBuilder.AccumulateCardDomains(new PlayerCardData(), 5, safe);
            Assert.AreEqual(0, safe[(int)MagicDomain.Mind], "null / 0 份 / 无领域都不得写入");

            // 源码契约：底栏必须有领域段，并且按份数累加卡自身的 MagicDomains
            string src = StripWholeLineComments(ReadDeckBuilderSource());
            Assert.IsTrue(src.Contains("_statsDomainFlow", System.StringComparison.Ordinal),
                "卡组构成条必须有魔法领域段");
            Assert.IsTrue(src.Contains("AccumulateCardDomains(data, copies, domainCounts)", System.StringComparison.Ordinal),
                "领域合计必须在 RefreshDeckStats 里按份数累加卡自身的领域");
            Assert.IsFalse(src.Contains("AccumulateDomainLoyalty", System.StringComparison.Ordinal),
                "不得再按领域忠诚需求统计构成条");
        }

        private static string ReadDeckBuilderSource()
        {
            using var f = Godot.FileAccess.Open("res://Script/UI/DeckBuilder.cs", Godot.FileAccess.ModeFlags.Read);
            Assert.IsTrue(f != null, "应能读到 DeckBuilder.cs（export 的 include_filter 需含 Script/**/*.cs）");
            return f.GetAsText();
        }

        private static string StripWholeLineComments(string src)
        {
            var sb = new System.Text.StringBuilder();
            foreach (string line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        private static int CountSubstr(string s, string sub)
        {
            int n = 0, i = 0;
            while ((i = s.IndexOf(sub, i, System.StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += sub.Length;
            }
            return n;
        }

        /// <summary>不透明像素的平均亮度（0-255）。</summary>
        private static float AverageLuma(Texture2D tex)
        {
            Image img = tex.GetImage();
            if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
            double sum = 0;
            int count = 0;
            int w = img.GetWidth(), h = img.GetHeight();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Color c = img.GetPixel(x, y);
                    if (c.A < 0.5f) continue;
                    sum += 0.299 * c.R * 255 + 0.587 * c.G * 255 + 0.114 * c.B * 255;
                    count++;
                }
            return count > 0 ? (float)(sum / count) : 0f;
        }
    }
}
