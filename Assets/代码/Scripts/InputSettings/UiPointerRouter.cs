using System.Collections.Generic;
using Game.Alchemy.Presentation;
using Game.Cultivation.Presentation;
using Game.Forging.Presentation;
using Game.Inventory;
using Game.Inventory.Presentation.V2;
using Game.UI.ItemDetail;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.InputSettings
{
    internal sealed class UiPointerRouter
    {
        private sealed class Channel
        {
            internal InputBinding Binding;
            internal bool Pressed;
            internal bool Held;
            internal bool Released;
            internal readonly HashSet<GameInputAction> Actions = new HashSet<GameInputAction>();
        }

        private readonly Channel[] channels = { new Channel(), new Channel(), new Channel() };
        private readonly List<RaycastResult> hits = new List<RaycastResult>();
        private readonly HashSet<KeyCode> scrollKeys = new HashSet<KeyCode>();
        private PointerEventData probe;
        private int sampledFrame = -1;
        private bool scrollOnUi;
        private bool fixedSettingsInput;

        internal bool IsHeld(int index) => Read(index)?.Held == true;
        internal bool IsPressed(int index) => Read(index)?.Pressed == true;
        internal bool IsReleased(int index) => Read(index)?.Released == true;

        internal bool OwnsKey(KeyCode key)
        {
            if (key == KeyCode.None) return false;
            Sample();
            foreach (Channel channel in channels)
                if (channel.Binding.IsBound && (channel.Binding.key == key || channel.Binding.secondMouseButton == key))
                    return true;
            return scrollKeys.Contains(key);
        }

        internal bool TryMatch(PointerEventData.InputButton button, GameInputAction action, out bool match)
        {
            Channel channel = Read((int)button);
            match = channel != null && channel.Actions.Contains(action);
            return channel != null && channel.Binding.IsBound;
        }

        internal Vector2 ScrollDelta()
        {
            Sample();
            if (fixedSettingsInput) return new Vector2(0, GamePointerInput.WheelDelta);
            if (!scrollOnUi || GameKeyboardInput.CapturingBinding) return Vector2.zero;
            return new Vector2(0, GamePointerInput.Scroll(GameInputAction.ScrollInterfaceUp,
                GameInputAction.ScrollInterfaceDown));
        }

        private Channel Read(int index)
        {
            if (index < 0 || index >= channels.Length) return null;
            Sample();
            return channels[index];
        }

        private void Sample()
        {
            if (sampledFrame == Time.frameCount) return;
            sampledFrame = Time.frameCount;
            scrollKeys.RemoveWhere(key => !Input.GetKey(key));
            foreach (Channel channel in channels)
            {
                channel.Pressed = false;
                channel.Released = channel.Held && !GamePointerInput.RawHeld(channel.Binding);
                channel.Held = channel.Binding.IsBound && GamePointerInput.RawHeld(channel.Binding);
                if (!channel.Held && !channel.Released)
                {
                    channel.Binding = default;
                    channel.Actions.Clear();
                }
            }

            GameObject hit = HitUi();
            scrollOnUi = hit != null;
            fixedSettingsInput = hit != null && hit.GetComponentInParent<OperationSettingsWindow>() != null;
            if (!scrollOnUi) return;
            if (fixedSettingsInput)
            {
                Assign(InputBinding.ForKey(KeyCode.Mouse0), InputContext.InterfaceControl, primary: true);
                return;
            }
            if (GameKeyboardInput.CapturingBinding) return;
            CaptureScrollKeys(GameInputAction.ScrollInterfaceUp);
            CaptureScrollKeys(GameInputAction.ScrollInterfaceDown);

            InputContext context = ContextAt(hit, out GameInputAction primary);
            InputActionDefinition primaryDefinition = InputActionCatalog.Get(primary);
            for (int slot = 0; slot < primaryDefinition.SlotCount; slot++)
            {
                InputBinding binding = GameKeyboardInput.GetBinding(primary, slot);
                if (GameKeyboardInput.ModifiersMatch(primary, binding))
                    Assign(binding, context, primary: true);
            }

            foreach (InputActionDefinition definition in InputActionCatalog.All)
            {
                if (definition.Action == primary || !IsUiAction(definition, context)) continue;
                for (int slot = 0; slot < definition.SlotCount; slot++)
                {
                    InputBinding binding = GameKeyboardInput.GetBinding(definition.Action, slot);
                    if (GameKeyboardInput.ModifiersMatch(definition.Action, binding))
                        Assign(binding, context, primary: false);
                }
            }
        }

        private void Assign(InputBinding binding, InputContext context, bool primary)
        {
            if (!GamePointerInput.RawDown(binding) || GameKeyboardInput.IsConsumed(binding.key)
                || GameKeyboardInput.IsConsumed(binding.secondMouseButton)
                || (GameplayUiInputGuard.IsEditingText && !GamePointerInput.IsMouseKey(binding.key))) return;
            foreach (Channel occupied in channels)
                if (occupied.Binding.Equals(binding)) return;

            int end = primary ? 1 : channels.Length;
            for (int index = primary ? 0 : 1; index < end; index++)
            {
                Channel channel = channels[index];
                if (channel.Binding.IsBound) continue;
                channel.Binding = binding;
                channel.Pressed = true;
                channel.Held = GamePointerInput.RawHeld(binding);
                channel.Released = GamePointerInput.RawUp(binding);
                foreach (InputActionDefinition definition in InputActionCatalog.All)
                {
                    if (!IsUiAction(definition, context)) continue;
                    for (int slot = 0; slot < definition.SlotCount; slot++)
                    {
                        if (!GameKeyboardInput.GetBinding(definition.Action, slot).Equals(binding)) continue;
                        channel.Actions.Add(definition.Action);
                        break;
                    }
                }
                return;
            }
        }

        private GameObject HitUi()
        {
            EventSystem system = EventSystem.current;
            if (system == null) return null;
            if (probe == null) probe = new PointerEventData(system);
            probe.Reset();
            probe.position = Input.mousePosition;
            hits.Clear();
            system.RaycastAll(probe, hits);
            foreach (RaycastResult hit in hits)
                if (hit.gameObject != null && hit.module is GraphicRaycaster) return hit.gameObject;
            return null;
        }

        private static bool IsUiAction(InputActionDefinition definition, InputContext context) =>
            (definition.Context & context) != 0
            && (definition.Gesture == InputGesture.Click || definition.Gesture == InputGesture.DoubleClick
                || definition.Gesture == InputGesture.Drag);

        private void CaptureScrollKeys(GameInputAction action)
        {
            InputActionDefinition definition = InputActionCatalog.Get(action);
            for (int slot = 0; slot < definition.SlotCount; slot++)
            {
                InputBinding binding = GameKeyboardInput.GetBinding(action, slot);
                if (!GamePointerInput.RawDown(binding) || GameKeyboardInput.IsConsumed(binding.key)
                    || (GameplayUiInputGuard.IsEditingText && !GamePointerInput.IsMouseKey(binding.key))
                    || GameKeyboardInput.IsConsumed(binding.secondMouseButton)
                    || !GameKeyboardInput.ModifiersMatch(action, binding)) continue;
                scrollKeys.Add(binding.key);
                if (binding.secondMouseButton != KeyCode.None)
                    scrollKeys.Add(binding.secondMouseButton);
            }
        }

        private static InputContext ContextAt(GameObject hit, out GameInputAction primary)
        {
            primary = GameInputAction.ItemDetail;
            if (hit.GetComponentInParent<InventorySlotView>() != null) return InputContext.Bag;
            if (hit.GetComponentInParent<InventoryEquipmentSlotView>() != null) return InputContext.Equipment;
            if (hit.GetComponentInParent<快捷栏图标显示控制器>() != null)
            {
                primary = GameInputAction.UseQuickbar;
                return InputContext.Quickbar;
            }
            if (hit.GetComponentInParent<AlchemyMaterialSlotView>() != null
                || hit.GetComponentInParent<锻造材料格子视图>() != null
                || hit.GetComponentInParent<ItemDetailHoverTrigger>()?.HasDetailSource == true)
                return InputContext.Material;
            primary = GameInputAction.InterfaceClick;
            InputContext context = InputContext.InterfaceControl | InputContext.WindowTitle;
            if (hit.GetComponentInParent<ItemDetailPanelDragHandle>() != null) context |= InputContext.Detail;
            if (hit.GetComponentInParent<InventoryBagRightDragScroll>() != null) context |= InputContext.Bag;
            if (hit.GetComponentInParent<AlchemyPanelView>() != null
                || hit.GetComponentInParent<锻造面板视图>() != null
                || hit.GetComponentInParent<CultivationMaterialDropTarget>() != null) context |= InputContext.Material;
            return context;
        }
    }
}
