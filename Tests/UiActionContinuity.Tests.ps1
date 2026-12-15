$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$base = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'LocalPlayerJumpPrediction.Tests.ps1') -Raw -Encoding UTF8
$base = $base -replace '(?m)^\$root = Split-Path \$PSScriptRoot -Parent\r?\n', ''
Invoke-Expression $base.Substring(0, $base.IndexOf('Add-Type -TypeDefinition $sources'))
$fixture = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ContinuousBasicAttack.Tests.ps1') -Raw -Encoding UTF8
$fixtureStart = $fixture.IndexOf('$input =')
Invoke-Expression $fixture.Substring($fixtureStart, $fixture.IndexOf('$sources =') - $fixtureStart)

$controllerSource = Get-Content -LiteralPath (Join-Path $root 'Assets/代码/Scripts/Player/AuthorityMovement/LocalPlayerInputController.cs') -Raw -Encoding UTF8
$actualKeys = (Read-Block $controllerSource 'private PlayerInputKeys ReadKeys(')
$actualHeld = (Read-Block $controllerSource 'private static PlayerInputActions ReadHeldActions(')
$extraMethods = @(
    (Read-Block $controllerSource 'private void UpdateRunMode(')
    (Read-Block $controllerSource 'private void UpdateAutoForward(')
    (Read-Block $controllerSource 'private void ReleaseLeftClickAttack(')
    (Read-Block $controllerSource 'private PlayerInputKeys ReadDirectionalKeys(')
    (Read-Block $controllerSource 'private bool WorldActionActive(')
    (Read-Block $controllerSource 'private bool WorldKeyActive(')
    (Read-Block $controllerSource 'private static bool SkillKeyPressed(')
    (Read-Block $controllerSource 'private void HandleManualCombatCancellation(')
) -join "`n"
if ($controllerSource -match 'Input.anyKeyDown' -or
    (Read-Block $controllerSource 'private void ApplyCombatApproachInput(') -match 'GameplayUiInputGuard.BlocksGameplayInput') {
    throw 'UI shortcuts and UI pointer state must not cancel an existing combat approach.'
}
foreach ($slot in 1..7) {
    if (!$controllerSource.Contains("!keyboardBlocked && GameKeyboardInput.WasPressed(GameInputAction.Skill$slot)")) {
        throw 'Skill keyboard input must be isolated while editing text.'
    }
}
$harness = $harness.Replace('public sealed class ContinuousAttackInputHarness', 'public sealed partial class ContinuousAttackInputHarness')
$harness = $harness.Replace('private PlayerInputKeys ReadKeys() => PlayerInputKeys.None;', $actualKeys)
$harness = $harness.Replace('private PlayerInputActions ReadHeldActions() => PlayerInputActions.None;', $actualHeld)
$harness = $harness.Replace('private float ReadMovementYaw() => 0f;', 'private float ReadMovementYaw() => cameraFollow?.ReadMovementYaw() ?? 0f;')
$pointerStub = @'
public static bool BlocksWorldKeyboardInput;
    public static int CapturedMouseButtons;
    public static bool BlocksCameraInput => BlocksGameplayInput || BlocksWorldKeyboardInput || BlocksWorldActions;
    public static bool IsWorldMouseButtonHeld(int button) => Input.GetMouseButton(button) && (CapturedMouseButtons & (1 << button)) == 0;
'@
$harness = $harness.Replace('public static bool BlocksCameraInput => BlocksGameplayInput;', $pointerStub)
$harness = $harness.Replace('public void CancelCombatApproach(string reason = null) { }', 'public int Cancellations; public void CancelCombatApproach(string reason = null) { Cancellations++; }')

$tests = @'
namespace UnityEngine
{
    public enum KeyCode
    {
        None, W, A, S, D, E, Q, B, C, V, X, Z, Space, T, R, Tab, Escape, Return, KeypadEnter, Home, F10, P, F, M,
        UpArrow, LeftArrow, DownArrow, RightArrow, LeftShift, RightShift, LeftControl, RightControl, LeftAlt, RightAlt,
        Alpha0 = 48, Alpha1, Alpha2, Alpha3, Alpha4, Alpha5, Alpha6, Alpha7, Alpha8, Alpha9,
        Keypad0 = 256, Keypad9 = 265, Mouse0 = 323, Mouse1, Mouse2, Mouse6 = 329
    }
    public static class Input
    {
        public static readonly System.Collections.Generic.HashSet<KeyCode> Held = new System.Collections.Generic.HashSet<KeyCode>();
        public static readonly System.Collections.Generic.HashSet<KeyCode> Pressed = new System.Collections.Generic.HashSet<KeyCode>();
        public static int MouseHeld, MousePressed;
        public static Vector2 mouseScrollDelta;
        public static bool GetKey(KeyCode key) => Held.Contains(key);
        public static bool GetKeyDown(KeyCode key) => Pressed.Contains(key);
        public static bool GetMouseButton(int button) => (MouseHeld & (1 << button)) != 0;
        public static bool GetMouseButtonDown(int button) => (MousePressed & (1 << button)) != 0;
        public static void Clear() { Held.Clear(); Pressed.Clear(); MouseHeld = MousePressed = 0; mouseScrollDelta = new Vector2(); }
    }
}
namespace Game.InputSettings
{
    internal static class GameMenuKeyboardInput
    {
        internal static bool OwnsPointerKey(KeyCode key) => false;
    }
    internal static class GamePointerInput
    {
        internal static bool HasButton(InputBinding binding) => binding.IsBound;
        internal static bool IsMouseKey(KeyCode key) => key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6;
        internal static bool HeldInWorld(GameInputAction action) =>
            (Input.MouseHeld & ~GameplayUiInputGuard.CapturedMouseButtons & 3) == 3;
        internal static bool PressedInWorld(GameInputAction action) => Input.GetMouseButtonDown(0);
        internal static float Scroll(GameInputAction up, GameInputAction down) => Input.mouseScrollDelta.y;
    }
    internal static class GameKeyboardInput
    {
        internal static InputBinding GetBinding(GameInputAction action, int slot)
        {
            var definition = InputActionCatalog.Get(action);
            if (definition.InheritFrom.HasValue) return GetBinding(definition.InheritFrom.Value, slot);
            return slot < definition.Defaults.Count ? definition.Defaults[slot] : default;
        }
        internal static bool IsKeyboardBinding(InputBinding binding) => binding.IsBound;
        internal static bool ModifiersMatch(GameInputAction action, InputBinding binding) => true;
        internal static bool IsConsumed(KeyCode key) => false;
        internal static bool WasPressed(GameInputAction action) =>
            InputActionCatalog.Get(action).Defaults.Any(binding => Input.GetKeyDown(binding.key));
    }
}
public sealed partial class ContinuousAttackInputHarness
{
    private bool runModeEnabled;
    private readonly System.Collections.Generic.HashSet<KeyCode> worldMovementKeys = new System.Collections.Generic.HashSet<KeyCode>();
    private readonly System.Collections.Generic.HashSet<KeyCode> uiMovementKeys = new System.Collections.Generic.HashSet<KeyCode>();
    public PlayerInputFrame Frame() => CreateInputFrame();
    public void SampleRunMode() => UpdateRunMode(GameplayUiInputGuard.BlocksWorldActions,
        GameplayUiInputGuard.BlocksWorldKeyboardInput);
    public void SampleAutoForward() => UpdateAutoForward(GameplayUiInputGuard.BlocksWorldActions,
        GameplayUiInputGuard.BlocksWorldKeyboardInput, ReadKeys(), Input.GetKeyDown(KeyCode.Space));
    public void SetCamera(float movementYaw, bool steering, float dragThreshold = 4f)
    {
        cameraFollow = new ThirdPersonCameraFollow { CharacterLookActive = steering,
            MovementYaw = movementYaw, mouseDragThreshold = dragThreshold };
    }
    public void ReleaseAttack() => ReleaseLeftClickAttack();
    public bool HasRepeat => repeatingAttackTarget.IsValid;
    public void ConsiderManualInput()
    {
        bool keyboard = GameplayUiInputGuard.BlocksWorldKeyboardInput;
        HandleManualCombatCancellation(GameplayUiInputGuard.BlocksWorldActions, keyboard,
            GameplayUiInputGuard.BlocksCameraInput, ReadKeys(), ReadHeldActions(),
            !keyboard && WorldActionActive(GameInputAction.Jump, true));
    }
    __EXTRA_METHODS__
}
public static class UiActionContinuityTests
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static ContinuousAttackInputHarness Create(out Animator animator)
    {
        Input.Clear(); Time.unscaledTime = 0;
        GameplayUiInputGuard.BlocksGameplayInput = false;
        GameplayUiInputGuard.BlocksWorldActions = false;
        GameplayUiInputGuard.BlocksWorldKeyboardInput = false;
        GameplayUiInputGuard.CapturedMouseButtons = 0;
        MonsterTargetingController.Dead.Clear(); NetworkManager.Instance = new NetworkManager();
        var motor = new PredictedCharacterMotor();
        motor.testComponent = new CharacterController { transform = motor.transform };
        typeof(PredictedCharacterMotor).GetMethod("Awake", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(motor, null);
        animator = new Animator { parameters = new[] { new AnimatorControllerParameter { name = "Attack", type = AnimatorControllerParameterType.Trigger } } };
        motor.BindAnimator(animator); motor.ResetAtSpawn(Vector3.zero, Quaternion.identity);
        return new ContinuousAttackInputHarness(motor, new LocalPlayerCombatController {
            LockedTarget = new CombatTargetSelection("monster", "monster-1", new Transform()) });
    }
    public static void Run()
    {
        Animator animator;
        var input = Create(out animator);
        input.Pump(true);
        animator.CurrentState = new AnimatorStateInfo { shortNameHash = Animator.StringToHash("Attack") };
        Time.unscaledTime = .02f; input.Pump();
        animator.CurrentState = default; Time.unscaledTime = .2f; input.Pump();
        int previousCancellations = input.combatController.Cancellations;
        GameplayUiInputGuard.BlocksGameplayInput = true;
        GameplayUiInputGuard.CapturedMouseButtons = 1;
        Input.Pressed.Add(KeyCode.T); Input.MouseHeld = Input.MousePressed = 1;
        Input.mouseScrollDelta = new Vector2(0, 5);
        input.ConsiderManualInput();
        Time.unscaledTime = .401f; input.Pump();
        Check(input.combatController.Requests == 2 && input.HasRepeat,
            "Opening, clicking and scrolling UI must preserve real repeated attack requests.");
        Check(input.combatController.Cancellations == previousCancellations, "UI interaction must not cancel combat approach.");
        GameplayUiInputGuard.BlocksWorldKeyboardInput = true;
        Input.Held.Add(KeyCode.W); Input.Held.Add(KeyCode.Space);
        Input.Pressed.Add(KeyCode.Q); Input.Pressed.Add(KeyCode.Alpha1); Input.Pressed.Add(KeyCode.Space);
        input.ConsiderManualInput();
        Check(input.HasRepeat && input.Frame().Keys == PlayerInputKeys.None,
            "Chat letters, jump and skill keys must not move the player or cancel existing combat.");

        input = Create(out animator);
        Input.Held.Add(KeyCode.W); Input.Pressed.Add(KeyCode.W);
        Check(input.Frame().Keys == PlayerInputKeys.W, "Normal world movement must be accepted.");
        Input.Pressed.Clear(); GameplayUiInputGuard.BlocksGameplayInput = true;
        Check(input.Frame().Keys == PlayerInputKeys.W, "Hovering/opening UI must not stop the held world key.");
        GameplayUiInputGuard.BlocksWorldKeyboardInput = true;
        Input.Held.Add(KeyCode.A); Input.Held.Add(KeyCode.LeftShift); Input.Held.Add(KeyCode.Space);
        Check(input.Frame().Keys == PlayerInputKeys.W, "New typing keys must be isolated while the original W remains held.");
        Input.Held.Remove(KeyCode.W);
        Check(input.Frame().Keys == PlayerInputKeys.None, "Releasing the original world key must stop movement while chatting.");
        GameplayUiInputGuard.BlocksWorldKeyboardInput = false;
        Check(input.Frame().Keys == PlayerInputKeys.None, "Keys held from typing must stay isolated after focus leaves.");
        Input.Clear(); input.Frame(); Input.Held.Add(KeyCode.A); Input.Pressed.Add(KeyCode.A);
        Check(input.Frame().Keys == PlayerInputKeys.A, "A fresh world press after releasing typing keys must resume control.");

        input = Create(out animator);
        Check(!input.Frame().IsRunning, "The player starts in walk mode.");
        Input.Pressed.Add(KeyCode.LeftShift); Input.Held.Add(KeyCode.LeftShift);
        input.SampleRunMode();
        Check(input.Frame().IsRunning && input.Frame().IsRunning,
            "Pressing Shift while idle selects run mode without toggling again when input is read.");
        Input.Pressed.Clear(); input.SampleRunMode();
        Check(input.Frame().IsRunning, "Holding Shift does not keep toggling run mode.");
        Input.Held.Remove(KeyCode.LeftShift); Input.Held.Add(KeyCode.W);
        input.SampleRunMode();
        Check(input.Frame().IsRunning && input.Frame().HasKey(PlayerInputKeys.W),
            "After releasing Shift, new movement still uses run mode.");
        GameplayUiInputGuard.BlocksWorldKeyboardInput = true;
        Input.Pressed.Add(KeyCode.RightShift); Input.Held.Add(KeyCode.RightShift);
        input.SampleRunMode();
        Check(input.Frame().IsRunning, "Shift while typing must not change run mode.");
        GameplayUiInputGuard.BlocksWorldKeyboardInput = false;
        Input.Pressed.Clear(); input.SampleRunMode();
        Check(input.Frame().IsRunning, "A Shift held from typing must not change run mode after focus leaves.");
        Input.Held.Remove(KeyCode.RightShift);
        Input.Pressed.Add(KeyCode.RightShift); Input.Held.Add(KeyCode.RightShift);
        input.SampleRunMode();
        Check(!input.Frame().IsRunning && input.Frame().HasKey(PlayerInputKeys.W),
            "A fresh right Shift press returns to walking without interrupting movement.");
        GameplayUiInputGuard.BlocksWorldActions = true;
        Input.Pressed.Clear(); Input.Pressed.Add(KeyCode.LeftShift);
        input.SampleRunMode();
        GameplayUiInputGuard.BlocksWorldActions = false;
        Input.Pressed.Clear(); input.SampleRunMode();
        Check(!input.Frame().IsRunning, "A Shift press while world actions are locked must not switch modes later.");

        input = Create(out animator);
        Input.Pressed.Add(KeyCode.E); input.SampleAutoForward(); Input.Pressed.Clear();
        input.SampleAutoForward();
        Check(input.Frame().Keys == PlayerInputKeys.W, "E must latch forward movement after release.");
        input.SetCamera(75f, steering: true, dragThreshold: 2f);
        Input.MouseHeld = 2; input.SampleAutoForward();
        var steered = input.Frame();
        Check(steered.HasKey(PlayerInputKeys.W) && steered.CameraYaw == 75f,
            "Right mouse steering must redirect auto-forward without stopping it.");
        Input.MouseHeld = 0;
        GameplayUiInputGuard.BlocksWorldKeyboardInput = true;
        Input.Pressed.Add(KeyCode.E); input.SampleAutoForward(); Input.Pressed.Clear();
        Check(input.Frame().HasKey(PlayerInputKeys.W), "Typing E must leave existing auto-forward active.");
        GameplayUiInputGuard.BlocksWorldKeyboardInput = false;
        Input.Pressed.Add(KeyCode.E); input.SampleAutoForward(); Input.Pressed.Clear();
        Check(!input.Frame().HasKey(PlayerInputKeys.W), "A second world E press must stop auto-forward.");

        Input.Pressed.Add(KeyCode.E); input.SampleAutoForward(); Input.Pressed.Clear();
        Input.Held.Add(KeyCode.LeftArrow); input.SampleAutoForward(); Input.Held.Clear();
        Check(!input.Frame().HasKey(PlayerInputKeys.W), "A manual turn must cancel auto-forward until E is pressed again.");
        Input.Pressed.Add(KeyCode.E); input.SampleAutoForward(); Input.Pressed.Clear();
        Input.Pressed.Add(KeyCode.Alpha1); input.SampleAutoForward(); Input.Pressed.Clear();
        Check(!input.Frame().HasKey(PlayerInputKeys.W), "A skill command must cancel auto-forward.");

        Input.Pressed.Add(KeyCode.E); input.SampleAutoForward(); Input.Pressed.Clear();
        input.Frame();
        Time.unscaledTime = 1f; input.ReleaseAttack();
        var braking = input.Frame();
        Check(!braking.HasKey(PlayerInputKeys.W) && !braking.HasAction(PlayerInputActions.PrimaryAction),
            "A real attack click must stop auto-forward and wait for the attack movement gate.");
        Time.unscaledTime = 2f;
        Check(input.Frame().HasAction(PlayerInputActions.PrimaryAction)
            && !input.Frame().HasAction(PlayerInputActions.PrimaryAction), "The attack must fire once after stopping.");

        input = Create(out animator);
        Input.Held.Add(KeyCode.W); input.Frame();
        GameplayUiInputGuard.BlocksWorldKeyboardInput = true;
        Input.Held.Add(KeyCode.UpArrow); input.Frame(); Input.Held.Remove(KeyCode.W);
        Check(input.Frame().Keys == PlayerInputKeys.None, "A newly typed arrow must not inherit ownership from the W alias.");

        input = Create(out animator);
        Input.MouseHeld = 3;
        Check(input.Frame().HasAction(PlayerInputActions.MouseLeftHeld) && input.Frame().HasAction(PlayerInputActions.MouseRightHeld), "World mouse movement must work.");
        GameplayUiInputGuard.BlocksGameplayInput = true;
        Check(input.Frame().HasAction(PlayerInputActions.MouseLeftHeld) && input.Frame().HasAction(PlayerInputActions.MouseRightHeld), "Opening UI must preserve world-owned held mouse movement.");
        GameplayUiInputGuard.CapturedMouseButtons = 3;
        Check(input.Frame().Actions == PlayerInputActions.None, "Buttons pressed on UI must not become mouse movement.");
        GameplayUiInputGuard.BlocksGameplayInput = false;
        Check(input.Frame().Actions == PlayerInputActions.None, "UI-owned drag must remain isolated after leaving UI.");
        GameplayUiInputGuard.BlocksGameplayInput = true;
        input.Pump(true);
        Check(input.combatController.Requests == 0, "A UI click must never become a new basic attack.");

        GameplayUiInputGuard.BlocksWorldActions = true;
        Input.Held.Add(KeyCode.W);
        input.ConsiderManualInput();
        Check(input.Frame().Keys == PlayerInputKeys.None && !input.HasRepeat, "Actual loading/action locks must still block world actions.");
    }
}
'@.Replace('__EXTRA_METHODS__', $extraMethods)
$keyboardDefinitions = @('InputBinding.cs', 'InputActionCatalog.cs') | ForEach-Object {
    Get-Content -LiteralPath (Join-Path $root "Assets/代码/Scripts/InputSettings/$_") -Raw -Encoding UTF8
}
$sourceBodies = @($stubs, $inputFrame, $motor, $selection, $gate, $harness, $tests, ($keyboardDefinitions -join "`n")) -join "`n"
$sources = "using System;`nusing System.Linq;`nusing System.Collections.Generic;`nusing UnityEngine;`nusing Game.InputSettings;`n" +
    ($sourceBodies -replace '(?m)^using [^;]+;[ \t]*\r?\n', '')
Add-Type -TypeDefinition $sources -IgnoreWarnings -WarningAction SilentlyContinue
[UiActionContinuityTests]::Run()
Write-Output 'PASS: UI action continuity, walk/run toggle, E auto-forward, camera steering, combat interruption and input isolation.'
