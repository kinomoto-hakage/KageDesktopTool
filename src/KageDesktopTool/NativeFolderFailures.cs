using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Kage.Desktop;

internal enum NativeFolderFailure
{
    BeforeCreate, AfterWindow, AfterSource, AttachForeground, OleInitialize, RegisterDrop,
    PositionBackground, PositionForeground, PositionFallback, AttachExplorer, DetachForeground
}

// 只拒绝指定宿主的一步；实际 HWND 查询、资源释放和其他 Folder 仍走 Windows。
// 检查结束必须释放作用域。生产显示意图 interface 与默认路径不增加配置。
internal static class NativeFolderFailures
{
    private static readonly ConditionalWeakTable<NativeFolderHost, Scope> active = new();

    internal static Scope Inject(NativeFolderHost host, params NativeFolderFailure[] points)
    {
        var scope = new Scope(host, points);
        active.Add(host, scope);
        return scope;
    }

    internal static bool Reject(NativeFolderHost host, NativeFolderFailure point, IntPtr acquired = default) =>
        active.TryGetValue(host, out var scope) && scope.Reject(point, acquired);

    internal sealed class Scope(NativeFolderHost host, NativeFolderFailure[] points) : IDisposable
    {
        private readonly HashSet<NativeFolderFailure> points = new(points);
        private bool disposed;
        internal int Hits { get; private set; }
        internal List<IntPtr> Windows { get; } = new();
        internal bool Reject(NativeFolderFailure point, IntPtr acquired)
        {
            if (!points.Contains(point)) return false;
            Hits++;
            if (acquired != IntPtr.Zero) Windows.Add(acquired);
            return true;
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            active.Remove(host);
        }
    }
}
