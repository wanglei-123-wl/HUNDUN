using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Game.InputSettings
{
    // These names are persisted as IDs. Keep them stable when changing labels or display order.
    public enum GameInputAction
    {
        MoveForward, MoveLeft, MoveBackward, MoveRight, Jump, ToggleRun, ToggleAutoForward, Meditate,
        RollForward, RollLeft, RollRight, MouseForward,
        BasicAttack, Skill1, Skill2, Skill3, Skill4, Skill5, Skill6, Skill7,
        FreeLook, SteerLook, ZoomIn, ZoomOut,
        ToggleTarget, PickUpLoot, OpenTeleporter,
        CharacterPanel, Inventory, Cultivation, Alchemy, Forging, Market, BackOrMenu, OpenSettings,
        NavigateUp, NavigateLeft, NavigateDown, NavigateRight, Confirm, InterfaceClick, DragWindow,
        ItemDetail, DragItem, UseBagItem, EquipBagItem, UnequipWornItem, DragScrollBag,
        RemoveMaterial, CloseItemDetail, UseQuickbar, ScrollInterfaceUp, ScrollInterfaceDown,
        MapCameraPanUp, MapCameraPanLeft, MapCameraPanDown, MapCameraPanRight,
        MapCameraFast, MapCameraReset, MapCameraOrbit, MapCameraZoomIn, MapCameraZoomOut,
        MonsterInspection, CycleEnemyTarget, PickUpNearbyLoot, OpenWorldMap
    }

    public enum InputGesture
    {
        Press,
        Hold,
        Click,
        DoubleClick,
        DoubleTap,
        Drag
    }

    [Flags]
    public enum InputContext
    {
        WorldGround = 1 << 0,
        WorldUnit = 1 << 1,
        WorldLoot = 1 << 2,
        WorldTeleporter = 1 << 3,
        World = WorldGround | WorldUnit | WorldLoot | WorldTeleporter,
        InterfaceControl = 1 << 4,
        Bag = 1 << 5,
        Equipment = 1 << 6,
        Material = 1 << 7,
        Detail = 1 << 8,
        Quickbar = 1 << 9,
        WindowTitle = 1 << 10,
        Interface = InterfaceControl | Bag | Equipment | Material | Detail | Quickbar | WindowTitle,
        MenuNavigation = 1 << 11,
        MapCamera = 1 << 12,
        Shortcut = World | Interface | MapCamera
    }

    public sealed class InputActionDefinition
    {
        public GameInputAction Action { get; }
        public string Group { get; }
        public string DisplayName { get; }
        public InputContext Context { get; }
        public InputGesture Gesture { get; }
        public IReadOnlyList<InputBinding> Defaults { get; }
        public GameInputAction? InheritFrom { get; }
        public int SlotCount => Math.Max(2, Defaults.Count);

        internal InputActionDefinition(GameInputAction action, string group, string displayName,
            InputContext context, InputGesture gesture, InputBinding[] defaults,
            GameInputAction? inheritFrom = null)
        {
            Action = action;
            Group = group;
            DisplayName = displayName;
            Context = context;
            Gesture = gesture;
            Defaults = Array.AsReadOnly(defaults);
            InheritFrom = inheritFrom;
        }
    }

    public static class InputActionCatalog
    {
        private const string Movement = "移动";
        private const string Combat = "战斗";
        private const string Camera = "镜头";
        private const string Interaction = "交互";
        private const string Interface = "界面";
        private const string MapCamera = "地图镜头";

        private static readonly InputActionDefinition[] Definitions =
        {
            Define(GameInputAction.MoveForward, Movement, "前进", InputContext.World, InputGesture.Hold, KeyCode.W, KeyCode.UpArrow),
            Define(GameInputAction.MoveLeft, Movement, "左移", InputContext.World, InputGesture.Hold, KeyCode.A, KeyCode.LeftArrow),
            Define(GameInputAction.MoveBackward, Movement, "后退", InputContext.World, InputGesture.Hold, KeyCode.S, KeyCode.DownArrow),
            Define(GameInputAction.MoveRight, Movement, "右移", InputContext.World, InputGesture.Hold, KeyCode.D, KeyCode.RightArrow),
            Define(GameInputAction.Jump, Movement, "跳跃", InputContext.World, InputGesture.Press, KeyCode.Space),
            Define(GameInputAction.ToggleRun, Movement, "切换走路和奔跑", InputContext.World, InputGesture.Press, KeyCode.LeftShift, KeyCode.RightShift),
            Define(GameInputAction.ToggleAutoForward, Movement, "持续前进", InputContext.World, InputGesture.Press, KeyCode.E),
            Define(GameInputAction.Meditate, Movement, "打坐", InputContext.World, InputGesture.Press, KeyCode.Q),
            Roll(GameInputAction.RollForward, "向前翻滚", GameInputAction.MoveForward),
            Roll(GameInputAction.RollLeft, "向左翻滚", GameInputAction.MoveLeft),
            Roll(GameInputAction.RollRight, "向右翻滚", GameInputAction.MoveRight),
            new InputActionDefinition(GameInputAction.MouseForward, Movement, "双键前进", InputContext.World,
                InputGesture.Hold, new[] { InputBinding.MouseChord(KeyCode.Mouse0, KeyCode.Mouse1) }),

            Define(GameInputAction.BasicAttack, Combat, "普通攻击", InputContext.World, InputGesture.Click, KeyCode.Mouse0),
            Define(GameInputAction.CycleEnemyTarget, Combat, "切换目标", InputContext.World, InputGesture.Press, KeyCode.Tab),
            Define(GameInputAction.MonsterInspection, Combat, "探查目标", InputContext.Shortcut, InputGesture.Press, KeyCode.R),
            Define(GameInputAction.Skill1, Combat, "技能槽 1", InputContext.World, InputGesture.Press, KeyCode.Alpha1),
            Define(GameInputAction.Skill2, Combat, "技能槽 2", InputContext.World, InputGesture.Press, KeyCode.Alpha2),
            Define(GameInputAction.Skill3, Combat, "技能槽 3", InputContext.World, InputGesture.Press, KeyCode.Alpha3),
            Define(GameInputAction.Skill4, Combat, "技能槽 4", InputContext.World, InputGesture.Press, KeyCode.Alpha4),
            Define(GameInputAction.Skill5, Combat, "技能槽 5", InputContext.World, InputGesture.Press, KeyCode.Alpha5),
            Define(GameInputAction.Skill6, Combat, "技能槽 6", InputContext.World, InputGesture.Press, KeyCode.Alpha6),
            Define(GameInputAction.Skill7, Combat, "技能槽 7", InputContext.World, InputGesture.Press, KeyCode.Alpha7),

            Define(GameInputAction.FreeLook, Camera, "拖动自由视角", InputContext.World, InputGesture.Drag, KeyCode.Mouse0),
            Define(GameInputAction.SteerLook, Camera, "拖动视角和角色方向", InputContext.World, InputGesture.Drag, KeyCode.Mouse1),
            Scroll(GameInputAction.ZoomIn, Camera, "拉近视角", InputContext.World, true),
            Scroll(GameInputAction.ZoomOut, Camera, "拉远视角", InputContext.World, false),
            Define(GameInputAction.ToggleTarget, Interaction, "锁定或取消目标", InputContext.WorldUnit, InputGesture.Click, KeyCode.Mouse1),
            Define(GameInputAction.PickUpLoot, Interaction, "拾取掉落", InputContext.WorldLoot, InputGesture.Click, KeyCode.Mouse2, KeyCode.Mouse1),
            Define(GameInputAction.PickUpNearbyLoot, Interaction, "拾取附近掉落", InputContext.World, InputGesture.Press, KeyCode.F),
            Define(GameInputAction.OpenTeleporter, Interaction, "打开传送", InputContext.WorldTeleporter, InputGesture.Click, KeyCode.Mouse1),

            Shortcut(GameInputAction.CharacterPanel, "人物面板", KeyCode.T),
            Shortcut(GameInputAction.OpenWorldMap, "打开地图", KeyCode.M),
            Shortcut(GameInputAction.Inventory, "背包", KeyCode.B),
            Shortcut(GameInputAction.Cultivation, "修炼", KeyCode.C),
            Shortcut(GameInputAction.Alchemy, "炼丹", KeyCode.X),
            Shortcut(GameInputAction.Forging, "锻造", KeyCode.Z),
            Shortcut(GameInputAction.Market, "玩家市场", KeyCode.V),
            Define(GameInputAction.BackOrMenu, Interface, "返回或系统菜单",
                InputContext.Shortcut | InputContext.MenuNavigation, InputGesture.Press, KeyCode.Escape),
            Shortcut(GameInputAction.OpenSettings, "打开设置", KeyCode.P),
            Define(GameInputAction.NavigateUp, Interface, "界面向上", InputContext.MenuNavigation, InputGesture.Hold, KeyCode.UpArrow, KeyCode.W),
            Define(GameInputAction.NavigateLeft, Interface, "界面向左", InputContext.MenuNavigation, InputGesture.Hold, KeyCode.LeftArrow, KeyCode.A),
            Define(GameInputAction.NavigateDown, Interface, "界面向下", InputContext.MenuNavigation, InputGesture.Hold, KeyCode.DownArrow, KeyCode.S),
            Define(GameInputAction.NavigateRight, Interface, "界面向右", InputContext.MenuNavigation, InputGesture.Hold, KeyCode.RightArrow, KeyCode.D),
            Define(GameInputAction.Confirm, Interface, "界面确认", InputContext.MenuNavigation, InputGesture.Press, KeyCode.Return, KeyCode.KeypadEnter, KeyCode.Space),
            Define(GameInputAction.InterfaceClick, Interface, "点击普通界面控件", InputContext.InterfaceControl, InputGesture.Click, KeyCode.Mouse0),
            Define(GameInputAction.DragWindow, Interface, "拖动窗口", InputContext.WindowTitle, InputGesture.Drag, KeyCode.Mouse0),
            Define(GameInputAction.ItemDetail, Interface, "查看物品详情",
                InputContext.Bag | InputContext.Equipment | InputContext.Material, InputGesture.Click, KeyCode.Mouse0),
            Define(GameInputAction.DragItem, Interface, "拖动物品",
                InputContext.Bag | InputContext.Equipment | InputContext.Material | InputContext.Quickbar, InputGesture.Drag, KeyCode.Mouse0),
            Define(GameInputAction.UseBagItem, Interface, "使用或学习背包物品", InputContext.Bag, InputGesture.DoubleClick, KeyCode.Mouse0),
            Define(GameInputAction.EquipBagItem, Interface, "穿戴背包装备", InputContext.Bag, InputGesture.Click, KeyCode.Mouse1),
            Define(GameInputAction.UnequipWornItem, Interface, "卸下已穿戴装备", InputContext.Equipment, InputGesture.Click, KeyCode.Mouse1),
            Define(GameInputAction.DragScrollBag, Interface, "拖动滚动背包", InputContext.Bag, InputGesture.Drag, KeyCode.Mouse1),
            Define(GameInputAction.RemoveMaterial, Interface, "移除炼丹或锻造材料", InputContext.Material, InputGesture.Click, KeyCode.Mouse1),
            Define(GameInputAction.CloseItemDetail, Interface, "关闭物品详情", InputContext.Detail, InputGesture.Click, KeyCode.Mouse1),
            Define(GameInputAction.UseQuickbar, Interface, "使用道具快捷栏", InputContext.Quickbar, InputGesture.Click, KeyCode.Mouse0),
            Scroll(GameInputAction.ScrollInterfaceUp, Interface, "向上滚动界面", InputContext.Interface, true),
            Scroll(GameInputAction.ScrollInterfaceDown, Interface, "向下滚动界面", InputContext.Interface, false),

            Define(GameInputAction.MapCameraPanUp, MapCamera, "镜头向前平移", InputContext.MapCamera, InputGesture.Hold, KeyCode.W),
            Define(GameInputAction.MapCameraPanLeft, MapCamera, "镜头向左平移", InputContext.MapCamera, InputGesture.Hold, KeyCode.A),
            Define(GameInputAction.MapCameraPanDown, MapCamera, "镜头向后平移", InputContext.MapCamera, InputGesture.Hold, KeyCode.S),
            Define(GameInputAction.MapCameraPanRight, MapCamera, "镜头向右平移", InputContext.MapCamera, InputGesture.Hold, KeyCode.D),
            Define(GameInputAction.MapCameraFast, MapCamera, "加快镜头平移", InputContext.MapCamera, InputGesture.Hold, KeyCode.LeftShift),
            Define(GameInputAction.MapCameraReset, MapCamera, "复位地图镜头", InputContext.MapCamera, InputGesture.Press, KeyCode.Home),
            Define(GameInputAction.MapCameraOrbit, MapCamera, "旋转地图镜头", InputContext.MapCamera, InputGesture.Drag, KeyCode.Mouse1),
            Scroll(GameInputAction.MapCameraZoomIn, MapCamera, "拉近地图镜头", InputContext.MapCamera, true),
            Scroll(GameInputAction.MapCameraZoomOut, MapCamera, "拉远地图镜头", InputContext.MapCamera, false)
        };

        private static readonly Dictionary<GameInputAction, InputActionDefinition> ByAction =
            Definitions.ToDictionary(definition => definition.Action);

        public static IReadOnlyList<InputActionDefinition> All { get; } = Array.AsReadOnly(Definitions);

        public static InputActionDefinition Get(GameInputAction action) => ByAction[action];

        private static InputActionDefinition Define(GameInputAction action, string group, string name,
            InputContext context, InputGesture gesture, params KeyCode[] keys)
        {
            return new InputActionDefinition(action, group, name, context, gesture,
                Array.ConvertAll(keys, key => InputBinding.ForKey(key)));
        }

        private static InputActionDefinition Roll(GameInputAction action, string name, GameInputAction movement)
        {
            return new InputActionDefinition(action, Movement, name, InputContext.World,
                InputGesture.DoubleTap, Array.Empty<InputBinding>(), movement);
        }

        private static InputActionDefinition Shortcut(GameInputAction action, string name, KeyCode key) =>
            Define(action, Interface, name, InputContext.Shortcut, InputGesture.Press, key);

        private static InputActionDefinition Scroll(GameInputAction action, string group, string name,
            InputContext context, bool up)
        {
            return new InputActionDefinition(action, group, name, context, InputGesture.Press,
                new[] { InputBinding.Wheel(up) });
        }
    }
}
