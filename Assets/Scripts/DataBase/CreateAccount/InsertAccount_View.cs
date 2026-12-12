using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class InsertAccount_View : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private TMP_InputField usernameInput;
    [SerializeField] private TMP_InputField passwordInput;
    [SerializeField] private TMP_InputField nicknameInput;
    [SerializeField] private Button createButton;
    [SerializeField] private Button backButton;
    [SerializeField] private TextMeshProUGUI messageText;

    [Header("Login")]
    [SerializeField] private Login_View loginView;

    private InsertAccount_Controller controller;

    private void Awake()
    {
        controller = GetComponent<InsertAccount_Controller>();
    }

    private void Start()
    {
        // Same sizes as the columns in the database
        usernameInput.characterLimit = 12;
        passwordInput.characterLimit = 18;
        nicknameInput.characterLimit = 16;

        passwordInput.contentType = TMP_InputField.ContentType.Password;

        createButton.onClick.AddListener(OnCreateButtonClicked);
        backButton.onClick.AddListener(OnBackButtonClicked);

        messageText.text = "";
    }

    private void OnCreateButtonClicked()
    {
        string username = usernameInput.text.Trim();
        string password = passwordInput.text;
        string nickname = nicknameInput.text.Trim();

        if (username.Length == 0 || password.Length == 0 || nickname.Length == 0)
        {
            messageText.text = Loc.Get("account.fill_fields", "Fill all the fields");
            return;
        }

        // Commas are used to separate the squad when saving a multiplayer score
        if (nickname.Contains(","))
        {
            messageText.text = Loc.Get("account.no_commas", "The nickname can't have commas");
            return;
        }

        createButton.interactable = false;
        messageText.text = Loc.Get("common.loading", "Loading...");

        controller.SendRequest(username, password, nickname, OnCallback);
    }

    private void OnCallback(bool success)
    {
        createButton.interactable = true;

        if (success)
        {
            usernameInput.text = "";
            passwordInput.text = "";
            nicknameInput.text = "";
            messageText.text = "";

            loginView.ShowLogin("Account created! Now log in");
        }
        else
        {
            messageText.text = Loc.Get("account.taken", "Error: the username or nickname is already used");
        }
    }

    private void OnBackButtonClicked()
    {
        messageText.text = "";
        loginView.ShowLogin("");
    }

    private void OnDestroy()
    {
        createButton.onClick.RemoveListener(OnCreateButtonClicked);
        backButton.onClick.RemoveListener(OnBackButtonClicked);
    }
}
