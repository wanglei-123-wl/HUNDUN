using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DefaultExecutionOrder(100)]
[DisallowMultipleComponent]
public sealed class MonsterHealthBarPresenter : MonoBehaviour
{
    [SerializeField] private MonsterNetworkView monsterNetworkView;
    [SerializeField] private GameObject healthBarRoot;
    [SerializeField] private Image fillImage;
    [SerializeField] private TMP_Text healthText;
    [SerializeField] private bool hideWhenDead;

    private bool subscribed;
    private bool isSelected;
    private bool hasVisibleHealth;
    private MonsterOverheadUiReferences worldOverhead;
    private MonsterOverheadUiReferences screenOverhead;
    private MonsterNameplateLayer screenLayer;

    private bool ShouldShowOverhead => isSelected && hasVisibleHealth;

    private void Awake()
    {
        if (ResolveReferences())
        {
            SetHealthBarVisible(false);
        }
    }

    private void OnEnable()
    {
        if (!ResolveReferences())
        {
            return;
        }

        Subscribe();

        if (monsterNetworkView != null && monsterNetworkView.MaxHp > 0)
        {
            HandleHealthChanged(monsterNetworkView.CurrentHp, monsterNetworkView.MaxHp);
        }
    }

    private void OnDisable()
    {
        SetSelected(false);
        RemoveScreenNameplate();
        screenLayer = null;
        Unsubscribe();
    }

    private void LateUpdate()
    {
        if (worldOverhead == null)
            return;

        MonsterNameplateLayer layer = MonsterNameplateLayer.Active;
        if (screenLayer != layer)
        {
            RemoveScreenNameplate();
            screenLayer = layer;
        }

        SetHealthBarVisible(ShouldShowOverhead && layer == null);
        if (layer == null)
            return;

        if (!ShouldShowOverhead || !layer.TryProject(worldOverhead.transform.position, out Vector2 position))
        {
            SetScreenNameplateVisible(false);
            return;
        }

        if (screenOverhead == null)
            screenOverhead = layer.CreateNameplate(worldOverhead);

        screenOverhead.transform.localPosition = new Vector3(position.x, position.y, 0f);
        SetScreenNameplateVisible(true);
    }

    internal void SetSelected(bool selected)
    {
        isSelected = selected;
        RefreshWorldVisibility();

        if (!selected)
            SetScreenNameplateVisible(false);
    }

    private void RemoveScreenNameplate()
    {
        if (screenOverhead != null)
        {
            screenOverhead.Root.SetActive(false);
            Destroy(screenOverhead.Root);
        }
        screenOverhead = null;
    }

    private void SetScreenNameplateVisible(bool visible)
    {
        if (screenOverhead != null && screenOverhead.Root.activeSelf != visible)
            screenOverhead.Root.SetActive(visible);
    }

    private void HandleHealthChanged(int currentHp, int maxHp)
    {
        int safeMaxHp = Mathf.Max(0, maxHp);
        int safeCurrentHp = safeMaxHp > 0
            ? Mathf.Clamp(currentHp, 0, safeMaxHp)
            : 0;

        float fill = safeMaxHp > 0 ? Mathf.Clamp01(safeCurrentHp / (float)safeMaxHp) : 0f;
        string health = safeCurrentHp + " / " + safeMaxHp;
        if (fillImage != null)
            fillImage.fillAmount = fill;
        if (healthText != null)
            healthText.text = health;
        if (screenOverhead != null)
        {
            screenOverhead.FillImage.fillAmount = fill;
            screenOverhead.HealthText.text = health;
        }

        hasVisibleHealth = safeMaxHp > 0
            && (!hideWhenDead || safeCurrentHp > 0);
        RefreshWorldVisibility();
        if (!ShouldShowOverhead)
            SetScreenNameplateVisible(false);
    }

    private void RefreshWorldVisibility()
    {
        SetHealthBarVisible(ShouldShowOverhead && (worldOverhead == null || MonsterNameplateLayer.Active == null));
    }

    private bool ResolveReferences()
    {
        if (monsterNetworkView == null)
        {
            monsterNetworkView = GetComponent<MonsterNetworkView>();
        }

        if (monsterNetworkView == null)
        {
            monsterNetworkView = GetComponentInParent<MonsterNetworkView>();
        }

        MonsterOverheadUiReferences[] uiReferences =
            GetComponentsInChildren<MonsterOverheadUiReferences>(true);
        if (uiReferences.Length > 1)
        {
            Debug.LogError("Monster health bar found multiple overhead UI references.", this);
            return false;
        }

        worldOverhead = null;
        if (uiReferences.Length == 1)
        {
            MonsterOverheadUiReferences ui = uiReferences[0];
            if (!ui.HasRequiredReferences)
            {
                Debug.LogError("Monster overhead UI is missing its fill, health text, or name text reference.", ui);
                return false;
            }

            worldOverhead = ui;
            healthBarRoot = ui.Root;
            fillImage = ui.FillImage;
            healthText = ui.HealthText;
        }

        return true;
    }

    private void Subscribe()
    {
        if (subscribed || monsterNetworkView == null)
        {
            return;
        }

        monsterNetworkView.OnHealthChanged += HandleHealthChanged;
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed || monsterNetworkView == null)
        {
            return;
        }

        monsterNetworkView.OnHealthChanged -= HandleHealthChanged;
        subscribed = false;
    }

    private void SetHealthBarVisible(bool visible)
    {
        if (healthBarRoot != null && healthBarRoot.activeSelf != visible)
        {
            healthBarRoot.SetActive(visible);
        }
    }
}
