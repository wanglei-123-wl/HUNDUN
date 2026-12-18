using System.Collections;
using UnityEngine;
using System;
using System.Diagnostics;
using QiDao.Bootstrap.CodeUpdate;
using UnityEngine.Video;

public sealed class StartupSceneController : MonoBehaviour
{
    private const float MinimumStartupSeconds = 4.5f;
    private const float VideoStartupTimeout = 5f;
    [SerializeField] private VideoPlayer startupVideo;
    private bool videoFinished;
    private bool videoFailed;
    private float videoStartedAt;

    private void OnDestroy()
    {
        if (startupVideo == null) return;
        startupVideo.loopPointReached -= OnVideoFinished;
        startupVideo.errorReceived -= OnVideoFailed;
    }

    private IEnumerator Start()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (Array.IndexOf(args, "-resource-probe-full") >= 0)
        {
            int urlIndex=Array.IndexOf(args,"-resource-probe-url");
            int cacheIndex=Array.IndexOf(args,"-resource-probe-cache");
            bool localUrl=urlIndex>=0 && urlIndex+1<args.Length && Uri.TryCreate(args[urlIndex+1],UriKind.Absolute,out var uri)
                && uri.IsLoopback && uri.Scheme==Uri.UriSchemeHttp;
            bool isolatedCache=cacheIndex>=0 && cacheIndex+1<args.Length
                && System.IO.Path.GetFullPath(args[cacheIndex+1]).StartsWith(@"C:\QiDaoBuild\",StringComparison.OrdinalIgnoreCase);
            if (!Application.isBatchMode || !localUrl || !isolatedCache)
                throw new InvalidOperationException("Resource verification requires batch mode, loopback HTTP and an isolated build cache.");
            gameObject.AddComponent<QiDao.Bootstrap.CodeUpdate.ResourceBindingAcceptanceRunner>();
            yield break;
        }
        int waitIndex = Array.IndexOf(args, "-hotupdate-wait-for-pid");
        if (waitIndex >= 0 && waitIndex + 1 < args.Length && int.TryParse(args[waitIndex + 1], out int previousPid))
        {
            Process previous = null;
            try { previous = Process.GetProcessById(previousPid); } catch { }
            if (previous != null)
            {
                float deadline = Time.realtimeSinceStartup + 30f;
                while (!previous.HasExited && Time.realtimeSinceStartup < deadline) yield return null;
                bool exited = previous.HasExited;
                previous.Dispose();
                if (!exited) { UnityEngine.Debug.LogError("The old game process did not exit; restart was stopped."); yield break; }
            }
        }
        LauncherStartupBridge launcher = null;
        int pipeIndex = Array.IndexOf(args, LauncherProtocol.PipeArgument);
        if (pipeIndex >= 0)
        {
            try
            {
                if (pipeIndex + 1 >= args.Length || !CodeExecutionHost.IsExecution)
                    throw new InvalidOperationException("Launcher startup requires a verified execution player.");
                launcher = new LauncherStartupBridge(args[pipeIndex + 1]);
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogError("Launcher startup connection failed: " + error);
                Application.Quit(1);
                yield break;
            }
        }
        StartupContentUpdate contentUpdate = GetComponent<StartupContentUpdate>();
        if (contentUpdate == null)
        {
            UnityEngine.Debug.LogError("Startup content update component is missing.");
            launcher?.Fail("启动组件缺失，请修复客户端后重试。");
            yield break;
        }
        StartupResourceServerSettings resourceSettings =
            GetComponent<StartupResourceServerSettings>();
        if (resourceSettings == null)
        {
            UnityEngine.Debug.LogError("Startup resource server settings component is missing.");
            launcher?.Fail("资源服务器配置缺失，请修复客户端后重试。");
            yield break;
        }
        if (!resourceSettings.TryApply(out string addressError))
        {
            UnityEngine.Debug.LogError("Startup resource server configuration failed: " + addressError);
            launcher?.Fail(addressError);
            yield break;
        }
        if (launcher == null) WindowsDisplayMode.Begin();
        if (startupVideo != null && startupVideo.isActiveAndEnabled)
        {
            startupVideo.loopPointReached += OnVideoFinished;
            startupVideo.errorReceived += OnVideoFailed;
            if (launcher == null) PlayVideo();
            else startupVideo.Prepare();
        }

        yield return launcher == null
            ? contentUpdate.Run()
            : contentUpdate.Run(launcher, () => ShowStartupScene(launcher));
        if (!contentUpdate.IsReady) yield break;

        yield return WaitForVideo();
        yield return contentUpdate.OpenLoginScene();
    }

    private IEnumerator ShowStartupScene(LauncherStartupBridge launcher)
    {
        yield return launcher.PresentStartup();
        if (!launcher.IsPresented) yield break;

        WindowsDisplayMode.Begin();
        PlayVideo();
        if (startupVideo == null || !startupVideo.isActiveAndEnabled || videoFailed) yield break;
        float deadline = Time.realtimeSinceStartup + VideoStartupTimeout;
        while (!videoFailed && startupVideo.frame < 0 && Time.realtimeSinceStartup < deadline) yield return null;
        if (!videoFailed && startupVideo.frame >= 0)
        {
            yield return null;
            UnityEngine.Debug.Log("[StartupVideo] The first startup video frame is ready before cache verification.");
        }
    }

    private void PlayVideo()
    {
        if (startupVideo == null || !startupVideo.isActiveAndEnabled || videoFailed) return;
        videoStartedAt = Time.realtimeSinceStartup;
        startupVideo.Play();
    }

    private IEnumerator WaitForVideo()
    {
        if (startupVideo == null || !startupVideo.isActiveAndEnabled || videoFailed) yield break;

        float duration = startupVideo.clip != null ? (float)startupVideo.clip.length : MinimumStartupSeconds;
        float deadline = videoStartedAt + Mathf.Max(MinimumStartupSeconds, duration) + VideoStartupTimeout;
        while (!videoFinished && !videoFailed && Time.realtimeSinceStartup < deadline) yield return null;
        if (!videoFinished && !videoFailed)
            UnityEngine.Debug.LogWarning("[StartupVideo] Playback timed out before the first loop completed.");
    }

    private void OnVideoFinished(VideoPlayer video)
    {
        if (videoFinished) return;
        videoFinished = true;
        UnityEngine.Debug.Log("[StartupVideo] The first startup video loop completed.");
    }

    private void OnVideoFailed(VideoPlayer video, string message)
    {
        videoFailed = true;
        UnityEngine.Debug.LogWarning("[StartupVideo] Playback failed: " + message);
    }
}
