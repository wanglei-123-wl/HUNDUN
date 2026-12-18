using System;
using System.Reflection;

namespace Game.InputSettings
{
    internal static class ClientDisplayMode
    {
        // Discover the optional window controls once so a code update can still run on older base clients.
        private static readonly Type Controller = Type.GetType("WindowsDisplayMode, QiDao.Bootstrap");
        private static readonly Func<bool?> Read = Bind<Func<bool?>>("GetWindowed");
        private static readonly Func<bool, bool> Write = Bind<Func<bool, bool>>("TrySetWindowed");
        private static readonly Action<bool> BlockShortcut = Bind<Action<bool>>("SetShortcutBlocked");

        internal static bool? Windowed => Read?.Invoke();
        internal static bool TrySetWindowed(bool windowed) => Write?.Invoke(windowed) == true;
        internal static void SetShortcutBlocked(bool blocked) => BlockShortcut?.Invoke(blocked);

        private static T Bind<T>(string name) where T : Delegate
        {
            MethodInfo method = Controller?.GetMethod(name, BindingFlags.Public | BindingFlags.Static);
            return method == null ? null : Delegate.CreateDelegate(typeof(T), method, false) as T;
        }
    }
}
