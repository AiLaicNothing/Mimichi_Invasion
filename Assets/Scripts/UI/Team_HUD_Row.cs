using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One player's entry in the team panel. Put this on the ROOT of the row prefab:
///
///   Team_Row (this component, + optional Image background)
///     ├─ Name_Text   (TextMeshProUGUI)
///     ├─ HP_Bar      (Slider)
///     └─ HP_Text     (TextMeshProUGUI, optional) "75 / 100" or "DEAD"
///
/// Team_HUD spawns one per player and calls Bind(). The row listens to that player's
/// health and name by itself. All look & feel (sizes, sprites, colors) is in the prefab.
/// </summary>
public class Team_HUD_Row : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private TextMeshProUGUI nameText;
    [Tooltip("Health bar. Its value is set 0..1 (min/max are forced to 0 and 1).")]
    [SerializeField] private Slider hpBar;
    [Tooltip("Optional: \"75 / 100\".")]
    [SerializeField] private TextMeshProUGUI hpText;
    [Tooltip("Optional: the bar's fill Image, recolored when low / dead. Empty = the Slider's Fill Rect image.")]
    [SerializeField] private Image barFill;
    [Tooltip("Optional: background highlighted while you spectate this player.")]
    [SerializeField] private Graphic background;

    [Header("Text")]
    [SerializeField] private string localSuffix = " (You)";
    [SerializeField] private string deadText = "DEAD";
    [Tooltip("{0} = current health, {1} = max health")]
    [SerializeField] private string hpFormat = "{0} / {1}";

    [Header("Colors")]
    [SerializeField] private Color healthyColor = new Color(0.35f, 0.85f, 0.4f);
    [SerializeField] private Color lowColor = new Color(0.95f, 0.3f, 0.25f);
    [Range(0f, 1f)]
    [SerializeField] private float lowThreshold = 0.3f;
    [SerializeField] private Color nameColor = Color.white;
    [SerializeField] private Color deadColor = new Color(0.6f, 0.6f, 0.6f);
    [SerializeField] private Color spectatedBackgroundColor = new Color(0.15f, 0.3f, 0.45f, 0.75f);

    public Player_Network Player { get; private set; }

    private Color normalBackgroundColor;

    private void Awake()
    {
        if (hpBar != null)
        {
            hpBar.interactable = false;          // display only
            hpBar.transition = Selectable.Transition.None;
            hpBar.minValue = 0f;
            hpBar.maxValue = 1f;
            hpBar.wholeNumbers = false;

            if (barFill == null && hpBar.fillRect != null) barFill = hpBar.fillRect.GetComponent<Image>();
        }

        if (background != null) normalBackgroundColor = background.color;
    }

    private void OnDestroy() => Unbind();

    // ------------------------------------------------------------------ binding

    public void Bind(Player_Network player)
    {
        Unbind();
        Player = player;
        if (Player == null) return;

        if (Player.Health != null) Player.Health.OnHealthChanged += HandleHealthChanged;
        Player.OnNameChanged += HandleNameChanged;
        Refresh();
    }

    public void Unbind()
    {
        if (Player == null) return;

        if (Player.Health != null) Player.Health.OnHealthChanged -= HandleHealthChanged;
        Player.OnNameChanged -= HandleNameChanged;
        Player = null;
    }

    private void HandleHealthChanged(float current, float max) => Refresh();
    private void HandleNameChanged(string newName) => Refresh();

    // ------------------------------------------------------------------ display

    public void Refresh()
    {
        if (Player == null) return;

        Player_Health health = Player.Health;
        bool dead = health != null && health.IsDead;
        float max = health != null ? Mathf.Max(1f, health.MaxHealth) : 1f;
        float cur = health != null ? Mathf.Max(0f, health.CurrentHealth) : 0f;
        float pct = Mathf.Clamp01(cur / max);

        if (nameText != null)
        {
            nameText.text = Player.DisplayName + (Player.IsLocal ? localSuffix : string.Empty);
            nameText.color = dead ? deadColor : nameColor;
        }

        if (hpBar != null) hpBar.SetValueWithoutNotify(pct);
        if (barFill != null) barFill.color = dead ? deadColor : (pct <= lowThreshold ? lowColor : healthyColor);

        if (hpText != null)
        {
            hpText.text = dead ? deadText : string.Format(hpFormat, Mathf.CeilToInt(cur), Mathf.CeilToInt(max));
            hpText.color = dead ? deadColor : nameColor;
        }

        if (background != null)
            background.color = Player_Spectator.Spectated == Player ? spectatedBackgroundColor : normalBackgroundColor;
    }
}
