using System;
using System.Collections.Generic;
using Godot;

// 当前 Web Mono 模板会给没有覆盖帧方法的 C# 节点也注册两种回调。
// 等待引擎自动注册完成后再关闭空回调。只关不启，不改变节点自行选择的处理状态。
internal sealed class WebNodeProcessing
{
    private readonly Dictionary<Type, (bool Idle, bool Physics)> _empty = new();
    private readonly List<Node> _pending = new();

    internal static void Install(Node owner)
    {
        var tree = owner.GetTree();
        var filter = new WebNodeProcessing();
        tree.NodeAdded += filter.Enqueue;
        tree.ProcessFrame += filter.Flush;
        owner.TreeExiting += () =>
        {
            tree.NodeAdded -= filter.Enqueue;
            tree.ProcessFrame -= filter.Flush;
        };
    }

    private void Enqueue(Node node)
    {
        if (node.GetType().Assembly == typeof(WebNodeProcessing).Assembly)
            _pending.Add(node);
    }

    private void Flush()
    {
        foreach (var node in _pending)
            if (GodotObject.IsInstanceValid(node) && node.IsInsideTree() && node.IsNodeReady())
                Apply(node);
        _pending.Clear();
    }

    internal void Apply(Node node)
    {
        var type = node.GetType();
        if (type.Assembly != typeof(WebNodeProcessing).Assembly) return;
        if (!_empty.TryGetValue(type, out var empty))
        {
            // 自定义 _Notification 也能接收帧通知，保留其处理开关。
            if (type.GetMethod(nameof(GodotObject._Notification), new[] { typeof(int) })?.DeclaringType == typeof(GodotObject))
            {
                var args = new[] { typeof(double) };
                empty = (type.GetMethod(nameof(Node._Process), args)?.DeclaringType == typeof(Node),
                    type.GetMethod(nameof(Node._PhysicsProcess), args)?.DeclaringType == typeof(Node));
            }
            _empty.Add(type, empty);
        }
        if (empty.Idle && node.IsProcessing()) node.SetProcess(false);
        if (empty.Physics && node.IsPhysicsProcessing()) node.SetPhysicsProcess(false);
    }
}
