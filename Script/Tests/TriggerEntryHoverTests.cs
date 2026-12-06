using Godot;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-07·G6】触发排序窗条目悬浮预览的**接线契约**。
    ///
    /// 背景：排序窗里的触发条目是"小卡图 + 名称 + 效果文本"，过去悬停没有任何反馈；
    /// 用户口径是"有卡图却看不了整张卡面"的窗要补齐一致性。
    ///
    /// ## 为什么只能做源码契约
    /// 排序窗是独立 `Window`，headless 无法真的把鼠标移进去；而 `CardPreviewBus` 未接管时
    /// `RequestHover` 是**静默无副作用**的（`Overlay == null` 直接 return）⇒ 行为断言会假绿。
    /// 所以这里钉三件容易做错、且做错就肉眼可见的事：
    ///  ① 条目必须真的接上 `MouseEntered/MouseExited`（否则悬停毫无反应）；
    ///  ② 浮层必须挂在**窗内**（`WindowOverlayName`）—— 挂主视口会被 Window 永久盖住，等于没做；
    ///  ③ **不得**在条目上 `AcceptEvent`/`SetInputAsHandled`：双击入堆叠与拖拽由
    ///     `OnlineTriggerOrderWindow._Input` 的几何命中驱动，条目一旦吞事件，整条交互链就废了。
    /// </summary>
    public class TriggerEntryHoverTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        public void TestTriggerHover_悬停必须由几何命中驱动()
        {
            string entry = Read("Script/UI/TriggerEntryUI.cs");
            Assert.IsFalse(string.IsNullOrEmpty(entry), "必须能读到 TriggerEntryUI.cs");
            string win = Read("Script/UI/OnlineTriggerOrderWindow.cs");
            Assert.IsFalse(string.IsNullOrEmpty(win), "必须能读到 OnlineTriggerOrderWindow.cs");

            // 🔴 曾经用 `MouseEntered` 接线，真机完全看不到浮层：条目里铺满 `CardArt`（TextureRect 默认
            // `MouseFilter=Stop`），而 `mouse_entered` 只在"可见区域未被其它控件遮挡"时触发
            // ⇒ 悬停在卡图上（最自然的位置）父控件收不到信号。
            Assert.IsFalse(entry.Contains("MouseEntered +="),
                "条目不得再靠 `MouseEntered` 驱动预览（被 CardArt 遮挡 ⇒ 真机不触发）");
            Assert.IsTrue(entry.Contains("public void ShowPreview()"),
                "条目必须暴露 `ShowPreview()` 供窗口的几何命中调用");
            Assert.IsTrue(entry.Contains("CardPreviewBus.RequestHover(this, SourceTemplate"),
                "悬停必须走模板直连预览（条目没有 `CardInstance`）");
            Assert.IsTrue(entry.Contains("CardPreviewBus.EndHover(this)"),
                "移开/离开树时必须关掉浮层（同一 owner 才能关掉自己弹的那份）");

            // 模板为空必须**静默跳过**，不能抛异常把排序窗带崩
            int show = entry.IndexOf("public void ShowPreview()", System.StringComparison.Ordinal);
            Assert.IsTrue(show >= 0, "必须存在 ShowPreview");
            int next = entry.IndexOf("\n        }", show + 10, System.StringComparison.Ordinal);   // 方法体结束（8 空格 + }）
            string body = next > show ? entry.Substring(show, next - show) : entry.Substring(show);
            Assert.IsTrue(body.Contains("if (SourceTemplate == null) return;"),
                "无模板（来源卡已离场）必须提前返回 —— 否则每次悬停都抛 NullReference");

            // 窗口侧：每帧几何命中 + 切换时先关旧的再开新的
            // 🔴 先剔整行注释：`// TickEntryHover();` 同样包含这个子串，反向验证会假绿。
            string winCode = StripCommentLines(win);
            Assert.IsTrue(winCode.Contains("TickEntryHover();"),
                "窗口 `_Process` 必须每帧驱动 `TickEntryHover()`");
            Assert.IsTrue(winCode.Contains("_root.PickEntryAt(GetViewport().GetMousePosition())"),
                "悬停判定必须与双击入堆叠共用 `PickEntryAt` 同一个命中源");
            Assert.IsTrue(winCode.Contains("_hoverEntry?.HidePreview()") && winCode.Contains("_hoverEntry?.ShowPreview()"),
                "换条目时必须先关旧浮层再开新的（否则两张浮层叠加）");
        }

        /// <summary>
        /// `SourceTemplate` 曾经只从 `PlayerTemplate` 取 ⇒ 秘社/地区来源的触发永远拿到 null，
        /// 悬停被"无模板"静默跳过 —— 真机表现就是"整卡浮层完全没有"。
        /// 本作的触发大多来自秘社卡，所以这条必须钉住。
        /// </summary>
        public void TestTriggerHover_秘社与地区来源也必须给模板()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");
            Assert.IsTrue(ol.Contains("ResolvePreviewTemplateByUid(uid)"),
                "排序窗条目必须用「任意卡种」模板解析（不能只取 PlayerTemplate）");

            int at = ol.IndexOf("private Script.Data.Cards.BaseCardData ResolvePreviewTemplateByUid",
                System.StringComparison.Ordinal);
            Assert.IsTrue(at >= 0, "必须存在 ResolvePreviewTemplateByUid，且返回 BaseCardData");
            int next = ol.IndexOf("\n        private ", at + 10, System.StringComparison.Ordinal);
            // 🔴 必须剔注释：紧接着的 `ResolveSourceArtPathByUid` 文档注释里也写着 `CouncilTemplate.CardImagePath`
            // —— 不剔的话，把代码删掉仍然是绿的（反向验证时实测踩到）。
            string body = StripCommentLines(next > at ? ol.Substring(at, next - at) : ol.Substring(at));
            Assert.IsTrue(body.Contains("CouncilTemplate"), "秘社卡来源必须能解析出模板（否则预览被静默跳过）");
            Assert.IsTrue(body.Contains("AreaTemplate"), "地区卡来源必须能解析出模板（地区卡不在 ZoneManager 桶里）");
        }

        /// <summary>剔除整行注释（`//` 开头），避免"把代码注释掉"骗过源码契约。</summary>
        private static string StripCommentLines(string src)
        {
            var sb = new System.Text.StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        public void TestTriggerHover_浮层必须挂在窗内()
        {
            string win = Read("Script/UI/OnlineTriggerOrderWindow.cs");
            Assert.IsFalse(string.IsNullOrEmpty(win), "必须能读到 OnlineTriggerOrderWindow.cs");

            Assert.IsTrue(win.Contains("Name = CardPreviewBus.WindowOverlayName"),
                "排序窗必须自带窗内浮层：`Window` 永远画在 Control 之上，"
                + "回落主视口那份浮层会被窗口整个盖住（坐标也偏出窗口）");
            Assert.IsTrue(win.Contains("PreviewScale = 0.8f"),
                "窗内浮层必须缩放（原尺寸 260×364 会顶到窗口边界）");
        }

        public void TestTriggerHover_不得吞掉双击与拖拽()
        {
            string entry = Read("Script/UI/TriggerEntryUI.cs");
            Assert.IsFalse(entry.Contains("override void _GuiInput"),
                "条目不得实现 `_GuiInput`：双击入堆叠/拖拽由窗口 `_Input` 的几何命中驱动，"
                + "条目接管 `_GuiInput` 并 AcceptEvent 会把双击整条吞掉");
            Assert.IsFalse(entry.Contains("AcceptEvent()") || entry.Contains("SetInputAsHandled"),
                "条目不得对输入做 handled 标记（同上）");

            string win = Read("Script/UI/OnlineTriggerOrderWindow.cs");
            Assert.IsTrue(win.Contains("mb.DoubleClick") && win.Contains("PickEntryAt(globalMouse)"),
                "窗口必须保留「双击命中条目 → 入堆叠」这条链路（G6 不得改动它）");
        }
    }
}
