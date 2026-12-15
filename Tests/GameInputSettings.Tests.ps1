$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$paths = @(
    'Assets/代码/Scripts/InputSettings/InputBinding.cs'
    'Assets/代码/Scripts/InputSettings/InputActionCatalog.cs'
    'Assets/代码/Scripts/InputSettings/GameInputSettings.cs'
    'Assets/代码/Scripts/InputSettings/GameKeyboardInput.cs'
    'Assets/代码/Scripts/InputSettings/GamePointerInput.cs'
    'Assets/代码/Scripts/InputSettings/UiPointerRouter.cs'
)
$files = @($paths | ForEach-Object { Get-Content -LiteralPath (Join-Path $root $_) -Raw -Encoding UTF8 })
$usings = @($files | ForEach-Object {
    [regex]::Matches($_, '(?m)^using [^;]+;') | ForEach-Object { $_.Value }
} | Sort-Object -Unique)
$bodies = @($files | ForEach-Object { $_ -replace '(?m)^using [^;]+;\r?\n', '' })

$harness = @'
namespace UnityEngine
{
    public enum KeyCode
    {
        None, W, A, S, D, Q, E, B, C, X, Z, V, R, H, I, K, G, F,
        Return, KeypadEnter, Space, Escape, Home, F10, Tab, P, T, M,
        UpArrow, DownArrow, LeftArrow, RightArrow,
        LeftShift, RightShift, LeftControl, RightControl, LeftAlt, RightAlt,
        Alpha0 = 48, Alpha1, Alpha2, Alpha3, Alpha4, Alpha5, Alpha6, Alpha7, Alpha8, Alpha9,
        Keypad0 = 256, Keypad9 = 265, Mouse0 = 323, Mouse1, Mouse2, Mouse3, Mouse4, Mouse5, Mouse6
    }

    public static class Application
    {
        public static string persistentDataPath => System.IO.Path.GetTempPath();
    }

    public static class Time { public static int frameCount; }

    public static class Mathf { public static float Max(float a, float b) => Math.Max(a, b); }
    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 zero => default;
        public float magnitude => (float)Math.Sqrt(x * x + y * y);
    }
    public class GameObject
    {
        private readonly System.Collections.Generic.Dictionary<Type, object> components =
            new System.Collections.Generic.Dictionary<Type, object>();
        public void Add<T>(T component) where T : class => components.Add(typeof(T), component);
        public T GetComponentInParent<T>() where T : class =>
            components.TryGetValue(typeof(T), out object component) ? (T)component : null;
    }

    public static class Input
    {
        private static readonly System.Collections.Generic.HashSet<KeyCode> Held =
            new System.Collections.Generic.HashSet<KeyCode>();
        private static KeyCode pressed, released;
        public static Vector2 mouseScrollDelta, mousePosition;
        public static float dragDistance;
        public static float GetAxisRaw(string axis) => axis == "Mouse X" ? dragDistance : 0f;
        public static bool anyKeyDown => pressed != KeyCode.None;
        public static bool GetKey(KeyCode key) => Held.Contains(key);
        public static bool GetKeyDown(KeyCode key) => key == pressed && key != KeyCode.None;
        public static bool GetKeyUp(KeyCode key) => key == released && key != KeyCode.None;
        public static void Frame(KeyCode press = KeyCode.None, KeyCode release = KeyCode.None, float delta = 0, float wheel = 0)
        {
            Time.frameCount++;
            dragDistance = delta;
            mouseScrollDelta = new Vector2(0, wheel);
            pressed = press;
            released = release;
            if (press != KeyCode.None) Held.Add(press);
            if (release != KeyCode.None) Held.Remove(release);
        }
    }

    public static class JsonUtility
    {
        private static readonly System.Text.Json.JsonSerializerOptions Options =
            new System.Text.Json.JsonSerializerOptions { IncludeFields = true, WriteIndented = true };

        public static T FromJson<T>(string json)
        {
            try { return System.Text.Json.JsonSerializer.Deserialize<T>(json, Options); }
            catch (System.Text.Json.JsonException error) { throw new ArgumentException(error.Message); }
        }

        public static string ToJson<T>(T value, bool prettyPrint) =>
            System.Text.Json.JsonSerializer.Serialize(value, Options);
    }
}

namespace UnityEngine.EventSystems
{
    public sealed class PointerEventData
    {
        public enum InputButton { Left, Right, Middle }
        public InputButton button;
        public Vector2 position;
        public bool dragging;
        public PointerEventData(EventSystem system) {}
        public void Reset() {}
    }
    public struct RaycastResult { public GameObject gameObject; public object module; }
    public sealed class EventSystem
    {
        public static EventSystem current = new EventSystem();
        public GameObject Hit;
        public void RaycastAll(PointerEventData eventData, System.Collections.Generic.List<RaycastResult> hits)
        {
            if (Hit != null) hits.Add(new RaycastResult { gameObject = Hit, module = new UnityEngine.UI.GraphicRaycaster() });
        }
    }
}
namespace UnityEngine.UI { public sealed class GraphicRaycaster {} }
namespace Game.Inventory { public sealed class InventorySlotView {} }
namespace Game.Inventory.Presentation.V2 { public sealed class InventoryEquipmentSlotView {} public sealed class InventoryBagRightDragScroll {} }
namespace Game.Alchemy.Presentation { public sealed class AlchemyMaterialSlotView {} public sealed class AlchemyPanelView {} }
namespace Game.Cultivation.Presentation { public sealed class CultivationMaterialDropTarget {} }
namespace Game.Forging.Presentation { public sealed class 锻造材料格子视图 {} public sealed class 锻造面板视图 {} }
namespace Game.UI.ItemDetail
{
    public sealed class ItemDetailHoverTrigger { public bool HasDetailSource; }
    public sealed class ItemDetailPanelDragHandle {}
}
public sealed class 快捷栏图标显示控制器 {}

public static class GameplayUiInputGuard
{
    public static bool BlocksWorldKeyboardInput => Game.InputSettings.GameKeyboardInput.OwnsWorldKeyboard;
    public static bool IsEditingText => false;
    public static bool BlocksWorldPointerInput => BlocksWorldKeyboardInput || EventSystem.current.Hit != null;
}

namespace Game.InputSettings
{
    public sealed class OperationSettingsWindow {}
    internal static class GameMenuKeyboardInput
    {
        internal static UiPointerRouter Router = new UiPointerRouter();
        internal static bool OwnsPointerKey(KeyCode key) => Router.OwnsKey(key);
        internal static bool TryMatchPointer(GameInputAction action,
            PointerEventData.InputButton button, out bool match) => Router.TryMatch(button, action, out match);
    }

    public static class GameInputSettingsChecks
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        public static string Run(string directory)
        {
            string path = Path.Combine(directory, "input-bindings.json");
            var settings = new GameInputSettings(path);
            Check(InputActionCatalog.All.Count == Enum.GetValues(typeof(GameInputAction)).Length,
                "Every action must have a definition.");
            Check(settings.GetBinding(GameInputAction.MoveForward, 1).key == KeyCode.UpArrow
                && settings.GetBinding(GameInputAction.ToggleRun, 1).key == KeyCode.RightShift
                && settings.GetBinding(GameInputAction.Confirm, 2).key == KeyCode.Space,
                "Current secondary movement, Shift aliases and UI Confirm alternatives must be represented.");
            Check(settings.GetBinding(GameInputAction.MouseForward, 0)
                    .Equals(InputBinding.MouseChord(KeyCode.Mouse1, KeyCode.Mouse0)),
                "The forward chord is an unordered combination of both mouse buttons.");

            Check(!settings.TrySetBinding(GameInputAction.Meditate, 0,
                    InputBinding.ForKey(KeyCode.B), out string error)
                && error.Contains("背包") && error.Contains("打坐"),
                "B must report Backpack as the conflicting action.");
            Check(!File.Exists(path) && settings.GetBinding(GameInputAction.Meditate, 0).key == KeyCode.Q,
                "Rejecting a conflict must preserve both the active binding and disk.");
            Check(settings.GetBinding(GameInputAction.MonsterInspection, 0).key == KeyCode.R
                && !settings.TrySetBinding(GameInputAction.Meditate, 0, InputBinding.ForKey(KeyCode.R), out error)
                && error.Contains("探查目标"), "The default R shortcut must report inspection conflicts.");
            Check(settings.TrySetBinding(GameInputAction.Meditate, 0, InputBinding.ForKey(KeyCode.G), out error), error);
            Check(new GameInputSettings(path).GetBinding(GameInputAction.Meditate, 0).DisplayName == "G",
                "Changing Q to G must persist with the new label.");

            Check(settings.TrySetBinding(GameInputAction.MoveForward, 0, InputBinding.ForKey(KeyCode.I), out error), error);
            Check(settings.GetBinding(GameInputAction.RollForward, 0).key == KeyCode.I,
                "The default forward roll must follow a remapped forward key.");
            Check(settings.TrySetBinding(GameInputAction.RollForward, 0, InputBinding.ForKey(KeyCode.H), out error), error);
            Check(settings.TrySetBinding(GameInputAction.MoveForward, 0, InputBinding.ForKey(KeyCode.K), out error), error);
            Check(settings.GetBinding(GameInputAction.RollForward, 0).key == KeyCode.H,
                "An explicit roll binding must stay independent.");
            Check(!settings.TrySetBinding(GameInputAction.MoveForward, 0, InputBinding.Wheel(true), out error),
                "A wheel step cannot replace a held direction.");

            Check(settings.TrySetBinding(GameInputAction.EquipBagItem, 0, InputBinding.ForKey(KeyCode.Mouse2), out error), error);
            Check(!settings.TrySetBinding(GameInputAction.EquipBagItem, 0, InputBinding.ForKey(KeyCode.Mouse0), out error)
                && error.Contains("查看物品详情"), "A click conflict on the same bag slot must be rejected.");
            Check(settings.TrySetBinding(GameInputAction.EquipBagItem, 0, InputBinding.ForKey(KeyCode.Mouse1), out error), error);
            Check(settings.GetBinding(GameInputAction.PickUpLoot, 1).key == KeyCode.Mouse1
                && settings.GetBinding(GameInputAction.SteerLook, 0).key == KeyCode.Mouse1
                && settings.GetBinding(GameInputAction.DragScrollBag, 0).key == KeyCode.Mouse1,
                "Right-click defaults must coexist across targets, contexts and drag gestures.");
            Check(settings.GetBinding(GameInputAction.PickUpNearbyLoot, 0).key == KeyCode.F
                && !settings.TrySetBinding(GameInputAction.Meditate, 0, InputBinding.ForKey(KeyCode.F), out error)
                && error.Contains("拾取附近掉落"), "The default F shortcut must report nearby pickup conflicts.");
            Check(settings.GetBinding(GameInputAction.OpenWorldMap, 0).key == KeyCode.M
                && !settings.TrySetBinding(GameInputAction.Meditate, 0, InputBinding.ForKey(KeyCode.M), out error)
                && error.Contains("打开地图"), "The default M shortcut must report map conflicts.");
            Check(!settings.TrySetBinding(GameInputAction.Meditate, 0,
                    InputBinding.ForKey(KeyCode.R, BindingModifiers.Shift), out error)
                && error.Contains("切换走路和奔跑"),
                "A standalone Shift bind must report a collision with a Shift chord.");
            Check(settings.TrySetBinding(GameInputAction.Meditate, 0,
                InputBinding.ForKey(KeyCode.R, BindingModifiers.Control), out error), error);
            Check(settings.TrySetBinding(GameInputAction.MoveForward, 1, default, out error), error);

            var loaded = new GameInputSettings(path);
            Check(loaded.LoadWarning == null && loaded.GetBinding(GameInputAction.Meditate, 0).DisplayName == "Ctrl + R"
                && !loaded.GetBinding(GameInputAction.MoveForward, 1).IsBound
                && loaded.GetBinding(GameInputAction.OpenSettings, 0).key == KeyCode.P
                && loaded.GetBinding(GameInputAction.CharacterPanel, 0).key == KeyCode.T,
                "Reload must preserve overrides and inherit defaults for unrecorded actions.");

            string legacyPath = Path.Combine(directory, "legacy-shortcut.json");
            File.WriteAllText(legacyPath, JsonUtility.ToJson(new
            {
                version = 1,
                bindings = new[]
                {
                    new { action = "Inventory", slot = 0, binding = InputBinding.ForKey(KeyCode.P) },
                    new { action = "Meditate", slot = 0, binding = InputBinding.ForKey(KeyCode.R) },
                    new { action = "Cultivation", slot = 0, binding = InputBinding.ForKey(KeyCode.T) },
                    new { action = "Alchemy", slot = 0, binding = InputBinding.ForKey(KeyCode.F) },
                    new { action = "Forging", slot = 0, binding = InputBinding.ForKey(KeyCode.M) }
                }
            }, true));
            var legacy = new GameInputSettings(legacyPath);
            Check(legacy.LoadWarning == null
                && legacy.GetBinding(GameInputAction.Inventory, 0).key == KeyCode.P
                && legacy.GetBinding(GameInputAction.OpenSettings, 0).key == KeyCode.F10
                && legacy.GetBinding(GameInputAction.Meditate, 0).key == KeyCode.R
                && !legacy.GetBinding(GameInputAction.MonsterInspection, 0).IsBound
                && legacy.GetBinding(GameInputAction.Cultivation, 0).key == KeyCode.T
                && legacy.GetBinding(GameInputAction.CharacterPanel, 0).key == KeyCode.Tab
                && !legacy.GetBinding(GameInputAction.CycleEnemyTarget, 0).IsBound
                && legacy.GetBinding(GameInputAction.Alchemy, 0).key == KeyCode.F
                && !legacy.GetBinding(GameInputAction.PickUpNearbyLoot, 0).IsBound
                && legacy.GetBinding(GameInputAction.Forging, 0).key == KeyCode.M
                && !legacy.GetBinding(GameInputAction.OpenWorldMap, 0).IsBound,
                "Previously customized P, R, T, F, and M bindings must survive new shortcut defaults.");

            File.WriteAllText(path, "{invalid json");
            var recovered = new GameInputSettings(path);
            Check(!string.IsNullOrEmpty(recovered.LoadWarning) && recovered.GetBinding(GameInputAction.Meditate, 0).key == KeyCode.Q
                && File.ReadAllText(path) == "{invalid json",
                "An unreadable file must use defaults and remain intact until an explicit save.");
            Check(recovered.TryRestoreDefaults(out error), error);
            Check(new GameInputSettings(path).LoadWarning == null, "Restore Defaults must write a readable configuration.");

            var unavailable = new GameInputSettings(Path.Combine(path, "invalid-settings-path.json"));
            Check(!unavailable.TrySetBinding(GameInputAction.Meditate, 0, InputBinding.ForKey(KeyCode.G), out error)
                && unavailable.GetBinding(GameInputAction.Meditate, 0).key == KeyCode.Q,
                "A failed write must leave the active settings intact.");

            CheckLiveKeyboard(recovered);
            CheckMouseRouting(recovered);
            return $"PASS: {InputActionCatalog.All.Count} actions, captured world/UI mouse gestures, custom buttons and scrolling.";
        }

        private static void CheckLiveKeyboard(GameInputSettings settings)
        {
            typeof(GameInputSettings).GetField("current", System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.NonPublic).SetValue(null, settings);

            Input.Frame(press: KeyCode.P);
            Check(GameKeyboardInput.WasPressed(GameInputAction.OpenSettings), "P must open settings by default.");
            GameKeyboardInput.SetSettingsOpen(true);
            Input.Frame();
            Check(!GameKeyboardInput.WasPressed(GameInputAction.OpenSettings), "Holding P must not toggle again.");
            Input.Frame(release: KeyCode.P);
            Input.Frame(press: KeyCode.P);
            Check(GameKeyboardInput.WasPressed(GameInputAction.OpenSettings), "Pressing P again must close settings.");
            GameKeyboardInput.SetSettingsOpen(false);
            Input.Frame(release: KeyCode.P);

            Input.Frame(press: KeyCode.F);
            Check(GameKeyboardInput.WasPressed(GameInputAction.PickUpNearbyLoot), "F must pick up nearby loot.");
            Input.Frame();
            Check(!GameKeyboardInput.WasPressed(GameInputAction.PickUpNearbyLoot), "Holding F must not repeat pickup.");
            Input.Frame(release: KeyCode.F);

            Input.Frame(press: KeyCode.Tab);
            Check(GameKeyboardInput.WasPressed(GameInputAction.CycleEnemyTarget)
                && !GameKeyboardInput.WasPressed(GameInputAction.CharacterPanel),
                "Tab must switch targets and leave the character panel on T.");
            Input.Frame(press: KeyCode.T, release: KeyCode.Tab);
            Check(GameKeyboardInput.WasPressed(GameInputAction.CharacterPanel), "T must open the character panel by default.");
            Input.Frame(release: KeyCode.T);

            Input.Frame(press: KeyCode.M);
            Check(GameKeyboardInput.WasPressed(GameInputAction.OpenWorldMap), "M must toggle the world map by default.");
            Input.Frame();
            Check(!GameKeyboardInput.WasPressed(GameInputAction.OpenWorldMap), "Holding M must avoid repeated toggles.");
            Input.Frame(release: KeyCode.M);

            Input.Frame(press: KeyCode.R);
            Check(GameKeyboardInput.WasPressed(GameInputAction.MonsterInspection), "R must trigger monster inspection.");
            Input.Frame();
            Check(!GameKeyboardInput.WasPressed(GameInputAction.MonsterInspection), "Holding R must avoid repeated toggles.");
            Input.Frame(release: KeyCode.R);

            Input.Frame(press: KeyCode.Q);
            Check(GameKeyboardInput.WasPressed(GameInputAction.Meditate), "Default Q must trigger meditation.");
            Check(settings.TrySetBinding(GameInputAction.Meditate, 0, InputBinding.ForKey(KeyCode.G), out string error), error);
            Input.Frame(press: KeyCode.Q, release: KeyCode.Q);
            Check(!GameKeyboardInput.WasPressed(GameInputAction.Meditate), "The old key must stop triggering the action.");
            Input.Frame(press: KeyCode.G);
            Check(GameKeyboardInput.WasPressed(GameInputAction.Meditate), "The edited setting must apply immediately.");

            GameKeyboardInput.SetSettingsOpen(true);
            GameKeyboardInput.CapturingBinding = true;
            Input.Frame(press: KeyCode.B, release: KeyCode.G);
            KeyCode modifier = KeyCode.None;
            Check(GameKeyboardInput.OwnsWorldKeyboard && !GameKeyboardInput.WasPressed(GameInputAction.Inventory)
                && GameKeyboardInput.TryReadCandidate(ref modifier, out InputBinding candidate) && candidate.key == KeyCode.B,
                "Recording must receive the raw key without firing the inventory shortcut.");
            GameKeyboardInput.EatPressedKey(KeyCode.B);
            GameKeyboardInput.SetSettingsOpen(false);
            Check(!GameKeyboardInput.IsHeld(GameInputAction.Inventory) && GameKeyboardInput.OwnsWorldKeyboard,
                "A captured key must stay consumed, and the transition frame must belong to Settings.");
            Input.Frame(release: KeyCode.B);
            Check(!GameKeyboardInput.IsHeld(GameInputAction.Inventory), "Release must clear the consumed key.");
            Input.Frame(press: KeyCode.B);
            Check(GameKeyboardInput.WasPressed(GameInputAction.Inventory), "A fresh press after release must work.");

            Input.Frame(press: KeyCode.LeftShift, release: KeyCode.B);
            Check(!GameKeyboardInput.TryReadCandidate(ref modifier, out _), "A held modifier must wait for a chord.");
            Input.Frame(release: KeyCode.LeftShift);
            Check(GameKeyboardInput.TryReadCandidate(ref modifier, out InputBinding standalone)
                && standalone.key == KeyCode.LeftShift, "Releasing a lone modifier must bind it as a key.");

            Input.Frame(press: KeyCode.Escape);
            Check(GameKeyboardInput.TryConsumeBack() && !GameKeyboardInput.TryConsumeBack(),
                "The return action can close only one window per frame.");
        }

        private static void CheckMouseRouting(GameInputSettings profile)
        {
            var router = GameMenuKeyboardInput.Router;
            GamePointerInput.SetDragThreshold(4f);
            Input.Frame(press: KeyCode.Mouse1, release: KeyCode.Escape);
            Check(GamePointerInput.PressedInWorld(GameInputAction.ToggleTarget), "Right button must start world interaction.");
            Check(GamePointerInput.CameraHeldInWorld(GameInputAction.SteerLook)
                && !GamePointerInput.DraggedInWorld(GameInputAction.SteerLook),
                "The camera must see the press for cursor capture before rotating the view.");
            Input.Frame(delta: 5f);
            Check(GamePointerInput.DraggedInWorld(GameInputAction.SteerLook), "Dragging the right button must steer.");
            Input.Frame(release: KeyCode.Mouse1);
            Check(!GamePointerInput.ClickedInWorld(GameInputAction.ToggleTarget)
                && !GamePointerInput.ClickedInWorld(GameInputAction.PickUpLoot)
                && !GamePointerInput.ClickedInWorld(GameInputAction.OpenTeleporter),
                "A completed world drag must not activate target, loot or teleporter clicks.");
            Input.Frame(press: KeyCode.Mouse1);
            GamePointerInput.PressedInWorld(GameInputAction.ToggleTarget);
            Input.Frame(release: KeyCode.Mouse1);
            Check(GamePointerInput.ClickedInWorld(GameInputAction.ToggleTarget), "A short world click must still activate.");

            Input.Frame(press: KeyCode.Mouse0, delta: 5f);
            Check(GamePointerInput.DraggedInWorld(GameInputAction.FreeLook), "Left drag must still orbit the view.");
            Input.Frame(release: KeyCode.Mouse0);
            Check(!GamePointerInput.ClickedInWorld(GameInputAction.BasicAttack), "Orbiting must not submit a basic attack.");

            Input.Frame(press: KeyCode.Mouse0);
            GamePointerInput.SuppressClick(GameInputAction.BasicAttack);
            Input.Frame(release: KeyCode.Mouse0);
            Check(!GamePointerInput.ClickedInWorld(GameInputAction.BasicAttack),
                "An attack press suppressed during an action lock must not fire after the lock ends.");

            Input.Frame(press: KeyCode.Mouse0);
            GamePointerInput.HeldInWorld(GameInputAction.MouseForward);
            Input.Frame(press: KeyCode.Mouse1);
            Check(GamePointerInput.HeldInWorld(GameInputAction.MouseForward), "The original two-button chord must move forward.");
            GamePointerInput.CancelCameraDrags();
            Check(GamePointerInput.HeldInWorld(GameInputAction.MouseForward), "Cancelling camera drag must preserve both-button movement.");
            Input.Frame(release: KeyCode.Mouse0);
            Check(!GamePointerInput.ClickedInWorld(GameInputAction.BasicAttack), "The forward chord must consume its click releases.");
            Input.Frame(release: KeyCode.Mouse1);

            Input.Frame(press: KeyCode.Mouse1, delta: 6f);
            Check(GamePointerInput.DraggedInWorld(GameInputAction.SteerLook), "Fixture must start camera drag.");
            EventSystem.current.Hit = new GameObject();
            Input.Frame();
            GamePointerInput.CancelCameraDrags();
            EventSystem.current.Hit = null;
            Input.Frame(delta: 6f);
            Check(!GamePointerInput.CameraHeldInWorld(GameInputAction.SteerLook)
                && !GamePointerInput.DraggedInWorld(GameInputAction.SteerLook)
                && GamePointerInput.HeldInWorld(GameInputAction.ToggleTarget),
                "Closing UI must not resume a cancelled drag or steal a world hold.");
            Input.Frame(release: KeyCode.Mouse1);
            Input.Frame(press: KeyCode.Mouse1, delta: 6f);
            Check(GamePointerInput.DraggedInWorld(GameInputAction.SteerLook), "A new press must rearm camera dragging.");
            Input.Frame(release: KeyCode.Mouse1);

            Input.Frame(press: KeyCode.Mouse0);
            GamePointerInput.CancelCameraDrags();
            Input.Frame(release: KeyCode.Mouse0);
            Check(!GamePointerInput.ClickedInWorld(GameInputAction.BasicAttack),
                "Releasing an interrupted press below the drag threshold must not attack.");

            GamePointerInput.CursorPositionRestored();
            Input.Frame(press: KeyCode.Mouse0, delta: 40f);
            Check(!GamePointerInput.DraggedInWorld(GameInputAction.FreeLook),
                "A cursor restore must not start an orbit through its mouse delta.");
            Input.Frame(delta: 6f);
            Check(GamePointerInput.DraggedInWorld(GameInputAction.FreeLook),
                "Physical motion after the restore frame must start a new orbit.");
            Input.Frame(release: KeyCode.Mouse0);

            Check(profile.TrySetBinding(GameInputAction.EquipBagItem, 0, InputBinding.ForKey(KeyCode.Mouse3), out string error), error);
            Check(profile.TrySetBinding(GameInputAction.ToggleTarget, 0, InputBinding.ForKey(KeyCode.Mouse3), out error), error);
            var bag = new GameObject();
            bag.Add(new Game.Inventory.InventorySlotView());
            EventSystem.current.Hit = bag;
            Input.Frame(press: KeyCode.Mouse3);
            var ui = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Right };
            Check(router.IsPressed(1) && GamePointerInput.MatchesUi(GameInputAction.EquipBagItem, ui)
                && !GamePointerInput.PressedInWorld(GameInputAction.ToggleTarget),
                "A mapped side button over a bag slot must stay in the UI.");
            ui.dragging = true;
            Check(!GamePointerInput.MatchesUi(GameInputAction.EquipBagItem, ui), "A drag must never equip.");
            EventSystem.current.Hit = null;
            Input.Frame(release: KeyCode.Mouse3);
            Check(router.IsReleased(1) && !GamePointerInput.ClickedInWorld(GameInputAction.ToggleTarget),
                "Releasing an input started in UI over the scene must not leak.");

            Check(profile.TrySetBinding(GameInputAction.InterfaceClick, 0, InputBinding.ForKey(KeyCode.Mouse1), out error), error);
            EventSystem.current.Hit = new GameObject();
            Input.Frame(press: KeyCode.Mouse1);
            Check(router.IsPressed(0), "A remapped generic UI button must be delivered as a UGUI primary click.");
            Check(profile.TrySetBinding(GameInputAction.ScrollInterfaceUp, 0, InputBinding.ForKey(KeyCode.W), out error), error);
            Input.Frame(press: KeyCode.W, release: KeyCode.Mouse1);
            Check(router.ScrollDelta().y == 1f && router.OwnsKey(KeyCode.W),
                "A custom keyboard scroll should consume the key while navigating UI.");
            EventSystem.current.Hit = null;
            Input.Frame();
            Check(router.OwnsKey(KeyCode.W), "A scroll key held across the UI boundary must not start world movement.");
            EventSystem.current.Hit = new GameObject();
            Input.Frame(release: KeyCode.W, wheel: 1f);
            Check(router.ScrollDelta().y == 0f, "The removed wheel binding must not scroll.");

            var settingsRoot = new GameObject();
            settingsRoot.Add(new OperationSettingsWindow());
            EventSystem.current.Hit = settingsRoot;
            Input.Frame(press: KeyCode.Mouse0);
            Check(router.IsPressed(0), "Settings must keep a physical left-click entry after a UI remap.");
            Input.Frame(release: KeyCode.Mouse0);
            EventSystem.current.Hit = null;
        }
    }
}
'@

$sources = ($usings -join "`n") + "`n" + ($bodies -join "`n") + "`n" + $harness
Add-Type -TypeDefinition $sources -IgnoreWarnings -WarningAction SilentlyContinue
$testDirectory = Join-Path ([IO.Path]::GetTempPath()) ('qidao-input-settings-test-' + [Guid]::NewGuid().ToString('N'))
try {
    [Game.InputSettings.GameInputSettingsChecks]::Run($testDirectory)
}
finally {
    foreach ($name in 'input-bindings.json', 'legacy-shortcut.json') {
        $testFile = Join-Path $testDirectory $name
        if ([IO.File]::Exists($testFile)) { [IO.File]::Delete($testFile) }
    }
    if ([IO.Directory]::Exists($testDirectory)) { [IO.Directory]::Delete($testDirectory) }
}
