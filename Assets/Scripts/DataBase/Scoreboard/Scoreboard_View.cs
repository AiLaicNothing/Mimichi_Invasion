using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class Scoreboard_View : MonoBehaviour
{
    [SerializeField] private Button singleplayerButton;
    [SerializeField] private Button multiplayerButton;

    [SerializeField] private Transform content;          
    [SerializeField] private Scoreboard_Row rowPrefab;
    [SerializeField] private TextMeshProUGUI messageText;

    private Scoreboard_Controller controller;

    private void Awake()
    {
        controller = GetComponent<Scoreboard_Controller>();
    }

    private void OnEnable()
    {
        singleplayerButton.onClick.AddListener(OnSingleplayerButtonClicked);
        multiplayerButton.onClick.AddListener(OnMultiplayerButtonClicked);

        // Show singleplayer by default
        OnSingleplayerButtonClicked();
    }

    private void OnDisable()
    {
        singleplayerButton.onClick.RemoveListener(OnSingleplayerButtonClicked);
        multiplayerButton.onClick.RemoveListener(OnMultiplayerButtonClicked);
    }

    private void OnSingleplayerButtonClicked()
    {
        ClearRows();
        messageText.text = Loc.Get("common.loading", "Loading...");
        controller.GetScoreboard(0, OnCallback);
    }

    private void OnMultiplayerButtonClicked()
    {
        ClearRows();
        messageText.text = Loc.Get("common.loading", "Loading...");
        controller.GetScoreboard(1, OnCallback);
    }

    private void OnCallback(ScoreArrayModel result)
    {
        if (result == null)
        {
            messageText.text = Loc.Get("scoreboard.error", "Error loading the scoreboard");
            return;
        }

        if (result.data.Length == 0)
        {
            messageText.text = Loc.Get("scoreboard.empty", "No scores yet");
            return;
        }

        messageText.text = "";

        for (int i = 0; i < result.data.Length; i++)
        {
            Scoreboard_Row row = Instantiate(rowPrefab, content);
            row.Setup(i + 1, result.data[i]);
        }
    }

    private void ClearRows()
    {
        foreach (Transform child in content)
        {
            Destroy(child.gameObject);
        }
    }
}
