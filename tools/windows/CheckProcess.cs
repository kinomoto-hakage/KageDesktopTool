using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Kage.Verification
{
    // 直接查询指定 PID，避免将 PowerShell 的受限枚举视图当作系统进程列表。
    public sealed class ProcessSnapshot
    {
        public string State { get; set; }
        public string Reason { get; set; }
        public string Executable { get; set; }
        public long StartedTicks { get; set; }

        public static ProcessSnapshot Read(int processId)
        {
            using (var handle = OpenProcess(0x101000, false, processId))
            {
                if (handle.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    return new ProcessSnapshot { State = error == 87 ? "Exited" : "Unknown", Reason = new Win32Exception(error).Message };
                }
                uint wait = WaitForSingleObject(handle, 0);
                if (wait == 0) return new ProcessSnapshot { State = "Exited", Reason = "进程句柄已结束" };
                if (wait != 258) return Unknown();
                long created, exited, kernel, user;
                if (!GetProcessTimes(handle, out created, out exited, out kernel, out user)) return Unknown();
                var path = new StringBuilder(32768);
                int length = path.Capacity;
                if (!QueryFullProcessImageName(handle, 0, path, ref length)) return Unknown();
                return new ProcessSnapshot { State = "Alive", Reason = "已核对原生进程身份", Executable = path.ToString(), StartedTicks = DateTime.FromFileTimeUtc(created).Ticks };
            }
        }

        private static ProcessSnapshot Unknown() => new ProcessSnapshot { State = "Unknown", Reason = new Win32Exception(Marshal.GetLastWin32Error()).Message };
        [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int length);
    }
}
