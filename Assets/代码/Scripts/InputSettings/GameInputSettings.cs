using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Game.InputSettings
{
    public sealed class GameInputSettings
    {
        private const int FormatVersion = 1;
        private static GameInputSettings current;
        private readonly string path;
        private Dictionary<(GameInputAction Action, int Slot), InputBinding> overrides =
            new Dictionary<(GameInputAction Action, int Slot), InputBinding>();

        public static GameInputSettings Current => current ?? (current = new GameInputSettings(
            Path.Combine(Application.persistentDataPath, "Settings", "input-bindings.json")));

        public string LoadWarning { get; private set; }

        public GameInputSettings(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException(nameof(path));
            this.path = Path.GetFullPath(path);
            Load();
        }

        public InputBinding GetBinding(GameInputAction action, int slot)
        {
            InputActionDefinition definition = InputActionCatalog.Get(action);
            if (slot < 0 || slot >= definition.SlotCount) throw new ArgumentOutOfRangeException(nameof(slot));
            return ResolveBinding(definition, slot, overrides);
        }

        public bool TrySetBinding(GameInputAction action, int slot, InputBinding binding, out string error)
        {
            InputActionDefinition definition = InputActionCatalog.Get(action);
            if (slot < 0 || slot >= definition.SlotCount)
            {
                error = "键位位置无效";
                return false;
            }

            if (binding.Equals(ResolveBinding(definition, slot, overrides)))
            {
                error = null;
                return true;
            }

            var candidate = new Dictionary<(GameInputAction Action, int Slot), InputBinding>(overrides);
            candidate.Remove((action, slot));
            if (!binding.Equals(ResolveBinding(definition, slot, candidate)))
                candidate.Add((action, slot), binding);
            if (!Validate(candidate, out error)) return false;
            return TrySave(candidate, out error);
        }

        public bool TryRestoreDefaults(out string error) =>
            TrySave(new Dictionary<(GameInputAction Action, int Slot), InputBinding>(), out error);

        private static InputBinding ResolveBinding(InputActionDefinition definition, int slot,
            Dictionary<(GameInputAction Action, int Slot), InputBinding> values)
        {
            if (values.TryGetValue((definition.Action, slot), out InputBinding saved)) return saved;
            if (definition.InheritFrom is GameInputAction parent)
                return ResolveBinding(InputActionCatalog.Get(parent), slot, values);
            return slot < definition.Defaults.Count ? definition.Defaults[slot] : default;
        }

        private static bool Validate(Dictionary<(GameInputAction Action, int Slot), InputBinding> values,
            out string error)
        {
            var occupied = new List<(InputActionDefinition Definition, InputBinding Binding)>();
            foreach (InputActionDefinition definition in InputActionCatalog.All)
            {
                for (int slot = 0; slot < definition.SlotCount; slot++)
                {
                    InputBinding binding = ResolveBinding(definition, slot, values);
                    if (!binding.IsValid()
                        || ((binding.kind == InputBindingKind.WheelUp || binding.kind == InputBindingKind.WheelDown)
                            && definition.Gesture != InputGesture.Press))
                    {
                        error = $"「{definition.DisplayName}」需要能完成该操作的按键";
                        return false;
                    }
                    if (!binding.IsBound) continue;

                    foreach (var entry in occupied)
                    {
                        if (!Conflicts(definition, binding, entry.Definition, entry.Binding)) continue;
                        error = $"「{definition.DisplayName}」与「{entry.Definition.DisplayName}」的键位冲突"
                            + $"（{binding.DisplayName} / {entry.Binding.DisplayName}）";
                        return false;
                    }
                    occupied.Add((definition, binding));
                }
            }
            error = null;
            return true;
        }

        private static bool Conflicts(InputActionDefinition first, InputBinding a,
            InputActionDefinition second, InputBinding b)
        {
            if ((first.Context & second.Context) == 0) return false;

            if (a.Equals(b))
            {
                if (first.InheritFrom == second.Action || second.InheritFrom == first.Action) return false;
                if (first.Gesture == second.Gesture) return true;
                // Pointer capture separates dragging, double-clicking and a plain click.
                return !IsPointerGesture(first.Gesture) || !IsPointerGesture(second.Gesture);
            }

            // A lone modifier would fire before its chord could be recognized.
            return UsesModifierOf(b, a) || UsesModifierOf(a, b);
        }

        private static bool IsPointerGesture(InputGesture gesture) =>
            gesture == InputGesture.Click || gesture == InputGesture.DoubleClick || gesture == InputGesture.Drag;

        private static bool UsesModifierOf(InputBinding chord, InputBinding standalone) =>
            standalone.kind == InputBindingKind.Button && standalone.modifiers == BindingModifiers.None
            && standalone.secondMouseButton == KeyCode.None
            && (chord.modifiers & InputBinding.GetModifier(standalone.key)) != 0;

        private void Load()
        {
            if (!File.Exists(path)) return;
            try
            {
                SavedSettings document = JsonUtility.FromJson<SavedSettings>(File.ReadAllText(path));
                if (document == null || document.version != FormatVersion || document.bindings == null)
                    throw new FormatException("键位配置版本或结构无效");

                var loaded = new Dictionary<(GameInputAction Action, int Slot), InputBinding>();
                foreach (SavedBinding entry in document.bindings)
                {
                    if (entry == null || string.IsNullOrEmpty(entry.action))
                        throw new FormatException("键位配置包含空记录");
                    if (!Enum.TryParse(entry.action, out GameInputAction action)
                        || !string.Equals(Enum.GetName(typeof(GameInputAction), action), entry.action,
                            StringComparison.Ordinal)) continue;

                    var address = (action, entry.slot);
                    if (entry.slot < 0 || entry.slot >= InputActionCatalog.Get(action).SlotCount
                        || loaded.ContainsKey(address))
                        throw new FormatException("键位配置包含错误或重复的绑定位置");
                    loaded.Add(address, entry.binding);
                }

                var inspectionSlot = (GameInputAction.MonsterInspection, 0);
                InputActionDefinition inspection = InputActionCatalog.Get(GameInputAction.MonsterInspection);
                // Leave the new shortcut unbound if an existing custom binding already uses R.
                if (!loaded.ContainsKey(inspectionSlot) && loaded.Any(entry => Conflicts(
                    inspection, inspection.Defaults[0], InputActionCatalog.Get(entry.Key.Action), entry.Value)))
                    loaded.Add(inspectionSlot, default);

                var characterPanelSlot = (GameInputAction.CharacterPanel, 0);
                InputActionDefinition characterPanel = InputActionCatalog.Get(GameInputAction.CharacterPanel);
                // Keep Tab for older profiles that already assigned T to another action.
                if (!loaded.ContainsKey(characterPanelSlot) && loaded.Any(entry => Conflicts(
                    characterPanel, characterPanel.Defaults[0], InputActionCatalog.Get(entry.Key.Action), entry.Value)))
                    loaded.Add(characterPanelSlot, InputBinding.ForKey(KeyCode.Tab));

                var cycleSlot = (GameInputAction.CycleEnemyTarget, 0);
                InputActionDefinition cycle = InputActionCatalog.Get(GameInputAction.CycleEnemyTarget);
                if (!loaded.ContainsKey(cycleSlot) && loaded.Any(entry => Conflicts(
                    cycle, cycle.Defaults[0], InputActionCatalog.Get(entry.Key.Action), entry.Value)))
                    loaded.Add(cycleSlot, default);

                var pickupSlot = (GameInputAction.PickUpNearbyLoot, 0);
                InputActionDefinition pickup = InputActionCatalog.Get(GameInputAction.PickUpNearbyLoot);
                if (!loaded.ContainsKey(pickupSlot) && loaded.Any(entry => Conflicts(
                    pickup, pickup.Defaults[0], InputActionCatalog.Get(entry.Key.Action), entry.Value)))
                    loaded.Add(pickupSlot, default);

                var worldMapSlot = (GameInputAction.OpenWorldMap, 0);
                InputActionDefinition worldMap = InputActionCatalog.Get(GameInputAction.OpenWorldMap);
                if (!loaded.ContainsKey(worldMapSlot) && loaded.Any(entry => Conflicts(
                    worldMap, worldMap.Defaults[0], InputActionCatalog.Get(entry.Key.Action), entry.Value)))
                    loaded.Add(worldMapSlot, default);

                if (!Validate(loaded, out string error))
                {
                    var settingsShortcut = (GameInputAction.OpenSettings, 0);
                    if (loaded.ContainsKey(settingsShortcut)) throw new FormatException(error);

                    // Keep existing custom P bindings usable when the new default would conflict.
                    loaded.Add(settingsShortcut, InputBinding.ForKey(KeyCode.F10));
                    if (!Validate(loaded, out _)) throw new FormatException(error);
                }
                overrides = loaded;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is ArgumentException || exception is FormatException)
            {
                LoadWarning = $"已加载默认键位。{exception.Message}";
            }
        }

        private bool TrySave(Dictionary<(GameInputAction Action, int Slot), InputBinding> values, out string error)
        {
            string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var document = new SavedSettings
                {
                    version = FormatVersion,
                    bindings = values.OrderBy(entry => entry.Key.Action).ThenBy(entry => entry.Key.Slot)
                        .Select(entry => new SavedBinding
                        {
                            action = entry.Key.Action.ToString(),
                            slot = entry.Key.Slot,
                            binding = entry.Value
                        }).ToArray()
                };
                File.WriteAllText(temporaryPath, JsonUtility.ToJson(document, true));
                if (File.Exists(path))
                    File.Replace(temporaryPath, path, null);
                else
                    File.Move(temporaryPath, path);

                overrides = values;
                LoadWarning = null;
                error = null;
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                error = "保存键位失败。" + exception.Message;
                return false;
            }
            finally
            {
                try { File.Delete(temporaryPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [Serializable]
        private sealed class SavedSettings
        {
            public int version;
            public SavedBinding[] bindings;
        }

        [Serializable]
        private sealed class SavedBinding
        {
            public string action;
            public int slot;
            public InputBinding binding;
        }
    }
}
