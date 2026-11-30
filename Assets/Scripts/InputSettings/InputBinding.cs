using System;
using UnityEngine;

namespace Game.InputSettings
{
    public enum InputBindingKind
    {
        Unbound,
        Button,
        WheelUp,
        WheelDown
    }

    [Flags]
    public enum BindingModifiers
    {
        None = 0,
        Shift = 1,
        Control = 2,
        Alt = 4
    }

    [Serializable]
    public struct InputBinding : IEquatable<InputBinding>
    {
        public InputBindingKind kind;
        public KeyCode key;
        public BindingModifiers modifiers;
        public KeyCode secondMouseButton;

        public static InputBinding ForKey(KeyCode key, BindingModifiers modifiers = BindingModifiers.None) =>
            new InputBinding { kind = InputBindingKind.Button, key = key, modifiers = modifiers };

        public static InputBinding MouseChord(KeyCode first, KeyCode second)
        {
            return new InputBinding
            {
                kind = InputBindingKind.Button,
                key = (int)first < (int)second ? first : second,
                secondMouseButton = (int)first < (int)second ? second : first
            };
        }

        public static InputBinding Wheel(bool up) =>
            new InputBinding { kind = up ? InputBindingKind.WheelUp : InputBindingKind.WheelDown };

        public bool IsBound => kind != InputBindingKind.Unbound;

        public bool Equals(InputBinding other) => kind == other.kind && key == other.key
            && modifiers == other.modifiers && secondMouseButton == other.secondMouseButton;

        public override bool Equals(object obj) => obj is InputBinding other && Equals(other);

        public override int GetHashCode() =>
            ((int)kind, (int)key, (int)modifiers, (int)secondMouseButton).GetHashCode();

        internal bool IsValid()
        {
            const BindingModifiers supported = BindingModifiers.Shift | BindingModifiers.Control | BindingModifiers.Alt;
            if ((modifiers & ~supported) != 0) return false;
            switch (kind)
            {
                case InputBindingKind.Unbound:
                case InputBindingKind.WheelUp:
                case InputBindingKind.WheelDown:
                    return key == KeyCode.None && secondMouseButton == KeyCode.None
                        && modifiers == BindingModifiers.None;
                case InputBindingKind.Button:
                    if (key == KeyCode.None || (int)key > (int)KeyCode.Mouse6
                        || !Enum.IsDefined(typeof(KeyCode), key)
                        || (GetModifier(key) & modifiers) != 0) return false;
                    return secondMouseButton == KeyCode.None
                        || (IsMouseButton(key) && IsMouseButton(secondMouseButton)
                            && (int)key < (int)secondMouseButton && modifiers == BindingModifiers.None);
                default:
                    return false;
            }
        }

        internal static BindingModifiers GetModifier(KeyCode value)
        {
            if (value == KeyCode.LeftShift || value == KeyCode.RightShift) return BindingModifiers.Shift;
            if (value == KeyCode.LeftControl || value == KeyCode.RightControl) return BindingModifiers.Control;
            if (value == KeyCode.LeftAlt || value == KeyCode.RightAlt) return BindingModifiers.Alt;
            return BindingModifiers.None;
        }

        private static bool IsMouseButton(KeyCode value) =>
            (int)value >= (int)KeyCode.Mouse0 && (int)value <= (int)KeyCode.Mouse6;

        public string DisplayName
        {
            get
            {
                if (kind == InputBindingKind.Unbound) return "未绑定";
                if (kind == InputBindingKind.WheelUp) return "滚轮向上";
                if (kind == InputBindingKind.WheelDown) return "滚轮向下";

                string label = "";
                if ((modifiers & BindingModifiers.Control) != 0) label += "Ctrl + ";
                if ((modifiers & BindingModifiers.Alt) != 0) label += "Alt + ";
                if ((modifiers & BindingModifiers.Shift) != 0) label += "Shift + ";
                label += KeyName(key);
                if (secondMouseButton != KeyCode.None) label += " + " + KeyName(secondMouseButton);
                return label;
            }
        }

        private static string KeyName(KeyCode value)
        {
            switch (value)
            {
                case KeyCode.Mouse0: return "鼠标左键";
                case KeyCode.Mouse1: return "鼠标右键";
                case KeyCode.Mouse2: return "鼠标中键";
                case KeyCode.UpArrow: return "↑";
                case KeyCode.LeftArrow: return "←";
                case KeyCode.DownArrow: return "↓";
                case KeyCode.RightArrow: return "→";
                case KeyCode.Space: return "空格";
                case KeyCode.Return: return "回车";
                case KeyCode.KeypadEnter: return "小键盘回车";
                case KeyCode.Escape: return "Esc";
                case KeyCode.LeftShift: return "左 Shift";
                case KeyCode.RightShift: return "右 Shift";
                default:
                    if ((int)value >= (int)KeyCode.Alpha0 && (int)value <= (int)KeyCode.Alpha9)
                        return ((int)value - (int)KeyCode.Alpha0).ToString();
                    if ((int)value >= (int)KeyCode.Keypad0 && (int)value <= (int)KeyCode.Keypad9)
                        return "小键盘 " + ((int)value - (int)KeyCode.Keypad0);
                    if (IsMouseButton(value)) return "鼠标键 " + ((int)value - (int)KeyCode.Mouse0 + 1);
                    return value.ToString();
            }
        }
    }
}
