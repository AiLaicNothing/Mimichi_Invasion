using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class Spectator_UI : MonoBehaviour
{
    [Header("References")]
    [Tooltip("The spectator panel. Turned on while the local player is dead.")]
    [SerializeField] private GameObject panel;
    [SerializeField] private TextMeshProUGUI youDiedText;
    [SerializeField] private TextMeshProUGUI moneyLostText;
    [Tooltip("Optional: name of the teammate being watched.")]
    [SerializeField] private TextMeshProUGUI spectatingText;
    [SerializeField] private Button previousButton;
    [SerializeField] private Button nextButton;

    [Header("Text")]
    [SerializeField] private string youDiedMessage = "YOU DIED";
    [Tooltip("{0} = money lost")]
    [SerializeField] private string moneyLostFormat = "-${0}";
    [Tooltip("Shown when nothing was lost (you had no money).")]
    [SerializeField] private string noMoneyLostMessage = "";
    [Tooltip("{0} = spectated player's name")]
    [SerializeField] private string spectatingFormat = "Spectating: {0}";
    [SerializeField] private string nobodyLeftMessage = "No teammates left alive";

    [Header("Fade (You died / money)")]
    [Tooltip("Seconds fully visible before starting to fade.")]
    [SerializeField] private float visibleTime = 2f;
    [Tooltip("Seconds to fade out.")]
    [SerializeField] private float fadeTime = 1f;

    private Player_Network local;
    private Player_Death localDeath;
    private Coroutine fadeRoutine;

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (previousButton != null) previousButton.onClick.AddListener(OnPreviousClicked);
        if (nextButton != null) nextButton.onClick.AddListener(OnNextClicked);

        if (panel != null) panel.SetActive(false);
        SetButtonsVisible(false);
    }

    private void OnEnable()
    {
        Player_Spectator.OnSpectateChanged += HandleSpectateChanged;
        Player_Network.WhenLocalReady(BindLocal);
    }

    private void OnDisable()
    {
        Player_Spectator.OnSpectateChanged -= HandleSpectateChanged;
        Unbind();
    }

    private void BindLocal(Player_Network player)
    {
        if (this == null || !isActiveAndEnabled) return;
        Unbind();

        local = player;
        if (local.Health != null) local.Health.OnDied += HandleLocalDied;
        localDeath = local.GetComponent<Player_Death>();
        if (localDeath != null) localDeath.OnMoneyLost += HandleMoneyLost;
    }

    private void Unbind()
    {
        if (local != null && local.Health != null) local.Health.OnDied -= HandleLocalDied;
        if (localDeath != null) localDeath.OnMoneyLost -= HandleMoneyLost;
        local = null;
        localDeath = null;
    }

    private void Update()
    {
        if (panel == null) return;

        // Shown while dead; hidden on revive and while the game over screen is up.
        bool show = local != null && local.Health != null && local.Health.IsDead && !Death_UI.IsShowing;
        if (panel.activeSelf != show) panel.SetActive(show);
    }

    // ------------------------------------------------------------------ events

    private void HandleLocalDied()
    {
        int lost = localDeath != null ? localDeath.LastMoneyLost : 0;
        ShowDeathMessages(lost);

        if (spectatingText != null) spectatingText.text = string.Empty;
        SetButtonsVisible(false);
    }

    // Player_Death applies the penalty during the same death event: refresh the amount.
    private void HandleMoneyLost(int lost)
    {
        if (moneyLostText != null) moneyLostText.text = FormatMoney(lost);
    }

    private void HandleSpectateChanged(Player_Network target)
    {
        bool dead = local != null && local.Health != null && local.Health.IsDead;

        if (spectatingText != null)
        {
            if (target != null) spectatingText.text = Loc.Format("spectate.watching", spectatingFormat, target.DisplayName);
            else spectatingText.text = dead && Player_Network.All.Count > 1 ? Loc.Get("spectate.nobody_left", nobodyLeftMessage) : string.Empty;
        }

        SetButtonsVisible(target != null);
    }

    // ------------------------------------------------------------------ buttons

    private void OnPreviousClicked()
    {
        Player_Spectator spectator = GetLocalSpectator();
        if (spectator != null) spectator.SpectatePrevious();
    }

    private void OnNextClicked()
    {
        Player_Spectator spectator = GetLocalSpectator();
        if (spectator != null) spectator.SpectateNext();
    }

    private Player_Spectator GetLocalSpectator() =>
        local != null ? local.GetComponent<Player_Spectator>() : null;

    private void SetButtonsVisible(bool visible)
    {
        if (previousButton != null) previousButton.gameObject.SetActive(visible);
        if (nextButton != null) nextButton.gameObject.SetActive(visible);
    }

    // ------------------------------------------------------------------ fade

    private void ShowDeathMessages(int moneyLost)
    {
        if (youDiedText != null) youDiedText.text = Loc.Get("death.you_died", youDiedMessage);
        if (moneyLostText != null) moneyLostText.text = FormatMoney(moneyLost);

        if (fadeRoutine != null) StopCoroutine(fadeRoutine);
        fadeRoutine = StartCoroutine(FadeOutMessages());
    }

    private IEnumerator FadeOutMessages()
    {
        SetMessagesAlpha(1f);
        SetMessagesActive(true);

        yield return new WaitForSeconds(visibleTime);

        float t = 0f;
        while (t < fadeTime)
        {
            t += Time.deltaTime;
            SetMessagesAlpha(1f - Mathf.Clamp01(t / fadeTime));
            yield return null;
        }

        // Fully gone: switch them off so they don't cover the view.
        SetMessagesAlpha(0f);
        SetMessagesActive(false);
        fadeRoutine = null;
    }

    private void SetMessagesAlpha(float alpha)
    {
        if (youDiedText != null) youDiedText.alpha = alpha;
        if (moneyLostText != null) moneyLostText.alpha = alpha;
    }

    private void SetMessagesActive(bool active)
    {
        if (youDiedText != null) youDiedText.gameObject.SetActive(active);
        if (moneyLostText != null) moneyLostText.gameObject.SetActive(active);
    }

    private string FormatMoney(int lost) =>
        lost > 0 ? string.Format(moneyLostFormat, lost) : noMoneyLostMessage;
}

