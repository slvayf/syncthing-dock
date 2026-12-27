using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace SyncthingDock.Services
{
    public class SyncthingProcessManager
    {
        private readonly Func<string> _exePathProvider;
        private readonly object _startLock = new object();
        private Process _startedProcess;

        public SyncthingProcessManager(Func<string> exePathProvider)
        {
            _exePathProvider = exePathProvider;
        }

        public string ExePath
        {
            get { return _exePathProvider() ?? ""; }
        }

        public bool IsRunning()
        {
            lock (_startLock)
            {
                if (IsStartedProcessAlive()) return true;
                string exe = ExePath;
                if (string.IsNullOrEmpty(exe)) return HasUnreadableProcessByName("syncthing");
                bool unreadable;
                List<Process> matches = GetMatchingProcesses(exe, out unreadable);
                try { return matches.Count > 0 || unreadable; }
                finally { DisposeAll(matches); }
            }
        }

        public void Start()
        {
            // The check-then-start sequence must be atomic. Without this lock two
            // callers could both see "not running" and launch a second Syncthing
            // instance against the same config/database.
            lock (_startLock)
            {
                string exe = ExePath;
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                    throw new FileNotFoundException("未找到 Syncthing 可执行文件。请安装 Syncthing，或在设置中选择 syncthing.exe 的路径。", exe);
                if (IsRunning()) return;

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.WorkingDirectory = Path.GetDirectoryName(exe) ?? "";
                Process p = Process.Start(psi);
                _startedProcess = p;
                AppLog.Info("已启动 Syncthing 进程, PID=" + (p == null ? "?" : p.Id.ToString()));
            }
        }

        public async Task<bool> WaitForExitAsync(int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (!IsRunning()) return true;
                await Task.Delay(250).ConfigureAwait(false);
            }
            return !IsRunning();
        }

        /// <summary>
        /// Last-resort cleanup. Only processes whose executable path matches the resolved
        /// Syncthing exe, plus the process this manager started itself, may be killed.
        /// Unrelated processes with the same image name are never touched.
        /// </summary>
        public void KillConfigured()
        {
            lock (_startLock)
            {
                try
                {
                    bool killedAny = false;

                    Process started = _startedProcess;
                    _startedProcess = null;
                    if (started != null)
                    {
                        try
                        {
                            if (!started.HasExited)
                            {
                                started.Kill();
                                started.WaitForExit(2000);
                                killedAny = true;
                            }
                        }
                        catch { }
                        finally { try { started.Dispose(); } catch { } }
                    }

                    string exe = ExePath;
                    bool unreadable = false;
                    if (!string.IsNullOrEmpty(exe))
                    {
                        List<Process> matches = GetMatchingProcesses(exe, out unreadable);
                        foreach (Process p in matches)
                        {
                            try
                            {
                                if (!p.HasExited)
                                {
                                    p.Kill();
                                    p.WaitForExit(2000);
                                    killedAny = true;
                                }
                            }
                            catch { }
                            finally { try { p.Dispose(); } catch { } }
                        }
                    }

                    if (!killedAny)
                    {
                        if (unreadable) AppLog.Warn("存在路径不可读取的同名 Syncthing 进程，无法确认或强制结束");
                        else AppLog.Warn("未找到可强制结束的 Syncthing 进程");
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Warn("结束 Syncthing 进程失败: " + ex.Message);
                }
            }
        }

        // Called while _startLock is held.
        private bool IsStartedProcessAlive()
        {
            Process p = _startedProcess;
            if (p == null) return false;
            try { if (!p.HasExited) return true; }
            catch { }
            try { p.Dispose(); } catch { }
            _startedProcess = null;
            return false;
        }

        /// <summary>
        /// Enumerates processes by the resolved exe's image name and keeps only those whose
        /// full executable path matches. Returns <paramref name="unreadable"/> true when any
        /// same-name process path cannot be read (for example an elevated/service process);
        /// such processes are treated as possibly running but are never killed. The returned
        /// Process objects are owned by the caller.
        /// </summary>
        private static List<Process> GetMatchingProcesses(string exePath, out bool unreadable)
        {
            unreadable = false;
            List<Process> result = new List<Process>();
            string name;
            string fullPath;
            try
            {
                name = Path.GetFileNameWithoutExtension(exePath);
                fullPath = Path.GetFullPath(exePath);
            }
            catch { return result; }
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(fullPath)) return result;

            Process[] candidates = null;
            try { candidates = Process.GetProcessesByName(name); }
            catch { return result; }

            foreach (Process p in candidates)
            {
                bool oneUnreadable;
                string runningPath = TryGetProcessPath(p, out oneUnreadable);
                if (oneUnreadable) unreadable = true;
                bool match = !string.IsNullOrEmpty(runningPath) &&
                    string.Equals(runningPath, fullPath, StringComparison.OrdinalIgnoreCase);

                if (match) result.Add(p);
                else { try { p.Dispose(); } catch { } }
            }
            return result;
        }

        private static bool HasUnreadableProcessByName(string imageName)
        {
            Process[] candidates = null;
            bool unreadable = false;
            try { candidates = Process.GetProcessesByName(imageName); }
            catch { return false; }
            try
            {
                foreach (Process p in candidates)
                {
                    bool oneUnreadable;
                    TryGetProcessPath(p, out oneUnreadable);
                    if (oneUnreadable) unreadable = true;
                }
            }
            finally
            {
                if (candidates != null)
                {
                    foreach (Process p in candidates) { try { p.Dispose(); } catch { } }
                }
            }
            return unreadable;
        }

        private static string TryGetProcessPath(Process p, out bool unreadable)
        {
            unreadable = false;
            try
            {
                ProcessModule module = p.MainModule;
                if (module == null)
                {
                    if (!IsExitedSafe(p)) unreadable = true;
                    return null;
                }
                return Path.GetFullPath(module.FileName);
            }
            catch
            {
                if (!IsExitedSafe(p)) unreadable = true;
                return null;
            }
        }

        private static bool IsExitedSafe(Process p)
        {
            try { return p.HasExited; } catch { return false; }
        }

        private static void DisposeAll(List<Process> processes)
        {
            if (processes == null) return;
            foreach (Process p in processes) { try { p.Dispose(); } catch { } }
        }
    }
}
