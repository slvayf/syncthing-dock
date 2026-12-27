using System;
using System.Runtime.InteropServices;

namespace SyncthingDock.Services
{
    /// <summary>
    /// Windows lowers a new process to the lower of the caller's integrity level and
    /// the executable file's integrity label. Running an exe file carrying a Low mandatory
    /// label (for example one inherited from its directory) yields a Low-integrity process
    /// that cannot write AppData or HKCU\...\Run and cannot start Syncthing normally.
    /// This guard detects that state so the app can direct the user to run a copy from a
    /// normal directory.
    /// </summary>
    public static class IntegrityCheck
    {
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, IntPtr tokenInformation, int tokenInformationLength, out int returnLength);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint subAuthorityIndex);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        /// <summary>Integrity RID: 0x1000 = Low, 0x2000 = Medium, 0x3000 = High; -1 if unknown.</summary>
        private static int GetCurrentIntegrityRid()
        {
            IntPtr token = IntPtr.Zero;
            IntPtr buf = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), 0x0008, out token)) return -1;
                int len;
                GetTokenInformation(token, 25, IntPtr.Zero, 0, out len); // TokenIntegrityLevel
                if (len <= 0) return -1;
                buf = Marshal.AllocHGlobal(len);
                if (!GetTokenInformation(token, 25, buf, len, out len)) return -1;
                IntPtr sid = Marshal.ReadIntPtr(buf);
                byte count = Marshal.ReadByte(sid, 1);
                if (count == 0) return -1;
                return Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
            }
            catch { return -1; }
            finally
            {
                if (buf != IntPtr.Zero) { try { Marshal.FreeHGlobal(buf); } catch { } }
                if (token != IntPtr.Zero) { try { CloseHandle(token); } catch { } }
            }
        }

        public static bool IsLowIntegrity()
        {
            int rid = GetCurrentIntegrityRid();
            return rid >= 0 && rid < 0x2000;
        }
    }
}
