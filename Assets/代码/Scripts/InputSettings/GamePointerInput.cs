using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Game.InputSettings
{
    internal static class GamePointerInput
    {
        private enum Phase { Press, Hold, Click, Drag, CameraHold }

        private sealed class WorldPress
        {
            public bool Owned;
            public bool Held;
            public bool Pressed;
            public bool Released;
            public bool ClickSuppressed;
            public bool CameraDragCancelled;
            public float DragDistance;
            public BindingModifiers Modifiers;
        }

        private static readonly GameInputAction[] WorldActions =
        {
            GameInputAction.MouseForward, GameInputAction.BasicAttack, GameInputAction.FreeLook,
            GameInputAction.SteerLook, GameInputAction.ToggleTarget, GameInputAction.PickUpLoot,
            GameInputAction.OpenTeleporter, GameInputAction.MapCameraOrbit
        };
        private static readonly Dictionary<KeyCode, WorldPress> Buttons = new Dictionary<KeyCode, WorldPress>();
        private static int sampledFrame = -1;
        private static int consumedScrollFrame = -1;
        private static int restoredCursorFrame = int.MinValue;
        private static float dragThreshold = 4f;

        internal static bool IsMouseKey(KeyCode key) =>
            (int)key >= (int)KeyCode.Mouse0 && (int)key <= (int)KeyCode.Mouse6;

        internal static KeyCode MouseKey(int index) => (KeyCode)((int)KeyCode.Mouse0 + index);

        internal static bool HasButton(InputBinding binding) => binding.kind == InputBindingKind.Button
            && binding.key != KeyCode.None;

        internal static bool RawHeld(InputBinding binding) => HasButton(binding) && Input.GetKey(binding.key)
            && (binding.secondMouseButton == KeyCode.None || Input.GetKey(binding.secondMouseButton));

        internal static bool RawDown(InputBinding binding) => HasButton(binding)
            && (binding.secondMouseButton == KeyCode.None
                ? Input.GetKeyDown(binding.key)
                : RawHeld(binding) && (Input.GetKeyDown(binding.key) || Input.GetKeyDown(binding.secondMouseButton)));

        internal static bool RawUp(InputBinding binding) => HasButton(binding)
            && (Input.GetKeyUp(binding.key)
                || (binding.secondMouseButton != KeyCode.None && Input.GetKeyUp(binding.secondMouseButton)));

        internal static void SetDragThreshold(float threshold) => dragThreshold = Mathf.Max(0f, threshold);

        internal static bool PressedInWorld(GameInputAction action) => ReadWorld(action, Phase.Press);
        internal static bool HeldInWorld(GameInputAction action) => ReadWorld(action, Phase.Hold);
        internal static bool ClickedInWorld(GameInputAction action) => ReadWorld(action, Phase.Click);
        internal static bool DraggedInWorld(GameInputAction action) => ReadWorld(action, Phase.Drag);
        internal static bool CameraHeldInWorld(GameInputAction action) => ReadWorld(action, Phase.CameraHold);

        internal static void CancelCameraDrags()
        {
            SampleWorld();
            CancelCameraDrag(GameInputAction.FreeLook);
            CancelCameraDrag(GameInputAction.SteerLook);
        }

        private static void CancelCameraDrag(GameInputAction action)
        {
            InputActionDefinition definition = InputActionCatalog.Get(action);
            for (int slot = 0; slot < definition.SlotCount; slot++)
            {
                InputBinding binding = GameKeyboardInput.GetBinding(action, slot);
                if (!Buttons.TryGetValue(binding.key, out WorldPress state) || !state.Owned
                    || (!state.Held && !state.Released)
                    || !GameKeyboardInput.ModifiersMatch(action, binding, state.Modifiers))
                    continue;

                state.CameraDragCancelled = true;
                state.ClickSuppressed = true;
            }
        }

        internal static Vector2 WorldMouseDelta => Time.frameCount <= restoredCursorFrame + 1
            ? Vector2.zero
            : new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));

        internal static void CursorPositionRestored() => restoredCursorFrame = Time.frameCount;

        internal static void SuppressClick(GameInputAction action)
        {
            SampleWorld();
            InputActionDefinition definition = InputActionCatalog.Get(action);
            for (int slot = 0; slot < definition.SlotCount; slot++)
            {
                InputBinding binding = GameKeyboardInput.GetBinding(action, slot);
                if (HasButton(binding) && Buttons.TryGetValue(binding.key, out WorldPress state))
                    state.ClickSuppressed = true;
            }
        }

        internal static float Scroll(GameInputAction positive, GameInputAction negative) =>
            ScrollAmount(positive) - ScrollAmount(negative);

        internal static float WheelDelta => consumedScrollFrame == Time.frameCount ? 0f : Input.mouseScrollDelta.y;

        internal static void ConsumeScroll() => consumedScrollFrame = Time.frameCount;

        internal static float ScrollAmount(GameInputAction action)
        {
            float result = 0f;
            float scroll = WheelDelta;
            InputActionDefinition definition = InputActionCatalog.Get(action);
            for (int slot = 0; slot < definition.SlotCount; slot++)
            {
                InputBinding binding = GameKeyboardInput.GetBinding(action, slot);
                if (binding.kind == InputBindingKind.WheelUp) result = Mathf.Max(result, scroll);
                else if (binding.kind == InputBindingKind.WheelDown) result = Mathf.Max(result, -scroll);
                else if ((IsMouseKey(binding.key) || !GameplayUiInputGuard.IsEditingText)
                    && !GameKeyboardInput.IsConsumed(binding.key) && RawDown(binding)
                    && GameKeyboardInput.ModifiersMatch(action, binding)) result = Mathf.Max(result, 1f);
            }
            return result;
        }

        internal static bool MatchesUi(GameInputAction action, PointerEventData eventData)
        {
            if (eventData == null) return false;
            InputActionDefinition definition = InputActionCatalog.Get(action);
            if (eventData.dragging && (definition.Gesture == InputGesture.Click
                || definition.Gesture == InputGesture.DoubleClick)) return false;
            if (GameMenuKeyboardInput.TryMatchPointer(action, eventData.button, out bool match)) return match;
            InputBinding button = InputBinding.ForKey(MouseKey((int)eventData.button));
            for (int slot = 0; slot < definition.SlotCount; slot++)
                if (button.IsBound && GameKeyboardInput.GetBinding(action, slot).Equals(button)) return true;
            return false;
        }

        private static bool ReadWorld(GameInputAction action, Phase phase)
        {
            SampleWorld();
            InputActionDefinition definition = InputActionCatalog.Get(action);
            for (int slot = 0; slot < definition.SlotCount; slot++)
            {
                InputBinding binding = GameKeyboardInput.GetBinding(action, slot);
                if (!HasButton(binding) || !Buttons.TryGetValue(binding.key, out WorldPress state)
                    || !state.Owned || !GameKeyboardInput.ModifiersMatch(action, binding, state.Modifiers)) continue;
                if (binding.secondMouseButton != KeyCode.None
                    && (!Buttons.TryGetValue(binding.secondMouseButton, out WorldPress second) || !second.Owned || !second.Held))
                    continue;
                if (phase == Phase.Press && state.Pressed) return true;
                if (phase == Phase.Hold && state.Held) return true;
                if (phase == Phase.CameraHold && state.Held && !state.CameraDragCancelled) return true;
                if (phase == Phase.Click && state.Released && !state.ClickSuppressed && state.DragDistance <= dragThreshold)
                    return true;
                if (phase == Phase.Drag && state.Held && state.DragDistance > dragThreshold
                    && (!state.CameraDragCancelled
                        || (action != GameInputAction.FreeLook && action != GameInputAction.SteerLook)))
                    return true;
            }
            return false;
        }

        private static void SampleWorld()
        {
            if (sampledFrame == Time.frameCount) return;
            sampledFrame = Time.frameCount;
            foreach (GameInputAction action in WorldActions)
            {
                for (int slot = 0; slot < InputActionCatalog.Get(action).SlotCount; slot++)
                {
                    InputBinding binding = GameKeyboardInput.GetBinding(action, slot);
                    if (!HasButton(binding)) continue;
                    AddButton(binding.key);
                    if (binding.secondMouseButton != KeyCode.None) AddButton(binding.secondMouseButton);
                }
            }
            bool blocked = GameplayUiInputGuard.BlocksWorldPointerInput;
            float movement = WorldMouseDelta.magnitude;
            BindingModifiers modifiers = GameKeyboardInput.ReadModifiers();
            foreach (var button in Buttons)
            {
                KeyCode key = button.Key;
                WorldPress state = button.Value;
                state.Pressed = Input.GetKeyDown(key);
                state.Released = Input.GetKeyUp(key);
                state.Held = Input.GetKey(key);
                if (state.Pressed)
                {
                    state.Owned = !blocked && !GameKeyboardInput.IsConsumed(key);
                    state.ClickSuppressed = false;
                    state.CameraDragCancelled = false;
                    state.DragDistance = 0f;
                    state.Modifiers = modifiers;
                }
                else if (!state.Held && !state.Released) state.Owned = false;
                if (state.Owned && (state.Held || state.Released)) state.DragDistance += movement;
                if (blocked && state.Released) state.Owned = false;
            }

            for (int slot = 0; slot < InputActionCatalog.Get(GameInputAction.MouseForward).SlotCount; slot++)
            {
                InputBinding binding = GameKeyboardInput.GetBinding(GameInputAction.MouseForward, slot);
                if (!RawHeld(binding) || !Buttons.TryGetValue(binding.key, out WorldPress first)
                    || !first.Owned || !GameKeyboardInput.ModifiersMatch(GameInputAction.MouseForward, binding, first.Modifiers))
                    continue;
                if (binding.secondMouseButton != KeyCode.None)
                {
                    if (!Buttons.TryGetValue(binding.secondMouseButton, out WorldPress second) || !second.Owned)
                        continue;
                    second.ClickSuppressed = true;
                }
                first.ClickSuppressed = true;
            }
        }

        private static void AddButton(KeyCode key)
        {
            if (!Buttons.ContainsKey(key)) Buttons.Add(key, new WorldPress());
        }
    }
}
