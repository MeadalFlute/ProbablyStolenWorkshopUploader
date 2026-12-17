using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>
    /// One window at a time. Every copy of the tool writes the same settings.json, the same
    /// staging folder and the same record files, so a second instance makes the first one fail
    /// scans with "文件被占用" — the symptom users read as a permissions problem. A named mutex
    /// keeps a second launch from ever getting that far; it just surfaces the window that is
    /// already open.
    /// </summary>
    internal static class SingleInstance
    {
        private const string MutexName = @"Local\ProbablyStolenWorkshopUploader.Studio.SingleInstance";
        private static Mutex mutex;

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int command);

        private const int SwRestore = 9;

        /// <summary>True when this process owns the instance slot (also true on the first run).</summary>
        internal static bool TryAcquire()
        {
            try
            {
                mutex = new Mutex(true, MutexName, out var created);
                if (created) return true;
                mutex.Dispose();
                mutex = null;
                return false;
            }
            catch (Exception e)
            {
                // A broken mutex must not stop the tool from starting.
                StudioLog.Warn("单实例检测失败，继续启动：" + e.Message);
                return true;
            }
        }

        /// <summary>Brings the already-running window to the front, so the second click is not a no-op.</summary>
        internal static void ActivateExisting()
        {
            try
            {
                foreach (var process in Process.GetProcessesByName("ProbablyStolenWorkshopUploader.Studio"))
                {
                    if (process.Id == Process.GetCurrentProcess().Id) continue;
                    var handle = process.MainWindowHandle;
                    if (handle == IntPtr.Zero) continue;
                    ShowWindow(handle, SwRestore);
                    SetForegroundWindow(handle);
                    StudioLog.Info("已经有一个窗口在运行，已切回那个窗口。");
                    return;
                }
            }
            catch (Exception e)
            {
                StudioLog.Warn("切回已有窗口失败：" + e.Message);
            }
        }
    }
}
