using TMPro;
using Unity.Services.Multiplayer;
using UnityEngine;

// When the game is lost it saves the score:
//   Singleplayer -> your nickname
//   Multiplayer  -> only the host saves it, with the nicknames of the whole squad
public class InsertScore_View : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI messageText; // optional, on the death panel

    private InsertScore_Controller controller;
    private bool alreadySent;

    private void Awake()
    {
        controller = GetComponent<InsertScore_Controller>();
    }

    private void Start()
    {
        if (messageText != null) messageText.text = "";

        Game_Manager.Instance.onDefeat += OnDefeat;
    }

    private void OnDefeat()
    {
        if (alreadySent) return;

        // CanRestart is true in singleplayer and for the host.
        // So the other players don't send the same score again.
        if (!Match_Flow.CanRestart) return;

        if (!Account_Session.IsLoggedIn())
        {
            Debug.LogWarning("Not logged in, the score is not saved");
            return;
        }

        alreadySent = true;

        int waves = Wave_Manager.Instance.WavesCompleted;
        int kills = Wave_Manager.Instance.EnemiesKilled;

        int mode;
        string players;

        ISession session = Session_Manager.Instance != null ? Session_Manager.Instance.ActiveSession : null;

        if (session == null)
        {
            // Singleplayer
            mode = 0;
            players = Account_Session._nickname;
        }
        else
        {
            // Multiplayer: the lobby name of each player is their nickname
            mode = 1;
            players = "";

            foreach (IReadOnlyPlayer player in session.Players)
            {
                if (players != "") players += ",";
                players += Session_Manager.GetPlayerName(player);
            }
        }

        if (messageText != null) messageText.text = Loc.Get("score.saving", "Saving score...");

        controller.SendRequest(waves, kills, mode, players, OnCallback);
    }

    private void OnCallback(bool success)
    {
        if (messageText == null) return;

        if (success)
        {
            messageText.text = Loc.Get("score.saved", "Score saved!");
        }
        else
        {
            messageText.text = Loc.Get("score.error", "Error saving score");
        }
    }

    private void OnDestroy()
    {
        if (Game_Manager.Instance != null) Game_Manager.Instance.onDefeat -= OnDefeat;
    }
}
