using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>
    /// Answers the question "why can't this process write here?" without needing a debugger.
    /// A workspace, or the tool's own install folder, can be labelled Low integrity by a harness —
    /// a normal (Medium) process then cannot write to Medium folders, and running as administrator
    /// "fixes" it, which is exactly the symptom users report as "scanning needs admin rights".
    /// </summary>
    internal static class EnvironmentProbe
    {
        private const uint TokenQuery = 0x0008;
        private const int TokenIntegrityLevel = 25;

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returned);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        // Both return a pointer to the value, not the value itself.
        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthority(IntPtr sid, int index);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>"Low" / "Medium" / "High" …, or "unknown" when the token cannot be read.</summary>
        internal static string IntegrityLevel()
        {
            var token = IntPtr.Zero;
            var buffer = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out token)) return "unknown";
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out var size);
                if (size <= 0) return "unknown";
                buffer = Marshal.AllocHGlobal(size);
                if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, size, out _)) return "unknown";
                // TOKEN_MANDATORY_LABEL { SID_AND_ATTRIBUTES { PSID Sid; DWORD Attributes; } }
                var sid = Marshal.ReadIntPtr(buffer);
                if (sid == IntPtr.Zero) return "unknown";
                var countAddress = GetSidSubAuthorityCount(sid);
                if (countAddress == IntPtr.Zero) return "unknown";
                var count = Marshal.ReadByte(countAddress);
                if (count <= 0) return "unknown";
                var rid = Marshal.ReadInt32(GetSidSubAuthority(sid, count - 1));
                return rid switch
                {
                    0x0000 => "Untrusted",
                    0x1000 => "Low",
                    0x2000 => "Medium",
                    0x3000 => "High",
                    0x4000 => "System",
                    0x5000 => "Protected",
                    _ => "0x" + rid.ToString("X")
                };
            }
            catch
            {
                return "unknown";
            }
            finally
            {
                if (token != IntPtr.Zero) CloseHandle(token);
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>One line: writable, or the exception that stopped it.</summary>
        internal static string WriteProbe(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "路径为空";
            try
            {
                Directory.CreateDirectory(path);
                var probe = Path.Combine(path, ".pswu-write-test");
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                return "可写";
            }
            catch (Exception e)
            {
                return "不可写（" + e.GetType().Name + " 0x" + e.HResult.ToString("X8") + "：" + e.Message.Trim() + "）";
            }
        }

        internal static bool IsElevated()
        {
            try
            {
                using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                return new System.Security.Principal.WindowsPrincipal(identity)
                    .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }
}
