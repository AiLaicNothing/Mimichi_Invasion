using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Game Jolt buttons for any menu (main menu, login scene, pause menu).
/// Every field is optional: hook up only the ones you placed.
/// Sign in / sign out swap automatically depending on the state.
/// </summary>
public class GameJolt_Panel : MonoBehaviour
{
    [SerializeField] private Button signInButton;
    [SerializeField] private Button signOutButton;
    [Tooltip("Opens the trophy list (achievement board). Asks to sign in first if needed.")]
    [SerializeField] private Button trophiesButton;
    [Tooltip("Shows 'Game Jolt: <user>' or 'not signed in'.")]
    [SerializeField] private TextMeshProUGUI statusText;

    private void Awake()
    {
        if (signInButton != null) signInButton.onClick.AddListener(SignIn);
        if (signOutButton != null) signOutButton.onClick.AddListener(GameJolt_Manager.SignOut);
        if (trophiesButton != null) trophiesButton.onClick.AddListener(GameJolt_Manager.ShowTrophies);
    }

    private void OnEnable()
    {
        GameJolt_Manager.StateChanged += Refresh;
        Loc.Changed += Refresh;
        Refresh();
    }

    private void OnDisable()
    {
        GameJolt_Manager.StateChanged -= Refresh;
        Loc.Changed -= Refresh;
    }

    private void SignIn()
    {
        if (!GameJolt_Manager.IsConfigured)
        {
            SetStatus(Loc.Get("gamejolt.not_configured", "Game Jolt is not configured"));
            return;
        }

        GameJolt_Manager.ShowSignIn(ok =>
        {
            if (!ok) SetStatus(Loc.Get("gamejolt.sign_in_failed", "Could not sign in to Game Jolt"));
            else Refresh();
        });
    }

    private void Refresh()
    {
        bool signedIn = GameJolt_Manager.IsSignedIn;

        if (signInButton != null) signInButton.gameObject.SetActive(!signedIn);
        if (signOutButton != null) signOutButton.gameObject.SetActive(signedIn);
        if (trophiesButton != null) trophiesButton.interactable = GameJolt_Manager.IsConfigured;

        SetStatus(signedIn
            ? Loc.Format("gamejolt.connected", "Game Jolt: {0}", GameJolt_Manager.UserName)
            : Loc.Get("gamejolt.not_connected", "Game Jolt: not signed in"));
    }

    private void SetStatus(string text)
    {
        if (statusText != null) statusText.text = text;
    }
}
