using System.Reflection;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI.Online;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【卡池高级筛选 · 2026-11-02】「条件改动即时生效」回归。
    ///
    /// 用户要求去掉面板里的「搜索」按钮，改成任何改动立刻搜。这里钉住 4 条实现约定，
    /// 它们都是"看起来能跑、实际会让人抓狂"的地方：
    ///   ① 面板里不能再出现「搜索」按钮（避免哪天被顺手加回来，出现"改了不生效/要再点一下"的双轨）；
    ///   ② 文本类条件必须**防抖**：连续敲字只搜最后一下（每次重绘 12 行实测 26–123ms，不防抖会明显卡顿）；
    ///   ③ 下拉/复选这类离散控件**立即**生效（一次点击只触发一次，成本≈翻一页，用户不该再等）；
    ///   ④ 条件变了但命中集一模一样时**跳过重绘**（例如把"调查 ≥ 空"改成"调查 ≥ 0"），
    ///      靠"首行节点实例是否被换掉"来验证——比数计时器稳定。
    ///
    /// 注意：程序里给 `LineEdit.Text` 赋值**不会**发 `text_changed`（只有真人输入才发），
    /// 所以下面模拟输入时都是"赋值 + 手动 EmitSignal"，否则会测出假绿。
    /// </summary>
    public class DeckFilterLiveTests : TestRunner
    {
        private const string ScenePath = "res://Scenes/DeckBuilder.tscn";
        private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;

        private static object Fld(object o, string n) => o.GetType().GetField(n, F)?.GetValue(o);
        private static object Call(object o, string n) => o.GetType().GetMethod(n, F)?.Invoke(o, null);
        private static object Call(object o, string n, params object[] args) =>
            o.GetType().GetMethod(n, F)?.Invoke(o, args);

        /// <summary>在子树里找第一个指定文字的按钮（自绘弹窗里的「删除 / 取消」用）。</summary>
        private static Button FindButton(Node root, string text)
        {
            if (root is Button b && b.Text == text) return b;
            foreach (var c in root.GetChildren())
            {
                var found = FindButton(c, text);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>卡组清单里是否有某个显示名的行（行＝HBox，里面有同名按钮）。</summary>
        private static bool HasDeckRow(object builder, string deckName)
        {
            var list = (VBoxContainer)Fld(builder, "_deckLoadList");
            if (list == null) return false;
            foreach (var row in list.GetChildren())
                if (FindButton(row, deckName) != null) return true;
            return false;
        }
        private static int Hits(object b) => ((System.Collections.IList)Fld(b, "_poolPaths")).Count;

        /// <summary>模拟真人敲键：赋值不会发信号，必须手动补一条。</summary>
        private static void TypeInto(LineEdit e, string text)
        {
            e.Text = text;
            e.EmitSignal(LineEdit.SignalName.TextChanged, text);
        }

        private static DeckBuilder Make(out Node host)
        {
            var scene = GD.Load<PackedScene>(ScenePath);
            var builder = scene.Instantiate<DeckBuilder>();
            host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance : (Engine.GetMainLoop() as SceneTree)?.Root;
            host.AddChild(builder);
            return builder;
        }

        public void Test秘社与玩家卡独立检索()
        {
            var b = Make(out var host);
            try
            {
                var player = b.GetNode<LineEdit>("PoolPanel/SearchBox");
                var council = b.GetNode<LineEdit>("PoolPanel/CouncilSearchBox");
                var toggle = (Button)Fld(b, "_filterToggleButton");
                var pack = (OptionButton)Fld(b, "_councilPack");
                var color = (OptionButton)Fld(b, "_councilColor");
                var org = (OptionButton)Fld(b, "_councilOrg");
                var paths = (System.Collections.Generic.List<string>)Fld(b, "_councilFilterPaths");
                void Choose(OptionButton option, int i)
                {
                    option.Select(i);
                    option.EmitSignal(OptionButton.SignalName.ItemSelected, (long)i);
                }

                TypeInto(player, "JC001");
                b.GetNode<CheckBox>("PoolPanel/FilterModeBar/CouncilModeCheck").ButtonPressed = true;
                Assert.IsTrue(!player.Visible && council.Visible && council.Text == "");
                toggle.ButtonPressed = true;
                Assert.IsTrue(((Control)Fld(b, "_councilFields")).Visible);
                Assert.IsFalse(((Control)Fld(b, "_costBar")).Visible);
                var codes = new System.Collections.Generic.HashSet<string>();
                foreach (string path in paths)
                    codes.Add(Script.IO.CardTemplateLookup.LoadCouncilByPath(path).UID.Substring(2,2));
                Assert.AreEqual(codes.Count+1, pack.ItemCount);
                int bq = -1, agency = -1;
                for (int i = 1; i < pack.ItemCount; i++)
                {
                    string code = pack.GetItemMetadata(i).AsString();
                    Assert.IsTrue(codes.Remove(code), "卡包必须有可选秘社且不重复");
                    if (code == "BQ") bq = i;
                }
                for (int i = 1; i < org.ItemCount; i++)
                    if (org.GetItemText(i) == "国家机构") agency = i;
                Assert.IsTrue(bq > 0 && agency > 0);
                Choose(pack, bq);
                Choose(org, agency);
                Choose(color, 1+(int)CardColor.Gray);
                Assert.AreEqual(1, paths.Count);
                Assert.IsTrue(paths[0].Contains("MSBQ02"));
                Choose(color, 1+(int)CardColor.Red);
                Assert.AreEqual(0, paths.Count);
                Choose(color, 0);
                TypeInto(council, "msbq 修格斯");
                b.GetNode<CheckBox>("PoolPanel/FilterModeBar/CardModeCheck").ButtonPressed = true;
                Assert.IsTrue(player.Visible && !council.Visible && player.Text == "JC001");
                Assert.IsFalse(toggle.ButtonPressed);
                Assert.IsTrue(Hits(b)>0);
                b.GetNode<CheckBox>("PoolPanel/FilterModeBar/CouncilModeCheck").ButtonPressed = true;
                Assert.AreEqual("msbq 修格斯", council.Text);
                Assert.IsTrue(toggle.ButtonPressed && org.Selected == agency && pack.Selected == bq);
                Assert.AreEqual(1, paths.Count);
                TypeInto(council, "不存在的秘社");
                ((Timer)Fld(b, "_searchTimer")).EmitSignal(Timer.SignalName.Timeout);
                Assert.AreEqual(0, paths.Count);
            }
            finally
            {
                host.RemoveChild(b);
                b.QueueFree();
            }
        }

        public void TestLiveFilterWiring()
        {
            var b = Make(out var host);
            try
            {
                // ① 面板里不应该再有「搜索」按钮
                var box = (VBoxContainer)Fld(b, "_filterBox");
                int searchBtns = 0;
                foreach (var row in box.GetChildren())
                    if (row is HBoxContainer h)
                        foreach (var c in h.GetChildren())
                            if (c is Button btn && btn.Text == "搜索") searchBtns++;
                Assert.AreEqual(0, searchBtns, "高级筛选面板里的「搜索」按钮应已删除");

                // ② 文本输入：只启动防抖，不立刻搜
                int hits0 = Hits(b);
                // 【2026-11-29】原「卡号」框已改成「卡名」框（卡号职能并入顶部全字段搜索）
                var uid = (LineEdit)Fld(b, "_fNameBox");
                string[] seq = { "通", "通灵", "通灵猫" };
                foreach (var s in seq) TypeInto(uid, s);

                var timer = (Timer)Fld(b, "_filterDebounce");
                Assert.IsTrue(timer.TimeLeft > 0.05, $"文本改动应启动防抖计时器，实际 TimeLeft={timer.TimeLeft}");
                Assert.AreEqual(hits0, Hits(b), "防抖期内不应立即过滤（连续敲字只该搜最后一次）");

                // ③ 防抖到期（手动发 timeout，等价于"停止输入 250ms"）：按卡名收窄
                timer.EmitSignal(Timer.SignalName.Timeout);
                int hitsAfter = Hits(b);
                Assert.IsTrue(hitsAfter < hits0, $"防抖到期后应按卡名收窄，{hits0} -> {hitsAfter}");
                var pageLabel = (Label)Fld(b, "_pageLabel");
                Assert.IsTrue(pageLabel.Text.Contains("共 " + hitsAfter + " 张"),
                    $"页码标签应同步命中数，实际：{pageLabel.Text}");

                // ④ 离散控件（类别下拉）立即生效，无需等防抖
                TypeInto(uid, "");
                timer.EmitSignal(Timer.SignalName.Timeout);
                int baseHits = Hits(b);
                var cat = (OptionButton)Fld(b, "_fCategoryOption");
                cat.Select(1);                                              // 角色
                cat.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
                int catHits = Hits(b);
                Assert.IsTrue(catHits > 0 && catHits < baseHits,
                    $"下拉改类别应立即收窄（{baseHits} -> {catHits}），不应等防抖");

                // ⑤ 结果集未变时跳过重绘："调查 ≥ 0" 对任何卡都成立 ⇒ 命中不变、首行节点不该被重建
                var list = (VBoxContainer)Fld(b, "_poolList");
                var firstBefore = list.GetChildCount() > 0 ? list.GetChild(0) : null;
                var attrs = (LineEdit[])Fld(b, "_fAttrEdits");
                TypeInto(attrs[0], "0");
                timer.EmitSignal(Timer.SignalName.Timeout);
                var firstAfter = list.GetChildCount() > 0 ? list.GetChild(0) : null;
                Assert.IsTrue(firstBefore != null && ReferenceEquals(firstBefore, firstAfter),
                    "条件等价（结果集不变）时应跳过重绘，首行节点不应被重建");

                // ⑥ 真正改变结果 ⇒ 必须重绘（首行换新实例）
                TypeInto(attrs[0], "3");
                timer.EmitSignal(Timer.SignalName.Timeout);
                var firstChanged = list.GetChildCount() > 0 ? list.GetChild(0) : null;
                Assert.IsTrue(firstChanged != null && !ReferenceEquals(firstBefore, firstChanged),
                    "属性阈值真的改变结果集时必须重绘");

                // ⑦ 组织下拉重建（程序化 Select）不得反触发搜索把结果打乱
                Call(b, "RefreshOrgOptions");
                Assert.IsTrue(Hits(b) > 0, "重建组织下拉后卡池仍应有结果");
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }

        /// <summary>
        /// 【2026-11-20】组织下拉的实际内容（不是源码字符串）：
        ///   ① 第 0 项「不限」是纯文字（neutral 图元语义是"无组织"，不能拿来当不限）；
        ///   ② 第 1 项「无组织」= neutral 图元 + 哨兵值，选中后过滤出 Organization 为空的卡；
        ///   ③ 无专属图元的派系（仙灵/破茧者/炼金师学会/昆仑）**显示中文名**；
        ///   ④ 【2026-11-21】昆仑恢复参与筛选，和仙灵一样按中文名列出（无专属图元）。
        /// 反向验证：给昆仑加回黑名单过滤 ⇒ ④ 立刻红；改回"无图元也贴 neutral 图元" ⇒ ③ 红。
        /// </summary>
        public void TestOrgDropdownItems()
        {
            var b = Make(out var host);
            try
            {
                Call(b, "EnsureIndexForStructured");   // 实体派系项来自索引，先把索引拉起来
                Call(b, "RefreshOrgOptions");

                var opts = (OptionButton)Fld(b, "_fOrgOption");
                var values = (System.Collections.Generic.List<string>)Fld(b, "_orgOptions");
                Assert.IsTrue(opts != null && values != null, "组织下拉应已构建");
                Assert.AreEqual(opts.ItemCount, values.Count, "选项数与值表必须一一对应");

                Assert.AreEqual("不限", opts.GetItemText(0), "第 0 项应为「不限」文字");
                Assert.AreEqual("", values[0], "「不限」的值应为空串（不过滤）");
                // 【2026-12-01 用户口径】「无组织」无专属图元，仍显示中文名
                Assert.AreEqual("无组织", opts.GetItemText(1), "「无组织」应直接显示中文名");
                Assert.IsTrue(opts.GetItemIcon(1) == null, "「无组织」无专属图元，保持文字");
                Assert.AreEqual(DeckFilterModel.OrganizationNone, values[1], "「无组织」必须用哨兵值");

                // ④ 昆仑恢复参与筛选：图标+中文名（2026-12-01 新增 Inline 图元）
                int kun = values.IndexOf("昆仑");
                Assert.IsTrue(kun > 0, "「昆仑」应出现在下拉里（卡表 CQ015 有该取值）");
                if (kun > 0)
                {
                    Assert.AreEqual("昆仑", opts.GetItemText(kun), "昆仑应显示中文名");
                    Assert.IsNotNull(opts.GetItemIcon(kun), "昆仑已有专属 Inline 图元，不得退化成纯文字");
                }

                // ③ 所有组织项都显示中文名（含过去"只留图元"的猎魔人）
                int sx = values.IndexOf("仙灵");
                Assert.IsTrue(sx > 0, "卡表里有「仙灵」组织，下拉里应存在该项（否则索引未就绪）");
                if (sx > 0) Assert.AreEqual("仙灵", opts.GetItemText(sx), "组织项必须直接显示中文名");
                int lmr = values.IndexOf("猎魔人");
                Assert.IsTrue(lmr > 0, "「猎魔人」应在下拉里");
                Assert.AreEqual("猎魔人", opts.GetItemText(lmr), "有图元的组织保留中文名");
                Assert.IsNotNull(opts.GetItemIcon(lmr), "组织下拉应恢复 Inline 图元（2026-12-01 口径）");

                // ⑤ 每个值都有中文名文本：杜绝"空文字项"（空文字＝那一行什么都看不到）
                for (int i = 0; i < opts.ItemCount; i++)
                {
                    if (i == 0) continue;
                    Assert.IsTrue(opts.GetItemText(i).Length > 0, $"第 {i} 项（{values[i]}）必须有显示文字");
                }

                // ② 选「无组织」后卡池确实收窄到"组织为空"的卡
                int before = Hits(b);
                opts.Select(1);
                opts.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
                int after = Hits(b);
                Assert.IsTrue(after > 0 && after < before, $"「无组织」应筛掉有组织的卡（{before} -> {after}）");
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }

        /// <summary>
        /// 【2026-11-21】构成条领域段的**真机行为**守门：喂一张「自身心灵 / 需求鲜血」的卡，
        /// 底栏必须显示心灵 3（卡组 3 份），不能显示鲜血 7（忠诚需求）。
        /// 这是比源码契约更硬的一层：只改 RefreshDeckStats 的调用口径也会红。
        /// 反向验证：把调用改回 DomainLoyaltyRequirements ⇒ 本用例立刻红。
        /// </summary>
        public void TestDeckStatsDomainUsesCardOwnDomain()
        {
            var b = Make(out var host);
            try
            {
                const string key = "TEST_DOMAIN_OWNERSHIP";
                var card = new PlayerCardData
                {
                    MagicDomains = new Godot.Collections.Array<MagicDomain> { MagicDomain.Mind },
                    DomainLoyaltyRequirements = new Godot.Collections.Array<DomainLoyaltyRequirement>
                    {
                        new DomainLoyaltyRequirement { Domain = MagicDomain.Blood, Amount = 7 },
                    },
                    Cost = 1,
                };
                // 清掉界面初始化时的示例卡组，只留这一张测试卡，避免别的领域混进来
                ((System.Collections.Generic.Dictionary<string, PlayerCardData>)Fld(b, "_boardData")).Clear();
                var working = (System.Collections.Generic.Dictionary<string, int>)Fld(b, "_workingCards");
                working.Clear();
                working[key] = 3;
                ((System.Collections.Generic.Dictionary<string, PlayerCardData>)Fld(b, "_boardData"))[key] = card;

                typeof(DeckBuilder).GetMethod("RefreshDeckStats", F)?.Invoke(b, null);

                var flow = (HBoxContainer)Fld(b, "_statsDomainFlow");
                Assert.IsTrue(flow != null, "卡组构成条应有领域段容器");
                Assert.AreEqual(1, flow.GetChildCount(), "只有心灵领域出现在构成条；鲜血是忠诚需求不该占位");
                var cell = (HBoxContainer)flow.GetChild(0);
                Assert.AreEqual("心灵", cell.TooltipText, "领域单元应标明卡自身所属领域");
                Assert.AreEqual("3", ((Label)cell.GetChild(cell.GetChildCount() - 1)).Text,
                    "领域合计应＝该领域的卡份数，不是领域忠诚需求点数");
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }

        public void TestDeckStatsShowsSharedUnplayableIconAndSeparateZeroCost()
        {
            var builder = Make(out var host);
            try
            {
                var data = (System.Collections.Generic.Dictionary<string, PlayerCardData>)Fld(builder, "_boardData");
                var cards = (System.Collections.Generic.Dictionary<string, int>)Fld(builder, "_workingCards");
                data.Clear();
                cards.Clear();
                data["unplayable"] = new PlayerCardData { Cost = -1 };
                data["otherNegative"] = new PlayerCardData { Cost = -3 };
                data["free"] = new PlayerCardData { Cost = 0 };
                cards["unplayable"] = 2;
                cards["otherNegative"] = 1;
                cards["free"] = 4;

                Call(builder, "RefreshDeckStats");

                var flow = (HBoxContainer)Fld(builder, "_statsCostFlow");
                Assert.AreEqual(2, flow.GetChildCount(), "全部负费用应合并为一档，0 费用单独一档");
                var unplayable = flow.GetChild<HBoxContainer>(0);
                var free = flow.GetChild<HBoxContainer>(1);
                Assert.AreEqual("res://Assets/Icons/Cost/x.webp", unplayable.GetChild<TextureRect>(0).Texture.ResourcePath,
                    "费用统计应取筛选同款圈叉资源");
                Assert.IsTrue(unplayable.GetChild<TextureRect>(0).Texture == DeckFilterIcons.CostIcon(-1),
                    "费用统计和筛选共用圈叉图元");
                Assert.AreEqual("3", unplayable.GetChild<Label>(1).Text, "负费用按实际份数相加");
                Assert.IsTrue(free.GetChild<TextureRect>(0).Texture == DeckFilterIcons.CostIcon(0), "0 费用保留数字图标");
                Assert.AreEqual("4", free.GetChild<Label>(1).Text, "0 费用数量单独显示");
                Assert.AreEqual("卡组构成：", builder.GetNode<Label>("BottomBar/StatsLabel").Text,
                    "统计标签不重复显示无费用文字和张数");
            }
            finally
            {
                if (builder.GetParent() == host) host.RemoveChild(builder);
                builder.QueueFree();
            }
        }

        public void TestRoomDeckPickersKeepSelectionWhenFilteredAndShareLastDeck()
        {
            const string card = "res://Cards/Data/PlayerCards/BH/BH046_sixushuimu.tres";
            string probe = "__ts_deck_picker_" + System.Guid.NewGuid().ToString("N");
            string first = Script.IO.DeckCatalog.SavePath(probe + "_1");
            string second = Script.IO.DeckCatalog.SavePath(probe + "_2");
            Script.IO.OnlineClientPrefs.EnsureLoaded();
            string previous = Script.IO.OnlineClientPrefs.LastDeckPath;
            var gm = GameManager.Instance;
            string previousSelectedPath = gm?.SelectedDeckPath;
            string previousEditorPath = gm?.EditingDeckPath;
            bool previousUseSelected = gm?.UseSelectedDeck ?? false;
            var sessionField = typeof(Script.IO.DeckSelection).GetField("_sessionChosen", BindingFlags.Static | BindingFlags.NonPublic);
            bool previousSession = Script.IO.DeckSelection.SessionChosen;
            var host = gm != null && GodotObject.IsInstanceValid(gm)
                ? (Node)gm : (Engine.GetMainLoop() as SceneTree).Root;
            Node local = null;
            Node online = null;
            DeckBuilder editor = null;
            try
            {
                var deck = new Script.IO.DeckList { DeckName = probe };
                deck.Cards.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = card, Copies = 1 });
                Assert.IsTrue(Script.IO.DeckListLoader.Save(deck, first), "应能创建第一份选组输入");
                deck.DeckName = probe + "_2";
                Assert.IsTrue(Script.IO.DeckListLoader.Save(deck, second), "应能创建第二份选组输入");
                Script.IO.DeckCatalog.InvalidateFacets();
                Script.IO.OnlineClientPrefs.SaveDeck(first);
                if (gm != null) gm.EditingDeckPath = null;

                local = GD.Load<PackedScene>("res://Scenes/Net/LocalRoomOl.tscn").Instantiate();
                host.AddChild(local);
                var localPaths = (System.Collections.Generic.List<string>)Fld(local, "_deckPaths");
                var localOption = local.GetNode<OptionButton>("Panel/Seat1Panel/Seat1Option");
                var filters = ((SavedDeckFilters[])Fld(local, "_deckFilters"))[1];
                Assert.AreEqual(first, localPaths[localOption.GetSelectedId()], "单机房间应打开上次选择的卡组");
                filters.Sources[Script.IO.DeckCatalog.DeckSource.Cloud].ButtonPressed = false;
                TypeInto(filters.Search, "找不到的卡组名");
                Assert.AreEqual(1, localOption.ItemCount, "搜索无结果时只保留原选中项的内部映射");
                TypeInto(filters.Search, "");
                filters.Color.Select(2);  // 黄，探针卡组仅有紫色卡
                filters.Color.EmitSignal(OptionButton.SignalName.ItemSelected, 2L);
                Assert.AreEqual(first, localPaths[localOption.GetSelectedId()], "当前卡组被筛掉时仍保持选择");
                Assert.IsTrue(localOption.GetItemText(localOption.Selected).Contains("筛选外"), "当前卡组应标明在筛选外");
                Assert.IsTrue(localOption.GetItemIndex(localPaths.IndexOf(second)) < 0, "颜色不匹配的其他卡组应隐藏");
                Assert.AreEqual(first, Script.IO.OnlineClientPrefs.LastDeckPath, "仅改筛选不会改写默认卡组");

                filters.Color.Select(6);  // 紫
                filters.Color.EmitSignal(OptionButton.SignalName.ItemSelected, 6L);
                int secondItem = localOption.GetItemIndex(localPaths.IndexOf(second));
                Assert.IsTrue(secondItem >= 0, "本地且含紫色的卡组应出现在房间下拉");
                var trigger = local.GetNode<Button>("Panel/Seat1Panel/DeckPicker");
                var popup = trigger.GetNode<PopupPanel>("DeckPickerPopup");
                Assert.IsTrue(popup.IsAncestorOf(filters.Bar), "筛选条只在选组弹窗内显示");
                trigger.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(popup.Visible);
                TypeInto(filters.Search, probe + "_2");
                var rows = (VBoxContainer)popup.FindChild("DeckRows", true, false);
                Assert.AreEqual(1, rows.GetChildCount());
                rows.GetChild<Button>(0).EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(trigger.Text.Contains(probe + "_2"), "选组后应更新入口名称");
                Assert.IsFalse(popup.Visible);
                Assert.AreEqual(second, Script.IO.OnlineClientPrefs.LastDeckPath, "实际换牌才更新所有入口的默认卡组");

                online = GD.Load<PackedScene>("res://Scenes/Net/RoomOl.tscn").Instantiate();
                var onlineOptions = (OptionButton[])Fld(online, "_seatOption");
                onlineOptions[1] = online.GetNode<OptionButton>("Panel/Seat1Panel/Seat1Option");
                onlineOptions[2] = online.GetNode<OptionButton>("Panel/Seat2Panel/Seat2Option");
                Call(online, "BuildDeckDropdowns");  // 只验证未入席的初始选择，连接仍由联机套件覆盖
                var onlinePaths = (System.Collections.Generic.List<string>)Fld(online, "_deckPaths");
                foreach (int seat in new[] { 1, 2 })
                    Assert.AreEqual(second, onlinePaths[onlineOptions[seat].GetSelectedId()], "新联机房间的双方默认应一致");

                editor = Make(out _);
                Assert.AreEqual(second, (string)Fld(editor, "_loadedDeckPath"), "组牌页应载入房间刚选的卡组");
                var editorFilters = (SavedDeckFilters)Fld(editor, "_deckLoadFilters");
                var nameEdit = (LineEdit)Fld(editor, "_nameEdit");
                nameEdit.Text = "未保存的名称";
                TypeInto(editorFilters.Search, probe.ToUpperInvariant() + "_1");
                Assert.AreEqual("未保存的名称", nameEdit.Text, "搜索不能改写编辑中的名称");
                FindButton((Node)Fld(editor, "_deckLoadList"), probe + "_1").EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual(probe, nameEdit.Text, "点选后应回填卡组名");
            }
            finally
            {
                editor?.Free();
                online?.Free();
                local?.Free();
                foreach (var path in new[] { first, second })
                    if (Godot.FileAccess.FileExists(path)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
                Script.IO.DeckCatalog.InvalidateFacets();
                Script.IO.OnlineClientPrefs.SaveDeck(previous);
                sessionField?.SetValue(null, previousSession);
                if (gm != null)
                {
                    gm.SelectedDeckPath = previousSelectedPath;
                    gm.EditingDeckPath = previousEditorPath;
                    gm.UseSelectedDeck = previousUseSelected;
                }
            }
        }

        /// <summary>
        /// 【2026-11-03】7 个属性「单行优先」的布局契约（用户口径）：
        ///   顺序必须是 调查 · 战斗 · 势力 · 先手调查 · 先手战斗 · 先手势力 · 防御，
        ///   容器必须是流式的（HFlowContainer，窄了自动折两行），且 7 格确实装得进一行。
        ///
        /// 三条都容易在"看着没问题"的情况下被改坏：
        ///   ① 换回 GridContainer(Columns=2) → 永远两行，但界面照样能看；
        ///   ② 顺序改了却忘了 `_fAttrEdits` 是按 `DeckFilterModel.Attr*` 下标存的 ⇒ 取值错位
        ///      （勾"先手调查"实际过滤了"战斗"），这种 bug 界面上完全看不出来；
        ///   ③ 标签/输入框被调回默认字号 → 7 格总宽 961px > 782px 可用宽度，静默折成两行。
        /// </summary>
        public void TestAttrRowSingleLineOrder()
        {
            var b = Make(out var host);
            try
            {
                var flow = (HFlowContainer)Fld(b, "_attrFlow");
                Assert.IsTrue(flow != null, "属性行容器 _attrFlow 应存在");
                Assert.AreEqual(7, flow.GetChildCount(), "属性行应有 7 格");

                // 期望顺序 + 每格对应的 _fAttrEdits 下标（= DeckFilterModel.Attr* 常量值）
                (string Label, int AttrIdx)[] expect =
                {
                    ("调查≥", DeckFilterModel.AttrInvestigation),
                    ("战斗≥", DeckFilterModel.AttrStrength),
                    ("势力≥", DeckFilterModel.AttrPower),
                    ("先手调查≥", DeckFilterModel.AttrFsInvestigation),
                    ("先手战斗≥", DeckFilterModel.AttrFsStrength),
                    ("先手势力≥", DeckFilterModel.AttrFsPower),
                    ("防御≥", DeckFilterModel.AttrDefense),
                };

                var edits = (LineEdit[])Fld(b, "_fAttrEdits");
                for (int i = 0; i < expect.Length; i++)
                {
                    var cell = (Control)flow.GetChild(i);
                    // 【2026-11-20】属性标签已由文字改图标：首 child 是 TextureRect、次为"≥" Label。
                    // 属性中文名移到 cell.TooltipText，输入框仍是最后一个 child。
                    var edit = (LineEdit)cell.GetChild(cell.GetChildCount() - 1);

                    Assert.AreEqual(expect[i].Label, cell.TooltipText,
                        $"第 {i + 1} 格图标 tooltip 应为「{expect[i].Label}」");
                    // 顺序变了但取值映射不能错：这一格必须还是同一个属性槽
                    Assert.IsTrue(ReferenceEquals(edit, edits[expect[i].AttrIdx]),
                        $"第 {i + 1} 格（{expect[i].Label}）绑错了属性槽：应绑 Attr 下标 {expect[i].AttrIdx}");
                }
                // PoolPanel 横向锚点 0.574 → 0.988，预留筛选区内外边距及滚动条。
                float availW = 0.414f * b.GetViewport().GetVisibleRect().Size.X - 52f;
                // 【2026-11-20】宽度不再是"猜一个常量刚好够"：先按可用宽度动态夹一遍输入框，
                // 再量总宽。这样窗口/画布变窄（用户报「防御那格换行」）也不会静默折行。
                var fit = b.GetType().GetMethod("FitAttrRowWidth", F);
                Assert.IsTrue(fit != null, "应有 FitAttrRowWidth（按可用宽度收窄 7 个输入框）");
                fit.Invoke(b, new object[] { availW });

                float need2 = 0f;
                for (int i = 0; i < expect.Length; i++)
                    need2 += ((Control)flow.GetChild(i)).GetCombinedMinimumSize().X;
                need2 += flow.GetThemeConstant("h_separation") * (expect.Length - 1);

                Assert.IsTrue(need2 <= availW,
                    $"7 个属性应能排进一行：所需 {need2}px，可用 {availW}px（超出就会静默折成两行）");

                // 【2026-11-20】窄宽度压力：窗口/Web 画布更窄时也必须靠收窄输入框保住单行
                //（用户报「防御那格换行」）。只有收到下限（两位数字放不下）才允许折行。
                float hSep = flow.GetThemeConstant("h_separation");
                foreach (float avail in new[] { 600f, 480f })
                {
                    fit.Invoke(b, new object[] { avail });
                    float total = 0f;
                    for (int i = 0; i < expect.Length; i++)
                        total += ((Control)flow.GetChild(i)).GetCombinedMinimumSize().X;
                    total += hSep * (expect.Length - 1);

                    float editW = edits[0].CustomMinimumSize.X;
                    Assert.IsTrue(total <= avail || editW <= 31f,
                        $"可用 {avail}px 时七格仍需 {total}px（输入框 {editW}px）——只有收到下限才允许折行");
                }
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }
        /// <summary>卡名与类别两行共享列宽。卡包选项沿用 CardCode。</summary>
        public void TestFilterPanelLayoutContract()
        {
            var b = Make(out var host);
            try
            {
                var box = (VBoxContainer)Fld(b, "_filterBox");
                Assert.IsTrue(box.GetChildCount() >= 2, "高级筛选至少应有卡名行与类别行");

                var row1 = box.GetChild<HBoxContainer>(0);
                var row2 = box.GetChild<HBoxContainer>(1);
                var name = row1.GetChild<HBoxContainer>(0);
                var category = row2.GetChild<HBoxContainer>(0);
                Assert.IsTrue(ReferenceEquals(name.GetChild(1), Fld(b, "_fNameBox")));
                Assert.IsTrue(ReferenceEquals(name.GetChild(2), Fld(b, "_fUniqueCheck")));
                Assert.IsTrue(ReferenceEquals(row1.GetChild<HBoxContainer>(1).GetChild(1), Fld(b, "_fSubNameBox")));
                Assert.IsTrue(ReferenceEquals(category.GetChild(1), Fld(b, "_fCategoryOption")));
                Assert.IsTrue(ReferenceEquals(row2.GetChild<HBoxContainer>(1).GetChild(1), Fld(b, "_fSubCatBox")));
                Assert.AreEqual(name.CustomMinimumSize.X, category.CustomMinimumSize.X, "左右分栏应跨行对齐");
                Assert.AreEqual(row1.GetThemeConstant("separation"), row2.GetThemeConstant("separation"));

                // ③ 卡包选项
                var pack = (OptionButton)Fld(b, "_fPackOption");
                Assert.AreEqual(Script.IO.CardCode.PackCodes.Length + 1, pack.ItemCount,
                    "卡包下拉＝不限 + 9 个卡包");
                Assert.AreEqual("不限", pack.GetItemText(0), "第 0 项应为「不限」");
                for (int i = 0; i < Script.IO.CardCode.PackCodes.Length; i++)
                    Assert.AreEqual(Script.IO.CardCode.PackNames[i], pack.GetItemText(i + 1),
                        $"第 {i + 1} 项应为卡包 {Script.IO.CardCode.PackCodes[i]} 的中文名");
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }

        /// <summary>
        /// 【2026-11-29 用户口径】费用档位行：
        ///   ① 默认**全选**（不按费用筛）；② 点掉某档 ⇒ 只剩其它档；③ 「全选」恢复；④「反选」取反。
        /// 反面验证：把默认值改成"全不选" ⇒ 一进界面卡池就空 ⇒ ① 立刻红。
        /// </summary>
        public void TestCostSlotsRow()
        {
            var b = Make(out var host);
            try
            {
                Call(b, "EnsureIndexForStructured");
                // 索引就绪后先做一次完整筛选，确保基线与后续费用筛选走同一路径。
                Call(b, "ApplyFilterFromUi");
                var bar = (HBoxContainer)Fld(b, "_costBar");
                Assert.IsTrue(bar != null, "高级筛选里应有费用档位行（原提示文字的位置）");
                Assert.AreEqual(DeckFilterModel.CostSlotCount + 3, bar.GetChildCount(),
                    "费用行＝「费用：」+ 12 个档位 + 全选 + 反选");

                var buttons = (Button[])Fld(b, "_costButtons");
                Assert.IsTrue(buttons != null && buttons.Length == DeckFilterModel.CostSlotCount, "应记录 12 个档位按钮");
                for (int i = 0; i < buttons.Length; i++)
                    Assert.IsTrue(buttons[i].ButtonPressed, $"费用档位「{DeckFilterModel.CostSlotLabel(i)}」默认应选中");

                // 2026-12-01：数字文字换成 Cost/ 图元；无费用档排最前（x 圆圈叉）。
                Assert.AreEqual("无费用", buttons[0].TooltipText, "第一档应是无费用");
                Assert.AreEqual("19", buttons[buttons.Length - 1].TooltipText, "最后一档应是 19 费");
                for (int i = 0; i < buttons.Length; i++)
                    Assert.IsTrue(buttons[i].Icon != null,
                        $"费用档位「{DeckFilterModel.CostSlotLabel(i)}」应有 Cost/ 图元（数字文字已替换）");
                int i3 = DeckFilterModel.CostSlotIndex(3);

                int all = Hits(b);
                Assert.IsTrue(all > 0, "默认全选时卡池应有内容");

                // 点掉「3」⇒ 只显示其余档位
                buttons[i3].ButtonPressed = false;
                int without3 = Hits(b);
                Assert.IsTrue(without3 > 0 && without3 < all, $"关掉费用 3 应立即收窄（{all} -> {without3}）");

                // 再点一下恢复选中
                buttons[i3].ButtonPressed = true;
                Assert.AreEqual(all, Hits(b), "重新选中费用 3 后应恢复到全选结果");

                // 反选（从"全选"→"一个都不选"）：结果必须为空
                var invert = (Button)bar.GetChild(bar.GetChildCount() - 1);
                var selectAll = (Button)bar.GetChild(bar.GetChildCount() - 2);
                Assert.AreEqual("反选", invert.Text, "最后一个按钮应是「反选」");
                Assert.AreEqual("全选", selectAll.Text, "倒数第二个按钮应是「全选」");
                invert.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.AreEqual(0, Hits(b), "全选状态下反选 ⇒ 一个档位都没选，结果应为空");
                Assert.IsFalse(buttons[i3].ButtonPressed, "反选后「3」应变为未选");

                // 单独选中「3」⇒ 只剩费用 3
                buttons[i3].ButtonPressed = true;
                int only3 = Hits(b);
                Assert.IsTrue(only3 > 0 && only3 < all, $"只选费用 3 时应只剩一小撮（{all} -> {only3}）");

                // 再反选 ⇒ 其它档位全选、只剩「3」未选（不能等于全量，也要远多于 only3）
                invert.EmitSignal(BaseButton.SignalName.Pressed);
                int without3Again = Hits(b);
                Assert.IsTrue(without3Again > only3 && without3Again < all,
                    $"反选「只选 3」后应是『除 3 以外全选』（only3={only3}，实际 {without3Again}，全量 {all}）");
                Assert.IsFalse(buttons[i3].ButtonPressed, "反选后「3」应变为未选");
                Assert.IsTrue(buttons[0].ButtonPressed, "反选后其它档位应变为选中");

                // 「全选」恢复全量
                selectAll.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.AreEqual(all, Hits(b), "「全选」应恢复到全量结果");

                // 费用和展开按钮共享顶部一行。
                var toggle = (Button)Fld(b, "_filterToggleButton");
                var toolbar = (HBoxContainer)Fld(b, "_filterToggleBar");
                toggle.ButtonPressed = true;
                Assert.IsTrue(bar.Visible, "展开高级筛选后费用行应可见");
                Assert.IsTrue(ReferenceEquals(bar.GetParent(), toolbar), "费用档位应回到顶部开关旁");
                var pool = (Control)Fld(b, "_poolPanel");
                if (pool != null && pool.Size.X > 1f)
                {
                    float avail = pool.Size.X - 20f - toggle.GetCombinedMinimumSize().X
                        - toolbar.GetThemeConstant("separation");
                    Call(b, "FitCostBar", avail);
                    Assert.IsTrue(bar.GetCombinedMinimumSize().X <= avail,
                        "费用档位应完整排布在筛选区内");

                    // 【2026-12-01】窄面板：从最高费用端裁档，可见档位必须是连续前缀，
                    // 且生效档位数跟着可见数走（被裁档位退出筛选，不产生幽灵条件）。
                    Call(b, "FitCostBar", 300f);
                    int visible = 0;
                    for (int i = 0; i < buttons.Length; i++) if (buttons[i].Visible) visible++;
                    Assert.IsTrue(visible > 0 && visible < buttons.Length,
                        "窄面板应从最高费用端裁掉若干档位");
                    for (int i = 1; i < buttons.Length; i++)
                        Assert.IsFalse(buttons[i].Visible && !buttons[i - 1].Visible,
                            "可见档位必须是「无费用→低费→高费」的连续前缀");
                    Assert.AreEqual(visible, ((DeckFilterModel)Fld(b, "_filter")).ActiveCostSlots,
                        "生效档位数应等于可见档位数");
                    Call(b, "FitCostBar", avail);   // 还原，避免影响后续用例
                }
                toggle.ButtonPressed = false;
                Assert.IsFalse(bar.Visible, "收起后费用行应隐藏（不占位）");
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }

        /// <summary>
        /// 【2026-11-29 用户口径】卡包下拉的真实过滤效果：选「基础」后卡池里
        /// **只剩 `JC` 包**的卡（同时证明指示物 `TK` 不属于任何卡包，会被一并排除）。
        /// </summary>
        public void TestPackDropdownFiltersByPack()
        {
            var b = Make(out var host);
            try
            {
                Call(b, "EnsureIndexForStructured");
                var pack = (OptionButton)Fld(b, "_fPackOption");
                int jcIndex = -1;
                for (int i = 1; i < pack.ItemCount; i++)
                    if (pack.GetItemText(i) == "基础") { jcIndex = i; break; }
                Assert.IsTrue(jcIndex > 0, "卡包下拉里应有「基础」（JC）");

                int before = Hits(b);
                pack.Select(jcIndex);
                pack.EmitSignal(OptionButton.SignalName.ItemSelected, (long)jcIndex);
                int after = Hits(b);
                Assert.IsTrue(after > 0 && after < before, $"选「基础」应收窄（{before} -> {after}）");

                var paths = (System.Collections.Generic.List<string>)Fld(b, "_poolPaths");
                foreach (var p in paths)
                {
                    string file = p.Substring(p.LastIndexOf('/') + 1);
                    Assert.IsTrue(file.StartsWith("JC", System.StringComparison.Ordinal),
                        $"选「基础」后卡池只应有 JC 包，实际出现 {file}");
                }
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }

        /// <summary>
        /// 【2026-11-29 用户口径】顶部搜索框＝**全字段全文检索**（真机行为，不是源码字符串）：
        /// 同一个框里输卡号、类别、领域、效果文关键字都应收窄，且拼不出结果的组合应为 0。
        /// </summary>
        public void TestTopSearchCoversAllFields()
        {
            var b = Make(out var host);
            try
            {
                Call(b, "EnsureIndexForStructured");
                var searchBox = (LineEdit)Fld(b, "_searchBox");
                var poolFilter = b.GetType().GetField("_poolFilter", F);
                var applyPool = b.GetType().GetMethod("ApplyPoolFilter", F);
                var refresh = b.GetType().GetMethod("RefreshPoolView", F);
                Assert.IsTrue(searchBox != null && poolFilter != null && applyPool != null, "顶部搜索框与过滤链路应可访问");

                int All() => Hits(b);
                int Search(string kw)
                {
                    poolFilter.SetValue(b, kw);
                    applyPool.Invoke(b, null);
                    refresh?.Invoke(b, null);
                    return Hits(b);
                }

                int total = All();
                Assert.IsTrue(total > 400, $"无关键字时卡池应为全量（实际 {total}）");

                int byNumber = Search("JC001");
                Assert.IsTrue(byNumber > 0 && byNumber < 20, $"按卡号「JC001」应只命中极少数（实际 {byNumber}）");

                // 类别名（不是卡名）：搜「角色」必须命中一大批，且远比全量少（说明真的按类别收了）
                int byCategory = Search("角色");
                Assert.IsTrue(byCategory > 100 && byCategory < total, $"按类别「角色」应命中一大批（实际 {byCategory}）");

                // 领域名
                int byDomain = Search("星空");
                Assert.IsTrue(byDomain > 0 && byDomain < total, $"按领域「星空」应命中（实际 {byDomain}）");

                // 效果文关键字（卡名里没有「结附」二字）
                int byEffect = Search("结附");
                Assert.IsTrue(byEffect > 0 && byEffect < total, $"按效果文「结附」应命中（实际 {byEffect}）");

                // 多词 AND：卡号 + 类别（JC001 是角色）命中 1 张；卡号 + 不存在的词应为 0
                Assert.AreEqual(1, Search("JC001 角色"), "「JC001 角色」应恰好命中 1 张（多词＝AND）");
                Assert.AreEqual(0, Search("JC001 吸血鬼"), "「JC001 吸血鬼」应 0 张（多词＝AND，不得退化成 OR）");

                // 空格分词顺序无关
                Assert.AreEqual(1, Search("角色 JC001"), "多词顺序不影响结果");

                Search("");
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }

        /// <summary>
        /// 【2026-11-29 用户口径】高级筛选版面必须"不用左右拖"：
        ///   ① 内容最小宽度 ≤ 卡池可视宽度（否则 FilterBoxScroll 出横向滚动条）；
        ///   ② 卡名框压窄且**不再有提示文**；③ 下拉按钮不随最长项变宽（fit_to_longest_item=false）；
        ///   ④ 领域/颜色/组织项都是**纯文字**（弹窗里没有图标列 ⇒ 不会"文字前多一段空格"）。
        /// 反面验证：把图标项加回去、或让组织下拉 fit_to_longest_item=true ⇒ 按钮回到 154px、
        /// 第 2 行 814px &gt; 783px ⇒ ① 立刻红。
        /// </summary>
        public void TestFilterPanelFitsWithoutHorizontalScroll()
        {
            var b = Make(out var host);
            try
            {
                Call(b, "EnsureIndexForStructured");
                var pool = (Control)b.GetNode("PoolPanel");
                var box = (VBoxContainer)Fld(b, "_filterBox");
                float avail = pool.Size.X - 12f;   // PoolScroll 左右各 6px
                float need = box.GetCombinedMinimumSize().X;
                Assert.IsTrue(need <= avail,
                    $"筛选面板最小宽度 {need:0.#}px 超过卡池可视宽度 {avail:0.#}px（会出现左右拖动）");

                var nameBox = (LineEdit)Fld(b, "_fNameBox");
                Assert.AreEqual("", nameBox.PlaceholderText, "卡名框不应再有「…如 通灵猫头鹰」提示文");
                Assert.IsTrue(nameBox.CustomMinimumSize.X <= 240f,
                    $"卡名框应压窄（实际最小宽 {nameBox.CustomMinimumSize.X}px）");

                foreach (var n in new[] { "_fCategoryOption", "_fDomainOption", "_fColorOption", "_fOrgOption", "_fPackOption" })
                {
                    var o = (OptionButton)Fld(b, n);
                    Assert.IsFalse(o.FitToLongestItem, $"{n} 不得按最长项撑宽按钮");
                    Assert.IsTrue(o.GetCombinedMinimumSize().X <= 100f,
                        $"{n} 按钮宽度应≈两字宽（实际 {o.GetCombinedMinimumSize().X}px）");
                }

                var dom = (OptionButton)Fld(b, "_fDomainOption");
                Assert.AreEqual("不限", dom.GetItemText(0), "领域第 0 项应为「不限」");
                Assert.AreEqual("无", dom.GetItemText(1), "领域第 1 项应为「无」");
                Assert.IsTrue(dom.GetItemIcon(0) == null && dom.GetItemIcon(1) == null,
                    "「不限/无」无图元，保持文字");
                Assert.IsNotNull(dom.GetItemIcon(2), "具体领域项应带图元（2026-12-01 恢复）");
                // 图标统一 30px：弹窗必然比纯文字宽，但不得回到历史版 128px 原图那种爆宽
                Assert.IsTrue(dom.GetPopup().GetContentsMinimumSize().X <= 120f,
                    $"领域弹窗宽度应受 30px 图标约束（实际 {dom.GetPopup().GetContentsMinimumSize().X:0.#}px）");

                var col = (OptionButton)Fld(b, "_fColorOption");
                Assert.AreEqual("不限", col.GetItemText(0), "颜色第 0 项应为「不限」");
                Assert.AreEqual("棕", col.GetItemText(1), "颜色第 1 项应为「棕」");
                Assert.IsTrue(col.GetItemIcon(0) == null, "「不限」无图元，保持文字");
                Assert.IsNotNull(col.GetItemIcon(1), "中立棕 2026-12-01 已补图元，不应再回落文字");
                Assert.IsNotNull(col.GetItemIcon(2), "具体颜色项应带图元（2026-12-01 恢复）");
                Assert.IsTrue(col.GetPopup().GetContentsMinimumSize().X <= 120f,
                    $"颜色弹窗宽度应受 30px 图标约束（实际 {col.GetPopup().GetContentsMinimumSize().X:0.#}px）");

                var org = (OptionButton)Fld(b, "_fOrgOption");
                Assert.AreEqual("无组织", org.GetItemText(1), "组织第 1 项应为「无组织」（无图元，纯文字）");
                // 30px 图标列 + 最长派系名（炼金师学会 6 字）
                Assert.IsTrue(org.GetPopup().GetContentsMinimumSize().X <= 230f,
                    $"组织弹窗宽度应受 30px 图标约束（实际 {org.GetPopup().GetContentsMinimumSize().X:0.#}px）");
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }

        /// <summary>
        /// 【2026-11-29 用户口径】卡组清单新增：来源筛选 / 颜色筛选 / 「删除」按钮（在保存左侧）/ 删除前确认。
        /// 钉住四点：
        ///   ① 删除按钮紧贴「保存」左边；
        ///   ② 下拉默认「不限」，来源 4 项（不限/云端/本地/内置）、颜色 10 项（不限+9 色）；
        ///   ③ 颜色口径＝卡组里卡牌自身的颜色（紫色探针卡组能被「紫」筛出来，「黄」筛不出来）；
        ///   ④ 点弹窗外面＝取消（文件必须还在），点「删除」才真正删掉本地文件。
        /// </summary>
        public void TestDeckLoadFiltersAndDelete()
        {
            const string probe = "__ts_dl_filter_probe__";
            const string purpleCard = "res://Cards/Data/PlayerCards/BH/BH046_sixushuimu.tres";
            string path = Script.IO.DeckCatalog.SavePath(probe);
            var deck = new Script.IO.DeckList { DeckName = probe };
            deck.Cards.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = purpleCard, Copies = 1 });
            Assert.IsTrue(Script.IO.DeckListLoader.Save(deck, path), "探针卡组应能写入 user://Decks");

            var b = Make(out var host);
            try
            {
                // ① 删除按钮在「保存」左侧
                var save = (Button)b.GetNode("DeckPanel/DeckBar/SaveButton");
                var del = (Button)Fld(b, "_deckDeleteButton");
                Assert.IsNotNull(del, "应有「删除」按钮");
                Assert.AreEqual(save.GetIndex() - 1, del.GetIndex(), "「删除」必须紧贴「保存」左侧");
                Assert.IsTrue(del.GetParent() is HBoxContainer, "删除按钮应与保存按钮同在卡组条上");

                var filters = (SavedDeckFilters)Fld(b, "_deckLoadFilters");
                var src = filters.Sources;
                Assert.AreEqual(3, src.Count);
                Assert.IsTrue(filters.MatchesSource(Script.IO.DeckCatalog.DeckSource.Cloud));
                Assert.IsTrue(filters.MatchesSource(Script.IO.DeckCatalog.DeckSource.Local));
                Assert.IsFalse(filters.MatchesSource(Script.IO.DeckCatalog.DeckSource.Builtin));
                src[Script.IO.DeckCatalog.DeckSource.Builtin].ButtonPressed = true;
                Assert.IsTrue(filters.MatchesSource(Script.IO.DeckCatalog.DeckSource.Builtin));
                src[Script.IO.DeckCatalog.DeckSource.Builtin].ButtonPressed = false;
                var color = filters.Color;
                Assert.IsNotNull(color, "应有「颜色」筛选下拉");
                Assert.AreEqual(10, color.ItemCount, "颜色＝不限 + 9 色");
                Assert.AreEqual("不限", color.GetItemText(0), "颜色默认「不限」");
                Assert.AreEqual(DeckFilterIcons.DisplayPixels, color.GetItemIcon(6)?.GetWidth() ?? 0,
                    "卡组颜色筛选应显示按统一尺寸缩放的图标");

                // 筛选条占一行后，滚动区必须吃满剩余高度（否则清单被压成一条）
                var scroll = (ScrollContainer)b.GetNode("DeckPanel/DeckLoadPanel/DeckLoadCol/DeckLoadScroll");
                Assert.IsTrue((scroll.SizeFlagsVertical & Control.SizeFlags.Expand) != 0,
                    "卡组清单滚动区必须 ExpandFill（VBox 里否则会被压扁）");
                Assert.IsTrue(color.GetParent() == src[Script.IO.DeckCatalog.DeckSource.Local].GetParent());

                // ③ 颜色口径
                int mask = Script.IO.DeckCatalog.ColorMaskOf(path);
                Assert.IsTrue((mask & (1 << (int)CardColor.Purple)) != 0, "紫色探针卡组的颜色掩码必须含紫");

                // ④ 来源=本地 + 颜色=紫 ⇒ 能看到探针；颜色=黄 ⇒ 看不到
                Call(b, "RefreshDeckLoadList");
                src[Script.IO.DeckCatalog.DeckSource.Cloud].ButtonPressed = false;
                TypeInto(filters.Search, "匹配不到的名字");
                Assert.IsFalse(HasDeckRow(b, probe));
                TypeInto(filters.Search, probe);
                Assert.IsTrue(HasDeckRow(b, probe));
                TypeInto(filters.Search, "");
                color.Select(6);   // 不限/棕/黄/白/绿/灰/**紫**
                color.EmitSignal(OptionButton.SignalName.ItemSelected, 6L);
                Assert.IsTrue(HasDeckRow(b, probe), "来源本地 + 颜色紫，应列出探针卡组");

                color.Select(2);   // 黄
                color.EmitSignal(OptionButton.SignalName.ItemSelected, 2L);
                Assert.IsFalse(HasDeckRow(b, probe), "探针卡组没有黄卡 ⇒ 颜色选黄时不应列出它");

                color.Select(0);
                color.EmitSignal(OptionButton.SignalName.ItemSelected, 0L);

                // 清空只影响编辑副本，保留尚未保存的名称和文件关联。
                Call(b, "LoadDeckFromFile", path);
                Call(b, "SetCouncil", "res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres");
                var clear = b.GetNode<Button>("DeckPanel/DeckBar/ClearButton");
                var name = (LineEdit)Fld(b, "_nameEdit");
                name.Text = "尚未保存的卡组名";
                var saved = Godot.FileAccess.GetFileAsString(path);
                Assert.IsFalse(clear.Disabled);
                clear.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("0 张", ((Label)Fld(b, "_countLabel")).Text);
                Assert.AreEqual("", (string)Fld(b, "_workingCouncil"));
                Assert.AreEqual("尚未保存的卡组名", name.Text);
                Assert.AreEqual(path, (string)Fld(b, "_loadedDeckPath"));
                Assert.AreEqual(saved, Godot.FileAccess.GetFileAsString(path));
                Assert.IsTrue(clear.Disabled);
                Call(b, "LoadDeckFromFile", path);
                Assert.AreEqual("1 张", ((Label)Fld(b, "_countLabel")).Text);
                Assert.IsFalse(clear.Disabled);

                // ⑤ 删除：先弹确认；点弹窗外面＝取消
                Assert.AreEqual(path, (string)Fld(b, "_loadedDeckPath"), "载入后应记住当前卡组路径");
                Call(b, "OnDeleteDeck");
                var modal = (Control)Fld(b, "_deckModal");
                Assert.IsNotNull(modal, "点「删除」应先弹确认框");
                Assert.IsTrue(Godot.FileAccess.FileExists(path), "还没确认前不得删除文件");

                // 注意：测试宿主这一帧可能还没跑容器布局，面板矩形会停在 (0,0,560,28)，
                // 所以取右下角 (1900,1000) 这种"无论面板居中还是停在左上"都在外面的点。
                var outside = new InputEventMouseButton
                {
                    Pressed = true,
                    ButtonIndex = MouseButton.Left,
                    GlobalPosition = new Vector2(1900f, 1000f),
                };
                modal.EmitSignal(Control.SignalName.GuiInput, outside);
                Assert.IsTrue(Godot.FileAccess.FileExists(path), "点弹窗外面＝取消，文件必须还在");
                Assert.IsNull(Fld(b, "_deckModal"), "取消后确认框应关闭");

                // ⑥ 再点一次删除，点「删除」按钮才真正删掉
                Call(b, "OnDeleteDeck");
                modal = (Control)Fld(b, "_deckModal");
                var okBtn = FindButton(modal, "确认");
                Assert.IsNotNull(okBtn, "确认框里应有「确认」按钮");
                Assert.IsNotNull(FindButton(modal, "取消"), "确认框里应有「取消」按钮");
                okBtn.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsFalse(Godot.FileAccess.FileExists(path), "确认后本地文件应被删除");
                Assert.IsNull(Fld(b, "_loadedDeckPath"), "删掉后不该再指向已不存在的文件");
            }
            finally
            {
                if (Godot.FileAccess.FileExists(path)) DirAccess.RemoveAbsolute(path);
                Script.IO.DeckCatalog.InvalidateFacets();
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }

        public void Test云端删除等服务端确认且不碰本地同名卡组()
        {
            const string name = "__test_cloud_delete__";
            string cloud = DeckCatalog.CloudPath(name);
            string local = DeckCatalog.SavePath(name);
            var deck = new DeckList { DeckName = name };
            string json = DeckListLoader.ToJsonText(deck);
            var previousSession = OnlineClientContext.Session;
            string previousToken = OnlineClientPrefs.AuthToken;
            string previousName = OnlineClientPrefs.LoginName;
            bool previousBound = OnlineClientPrefs.AccountBound;
            var transport = new LoopbackTransport();
            using var session = new ClientSession(transport, "测试删除");
            LobbyRequest sent = null;
            transport.RegisterSession("fixture", _ => { });
            transport.OnSessionMessage((_, message) =>
            {
                if (NetEnvelope.TryUnwrap(message, out var type, out var payload)
                    && type == NetEnvelope.Types.LobbyRequest)
                    sent = LobbySerializer.DeserializeRequest(payload);
            });
            transport.Start();
            void Reply(LobbyResponse response) => Call(session, "OnMessage", "fixture",
                NetEnvelope.Wrap(NetEnvelope.Types.LobbyResponse, LobbySerializer.Serialize(response)));

            var b = Make(out var host);
            try
            {
                Assert.IsTrue(CloudDeckCache.WriteRaw(name, json));
                Assert.IsTrue(DeckListLoader.Save(deck, local));
                OnlineClientPrefs.SaveAccount("fixture-token", true, "fixture");
                OnlineClientContext.SetSession(session);

                Call(b, "LoadDeckFromFile", cloud);
                Assert.AreEqual(cloud, (string)Fld(b, "_loadedDeckPath"));
                Call(b, "OnDeleteDeck");
                var modal = (Control)Fld(b, "_deckModal");
                Assert.IsNull(sent, "没确认前不能发送云端删除");
                Assert.IsNotNull(FindButton(modal, "取消"));
                FindButton(modal, "确认").EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsNull(sent, "连接尚未完成身份确认时不能发送删除");
                Reply(new LobbyResponse
                {
                    Ok = true, RequestId = "fixture-hello", SessionId = "fixture",
                    Account = new Script.Net.Account.AccountView { HasPassword = true, LoginName = "fixture" },
                    AuthToken = "renewed-fixture-token"
                });
                Assert.IsNotNull(sent);
                Assert.AreEqual(LobbyRequestKind.DeleteDeck, sent.Kind);
                Assert.AreEqual(name, sent.DeckName);
                Assert.IsTrue(Godot.FileAccess.FileExists(cloud), "等到服务器确认才改镜像");

                Reply(new LobbyResponse { Ok = true, RequestId = "other-request" });
                Assert.IsTrue(Godot.FileAccess.FileExists(cloud), "不能把其他请求的成功当成删除成功");
                Reply(new LobbyResponse { RequestId = sent.RequestId, ErrorCode = LobbyErrorCode.StorageUnavailable });
                Assert.IsTrue(Godot.FileAccess.FileExists(cloud), "服务端拒绝时必须保留镜像");
                Assert.IsTrue(Godot.FileAccess.FileExists(local));

                Call(b, "OnDeleteDeck");
                FindButton((Control)Fld(b, "_deckModal"), "确认").EmitSignal(BaseButton.SignalName.Pressed);
                Reply(new LobbyResponse { Ok = true, RequestId = sent.RequestId });
                Assert.IsFalse(Godot.FileAccess.FileExists(cloud), "服务器确认后移除云端镜像");
                Assert.IsTrue(Godot.FileAccess.FileExists(local), "同名本地文件不应删除");
                Assert.IsNull(Fld(b, "_loadedDeckPath"));
            }
            finally
            {
                OnlineClientContext.SetSession(previousSession);
                OnlineClientPrefs.ClearAuthToken();
                if (!string.IsNullOrEmpty(previousToken))
                    OnlineClientPrefs.SaveAccount(previousToken, previousBound, previousName);
                if (Godot.FileAccess.FileExists(cloud)) DirAccess.RemoveAbsolute(cloud);
                if (Godot.FileAccess.FileExists(local)) DirAccess.RemoveAbsolute(local);
                DeckCatalog.InvalidateFacets();
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }

        public void TestFilterDropdownsShareThirdRow()
        {
            var b = Make(out var host);
            try
            {
                Call(b, "EnsureIndexForStructured");
                var box = (VBoxContainer)Fld(b, "_filterBox");
                var row = box.GetChild<HBoxContainer>(2);
                string[] labels = { "领域", "颜色", "组织", "卡包" };
                string[] optionFields = { "_fDomainOption", "_fColorOption", "_fOrgOption", "_fPackOption" };
                float inputHeight = ((LineEdit)Fld(b, "_fSubCatBox")).CustomMinimumSize.Y;
                int spacing = row.GetThemeConstant("separation");
                Assert.AreEqual(labels.Length, row.GetChildCount());
                for (int g = 0; g < labels.Length; g++)
                {
                    var group = row.GetChild<HBoxContainer>(g);
                    var option = group.GetChild<OptionButton>(1);
                    Assert.AreEqual(labels[g], group.GetChild<Label>(0).Text);
                    Assert.IsTrue(ReferenceEquals(option, Fld(b, optionFields[g])),
                        $"第 {g} 组的下拉框应是 {optionFields[g]}");
                    Assert.AreEqual(Control.SizeFlags.ExpandFill, group.SizeFlagsHorizontal);
                    Assert.AreEqual(spacing, group.GetThemeConstant("separation"));
                    Assert.AreEqual(0f, group.GetChild<Label>(0).CustomMinimumSize.X, "标签保留自然宽度");
                    Assert.AreEqual(inputHeight, option.CustomMinimumSize.Y, "下拉与输入框高度应一致");
                }
                for (int i = 0; i < 2; i++)
                {
                    var upperRow = box.GetChild<HBoxContainer>(i);
                    Assert.AreEqual(spacing, upperRow.GetThemeConstant("separation"));
                    foreach (var child in upperRow.GetChildren())
                        Assert.AreEqual(spacing, ((HBoxContainer)child).GetThemeConstant("separation"));
                }
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(host) && b.GetParent() == host) host.RemoveChild(b);
                b.QueueFree();
            }
        }
    }
}
