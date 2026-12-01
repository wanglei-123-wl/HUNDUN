using Game.InputSettings;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class MonsterInspectionPanelToggle : MonoBehaviour
{
    [SerializeField] private GameObject panelContent;

    private void Update()
    {
        if (panelContent == null || !GameKeyboardInput.WasPressed(GameInputAction.MonsterInspection)
            || GameplayUiInputGuard.BlocksWindowShortcuts)
            return;

        if (panelContent.activeSelf)
        {
            panelContent.SetActive(false);
            return;
        }

        LocalPlayerProvider provider = LocalPlayerProvider.Instance;
        Transform player = provider != null ? provider.PlayerTransform : null;
        if (player != null && player.TryGetComponent(out LocalPlayerCombatController combat)
            && combat.LockedTarget.EntityType == "monster")
            panelContent.SetActive(true);
    }
}
