using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Game.InputSettings
{
    internal static class GameKeyboardInput
    {
        private static readonly KeyCode[] Keys = Enum.GetValues(typeof(KeyCode)).Cast<KeyCode>()
            .Where(IsKeyboardKey).Distinct().ToArray();
        private static readonly HashSet<KeyCode> ConsumedKeys = new HashSet<KeyCode>();
        private static int consumedBackFrame = -1;
        private static int lastSampledFrame = -1;
        private static int settingsClosedFrame = -1;

        internal static bool SettingsOpen { get; private set; }
        internal static bool CapturingBinding { get; set; }
        internal static bool OwnsWorldKeyboard => SettingsOpen || settingsClosedFrame == Time.frameCount;

        internal static void SetSettingsOpen(bool open)
        {
            SettingsOpen = open;
            if (!open)
            {
                CapturingBinding = false;
                settingsClosedFrame = Time.frameCount;
            }
        }

        internal static InputBinding GetBinding(GameInputAction action, int slot) =>
            GameInputSettings.Current.GetBinding(action, slot);

        internal static bool WasPressed(GameInputAction action) => IsActive(action, pressedThisFrame: true);
        internal static bool IsHeld(GameInputAction action) => IsActive(action, pressedThisFrame: false);

        internal static bool TryConsumeBack()
        {
            if (consumedBackFrame == Time.frameCount || GameplayUiInputGuard.BlocksWorldKeyboardInput
                || !WasPressed(GameInputAction.BackOrMenu)) return false;
            consumedBackFrame = Time.frameCount;
            return true;
        }

        internal static bool IsKeyboardBinding(InputBinding binding) =>
            binding.kind == InputBindingKind.Button && IsKeyboardKey(binding.key)
            && binding.secondMouseButton == KeyCode.None;

        internal static void RefreshConsumedKeys()
        {
            if (lastSampledFrame != Time.frameCount)
            {
                lastSampledFrame = Time.frameCount;
                ConsumedKeys.RemoveWhere(released => !Input.GetKey(released));
            }
        }

        internal static bool IsConsumed(KeyCode key)
        {
            RefreshConsumedKeys();
            return ConsumedKeys.Contains(key);
        }

        internal static void EatPressedKey(KeyCode key)
        {
            if (key == KeyCode.None || (!Input.GetKey(key) && !Input.GetKeyDown(key))) return;
            IsConsumed(key);
            ConsumedKeys.Add(key);
        }

        internal static bool ModifiersMatch(GameInputAction action, InputBinding binding)
        {
            return ModifiersMatch(action, binding, ReadModifiers());
        }

        internal static bool ModifiersMatch(GameInputAction action, InputBinding binding, BindingModifiers modifiers)
        {
            BindingModifiers held = modifiers & ~InputBinding.GetModifier(binding.key);
            if (binding.modifiers != BindingModifiers.None) return held == binding.modifiers;
            if (held == BindingModifiers.None) return true;

            // A plain key stays usable alongside held modifiers such as the walk/run toggle.
            // A configured chord for that key takes precedence within its input context.
            InputContext context = InputActionCatalog.Get(action).Context;
            foreach (InputActionDefinition other in InputActionCatalog.All)
            {
                if ((context & other.Context) == 0) continue;
                for (int slot = 0; slot < other.SlotCount; slot++)
                {
                    InputBinding alternative = GetBinding(other.Action, slot);
                    if (alternative.key == binding.key && alternative.modifiers == held) return false;
                }
            }
            return true;
        }

        internal static bool TryReadCandidate(ref KeyCode pendingModifier, out InputBinding binding)
        {
            if (Input.anyKeyDown)
            {
                foreach (KeyCode key in Keys)
                {
                    if (!Input.GetKeyDown(key)) continue;
                    if (InputBinding.GetModifier(key) != BindingModifiers.None)
                    {
                        pendingModifier = key;
                        continue;
                    }
                    binding = InputBinding.ForKey(key, ReadModifiers());
                    pendingModifier = KeyCode.None;
                    return true;
                }
            }

            if (pendingModifier != KeyCode.None && Input.GetKeyUp(pendingModifier))
            {
                binding = InputBinding.ForKey(pendingModifier);
                pendingModifier = KeyCode.None;
                return true;
            }
            binding = default;
            return false;
        }

        private static bool IsKeyboardKey(KeyCode key) => key != KeyCode.None && (int)key < (int)KeyCode.Mouse0;

        internal static BindingModifiers ReadModifiers()
        {
            BindingModifiers held = BindingModifiers.None;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) held |= BindingModifiers.Shift;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) held |= BindingModifiers.Control;
            if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) held |= BindingModifiers.Alt;
            return held;
        }

        private static bool IsActive(GameInputAction action, bool pressedThisFrame)
        {
            if (CapturingBinding) return false;
            InputActionDefinition definition = InputActionCatalog.Get(action);
            for (int slot = 0; slot < definition.SlotCount; slot++)
            {
                InputBinding binding = GetBinding(action, slot);
                if (!binding.IsBound || IsConsumed(binding.key) || IsConsumed(binding.secondMouseButton)) continue;
                bool pointer = !IsKeyboardBinding(binding);
                bool menuInput = definition.Context == InputContext.MenuNavigation
                    || action == GameInputAction.BackOrMenu
                    || (SettingsOpen && action == GameInputAction.OpenSettings);
                if (!menuInput && (GameMenuKeyboardInput.OwnsPointerKey(binding.key)
                    || GameMenuKeyboardInput.OwnsPointerKey(binding.secondMouseButton))) continue;
                if (pointer && !menuInput && GameplayUiInputGuard.BlocksWorldPointerInput) continue;
                if (binding.kind == InputBindingKind.WheelUp || binding.kind == InputBindingKind.WheelDown)
                {
                    float wheel = GamePointerInput.WheelDelta;
                    if (pressedThisFrame && (binding.kind == InputBindingKind.WheelUp ? wheel > 0f : wheel < 0f))
                        return true;
                    continue;
                }
                bool active = pressedThisFrame ? GamePointerInput.RawDown(binding) : GamePointerInput.RawHeld(binding);
                if (active && ModifiersMatch(action, binding)) return true;
            }
            return false;
        }
    }
}
