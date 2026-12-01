using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

public class Login_Controller : MonoBehaviour
{
    private const string url = "https://progra262jpgrupo2.samidareno.com/Login.php\n";

    public void SendRequest(string _username, string _password, Action<AccountModel> callback)
    {
        StartCoroutine(Send(_username, _password, callback));
    }

    private IEnumerator Send(string _username, string _password, Action<AccountModel> callback)
    {
        WWWForm form = new WWWForm();

        form.AddField("_username", _username);
        form.AddField("_password", _password);

        using (UnityWebRequest www = UnityWebRequest.Post(url, form))
        {
            yield return www.SendWebRequest();

            string text = www.downloadHandler.text;

            if (www.result == UnityWebRequest.Result.Success && text != "Error")
            {
                AccountModel account = JsonUtility.FromJson<AccountModel>(text);

                callback?.Invoke(account);
            }
            else
            {
                Debug.LogError("Error: " + www.error + " " + text);

                callback?.Invoke(null);
            }
        }
    }
}
