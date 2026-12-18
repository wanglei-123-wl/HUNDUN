#if QIDAO_NATIVE_LAUNCHER
#nullable disable
#endif
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace QiDao.Bootstrap.CodeUpdate
{
    internal static class CodeExecutionFiles
    {
        public static string HostDirectory(string cacheRoot, string buildGuid, CodeRelease release)
        {
            string identity = Identity(cacheRoot, buildGuid, release);
            string key = CodeUpdateProtocol.Hash(Encoding.UTF8.GetBytes(identity)).Substring(0, 24);
            // Keep native Mono/Win32 DLL paths below MAX_PATH, including long
            // engine module names. The full code hash is still verified below.
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QiDao", "CodeExecution", key);
        }

        public static string ManagedGamePath(string executable)
        {
            return Path.Combine(Path.GetDirectoryName(executable), Path.GetFileNameWithoutExtension(executable)
                + "_Data", "Managed", CodeUpdateProtocol.AssemblyName + ".dll");
        }

        public static string Identity(string cacheRoot, string buildGuid, CodeRelease release)
        {
            if (!CodeUpdateProtocol.IsHex(buildGuid, 32)) throw new InvalidDataException("Base player build identity is missing.");
            return Path.GetFullPath(cacheRoot).ToUpperInvariant() + "|" + buildGuid + "|" + release.codeSha256;
        }

        public static FileStream AcquireUsageLease(string directory, CancellationToken cancellation = default)
        {
            Exception failure = null;
            // A cleaner may be removing an inactive old copy. Retry opening its
            // shared read lease, then recreate/verify the copy as necessary.
            for (int attempt = 0; attempt < 50; attempt++)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    Directory.CreateDirectory(directory);
                    string path = Path.Combine(directory, ".usage-v1");
                    if (!File.Exists(path))
                    {
                        try { using (var created = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) created.Flush(true); }
                        catch (IOException) { if (!File.Exists(path)) throw; }
                    }
                    return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                }
                catch (IOException error) { failure = error; cancellation.WaitHandle.WaitOne(100); }
            }
            throw new IOException("The execution copy is busy; retry startup.", failure);
        }

        public static string Prepare(string original, string directory, string identity, CodeRelease release, byte[] code,
            CancellationToken cancellation = default)
        {
            string source = Path.GetFullPath(Path.GetDirectoryName(original)).TrimEnd('\\', '/');
            string target = Path.GetFullPath(directory).TrimEnd('\\', '/');
            if (target.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || File.Exists(ManagedGamePath(original)))
                throw new InvalidDataException("The execution source must be the fixed bootstrap outside its execution cache.");
            CodeUpdateProtocol.VerifyCodeBytes(release, code);
            string name = "Local\\QiDao.ExecutionHost." + CodeUpdateProtocol.Hash(Encoding.UTF8.GetBytes(target.ToUpperInvariant()));
            using (var mutex = new Mutex(false, name))
            {
                AcquirePreparationLock(mutex, cancellation);
                try
                {
                    Directory.CreateDirectory(target);
                    string marker = Path.Combine(target, ".host-identity");
                    if (File.Exists(marker) && File.ReadAllText(marker) != identity)
                        throw new InvalidDataException("The execution directory belongs to another complete build/code identity.");
                    foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        string relative = file.Substring(source.Length + 1);
                        if (relative.StartsWith("Launcher" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                        string copy = Path.Combine(target, relative);
                        string expected = HashFile(file);
                        if (File.Exists(copy) && new FileInfo(copy).Length == new FileInfo(file).Length && HashFile(copy) == expected) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(copy));
                        bool valid = false;
                        for (int attempt = 0; attempt < 3 && !valid; attempt++)
                        {
                            string temporary = copy + ".p-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                            try
                            {
                                using (var input = File.OpenRead(file))
                                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                                { input.CopyTo(output); output.Flush(true); }
                                valid = HashFile(temporary) == expected && HashFile(file) == expected;
                                if (valid)
                                {
                                    if (File.Exists(copy)) File.Replace(temporary, copy, null);
                                    else File.Move(temporary, copy);
                                }
                            }
                            finally { if (File.Exists(temporary)) File.Delete(temporary); }
                        }
                        if (!valid) throw new IOException("Fixed player copy could not be verified: " + relative);
                    }
                    cancellation.ThrowIfCancellationRequested();
                    string executable = Path.Combine(target, Path.GetFileName(original));
                    string game = ManagedGamePath(executable);
                    if (!File.Exists(game) || CodeUpdateProtocol.Hash(File.ReadAllBytes(game)) != release.codeSha256)
                        CodeUpdateCache.AtomicWrite(game, code);
                    CodeUpdateProtocol.VerifyCodeBytes(release, File.ReadAllBytes(game));
                    CodeUpdateCache.AtomicWrite(marker, Encoding.UTF8.GetBytes(identity));
                    return executable;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private static string HashFile(string path)
        {
            using (var hash = System.Security.Cryptography.SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static void AcquirePreparationLock(Mutex mutex, CancellationToken cancellation)
        {
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (deadline.Elapsed < TimeSpan.FromMinutes(2))
            {
                cancellation.ThrowIfCancellationRequested();
                try { if (mutex.WaitOne(100)) return; }
                catch (AbandonedMutexException) { return; }
            }
            throw new IOException("Another client is preparing the execution directory; retry startup.");
        }
    }
}
