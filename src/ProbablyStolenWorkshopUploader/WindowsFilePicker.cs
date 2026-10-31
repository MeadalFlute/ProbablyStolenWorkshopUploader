using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ProbablyStolenWorkshopUploader
{
    internal static class WindowsFilePicker
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal sealed class OpenFileName
        {
            internal int structSize;
            internal IntPtr owner, instance;
            [MarshalAs(UnmanagedType.LPWStr)] internal string filter;
            internal IntPtr customFilter;
            internal int maxCustomFilter, filterIndex;
            internal IntPtr file;
            internal int maxFile;
            internal IntPtr fileTitle;
            internal int maxFileTitle;
            [MarshalAs(UnmanagedType.LPWStr)] internal string initialDirectory, title;
            internal uint flags;
            internal short fileOffset, fileExtension;
            [MarshalAs(UnmanagedType.LPWStr)] internal string defaultExtension;
            internal IntPtr customData, hook;
            [MarshalAs(UnmanagedType.LPWStr)] internal string templateName;
            internal IntPtr reserved;
            internal int reservedValue, extendedFlags;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetOpenFileNameW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetOpenFileName([In, Out] OpenFileName info);
        [DllImport("comdlg32.dll")]
        private static extern uint CommDlgExtendedError();
        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        internal static void SelectImage(string current, string modDirectory, Action<Action> dispatch,
            Action<string, string> done)
        {
            var owner = GetActiveWindow();
            var initial = modDirectory;
            if (!string.IsNullOrWhiteSpace(current))
            {
                try
                {
                    var full = Path.IsPathRooted(current) ? current : Path.Combine(modDirectory, current);
                    if (File.Exists(full)) initial = Path.GetDirectoryName(full);
                }
                catch { }
            }
            var thread = new Thread(() =>
            {
                string result = null, error = null;
                IntPtr buffer = IntPtr.Zero;
                try
                {
                    buffer = Marshal.AllocHGlobal(32768 * 2);
                    Marshal.WriteInt16(buffer, 0);
                    var info = new OpenFileName
                    {
                        structSize = Marshal.SizeOf(typeof(OpenFileName)), owner = owner, filterIndex = 1,
                        filter = "PNG / JPEG\0*.png;*.jpg;*.jpeg\0" + Core.Text.T("所有文件", "All files") + "\0*.*\0\0",
                        file = buffer, maxFile = 32768, initialDirectory = initial,
                        title = Core.Text.T("选择工坊封面", "Select Workshop preview"),
                        flags = 0x00080000 | 0x00001000 | 0x00000800 | 0x00000008 | 0x02000000
                    };
                    if (GetOpenFileName(info)) result = Marshal.PtrToStringUni(info.file);
                    else
                    {
                        var code = CommDlgExtendedError();
                        if (code != 0) error = "Windows file dialog: 0x" + code.ToString("X");
                    }
                }
                catch (Exception e) { error = e.Message; }
                finally { if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer); }
                dispatch(() => done(result, error));
            }) { IsBackground = true, Name = "PS Workshop cover picker" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }
}
