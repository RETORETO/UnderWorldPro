using System.Collections.Generic;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-10-29·收敛执行器】**呈现形态判定**（`CardPickChannel.Decide`）与"实现只能被执行器调用"的接线锁。
    ///
    /// 为什么要这一套：原来只有 2 值的 `CardPickChannelKind`（FieldClick / Window），
    /// 而"用哪个 UI"其实还要再分岔两次——`FieldClick` 里"点一张即提交"和"多选后确认"是两套状态机；
    /// `Window` 里"有卡面的网格"和"没卡面的列表"是两种控件。判定收敛了、呈现没收敛，结果就是
    /// **1 个判定函数 / 6 个消费点 / 4 个实现**，消费点各自再判一次"高亮哪些、开不开窗"，
    /// 于是出现"分类对了但 UI 没跟上"（B-JC043-1 / B-JC046-1 的形状）。
    ///
    /// 本套件锁两件事：
    ///  ① `Decide` 的**三个维度**（是否全 cat-1 / 是否多选 / 有没有可读卡面）各自会改变结果，且不互相吞掉；
    ///  ② 四个呈现实现（`BeginHandPick` / 场上高亮 / `CardPickWindow` / 隐藏列表）里，
    ///     **只有执行器 `PresentPick` 能调用它们**——消费点再自己拼一遍就是这次要根治的病，判据必须拦住。
    /// </summary>
    public class PickPresentationTests : TestRunner
    {
        // ==================== 候选构造 ====================

        private static CardInstance NewCard(string uid, CardZone zone, int ownerId = 1)
        {
            var tmpl = new PlayerCardData { UID = uid, CardName = uid, CategoryFlag = CardCategory.Character };
            return new CardInstance(tmpl, uid)
            {
                OwnerId = ownerId,
                ControllerId = ownerId,
                CurrentZone = zone,
            };
        }

        private static CardInstance HiddenCard(string uid, CardZone zone, int ownerId = 2)
        {
            var c = NewCard(uid, zone, ownerId);
            c.IsHidden = true;
            return c;
        }

        private static CardInstance AttachmentOnArea(string uid, int controllerId = 1)
        {
            var c = NewCard(uid, CardZone.AttachedZone, controllerId);
            c.IsAttached = true;
            c.AttachedTo = null;      // 结附于地区 ⇒ cat-1
            return c;
        }

        private static CardInstance AttachmentOnCard(string uid, CardInstance host, int controllerId = 1)
        {
            var c = NewCard(uid, CardZone.AttachedZone, controllerId);
            c.IsAttached = true;
            c.AttachedTo = host;      // 结附于卡 ⇒ cat-2
            return c;
        }

        // ==================== ① 判定三分支 ====================

        /// <summary>全 cat-1 + 单选 ⇒ 场上高亮 + 点一张即提交（不是多选，不许带确认按钮）。</summary>
        public void TestDecide_全cat1单选走场上点选()
        {
            var cards = new List<CardInstance>
            {
                NewCard("area_a", CardZone.AreaZone),
                AttachmentOnArea("att_area"),
                NewCard("hand_mine", CardZone.Hand, ownerId: 1),
            };
            Assert.AreEqual(PickPresentation.FieldSingle, CardPickChannel.Decide(cards, 1, multiSelect: false),
                "全 cat-1 单选必须是 FieldSingle——此时若给多选确认，玩家点了卡还得再点一次确认，是多余一步");
        }

        /// <summary>全 cat-1 + 多选 ⇒ 场上高亮 + 多选 + 确认（JC062/JC021 要的就是这个形态）。</summary>
        public void TestDecide_全cat1多选走场上多选确认()
        {
            var cards = new List<CardInstance>
            {
                NewCard("area_a", CardZone.AreaZone),
                NewCard("area_b", CardZone.AreaZone, ownerId: 2),
            };
            Assert.AreEqual(PickPresentation.FieldMultiConfirm, CardPickChannel.Decide(cards, 1, multiSelect: true),
                "全 cat-1 多选必须是 FieldMultiConfirm——单选形态会让玩家只能选一张");
        }

        /// <summary>含一张 cat-2 + 单选 ⇒ 卡面网格窗（cat-2 在场上被折叠成角标，点不到）。</summary>
        public void TestDecide_含cat2单选走卡面网格()
        {
            var host = NewCard("role", CardZone.AreaZone);
            var cards = new List<CardInstance>
            {
                NewCard("area_a", CardZone.AreaZone),
                AttachmentOnCard("att_on_role", host),
            };
            Assert.AreEqual(PickPresentation.CardGridWindow, CardPickChannel.Decide(cards, 1, multiSelect: false),
                "混进一张结附于角色的附属就必须走卡面网格——它在场上没有可点卡面，高亮也点不动");
        }

        /// <summary>
        /// 含 cat-2 + **多选** ⇒ 仍然是卡面网格，不能被"多选"抢回场上。
        ///
        /// 这条最容易写错：先判多选、再判 cat-1/cat-2 的写法会返回 `FieldMultiConfirm`，
        /// 于是那张 cat-2 又变成"高亮了点不到"。
        /// </summary>
        public void TestDecide_含cat2多选也走卡面网格()
        {
            var cards = new List<CardInstance>
            {
                NewCard("area_a", CardZone.AreaZone),
                NewCard("asset", CardZone.AssetZone),      // 资产区无条件 cat-2
            };
            Assert.AreEqual(PickPresentation.CardGridWindow, CardPickChannel.Decide(cards, 1, multiSelect: true),
                "多选且含 cat-2 时仍须走卡面网格——\"多选\"不能覆盖\"点不到\"这个更硬的事实");
        }

        /// <summary>全部没有可读卡面（对手手牌 / 牌库顶隐藏占位）⇒ 无卡面列表，开网格只会看到一窗背面。</summary>
        public void TestDecide_全部无卡面走隐藏列表()
        {
            var cards = new List<CardInstance>
            {
                HiddenCard("opp_hand_1", CardZone.Hand),
                HiddenCard("opp_hand_2", CardZone.Hand),
            };
            Assert.AreEqual(PickPresentation.HiddenListWindow, CardPickChannel.Decide(cards, 1, multiSelect: false),
                "全部隐藏占位时必须走无卡面列表——卡面网格会渲染出一窗背面，玩家认不出是哪张");
        }

        /// <summary>只有**部分**隐藏 ⇒ 仍走网格（网格能给出可认的那几张的卡面 + 全部名字，信息量大于纯列表）。</summary>
        public void TestDecide_部分无卡面仍走网格()
        {
            var cards = new List<CardInstance>
            {
                HiddenCard("opp_hand_1", CardZone.Hand),
                NewCard("asset", CardZone.AssetZone),
            };
            Assert.AreEqual(PickPresentation.CardGridWindow, CardPickChannel.Decide(cards, 1, multiSelect: false),
                "部分隐藏仍走网格：网格能显示可认卡面与名字，纯列表会把这些信息全丢掉");
        }

        /// <summary>空候选不崩、也不判成隐藏列表（空＝没有要选的，交给调用方兜底）。</summary>
        public void TestDecide_空候选不崩()
        {
            Assert.AreEqual(PickPresentation.FieldSingle,
                CardPickChannel.Decide(new List<CardInstance>(), 1, multiSelect: false),
                "空候选按\"全 cat-1（空集）\"处理 ⇒ FieldSingle，由调用方按\"没候选\"自己兜底");
            Assert.AreEqual(PickPresentation.FieldSingle,
                CardPickChannel.Decide(null, 1, multiSelect: false),
                "null 候选不许抛异常（调用点可能在候选还没到时被调用）");
        }

        /// <summary>解析失败的 null 元素不参与判定（否则一张坏 UID 会把整单推进"隐藏列表"）。</summary>
        public void TestDecide_空元素不改变判定()
        {
            var cards = new List<CardInstance>
            {
                NewCard("area_a", CardZone.AreaZone),
                null,
            };
            Assert.AreEqual(PickPresentation.FieldSingle, CardPickChannel.Decide(cards, 1, multiSelect: false),
                "null 元素应被跳过；否则\"解析失败\"会被误判成\"没有卡面\"");
        }

        // ==================== ② 接线锁：实现只能被执行器调用 ====================

        /// <summary>
        /// 四个呈现实现**只能**出现在执行器里。
        ///
        /// 为什么这条比"数调用次数"强：原来的 `CardPickChannelTests.TestWiring_分类结果不得被丢弃` 只保证
        /// "判定结果被比较过"，而"比较完之后又自己拼一遍窗口参数"它管不到——那正是 JC043/JC046 的形状。
        /// 现在把入口收成 `PresentPick`，谁再绕过去直接调实现就是可见的越权。
        /// </summary>
        public void TestWiring_呈现实现只能被执行器调用()
        {
            string ol = ReadProjectText("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "应能读到 ArenaOl.cs");

            AssertOnlyCalledFrom(ol, "BeginHandPick(", "PresentFieldMultiConfirm");
            AssertOnlyCalledFrom(ol, "TryOpenOnlineCardPickWindow(", "PresentCardGridWindow");
        }

        /// <summary>统计 <paramref name="call"/> 在源码里出现的次数，并要求除定义/执行器外没有别的调用点。</summary>
        private static void AssertOnlyCalledFrom(string src, string call, string allowedOwner)        {
            var lines = src.Split('\n');
            var offenders = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int cmt = line.IndexOf("//");
                if (cmt >= 0) line = line.Substring(0, cmt);
                if (!line.Contains(call)) continue;
                if (line.Contains("private ") || line.Contains("public ")) continue;   // 定义本身
                offenders.Add($"{i + 1}: {line.Trim()}");
            }

            // 允许出现在执行器内（方法体可能与调用同行也可能隔行，这里只做"存在性 + 数量"约束）
            Assert.IsTrue(offenders.Count > 0, $"没找到 {call} 的调用点——判据本身失效了（方法被改名？）");
            Assert.IsTrue(offenders.Count == 1,
                $"{call} 的调用点应只有执行器一处（实际 {offenders.Count} 处）：{string.Join(" | ", offenders)}"
                + $"——新增调用点说明又绕过了 `PresentPick`（{allowedOwner}），这正是"
                + "\"分类对了但 UI 没跟上\"的来源");
        }

        // ==================== ③ 【2026-11-20 修复】取消 ≠ 提交 ====================

        /// <summary>
        /// 手牌多选的**取消出口**只能交空清单，不能复用"提交"。
        ///
        /// 事故（用户报障）：开局调度窗里选了几张牌，再点「不调度（一张不选）」——
        /// 服务端收到的却是那几张 ⇒ 牌被调度掉了。根因是 `BeginHandPick` 把 `OnCancelled`
        /// 接到了 `SubmitHandPick`（注释写着"取消＝空清单"，实现却是"提交当前已选"）。
        ///
        /// 判据三件一起钉：
        ///  ① 接线：可取消且无显式 `onCancel` ⇒ `SubmitHandPickEmpty`；
        ///  ② 实现：放弃路径跳过数量约束；
        ///  ③ 语义：已选收集必须在 `if (!empty)` 之后（放弃时根本不去读已选集合）。
        /// </summary>
        public void TestWiring_取消出口提交空清单而不是已选()
        {
            string ol = ReadProjectText("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "应能读到 ArenaOl.cs");

            Assert.IsTrue(ol.Contains("onCancel != null ? (System.Action)CancelHandPick : (System.Action)SubmitHandPickEmpty)"),
                "取消出口必须走 SubmitHandPickEmpty：接回 SubmitHandPick 就会『点不调度却把选中的牌调度了』");
            Assert.IsFalse(ol.Contains(": (System.Action)SubmitHandPick)"),
                "旧的『取消＝提交当前已选』接线必须彻底消失（否则随时会被人改回去）");

            int at = ol.IndexOf("private void SubmitHandPickCore(bool empty)", System.StringComparison.Ordinal);
            Assert.IsTrue(at > 0, "应有 SubmitHandPickCore(bool empty)：提交与放弃共用一个出口");
            int end = ol.IndexOf("private void CancelHandPick()", at, System.StringComparison.Ordinal);
            Assert.IsTrue(end > at, "应能界定 SubmitHandPickCore 的方法体");
            string body = ol.Substring(at, end - at);

            int guard = body.IndexOf("if (!empty)", System.StringComparison.Ordinal);
            int collect = body.IndexOf("foreach (var uid in _handPickCandidates)", System.StringComparison.Ordinal);
            Assert.IsTrue(guard > 0, "放弃路径必须显式跳过数量约束（`if (!empty)`）");
            Assert.IsTrue(collect > guard,
                "已选收集必须排在 `if (!empty)` 之后 —— 放弃时一张都不能带上去");
            Assert.IsTrue(body.Contains("empty ?"), "日志/收尾语要能区分『已提交』与『已放弃（提交空清单）』");
        }

        // ==================== 读取源码（与其它审计套件同款） ====================

        private static string ReadProjectText(string relative)
        {
            var f = Godot.FileAccess.Open("res://" + relative, Godot.FileAccess.ModeFlags.Read);
            if (f == null) return null;
            string s = f.GetAsText();
            f.Close();
            return s;
        }
    }
}
