using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace QiDao.Bootstrap.CodeUpdate
{
    // Unity must see the selected assembly during native engine initialization
    // to deserialize nested [Serializable] data. The installed bootstrap stays
    // immutable; each verified code hash gets its own writable execution copy.
    public sealed class CodeExecutionHost
    {
        public const string ReleaseArgument = "-hotupdate-execution-release";
        private const string OriginalArgument = "-hotupdate-execution-original";
        private const string RecoveryArgument = "-hotupdate-execution-recovery";
        private FileStream usageLease;
        private static FileStream executionLease;
        public static bool IsExecution => Argument(ReleaseArgument) != null;
        public static string PinnedReleaseId => Argument(ReleaseArgument);
        public static bool IsRecovery => CodeUpdateRuntime.HasArgument(RecoveryArgument);
        public Process Child { get; private set; }
        public string Error { get; private set; }

        public static string OriginalPlayer
        {
            get
            {
                string original = Argument(OriginalArgument);
                if (original != null) return Path.GetFullPath(original);
                using (var process = Process.GetCurrentProcess()) return process.MainModule.FileName;
            }
        }

        public static string HostDirectory(string cacheRoot, string buildGuid, CodeRelease release)
            => CodeExecutionFiles.HostDirectory(cacheRoot, buildGuid, release);

        public static string ManagedGamePath(string executable) => CodeExecutionFiles.ManagedGamePath(executable);

        public IEnumerator Launch(CodeRelease release, byte[] code, CodeUpdateCache cache, bool recovery)
        {
            string original = OriginalPlayer;
            string directory = HostDirectory(cache.Root, Application.buildGUID, release);
            string identity = CodeExecutionFiles.Identity(cache.Root, Application.buildGUID, release);
            var preparation = Task.Run(() =>
            {
                usageLease = CodeExecutionFiles.AcquireUsageLease(directory);
                return CodeExecutionFiles.Prepare(original, directory, identity, release, code);
            });
            while (!preparation.IsCompleted) yield return null;
            if (preparation.IsFaulted) { ReleaseUsageLease(); Error = preparation.Exception.ToString(); yield break; }
            try
            {
                string executable = preparation.Result;
                var start = new ProcessStartInfo(executable, ForwardArguments(release.releaseId, original, recovery))
                { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable) };
                if (CodeUpdateRuntime.HasArgument("-batchmode")) start.WindowStyle = ProcessWindowStyle.Hidden;
                Child = Process.Start(start);
                if (Child == null) throw new IOException("The verified game process could not be started.");
                cache.BeginStart(release, JsonUtility.ToJson(new CodeStartJournal
                {
                    releaseId = release.releaseId, processId = Child.Id,
                    processStartTicks = Child.StartTime.ToUniversalTime().Ticks
                }));
            }
            catch (Exception error) { ReleaseUsageLease(); Error = error.ToString(); }
            if (Error == null && !CodeUpdateRuntime.HasArgument("-batchmode"))
            {
                float deadline = Time.realtimeSinceStartup + 20f;
                while (!Child.HasExited && Time.realtimeSinceStartup < deadline)
                {
                    Child.Refresh();
                    if (Child.MainWindowHandle != IntPtr.Zero) break;
                    yield return null;
                }
                if (Child.HasExited) Error = "The verified game process exited before its startup window was ready.";
            }
        }

        public static void HoldCurrentExecutionLease(string directory)
        {
            if (executionLease != null) return;
            executionLease = CodeExecutionFiles.AcquireUsageLease(directory);
            Application.quitting += ReleaseCurrentExecutionLease;
        }

        private static void ReleaseCurrentExecutionLease()
        {
            executionLease?.Dispose(); executionLease = null;
        }

        public void ReleaseUsageLease()
        {
            usageLease?.Dispose(); usageLease = null;
        }

        private static string ForwardArguments(string release, string original, bool recovery)
        {
            string[] args = Environment.GetCommandLineArgs();
            var result = new System.Collections.Generic.List<string>();
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == ReleaseArgument || args[i] == OriginalArgument || args[i] == "-hotupdate-wait-for-pid") { i++; continue; }
                if (args[i] == RecoveryArgument || args[i] == "-hotupdate-recovery") continue;
                string value = args[i];
                result.Add(Quote(value));
                if (value == "-logFile" && i + 1 < args.Length) result.Add(Quote(args[++i] + ".execution.log"));
            }
            result.Add(Quote(ReleaseArgument)); result.Add(Quote(release));
            result.Add(Quote(OriginalArgument)); result.Add(Quote(original));
            if (recovery) result.Add(Quote(RecoveryArgument));
            return string.Join(" ", result);
        }

        internal static string Quote(string value)
        {
            var result = new StringBuilder("\""); int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                result.Append('\\', c == '"' ? slashes * 2 + 1 : slashes); result.Append(c); slashes = 0;
            }
            return result.Append('\\', slashes * 2).Append('"').ToString();
        }

        private static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
