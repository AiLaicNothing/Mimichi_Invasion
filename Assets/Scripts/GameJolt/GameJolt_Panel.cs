using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class GameJolt_Panel : MonoBehaviour
{
    [SerializeField] private Button signInButton;
    [SerializeField] private Button signOutButton;
    [SerializeField] private Button trophiesButton;
    [SerializeField] private TextMeshProUGUI statusText;

    private void Awake()
    {
        signInButton.onClick.AddListener(() => GameJolt_Manager.SignIn(ok => Refresh()));
        signOutButton.onClick.AddListener(() => { GameJolt_Manager.SignOut(); Refresh(); });
        trophiesButton.onClick.AddListener(ShowTrophies);
    }

    // You need to be signed in to see your trophies.
    private void ShowTrophies()
    {
        if (GameJolt_Manager.IsSignedIn)
        {
            GameJolt_Manager.ShowTrophies();
            return;
        }

        GameJolt_Manager.SignIn(ok =>
        {
            Refresh();
            if (ok) GameJolt_Manager.ShowTrophies();
        });
    }

    private void OnEnable() => Refresh();

    private void Refresh()
    {
        bool signedIn = GameJolt_Manager.IsSignedIn;

        signInButton.gameObject.SetActive(!signedIn);
        signOutButton.gameObject.SetActive(signedIn);

        statusText.text = signedIn
            ? Loc.Format("gamejolt.connected", "Game Jolt: {0}", GameJolt_Manager.UserName)
            : Loc.Get("gamejolt.not_connected", "Game Jolt: not signed in");
    }
}
