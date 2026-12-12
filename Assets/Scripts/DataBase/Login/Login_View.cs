using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class Login_View : MonoBehaviour
{
    [Header("Panels")]
    [SerializeField] private GameObject loginPanel;
    [SerializeField] private GameObject createAccountPanel;

    [Header("UI")]
    [SerializeField] private TMP_InputField usernameInput;
    [SerializeField] private TMP_InputField passwordInput;
    [SerializeField] private Button loginButton;
    [SerializeField] private Button createAccountButton;
    [SerializeField] private TextMeshProUGUI messageText;

    private Login_Controller controller;

    private void Awake()
    {
        controller = GetComponent<Login_Controller>();
    }

    private void Start()
    {
        passwordInput.contentType = TMP_InputField.ContentType.Password;

        loginButton.onClick.AddListener(OnLoginButtonClicked);
        createAccountButton.onClick.AddListener(OnCreateAccountButtonClicked);

        loginPanel.SetActive(true);
        createAccountPanel.SetActive(false);
        messageText.text = "";
    }

    private void OnLoginButtonClicked()
    {
        string username = usernameInput.text.Trim();
        string password = passwordInput.text;

        if (username.Length == 0 || password.Length == 0)
        {
            messageText.text = Loc.Get("login.fill_fields", "Write your username and password");
            return;
        }

        loginButton.interactable = false;
        messageText.text = Loc.Get("common.loading", "Loading...");

        controller.SendRequest(username, password, OnCallback);
    }

    private void OnCallback(AccountModel account)
    {
        if (account != null)
        {
            // Save who logged in and go to the menu
            Account_Session._account_ID = account._account_ID;
            Account_Session._nickname = account._nickname;

            SceneManager.LoadScene("MainMenu");
        }
        else
        {
            messageText.text = Loc.Get("login.wrong_credentials", "Wrong username or password");
            loginButton.interactable = true;
        }
    }

    private void OnCreateAccountButtonClicked()
    {
        loginPanel.SetActive(false);
        createAccountPanel.SetActive(true);
    }

    // The Create Account panel calls this to come back
    public void ShowLogin(string message)
    {
        createAccountPanel.SetActive(false);
        loginPanel.SetActive(true);
        messageText.text = message;
    }

    private void OnDestroy()
    {
        loginButton.onClick.RemoveListener(OnLoginButtonClicked);
        createAccountButton.onClick.RemoveListener(OnCreateAccountButtonClicked);
    }
}
