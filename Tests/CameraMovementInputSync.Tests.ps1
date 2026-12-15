$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$camera = Get-Content -LiteralPath (Join-Path $root 'Assets/代码/Scripts/Player/ThirdPersonCameraFollow.cs') -Raw
$input = Get-Content -LiteralPath (Join-Path $root 'Assets/代码/Scripts/Player/AuthorityMovement/LocalPlayerInputController.cs') -Raw
$sample = [regex]::Match($camera, '(?s)    public void SampleInput\(\).*?(?=    private void LateUpdate\(\))')
$release = [regex]::Match($camera, '(?s)    private void CancelCameraDrag\(.*?(?=    private static float NormalizePitch)')
$focus = [regex]::Match($camera, '(?s)    private void OnApplicationFocus\(.*?(?=    internal float ReadMovementYaw)')
$cursor = Get-Content -LiteralPath (Join-Path $root 'Assets/代码/Scripts/Player/WorldCameraCursor.cs') -Raw
$cursor = $cursor -replace '(?m)^using [^;]+;\r?\n', ''
$cursor = [regex]::Replace($cursor, '(?ms)    \[DllImport\("user32\.dll"\)\][\s\S]*?(?=^#endif)', @'
    private static IntPtr GetForegroundWindow() => Cursor.Window;
    private static bool GetCursorPos(out ScreenPoint position)
    {
        position = new ScreenPoint { X = Cursor.X, Y = Cursor.Y };
        return true;
    }
    private static bool SetCursorPos(int x, int y)
    {
        Cursor.RestoredWhileVisible |= Cursor.visible;
        Cursor.X = x;
        Cursor.Y = y;
        Cursor.Restores++;
        return true;
    }
    private static bool ScreenToClient(IntPtr window, ref ScreenPoint position) => true;
    private static bool GetClientRect(IntPtr window, out ClientRect bounds)
    {
        bounds = new ClientRect { Left = 0, Top = 0, Right = 800, Bottom = 600 };
        return true;
    }
'@ + "`n")
$update = [regex]::Match($input, '(?s)    private void Update\(\).*?(?=    public void Bind\()')
if (-not $sample.Success -or -not $release.Success -or -not $focus.Success -or -not $update.Success -or
    $camera.IndexOf('SampleInput();', $sample.Index + $sample.Length) -lt 0 -or
    $update.Value.IndexOf('cameraFollow?.SampleInput();') -lt 0 -or
    $update.Value.IndexOf('cameraFollow?.SampleInput();') -gt $update.Value.IndexOf('UpdateMovement(CreateInputFrame(), MovementNow)') -or
    $input -notmatch 'CameraYaw = cameraYaw' -or
    $input -notmatch 'cameraFollow\.ReadMovementYaw\(\)') {
    throw 'Camera input must be sampled before movement and reused for the render frame.'
}

$harness = @'
using System;
using System.Runtime.InteropServices;
using UnityEngine;
namespace UnityEngine
{
    public static class Time { public static int frameCount; }
    public static class Application { public static bool isFocused = true; }
    public enum CursorLockMode { None, Locked }
    public static class Cursor
    {
        private static CursorLockMode mode;
        public static bool visible = true;
        public static bool RestoredWhileVisible;
        public static int X = 150, Y = 240, Restores;
        public static IntPtr Window = new IntPtr(1);
        public static CursorLockMode lockState
        {
            get => mode;
            set
            {
                mode = value;
                if (value != CursorLockMode.Locked) return;
                X = 400;
                Y = 300;
                visible = false;
            }
        }
    }
    public static class Input
    {
        public static bool LeftHeld, RightHeld, LeftDown, RightDown, LeftUp, RightUp;
        public static float MouseX, MouseY;
        public static Vector2 mouseScrollDelta;
        public static bool GetMouseButton(int index) { return index == 0 ? LeftHeld : RightHeld; }
        public static bool GetMouseButtonDown(int index) { return index == 0 ? LeftDown : RightDown; }
        public static bool GetMouseButtonUp(int index) { return index == 0 ? LeftUp : RightUp; }
        public static float GetAxisRaw(string axis) { return axis == "Mouse X" ? MouseX : MouseY; }
    }
    public static class Mathf
    {
        public static float Clamp(float value, float min, float max)
        { return Math.Max(min, Math.Min(max, value)); }
    }
    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 zero { get { return new Vector2(); } }
        public float magnitude { get { return (float)Math.Sqrt(x * x + y * y); } }
    }
}
public static class GameplayUiInputGuard
{
    public static bool BlocksGameplayInput;
    public static bool BlocksCameraInput => BlocksGameplayInput;
}
public enum GameInputAction { FreeLook, SteerLook, ZoomIn, ZoomOut }
public static class GamePointerInput
{
    private static float threshold, leftDistance, rightDistance;
    private static bool leftCancelled, rightCancelled;
    public static void SetDragThreshold(float value) => threshold = value;
    public static Vector2 WorldMouseDelta => new Vector2(Input.MouseX, Input.MouseY);
    public static void CursorPositionRestored() { }
    public static void CancelCameraDrags()
    {
        leftCancelled |= Input.LeftHeld;
        rightCancelled |= Input.RightHeld;
    }
    public static bool CameraHeldInWorld(GameInputAction action)
    {
        bool left = action == GameInputAction.FreeLook;
        ref bool cancelled = ref (left ? ref leftCancelled : ref rightCancelled);
        if (left ? Input.LeftDown : Input.RightDown) cancelled = false;
        return !cancelled && (left ? Input.LeftHeld : Input.RightHeld);
    }
    public static float Scroll(GameInputAction positive, GameInputAction negative) => Input.mouseScrollDelta.y;
    public static bool DraggedInWorld(GameInputAction action)
    {
        bool left = action == GameInputAction.FreeLook;
        ref float distance = ref (left ? ref leftDistance : ref rightDistance);
        ref bool cancelled = ref (left ? ref leftCancelled : ref rightCancelled);
        if (left ? !Input.LeftHeld : !Input.RightHeld) { distance = 0; return false; }
        if (left ? Input.LeftDown : Input.RightDown) { distance = 0; cancelled = false; }
        distance += new Vector2(Input.MouseX, Input.MouseY).magnitude;
        return !cancelled && distance > threshold;
    }
}
public sealed class CameraSampleHarness
{
    public float mouseXSpeed = 2f, mouseYSpeed = 1.5f;
    public float mouseDragThreshold = 4f, minPitch = -80f, maxPitch = 80f;
    private float yaw, pitch = 20f, characterLookYaw;
    private bool leftDragging, rightDragging;
    private readonly WorldCameraCursor cameraCursor = new WorldCameraCursor();
    private int lastSampledInputFrame = -1;
    public bool HasTarget = true;
    public bool Captured => cameraCursor.IsCaptured;
    public float CameraYaw { get { return yaw; } }
    public float CameraPitch => pitch;
    public float ReadScroll() => ReadScrollInput();
    public bool CharacterLookActive { get { return rightDragging && !GameplayUiInputGuard.BlocksGameplayInput; } }
    private object GetFollowTarget() { return HasTarget ? new object() : null; }
    public void ChangeFocus(bool focused)
    {
        Application.isFocused = focused;
        OnApplicationFocus(focused);
    }
__SAMPLE__
__RELEASE__
__FOCUS__
}
public static class CameraMovementInputSyncTests
{
    private static void Check(bool condition, string message)
    { if (!condition) throw new Exception(message); }
    public static void Run()
    {
        var camera = new CameraSampleHarness();
        UnityEngine.Time.frameCount = 1;
        UnityEngine.Input.RightHeld = true;
        UnityEngine.Input.RightDown = true;
        UnityEngine.Input.MouseX = 2f;
        camera.SampleInput();
        Check(camera.CameraYaw == 0f && !camera.CharacterLookActive,
            "Right click below the drag threshold must not rotate the camera.");
        Check(camera.Captured && !Cursor.visible && Cursor.lockState == CursorLockMode.None
            && Cursor.X == 150 && Cursor.Y == 240,
            "The press frame must save the original point and hide the cursor before the drag threshold.");

        UnityEngine.Time.frameCount = 2;
        UnityEngine.Input.RightDown = false;
        UnityEngine.Input.MouseX = 3f;
        Cursor.X = 153;
        Cursor.Y = 241;
        camera.SampleInput();
        Check(camera.CameraYaw == 6f && camera.CharacterLookActive && camera.Captured,
            "Movement input must see the current frame's right-drag yaw.");
        Check(Cursor.X == 400 && Cursor.Y == 300 && !Cursor.visible,
            "An ordinary drag must capture the cursor.");
        camera.SampleInput();
        Check(camera.CameraYaw == 6f, "The render frame must not apply the mouse delta again.");

        UnityEngine.Time.frameCount = 3;
        UnityEngine.Input.RightHeld = false;
        UnityEngine.Input.RightUp = true;
        UnityEngine.Input.LeftHeld = true;
        UnityEngine.Input.LeftDown = true;
        UnityEngine.Input.MouseX = 5f;
        camera.SampleInput();
        Check(camera.CameraYaw == 16f && !camera.CharacterLookActive,
            "Left drag may rotate the view without enabling right-drag character look.");

        UnityEngine.Time.frameCount = 4;
        GameplayUiInputGuard.BlocksGameplayInput = true;
        UnityEngine.Input.LeftDown = false;
        UnityEngine.Input.MouseX = 100;
        UnityEngine.Input.MouseY = 100;
        UnityEngine.Input.mouseScrollDelta = new Vector2(0, 10);
        float previousPitch = camera.CameraPitch;
        camera.SampleInput();
        Check(camera.CameraYaw == 16f && camera.CameraPitch == previousPitch
            && camera.ReadScroll() == 0 && !camera.CharacterLookActive && !camera.Captured,
            "Blocking gameplay UI must stop camera drag without changing the view.");
        Check(Cursor.visible && Cursor.X == 150 && Cursor.Y == 240 && Cursor.Restores == 1,
            "UI takeover must return the cursor to its pre-lock position once.");

        UnityEngine.Time.frameCount = 5;
        GameplayUiInputGuard.BlocksGameplayInput = false;
        Check(camera.ReadScroll() == 10, "World scroll must still be available after UI releases input.");
        camera.SampleInput();
        Check(camera.CameraYaw == 16f && !camera.Captured && Cursor.Restores == 1,
            "Closing UI with the same held button must not recapture the cursor.");

        UnityEngine.Time.frameCount = 6;
        UnityEngine.Input.LeftHeld = false;
        UnityEngine.Input.RightUp = false;
        camera.HasTarget = false;
        camera.SampleInput();
        Check(camera.CameraYaw == 16f, "An unbound camera must not consume mouse input.");

        UnityEngine.Time.frameCount = 7;
        camera.HasTarget = true;
        UnityEngine.Input.RightHeld = UnityEngine.Input.RightDown = true;
        UnityEngine.Input.MouseX = 5;
        UnityEngine.Input.MouseY = 0;
        camera.SampleInput();
        Check(camera.Captured, "A fresh press must capture after interruption.");
        UnityEngine.Input.RightDown = false;
        camera.HasTarget = false;
        camera.SampleInput();
        Check(!camera.Captured && !camera.CharacterLookActive && Cursor.Restores == 2,
            "Target loss must release even after sampling earlier in the same frame.");

        UnityEngine.Time.frameCount = 8;
        camera.HasTarget = true;
        camera.SampleInput();
        Check(!camera.Captured, "A replacement target must not resume a cancelled drag.");

        UnityEngine.Time.frameCount = 9;
        Cursor.X = 710;
        Cursor.Y = 120;
        UnityEngine.Input.LeftHeld = UnityEngine.Input.LeftDown = true;
        UnityEngine.Input.RightHeld = false;
        camera.SampleInput();
        UnityEngine.Time.frameCount = 10;
        UnityEngine.Input.LeftHeld = UnityEngine.Input.LeftDown = false;
        camera.SampleInput();
        Check(Cursor.visible && Cursor.X == 710 && Cursor.Y == 120 && Cursor.Restores == 3,
            "Normal release must restore the position saved for this drag.");

        UnityEngine.Time.frameCount = 11;
        UnityEngine.Input.RightHeld = UnityEngine.Input.RightDown = true;
        camera.SampleInput();
        UnityEngine.Input.RightDown = false;
        camera.ChangeFocus(false);
        Check(!camera.Captured && Cursor.visible && Cursor.Restores == 3,
            "Losing application focus must release without moving the desktop pointer.");
        UnityEngine.Time.frameCount = 12;
        camera.ChangeFocus(true);
        camera.SampleInput();
        Check(!camera.Captured, "Regaining focus must require a new mouse press.");

        UnityEngine.Time.frameCount = 13;
        UnityEngine.Input.RightHeld = false;
        UnityEngine.Input.LeftHeld = UnityEngine.Input.LeftDown = true;
        UnityEngine.Input.MouseX = 0f;
        Cursor.X = 121;
        Cursor.Y = 183;
        float yawBeforeClick = camera.CameraYaw;
        camera.SampleInput();
        Check(!Cursor.visible && Cursor.lockState == CursorLockMode.None,
            "Free-look must hide immediately during a short click as well.");
        UnityEngine.Time.frameCount = 14;
        UnityEngine.Input.LeftHeld = UnityEngine.Input.LeftDown = false;
        Cursor.X = 123;
        Cursor.Y = 184;
        camera.SampleInput();
        Check(Cursor.visible && Cursor.X == 121 && Cursor.Y == 183
            && !camera.Captured && camera.CameraYaw == yawBeforeClick && !Cursor.RestoredWhileVisible,
            "A short click must restore its start point without rotating the view.");
    }
}
'@.Replace('__SAMPLE__', $sample.Value).Replace('__RELEASE__', $release.Value).Replace('__FOCUS__', $focus.Value)

Add-Type -TypeDefinition ($harness + "`n" + $cursor) -CompilerOptions '/define:UNITY_STANDALONE_WIN'
[CameraMovementInputSyncTests]::Run()
Write-Output 'Camera movement input sync tests passed.'
