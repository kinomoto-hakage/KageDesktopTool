using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Kage.Desktop;

// 记录 adapter 只证明发送责任协议，不证明 Windows 已收到输入。
internal static class DesktopGestureProtocolChecks
{
    private static string? logPath;
    internal static int Run()
    {
        logPath = Path.Combine(DesktopCheckSession.EvidenceFor("desktop-gestures-protocol"), "责任协议.txt");
        File.WriteAllText(logPath, "记录 adapter 仅证明手势责任协议，不证明 Windows 实际输入。\n");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exit = 1;
        app.Startup += async (_, _) =>
        {
            try { await VerifyAsync(); exit = 0; }
            catch (Exception error) { Console.Error.WriteLine(error); File.AppendAllText(logPath, "失败：" + error + "\n"); }
            finally { app.Shutdown(); }
        };
        app.Run(); return exit;
    }

    private static async Task VerifyAsync()
    {
        await DesktopKeyboardProtocolChecks.VerifyAsync(message => Require(true, message));
        await DesktopCombinedGestureProtocolChecks.VerifyAsync(message => Require(true, message));
        foreach (var interval in new[] { 200, 500 })
        {
            var doubleAdapter = new RecordingInput();
            IDesktopCheckGestures doubleInput = new DesktopCheckGestures(doubleAdapter, _ => { });
            var doubleTarget = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "双击协议目标",
                () => Task.FromResult(new Point(20, 30)), () => new Point(20, 30));
            await doubleInput.DoubleClickAsync(doubleTarget, interval);
            Require(doubleAdapter.Presses.Count == 2 && doubleAdapter.Presses[1] - doubleAdapter.Presses[0] < interval
                && doubleAdapter.Releases == 2 && !doubleAdapter.Down && !doubleInput.HasPendingInput,
                $"双击两次按下位于系统间隔内且逐次释放：上限{interval}ms，实际{doubleAdapter.Presses[1] - doubleAdapter.Presses[0]}ms；仅协议");
        }
        var secondPress = new RecordingInput { FailPressNumber = 2 };
        IDesktopCheckGestures doubleGesture = new DesktopCheckGestures(secondPress, _ => { });
        var doublePoint = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "第二次发送故障目标",
            () => Task.FromResult(new Point(20, 30)), () => new Point(20, 30));
        await Failure(() => doubleGesture.DoubleClickAsync(doublePoint, 500));
        Require(secondPress.Presses.Count == 2 && secondPress.Releases == 2 && !secondPress.Down && !doubleGesture.HasPendingInput,
            "双击第二次按下后异常仍局部配对释放，不遗留责任；仅协议");
        var changedCalls = 0;
        var lost = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "两次按下间失效目标", () => Task.FromResult(new Point(20, 30)),
            () => ++changedCalls >= 3 ? throw new IOException("第二次前目标消失") : new Point(20, 30));
        secondPress = new RecordingInput(); doubleGesture = new DesktopCheckGestures(secondPress, _ => { });
        await Failure(() => doubleGesture.DoubleClickAsync(lost, 500));
        Require(secondPress.Presses.Count == 1 && secondPress.Releases == 1 && !secondPress.Down && !doubleGesture.HasPendingInput,
            "双击间目标失效不发送第二次按下，第一次已完整释放；仅协议");
        secondPress = new RecordingInput();
        secondPress.AfterPause = () => { if (secondPress.Presses.Count == 1 && secondPress.Releases == 1) secondPress.Down = true; };
        doubleGesture = new DesktopCheckGestures(secondPress, _ => { });
        await Failure(() => doubleGesture.DoubleClickAsync(doublePoint, 500));
        Require(secondPress.Presses.Count == 1 && secondPress.Releases == 1 && secondPress.Down && !doubleGesture.HasPendingInput,
            "双击间外部按住不被接管或松开，成功释放的旧责任不重放；仅协议");
        secondPress = new RecordingInput { IgnoreRelease = true };
        doubleGesture = new DesktopCheckGestures(secondPress, _ => { });
        await Failure(() => doubleGesture.DoubleClickAsync(doublePoint, 500));
        Require(secondPress.Presses.Count == 1 && secondPress.Down && doubleGesture.HasPendingInput,
            "双击首次释放未确认时不发送第二次，保留未释放责任；仅协议");
        secondPress.IgnoreRelease = false; await doubleGesture.RestoreAsync();
        Require(!secondPress.Down && !doubleGesture.HasPendingInput, "双击首次释放可由会话继续恢复；仅协议");
        var adapter = new RecordingInput();
        IDesktopCheckGestures input = new DesktopCheckGestures(adapter, _ => { });
        var target = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "协议目标", () => Task.FromResult(new Point(20, 30)), () => new Point(20, 30));
        await input.ClickAsync(target);
        Require(!adapter.Down && !input.HasPendingInput, "完整点击配对释放本次输入");
        await input.RestoreAsync(); await input.RestoreAsync();
        Require(adapter.Releases == 1, "成功释放后重复恢复不重放输入");
        adapter = new RecordingInput { FailDownAfterSend = true };
        var identityDiagnostics = new List<string>();
        input = new DesktopCheckGestures(adapter, identityDiagnostics.Add);
        await Failure(() => input.ClickAsync(target));
        Require(identityDiagnostics.Exists(detail => detail.Contains("阶段=按下")
            && detail.Contains("已验证落点=20,30") && detail.Contains("已验证命中HWND=")
            && detail.Contains("现场=")), "发送失败记录已验证落点、命中身份和独立现场，不把旧验证伪装为当前命中");
        adapter = new RecordingInput { FailRelease = true };
        identityDiagnostics.Clear();
        var identityTarget = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "协议窗口=111；控件=目标",
            () => Task.FromResult(new Point(20, 30)), () => new Point(20, 30), observe: point => point is { } verified
                ? new(verified, new IntPtr(111), "协议已验证窗口=111")
                : new(new Point(80, 90), new IntPtr(222), "协议当前窗口=222；捕获HWND=333"));
        input = new DesktopCheckGestures(adapter, identityDiagnostics.Add);
        var identityFailure = await Failure(() => input.HoldPointerAsync(identityTarget, async held =>
        {
            await held.MoveAsync(new Point(80, 90));
            throw new IOException("身份变化后的场景主因");
        }));
        Require(identityDiagnostics.Count == 2 && identityDiagnostics.TrueForAll(detail =>
            detail.Contains("已验证落点=20,30；已验证命中HWND=111")
            && detail.Contains("现场=当前落点=80,90；当前命中HWND=222") && detail.Contains("捕获HWND=333"))
            && identityFailure.ToString().Contains("身份变化后的场景主因") && identityFailure.ToString().Contains("释放故障"),
            "持有移动后的操作和释放故障区分已验证身份与新现场，且保留双方主因；仅协议");
        adapter.FailRelease = false; await input.RestoreAsync();

        adapter = new RecordingInput { FailRelease = true };
        var diagnosticBroken = false; var prepares = 0;
        identityTarget = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "诊断故障目标",
            () => { prepares++; return Task.FromResult(new Point(20, 30)); }, () => new Point(20, 30),
            observe: point => diagnosticBroken ? throw new IOException("现场采集指定故障")
                : new(point!.Value, new IntPtr(111), "协议已验证身份"));
        using (var diagnosticSession = new DesktopCheckSession("gesture-diagnostics", adapter, identityDiagnostics.Add))
        {
            identityFailure = await Failure(() => diagnosticSession.Input.HoldPointerAsync(identityTarget, _ =>
            { diagnosticBroken = true; throw new IOException("诊断失败前的主因"); }));
            Require(identityFailure.ToString().Contains("诊断失败前的主因") && identityFailure.ToString().Contains("释放故障")
                && identityFailure.ToString().Contains("现场采集指定故障") && diagnosticSession.Input.HasPendingInput,
                "现场采集失败仍保留操作、释放和诊断错误，责任未丢失；仅协议");
            var recovered = false;
            diagnosticSession.Defer(() => { recovered = !adapter.Down; });
            adapter.FailRelease = false; await diagnosticSession.RestoreAsync();
            Require(recovered && prepares == 1 && !diagnosticSession.Input.HasPendingInput,
                "诊断故障不阻断局部释放尝试及会话优先恢复，也不重新准备旧目标；仅协议");
        }
        adapter = new RecordingInput { FailDownAfterSend = true };
        input = new DesktopCheckGestures(adapter, _ => throw new IOException("诊断故障"));
        var failure = await Failure(() => input.ClickAsync(target));
        Require(failure.ToString().Contains("按下后故障") && failure.ToString().Contains("诊断故障")
            && !adapter.Down && !input.HasPendingInput, "发送后异常与诊断失败保留主因，局部释放先于会话恢复");
        adapter = new RecordingInput { FailRelease = true };
        var diagnostics = new List<string>();
        input = new DesktopCheckGestures(adapter, diagnostics.Add);
        failure = await Failure(() => input.ClickAsync(target));
        Require(input.HasPendingInput && adapter.Down && diagnostics.Exists(d => d.Contains("释放")), "释放失败保留待清理责任并留下阶段诊断");
        var beforeRefusal = adapter.Moves;
        await Failure(() => input.ClickAsync(target));
        Require(adapter.Moves == beforeRefusal, "尚有未清理责任时拒绝新动作");
        adapter.FailRelease = false; await input.RestoreAsync();

        adapter = new RecordingInput { IgnoreRelease = true };
        input = new DesktopCheckGestures(adapter, diagnostics.Add);
        await Failure(() => input.ClickAsync(target));
        Require(adapter.Down && input.HasPendingInput, "一次释放发送不等于已松开，未确认责任保留");
        adapter.IgnoreRelease = false; await input.RestoreAsync();
        adapter = new RecordingInput { FailRelease = true };
        using (var session = new DesktopCheckSession("gesture-protocol", adapter, diagnostics.Add))
        {
            await Failure(() => session.Input.ClickAsync(target));
            var restoredAfterRelease = false;
            session.Defer(() => { restoredAfterRelease = !adapter.Down; });
            adapter.FailRelease = false;
            await session.RestoreAsync();
            Require(restoredAfterRelease && !session.Input.HasPendingInput, "会话先重试失败输入，再恢复后登记的场景资源");
            await Failure(() => session.Input.ClickAsync(target));
            Require(adapter.Releases == 1, "结束会话拒绝新手势且不重放已释放责任");
        }
        adapter = new RecordingInput { FailMoveNumber = 2 };
        input = new DesktopCheckGestures(adapter, diagnostics.Add);
        failure = await Failure(() => input.HoldPointerAsync(target, held => held.MoveAsync(new Point(80, 90))));
        Require(failure.Message.Contains("移动故障") && !adapter.Down && !input.HasPendingInput, "移动中异常在外层恢复之前配对松开");

        adapter = new RecordingInput { Down = true };
        input = new DesktopCheckGestures(adapter, diagnostics.Add);
        await Failure(() => input.ClickAsync(target));
        Require(adapter.Down && adapter.Releases == 0 && adapter.Moves == 0, "外部已按住时拒绝取得责任，不移动或松开外部输入");

        adapter = new RecordingInput(); input = new DesktopCheckGestures(adapter, diagnostics.Add);
        var blocked = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "遮挡目标", () => throw new IOException("准备超时"), () => new Point());
        await Failure(() => input.ClickAsync(blocked));
        Require(adapter.Moves == 0 && adapter.Releases == 0 && !adapter.Down, "准备超时在发送前失败");
        var changed = new DesktopInputTarget(Dispatcher.CurrentDispatcher, "失效目标", () => Task.FromResult(new Point(20, 30)), () => throw new IOException("目标失效"));
        await Failure(() => input.ClickAsync(changed));
        Require(adapter.Moves == 0 && adapter.Releases == 0, "发送前目标失效不会改点或按下");
        await input.HoverAsync(target);
        Require(adapter.Moves == 1 && adapter.Releases == 0 && !adapter.Down, "悬停定位不产生按下或松开");

        DesktopPointerHold? escaped = null;
        await input.HoldPointerAsync(target, async held =>
        {
            escaped = held;
            await Failure(() => input.ClickAsync(target));
            Require(adapter.Down, "独立嵌套手势拒绝发送且不清理外层持有");
        });
        var previousMoves = adapter.Moves;
        await Failure(() => escaped!.MoveAsync(new Point()));
        await Failure(() => Task.Run(() => input.ClickAsync(target)));
        Require(adapter.Moves == previousMoves && !adapter.Down, "旧持有能力和跨线程动作在新增输入前拒绝");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
        Console.WriteLine("通过：" + message);
        if (logPath != null) File.AppendAllText(logPath, "通过：" + message + "\n");
    }

    private static async Task<Exception> Failure(Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) { return error; }
        throw new InvalidOperationException("预期失败，但操作成功。");
    }

    private sealed class RecordingInput : IDesktopInputAdapter
    {
        internal bool Down; internal int Releases;
        internal readonly List<int> Presses = new();
        internal int FailPressNumber;
        internal Action? AfterPause;
        private int elapsed;
        internal bool FailDownAfterSend;
        internal bool FailRelease;
        internal bool IgnoreRelease;
        internal int FailMoveNumber; internal int Moves;
        public bool IsDown(DesktopInputCode code) => Down;
        public void Move(Point point) { Moves++; if (Moves == FailMoveNumber) throw new IOException("移动故障"); }
        public void Send(DesktopInputCode code, bool down)
        {
            if (!down && FailRelease) throw new IOException("释放故障");
            if (!down && IgnoreRelease) { Releases++; return; }
            Down = down; if (down) Presses.Add(elapsed); if (!down) Releases++;
            if (down && (FailDownAfterSend || Presses.Count == FailPressNumber)) throw new IOException("按下后故障");
        }
        public Task PauseAsync(int milliseconds) { elapsed += milliseconds; AfterPause?.Invoke(); return Task.CompletedTask; }
    }
}
