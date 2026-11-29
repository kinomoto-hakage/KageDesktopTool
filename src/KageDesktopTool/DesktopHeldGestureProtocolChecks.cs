using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Kage.Desktop;

// 此入口只观察批准的输入协议，不能替代 Windows 键鼠及捕获结果。
internal static class DesktopHeldGestureProtocolChecks
{
    internal static int Run()
    {
        var log = Path.Combine(DesktopCheckSession.EvidenceFor("desktop-held-gestures-protocol"), "持有协议.txt");
        File.WriteAllText(log, "记录 adapter 只证明持有协议。\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; var exit = 1;
        app.Startup += async (_, _) =>
        {
            try { await VerifyAsync(message => File.AppendAllText(log, "通过：" + message + "\n")); exit = 0; }
            catch (Exception error) { Console.Error.WriteLine(error); File.AppendAllText(log, "失败：" + error + "\n"); }
            finally { app.Shutdown(); }
        };
        app.Run(); return exit;
    }

    private static async Task VerifyAsync(Action<string> passed)
    {
        var adapter = new RecordingInput();
        IDesktopCheckGestures input = new DesktopCheckGestures(adapter, _ => { });
        var target = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "持有协议目标",
            () => Task.FromResult(new Point(20, 30)), () => new Point(20, 30));
        await input.HoldPointerAsync(target, async hold =>
        {
            adapter.HeldPause = new TaskCompletionSource();
            var first = hold.MoveAsync(new Point(30, 40));
            var moves = adapter.Moves;
            var error = await Failure(() => hold.MoveAsync(new Point(90, 90)).WaitAsync(TimeSpan.FromMilliseconds(50)));
            adapter.HeldPause.SetResult(); await first; adapter.HeldPause = null;
            Require(error.Message.Contains("竞争") && adapter.Moves == moves && adapter.Down,
                "竞争移动在新增输入前拒绝，外层持有继续有效", passed);
            await hold.MoveAsync(new Point(40, 50));
        });
        Require(!adapter.Down && !input.HasPendingInput, "竞争拒绝后仍正常局部释放", passed);
        await input.HoldPointerAsync(target, async hold =>
        {
            await Failure(input.RestoreAsync);
            await hold.MoveAsync(new Point(45, 55));
            Require(adapter.Down, "活动范围内恢复请求被拒绝且不松开本次输入", passed);
        });
        await input.ClickAsync(target);
        Require(!input.HasPendingInput && !adapter.Down, "被拒绝的活动恢复不终止会话，后续手势仍可用", passed);

        DesktopPointerHold? escaped = null;
        await input.HoldPointerAsync(target, async hold =>
        {
            escaped = hold; var moves = adapter.Moves;
            await Failure(() => Task.Run(() => hold.MoveAsync(new Point(80, 90))));
            await Failure(() => input.HoldPointerAsync(target, _ => Task.CompletedTask));
            Require(adapter.Moves == moves && adapter.Down, "跨线程移动及独立嵌套持有均在新增输入前拒绝", passed);
        });
        await input.HoldPointerAsync(target, async current =>
        {
            var moves = adapter.Moves;
            await Failure(() => escaped!.MoveAsync(new Point(90, 100)));
            Require(adapter.Moves == moves && adapter.Down, "旧持有对象不能影响后来手势", passed);
            await current.MoveAsync(new Point(50, 60));
        });

        var invalid = false; var preparations = 0;
        var invalidatingTarget = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "按住后失效的目标",
            () => { preparations++; return Task.FromResult(new Point(20, 30)); },
            () => invalid ? throw new IOException("旧目标不应再访问") : new Point(20, 30));
        await input.HoldPointerAsync(invalidatingTarget, _ => { invalid = true; return Task.CompletedTask; });
        Require(preparations == 1 && !adapter.Down && !input.HasPendingInput, "目标失效后松开不重新准备或访问旧目标", passed);

        adapter.FailRelease = true;
        var error = await Failure(() => input.HoldPointerAsync(target, _ => throw new IOException("场景主因")));
        Require(error.ToString().Contains("场景主因") && error.ToString().Contains("释放故障") && adapter.Down && input.HasPendingInput,
            "持有回调及释放同时失败时保留两个原因及待清理责任", passed);
        var beforeRefusal = adapter.Moves;
        await Failure(() => input.HoldPointerAsync(target, _ => Task.CompletedTask));
        Require(adapter.Moves == beforeRefusal, "持有清理未完成时拒绝新动作", passed);
        adapter.FailRelease = false; await input.RestoreAsync();
        var releases = adapter.Releases; await input.RestoreAsync();
        Require(!adapter.Down && !input.HasPendingInput && adapter.Releases == releases,
            "会话有界兜底完成持有责任，重复恢复不重放释放", passed);
    }

    private static void Require(bool value, string message, Action<string> passed)
    { if (!value) throw new InvalidOperationException(message); passed(message); }

    private static async Task<Exception> Failure(Func<Task> action)
    {
        try { await action(); } catch (Exception error) { return error; }
        throw new InvalidOperationException("预期拒绝，但操作成功。");
    }

    private sealed class RecordingInput : IDesktopInputAdapter
    {
        internal bool Down, FailRelease; internal int Moves, Releases;
        internal TaskCompletionSource? HeldPause;
        public bool IsDown(DesktopInputCode code) => Down;
        public void Move(Point point) => Moves++;
        public void Send(DesktopInputCode code, bool down)
        {
            if (!down && FailRelease) throw new IOException("指定释放故障");
            Down = down; if (!down) Releases++;
        }
        public Task PauseAsync(int milliseconds) => HeldPause?.Task ?? Task.CompletedTask;
    }
}
