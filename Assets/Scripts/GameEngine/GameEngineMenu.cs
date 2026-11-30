using UnityEngine;

public class GameEngineMenu : MonoBehaviour
{
    public void BackToMainMenu()
    {
        UnityEngine.SceneManagement.SceneManager.LoadScene("Main Menu");
    }
}
