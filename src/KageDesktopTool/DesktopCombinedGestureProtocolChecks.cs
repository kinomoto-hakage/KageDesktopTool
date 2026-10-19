using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Kage.Desktop;

// 仅证明跨输入与会话恢复协议；真实系统状态由独立 Windows 入口观察。
internal static class DesktopCombinedGestureProtocolChecks
{
    internal static async Task VerifyAsync(Action<string> record)
    {
        var adapter = new RecordingInput();
        var target = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "联合恢复协议目标",
            () => Task.FromResult(new Point(20, 30)), () => new Point(20, 30));
        using var session = new DesktopCheckSession("combined-protocol", adapter, _ => { });
        var restored = false;
        session.Defer(() => restored = true);
        await session.Input.HoldPointerAsync(target, async _ =>
        {
            await Failure(session.RestoreAsync);
            Check(!restored && adapter.IsDown(DesktopInputCode.LeftButton),
                "活动持有内拒绝会话恢复，不关闭目标或提前消耗场景恢复栈");
        });
        await session.Input.KeyAsync(target, 0x75, 0x11, 0x10);
        await session.RestoreAsync();
        Check(restored && adapter.Down.Count == 0, "活动恢复拒绝后仍可按序执行键盘并完整恢复");

        adapter = new RecordingInput { FailedRelease = new(0x11) };
        using var interrupted = new DesktopCheckSession("combined-interrupted-protocol", adapter,
            _ => throw new IOException("联合诊断故障"));
        var failure = await Failure(() => interrupted.Input.HoldKeysAsync(target, [0x11, 0x10],
            () => throw new IOException("联合场景中断")));
        Check(failure.ToString().Contains("联合场景中断") && failure.ToString().Contains("联合释放故障")
            && failure.ToString().Contains("联合诊断故障") && adapter.Down.SetEquals([new DesktopInputCode(0x11)]),
            "联合中断保留场景、单项释放与诊断错误，其他输入局部释放");
        var sent = adapter.Sends;
        await Failure(() => interrupted.Input.ClickAsync(target));
        await Failure(() => interrupted.Input.KeyAsync(target, 0x75));
        Check(sent == adapter.Sends, "跨键盘与指针的新动作均不能越过待清理责任");
        var allRestored = 0;
        interrupted.Defer(() => { allRestored++; throw new IOException("资源恢复甲"); });
        interrupted.Defer(() => { allRestored++; throw new IOException("资源恢复乙"); });
        failure = await Failure(interrupted.RestoreAsync);
        Check(allRestored == 2 && failure.ToString().Contains("联合释放故障")
            && failure.ToString().Contains("资源恢复甲") && failure.ToString().Contains("资源恢复乙")
            && interrupted.Input.HasPendingInput, "真实释放故障不阻断其余全部恢复，恢复错误完整聚合");
        adapter.FailedRelease = null;
        await interrupted.RestoreAsync();
        sent = adapter.Sends;
        await interrupted.RestoreAsync();
        await Failure(() => interrupted.Input.ClickAsync(target));
        Check(allRestored == 2 && adapter.Sends == sent && adapter.Down.Count == 0 && !interrupted.Input.HasPendingInput,
            "后续恢复只重试未完成输入，成功责任与资源均不重放，结束会话拒绝新动作");

        void Check(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); record(message); }
    }

    private static async Task<Exception> Failure(Func<Task> action)
    { try { await action(); } catch (Exception error) { return error; } throw new InvalidOperationException("预期失败但手势成功。"); }

    private sealed class RecordingInput : IDesktopInputAdapter
    {
        internal readonly HashSet<DesktopInputCode> Down = [];
        internal DesktopInputCode? FailedRelease;
        internal int Sends;
        public bool IsDown(DesktopInputCode code) => Down.Contains(code);
        public void Move(Point point) { }
        public void Send(DesktopInputCode code, bool down)
        {
            Sends++;
            if (!down && code == FailedRelease) throw new IOException("联合释放故障");
            if (down) Down.Add(code); else Down.Remove(code);
        }
        public Task PauseAsync(int milliseconds) => Task.CompletedTask;
    }
}
