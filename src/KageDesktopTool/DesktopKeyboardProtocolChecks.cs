using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Kage.Desktop;

// 定向 adapter 只证明按键责任协议，真实按键由独立 Windows 夹具观察。
internal static class DesktopKeyboardProtocolChecks
{
    internal static async Task VerifyAsync(Action<string> record)
    {
        var target = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "键盘协议目标", () => Task.FromResult(new Point(20, 30)), () => new Point(20, 30));
        var adapter = new RecordingKeys();
        IDesktopCheckGestures input = new DesktopCheckGestures(adapter, _ => { });
        await input.KeyAsync(target, 0x73, 0x12);
        Check(adapter.Events.SequenceEqual(["18↓", "115↓", "115↑", "18↑"]) && !input.HasPendingInput,
            "Alt+F4 正序取得责任、逆序释放全部按键");
        await input.RestoreAsync(); await input.RestoreAsync();
        Check(adapter.Events.Count == 4, "组合键成功后重复恢复不重放");

        adapter = new RecordingKeys(); input = new DesktopCheckGestures(adapter, _ => { });
        var error = await Failure(() => input.HoldKeysAsync(target, [0x11, 0x10], () => throw new IOException("修饰键场景故障")));
        Check(error.Message.Contains("修饰键场景故障") && adapter.Down.Count == 0 && !input.HasPendingInput,
            "修饰键持有回调异常局部松开且保留主因");

        foreach (var afterSend in new[] { false, true })
        {
            adapter = new RecordingKeys { FailDownKey = 0x10, FailAfterSend = afterSend };
            input = new DesktopCheckGestures(adapter, _ => { });
            error = await Failure(() => input.KeyAsync(target, 0x41, 0x11, 0x10));
            Check(error.Message.Contains("部分发送故障") && adapter.Down.Count == 0 && !input.HasPendingInput
                && adapter.Events.SequenceEqual(["17↓", "16↓", "16↑", "17↑"]),
                $"部分修饰键发送{(afterSend ? "后" : "前")}异常仍清理不确定责任，未发送主键且未重放");
        }

        adapter = new RecordingKeys { FailReleaseKey = 0x41 };
        input = new DesktopCheckGestures(adapter, _ => throw new IOException("诊断故障"));
        error = await Failure(() => input.HoldKeysAsync(target, [0x11, 0x10, 0x41], () => throw new IOException("场景主因")));
        Check(error.ToString().Contains("场景主因") && error.ToString().Contains("释放故障") && error.ToString().Contains("诊断故障")
            && adapter.Down.SetEquals([0x41]) && input.HasPendingInput && adapter.Events.TakeLast(3).SequenceEqual(["65↑", "16↑", "17↑"]),
            "单键释放失败仍释放其余修饰键，聚合场景、清理与诊断错误");
        var eventCount = adapter.Events.Count; var moves = adapter.Moves;
        await Failure(() => input.KeyAsync(target, 0x42));
        Check(adapter.Events.Count == eventCount && adapter.Moves == moves, "待清理按键责任阻止新增手势");
        adapter.FailReleaseKey = 0; await input.RestoreAsync(); await input.RestoreAsync();
        Check(adapter.Down.Count == 0 && !input.HasPendingInput && adapter.Events.Count == eventCount + 1,
            "会话只重试未完成按键责任，成功后恢复幂等");

        adapter = new RecordingKeys(); adapter.Down.Add(0x12);
        input = new DesktopCheckGestures(adapter, _ => { });
        await Failure(() => input.KeyAsync(target, 0x73, 0x12));
        Check(adapter.Down.SetEquals([0x12]) && adapter.Events.Count == 0 && adapter.Moves == 0,
            "外部 Alt 已按住时拒绝移动、发送或代为释放");

        adapter = new RecordingKeys(); input = new DesktopCheckGestures(adapter, _ => { });
        var focused = false;
        var focusTarget = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "键盘焦点目标",
            () => Task.FromResult(new Point(20, 30)), () => new Point(20, 30),
            () => { if (!focused) throw new IOException("旧目标已失去焦点"); });
        await Failure(() => input.KeyAsync(focusTarget, 0x73, 0x12));
        Check(adapter.Moves == 0 && adapter.Events.Count == 0, "旧窗口失去活动焦点时拒绝准备和按键");
        focused = true; adapter.OnMove = () => focused = false;
        await Failure(() => input.KeyAsync(focusTarget, 0x73, 0x12));
        Check(adapter.Moves == 1 && adapter.Events.Count == 0, "准备后焦点变化在实际发送前拒绝，不关闭替代窗口");

        adapter = new RecordingKeys { FailReleaseKey = 0x12 };
        using (var session = new DesktopCheckSession("keyboard-protocol", adapter, _ => { }))
        {
            await Failure(() => session.Input.KeyAsync(target, 0x41, 0x12));
            var sceneObservedReleased = false;
            session.Defer(() => sceneObservedReleased = adapter.Down.Count == 0);
            adapter.FailReleaseKey = 0;
            await session.RestoreAsync();
            Check(sceneObservedReleased && !session.Input.HasPendingInput, "会话优先完成按键清理，再恢复场景资源");
        }

        void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); record(message); }
    }

    private static async Task<Exception> Failure(Func<Task> action)
    { try { await action(); } catch (Exception error) { return error; } throw new InvalidOperationException("预期失败但手势成功。"); }

    private sealed class RecordingKeys : IDesktopInputAdapter
    {
        internal readonly HashSet<int> Down = [];
        internal readonly List<string> Events = [];
        internal int FailDownKey, FailReleaseKey, Moves;
        internal bool FailAfterSend;
        internal Action? OnMove;
        public bool IsDown(DesktopInputCode code) => Down.Contains(code.VirtualKey);
        public void Move(Point point) { Moves++; OnMove?.Invoke(); }
        public void Send(DesktopInputCode code, bool down)
        {
            Events.Add(code.VirtualKey + (down ? "↓" : "↑"));
            if (!down && code.VirtualKey == FailReleaseKey) throw new IOException("指定释放故障");
            if (down && code.VirtualKey == FailDownKey && !FailAfterSend) throw new IOException("指定部分发送故障");
            if (down) Down.Add(code.VirtualKey); else Down.Remove(code.VirtualKey);
            if (down && code.VirtualKey == FailDownKey) throw new IOException("指定部分发送故障");
        }
        public Task PauseAsync(int milliseconds) => Task.CompletedTask;
    }
}
