using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

public class InsertAccount_Controller : MonoBehaviour
{
    private const string url = "https://progra262jpgrupo2.samidareno.com/InsertAccount.php\n";

    public void SendRequest(string _username, string _password, string _nickname, Action<bool> callback)
    {
        StartCoroutine(Send(_username, _password, _nickname, callback));
    }

    private IEnumerator Send(string _username, string _password, string _nickname, Action<bool> callback)
    {
        WWWForm form = new WWWForm();

        form.AddField("_username", _username);
        form.AddField("_password", _password);
        form.AddField("_nickname", _nickname);

        using (UnityWebRequest www = UnityWebRequest.Post(url, form))
        {
            yield return www.SendWebRequest();

            // The PHP answers "Success" or "Error"
            bool success = www.result == UnityWebRequest.Result.Success && www.downloadHandler.text == "Success";

            if (success)
            {
                Debug.Log("Account created");
            }
            else
            {
                Debug.LogError("Error: " + www.error + " " + www.downloadHandler.text);
            }

            callback?.Invoke(success);
        }
    }
}
