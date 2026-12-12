using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Game over screen. When the player dies: stops the waves, waits a moment, then shows
/// waves survived, the equipped weapon and enemies killed, with Retry and Main Menu buttons.
/// Put this on an always-active object (e.g. the Canvas), NOT on the panel it shows.
/// </summary>
public class Death_UI : MonoBehaviour
{
    [SerializeField] private GameObject deathPanel;

    [Header("Texts")]
    [SerializeField] private TextMeshProUGUI wavesText;
    [SerializeField] private TextMeshProUGUI weaponText;
    [SerializeField] private TextMeshProUGUI killsText;
    [Tooltip("Optional: shows the weapon's icon. Hidden if the weapon has none.")]
    [SerializeField] private Image weaponIcon;

    [Header("Formats")]
    [Tooltip("{0} = waves survived (fully cleared), {1} = wave you died in")]
    [SerializeField] private string wavesFormat = "Waves survived: {0}";
    [SerializeField] private string weaponFormat = "Weapon: {0}";
    [SerializeField] private string killsFormat = "Enemies defeated: {0}";
    [SerializeField] private string noWeaponText = "None";

    [Header("Buttons")]
    [SerializeField] private Button retryButton;
    [SerializeField] private Button menuButton;
    [SerializeField] private string menuSceneName = "MainMenu";

    [Header("Timing")]
    [Tooltip("Seconds between dying and the panel appearing (let the death play out).")]
    [SerializeField] private float showDelay = 1.5f;
    [SerializeField] private float fadeInTime = 0.5f;

    public static bool IsShowing { get; private set; }

    private Player_Weapons playerWeapons;
    private bool gameOver;

    private void Awake()
    {
        if (retryButton != null) retryButton.onClick.AddListener(Retry);
        if (menuButton != null) menuButton.onClick.AddListener(GoToMenu);

        IsShowing = false;
        if (deathPanel != null) deathPanel.SetActive(false);
    }

    private void Start()
    {
        Player_Network.OnAnyPlayerDied += HandleSomeoneDied;
        Player_Network.OnPlayerRemoved += HandleSomeoneLeft;
        Player_Network.WhenLocalReady(p => { if (this != null) playerWeapons = p.Weapons; });
    }

    private void OnDestroy()
    {
        Player_Network.OnAnyPlayerDied -= HandleSomeoneDied;
        Player_Network.OnPlayerRemoved -= HandleSomeoneLeft;
        IsShowing = false;
    }

    private void HandleSomeoneDied(Player_Network who) => CheckTeamWipe();

    // A living teammate disconnecting can leave only dead players behind.
    private void HandleSomeoneLeft(Player_Network who) => CheckTeamWipe();

    private void CheckTeamWipe()
    {
        if (gameOver || !Player_Network.AllPlayersDead) return;
        gameOver = true;

        if (Wave_Manager.Instance != null) Wave_Manager.Instance.StopWaves();
        if (Game_Manager.Instance != null) Game_Manager.Instance.OnDefeat();

        StartCoroutine(ShowAfterDelay());
    }

    private IEnumerator ShowAfterDelay()
    {
        // Snapshot the weapon now, before anything can change it.
        Weapon weapon = playerWeapons != null ? playerWeapons.CurrentWeapon : null;

        yield return new WaitForSeconds(showDelay);

        FillStats(weapon);

        IsShowing = true;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;

        // Only singleplayer / the host can restart the match.
        if (retryButton != null) retryButton.gameObject.SetActive(Match_Flow.CanRestart);

        deathPanel.SetActive(true);

        // Fade in with a CanvasGroup if the panel has one.
        CanvasGroup group = deathPanel.GetComponent<CanvasGroup>();
        if (group != null)
        {
            float t = 0f;
            group.alpha = 0f;
            while (t < fadeInTime)
            {
                t += Time.unscaledDeltaTime;
                group.alpha = t / fadeInTime;
                yield return null;
            }
            group.alpha = 1f;
        }
    }

    private void FillStats(Weapon weapon)
    {
        Wave_Manager waves = Wave_Manager.Instance;
        int survived = waves != null ? waves.WavesCompleted : 0;
        int reached = waves != null ? waves.CurrentWave : 0;
        int kills = waves != null ? waves.EnemiesKilled : 0;

        if (wavesText != null) wavesText.text = Loc.Format("death.waves", wavesFormat, survived, reached);
        if (killsText != null) killsText.text = Loc.Format("death.kills", killsFormat, kills);

        string weaponName = Loc.Get("death.no_weapon", noWeaponText);
        if (weapon != null && weapon.Data != null)
            weaponName = string.IsNullOrEmpty(weapon.Data._name) ? weapon.Data.name : weapon.Data._name;

        if (weaponText != null) weaponText.text = Loc.Format("death.weapon", weaponFormat, weaponName);

        if (weaponIcon != null)
        {
            Sprite icon = weapon != null && weapon.Data != null ? weapon.Data.icon : null;
            weaponIcon.gameObject.SetActive(icon != null);
            if (icon != null) weaponIcon.sprite = icon;
        }
    }

    public void Retry()
    {
        if (!Match_Flow.CanRestart) return;
        ResetGlobalState();
        Match_Flow.Restart();
    }

    public void GoToMenu()
    {
        ResetGlobalState();
        Match_Flow.QuitToMenu(menuSceneName);
    }

    private void ResetGlobalState()
    {
        IsShowing = false;
        Time.timeScale = 1f;
        AudioListener.pause = false;
    }
}
