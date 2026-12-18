using System;

namespace QiDao.Bootstrap.CodeUpdate
{
    public static class LauncherProtocol
    {
        public const int Version = 2;
        public const string PipeArgument = "-qidao-launcher-pipe";
        public const string PipePrefix = "QiDao.Launcher.";
        public const string Status = "status";
        public const string Failed = "failed";
        public const string ShowStartup = "show_startup";
        public const string StartupShown = "startup_shown";
    }

    [Serializable]
    internal sealed class LauncherMessage
    {
        public string kind = "";
        public string message = "";
        public string detail = "";
        public float progress;
    }
}
