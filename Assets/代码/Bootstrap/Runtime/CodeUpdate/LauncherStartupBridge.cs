using System;
using System.Collections;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace QiDao.Bootstrap.CodeUpdate
{
    internal sealed class LauncherStartupBridge
    {
        private readonly NamedPipeClientStream pipe;
        private readonly StreamReader reader;
        private readonly StreamWriter writer;
        private readonly bool originalRunInBackground;
        private string status;
        private string detail;
        private float lastProgress;
        private float lastReportAt;
        private bool finished;
        public bool IsPresented { get; private set; }

        public LauncherStartupBridge(string pipeId)
        {
            if (!CodeUpdateProtocol.IsHex(pipeId, 32)) throw new InvalidDataException("Invalid launcher pipe.");
            pipe = new NamedPipeClientStream(".", LauncherProtocol.PipePrefix + pipeId,
                PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                pipe.Connect(3000);
                var encoding = new UTF8Encoding(false);
                reader = new StreamReader(pipe, encoding, false, 1024, leaveOpen: true);
                writer = new StreamWriter(pipe, encoding, 1024, leaveOpen: true) { AutoFlush = true };
            }
            catch { pipe.Dispose(); throw; }
            originalRunInBackground = Application.runInBackground;
            Application.runInBackground = true;
        }

        public void Report(string message, string metric = "", float progress = -1)
        {
            if (finished) return;
            float now = Time.realtimeSinceStartup;
            if (status == message && now - lastReportAt < 0.1f && progress >= 0 && progress < 1) return;
            if (status == message && detail == metric && lastProgress == progress) return;
            status = message;
            detail = metric;
            lastProgress = progress;
            lastReportAt = now;
            Send(LauncherProtocol.Status, message, metric, progress);
        }

        public void ReportProgress(float progress)
        {
            if (!string.IsNullOrEmpty(status)) Report(status, detail, progress);
        }

        public IEnumerator PresentStartup()
        {
            Report("正在打开启动画面");
            if (finished || !Send(LauncherProtocol.ShowStartup, "", "", 1f)) yield break;

            var response = reader.ReadLineAsync();
            float deadline = Time.realtimeSinceStartup + 15f;
            while (!response.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;

            IsPresented = response.Status == TaskStatus.RanToCompletion
                && response.Result == LauncherProtocol.StartupShown;
            if (!IsPresented)
            {
                Debug.LogWarning("[Launcher] The startup scene window could not be displayed: " + response.Exception);
                Application.Quit(1);
            }
            End();
        }

        public void Fail(string message)
        {
            if (finished) return;
            Send(LauncherProtocol.Failed, message, "", -1);
            End();
            Application.Quit(1);
        }

        private bool Send(string kind, string message, string metric, float progress)
        {
            try
            {
                writer.WriteLine(JsonUtility.ToJson(new LauncherMessage
                { kind = kind, message = message, detail = metric, progress = progress }));
                return true;
            }
            catch (IOException error)
            {
                Debug.LogWarning("[Launcher] Startup window disconnected: " + error.Message);
                End();
                Application.Quit(1);
                return false;
            }
        }

        private void End()
        {
            if (finished) return;
            finished = true;
            Application.runInBackground = originalRunInBackground;
            try { writer.Dispose(); }
            catch (IOException) { }
            reader.Dispose();
            pipe.Dispose();
        }
    }
}
