using UnityEngine;
using UnityEngine.EventSystems;

namespace Game.InputSettings
{
    internal sealed class GameMenuKeyboardInput : BaseInput
    {
        private static GameMenuKeyboardInput active;
        private StandaloneInputModule module;
        private readonly UiPointerRouter pointer = new UiPointerRouter();

        internal void Bind(StandaloneInputModule inputModule)
        {
            module = inputModule;
            module.inputOverride = this;
            active = this;
        }

        protected override void OnDestroy()
        {
            if (active == this) active = null;
            base.OnDestroy();
        }

        internal static bool TryMatchPointer(GameInputAction action, PointerEventData.InputButton button, out bool match)
        {
            match = false;
            return active != null && active.pointer.TryMatch(button, action, out match);
        }

        internal static bool OwnsPointerKey(KeyCode key) => active != null && active.pointer.OwnsKey(key);

        internal static bool PrimaryPressed()
        {
            InputActionDefinition definition = InputActionCatalog.Get(GameInputAction.InterfaceClick);
            for (int slot = 0; slot < definition.SlotCount; slot++)
            {
                InputBinding binding = GameKeyboardInput.GetBinding(GameInputAction.InterfaceClick, slot);
                if (GamePointerInput.RawDown(binding)
                    && GameKeyboardInput.ModifiersMatch(GameInputAction.InterfaceClick, binding)) return true;
            }
            return false;
        }

        public override bool GetMouseButton(int button) => pointer.IsHeld(button);
        public override bool GetMouseButtonDown(int button) => pointer.IsPressed(button);
        public override bool GetMouseButtonUp(int button) => pointer.IsReleased(button);
        public override Vector2 mouseScrollDelta => pointer.ScrollDelta();

        public override float GetAxisRaw(string axisName)
        {
            if (module == null || (axisName != module.horizontalAxis && axisName != module.verticalAxis))
                return base.GetAxisRaw(axisName);
            if (GameKeyboardInput.CapturingBinding || GameplayUiInputGuard.IsEditingText) return 0f;
            return axisName == module.horizontalAxis
                ? Axis(GameInputAction.NavigateRight, GameInputAction.NavigateLeft)
                : Axis(GameInputAction.NavigateUp, GameInputAction.NavigateDown);
        }

        public override bool GetButtonDown(string buttonName)
        {
            if (module == null) return base.GetButtonDown(buttonName);
            if (buttonName == module.submitButton)
            {
                return !GameplayUiInputGuard.IsEditingText && GameKeyboardInput.WasPressed(GameInputAction.Confirm);
            }
            if (buttonName == module.cancelButton)
            {
                // The settings window handles its own return action before EventSystem dispatch.
                return !GameKeyboardInput.OwnsWorldKeyboard && !GameplayUiInputGuard.IsEditingText
                    && GameKeyboardInput.WasPressed(GameInputAction.BackOrMenu);
            }
            if (buttonName == module.horizontalAxis)
            {
                return PressedAxis(GameInputAction.NavigateLeft, GameInputAction.NavigateRight);
            }
            if (buttonName == module.verticalAxis)
            {
                return PressedAxis(GameInputAction.NavigateUp, GameInputAction.NavigateDown);
            }
            return base.GetButtonDown(buttonName);
        }

        private static float Axis(GameInputAction positive, GameInputAction negative) =>
            (GameKeyboardInput.IsHeld(positive) ? 1f : 0f) - (GameKeyboardInput.IsHeld(negative) ? 1f : 0f);

        private static bool PressedAxis(GameInputAction first, GameInputAction second) =>
            !GameplayUiInputGuard.IsEditingText && (GameKeyboardInput.WasPressed(first) || GameKeyboardInput.WasPressed(second));
    }
}
