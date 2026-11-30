
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class MultiplayerMenu : MonoBehaviour
{
    [Header("Panels")]
    [SerializeField] private GameObject mainMenuPanel;
    [SerializeField] private GameObject multiplayerPanel;
    [SerializeField] private GameObject hostGamePanel;
    [SerializeField] private GameObject joinGamePanel;

    [Header("Multiplayer Panel")]
    [SerializeField] private Button hostButton;
    [SerializeField] private Button joinButton;
    [SerializeField] private Button multiplayerBackButton;

    [Header("Host GamePanel")]
    [SerializeField] private Button hostBackButton;
    [SerializeField] private Button startGameButton;
    [SerializeField] private TMP_Text sessionCodeText;
    [SerializeField] private TMP_Text playerNumberText;
    [SerializeField] private TMP_Text hostStatusText;

    [Header("Join GamePanel")]
    [SerializeField] private Button joinBackButton;
    [SerializeField] private TMP_InputField sessionCodeInput;
    [SerializeField] private Button confirmJoinButton;
    [SerializeField] private TMP_Text joinStatusText;

    private SessionManager sessionManager;
    private bool busy;
    private bool joined;

    public TMP_InputField SessionCodeInput => sessionCodeInput;
    public Button ConfirmJoinButton => confirmJoinButton;

    private void Awake()
    {
        hostButton.onClick.AddListener(OpenHostPanel);
        joinButton.onClick.AddListener(OpenJoinPanel);
        multiplayerBackButton.onClick.AddListener(BackToMainMenu);

        hostBackButton.onClick.AddListener(BackToMultiplayer);
        startGameButton.onClick.AddListener(StartGame);

        joinBackButton.onClick.AddListener(BackToMultiplayer);
        confirmJoinButton.onClick.AddListener(JoinGame);
        sessionCodeInput.onValueChanged.AddListener(OnSessionCodeChanged);

        startGameButton.interactable = false;
        UpdateJoinButtonState();
    }

    private void OnEnable()
    {
        if (SessionManager.Instance != null)
        {
            sessionManager = SessionManager.Instance;
            sessionManager.PlayerCountChanged += UpdatePlayerCount;
        }
    }

    private void OnDisable()
    {
        if (sessionManager != null)
            sessionManager.PlayerCountChanged -= UpdatePlayerCount;
    }

    private void Start()
    {
        sessionManager = SessionManager.Instance;

        if (sessionManager == null)
        {
            Debug.LogError(
                "[MultiplayerMenu] SessionManager was not found in Start!"
            );
            return;
        }

        sessionManager.PlayerCountChanged -= UpdatePlayerCount;
        sessionManager.PlayerCountChanged += UpdatePlayerCount;

        Debug.Log("[MultiplayerMenu] SessionManager successfully connected!");
    }

    public void Open()
    {
        ShowPanel(multiplayerPanel);
    }

    private void ShowPanel(GameObject panel)
    {
        mainMenuPanel.SetActive(panel == mainMenuPanel);
        multiplayerPanel.SetActive(panel == multiplayerPanel);
        hostGamePanel.SetActive(panel == hostGamePanel);
        joinGamePanel.SetActive(panel == joinGamePanel);
    }

    private void OpenHostPanel()
    {
        if (busy) return;
        ShowPanel(hostGamePanel);

        sessionCodeText.text = "Creating session...";
        playerNumberText.text = "Players: 0 / 2";
        hostStatusText.text = "Preparing host session...";

        startGameButton.interactable = false;

        CreateHost();
    }

    private async void CreateHost()
    {
        sessionManager = SessionManager.Instance;

        if (sessionManager == null)
        {
            Debug.LogError("[MultiplayerMenu] SessionManager not found!");
            return;
        }

        try
        {
            SetBusy(true);
            string code = await sessionManager.CreateHostSessionAsync();
            if (this == null) return;
            sessionCodeText.text = code;
            UpdatePlayerCount(sessionManager.PlayerCount);
            if (hostGamePanel.activeInHierarchy)
            {
                var narration = FindAnyObjectByType<MenuNarration>();
                if (narration != null)
                    narration.Speak("Session created. Your join code is: "
                        + string.Join(". ", code.ToCharArray()) + ". Waiting for another player.");
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            if (this != null) hostStatusText.text = "Could not create session: " + e.Message;
        }
        finally { if (this != null) SetBusy(false); }
    }

    private void UpdatePlayerCount(int count)
    {
        if (playerNumberText != null)
            playerNumberText.text = $"Players: {count} / 2";

        if (hostStatusText != null)
        {
            hostStatusText.text = sessionManager != null && sessionManager.CanStartGame
                ? "Player connected! You can start the game."
                : count >= 2 ? "Connecting the second player..." : "Waiting for another player...";
        }

        if (startGameButton != null)
            startGameButton.interactable = !busy && sessionManager != null && sessionManager.CanStartGame;
    }

    private void StartGame()
    {
        if (busy || sessionManager == null || !sessionManager.CanStartGame) return;
        startGameButton.interactable = false;
        hostStatusText.text = "Starting game...";

        sessionManager.StartGame();
    }

    private async void JoinGame()
    {
        if (busy || joined) return;
        sessionManager = SessionManager.Instance;

        if (sessionManager == null)
        {
            Debug.LogError("[MultiplayerMenu] SessionManager not found!");
            return;
        }

        string code = sessionCodeInput.text.Trim();

        Debug.Log($"[MultiplayerMenu] Attempting to join with code: {code}");

        if (string.IsNullOrWhiteSpace(code))
        {
            joinStatusText.text = "Please enter a session code.";
            return;
        }

        SetBusy(true);
        joinStatusText.text = "Joining session...";

        try
        {
            Debug.Log("[MultiplayerMenu] Calling JoinSessionAsync...");

            await sessionManager.JoinSessionAsync(code);
            if (this == null) return;
            joined = true;
            Debug.Log("[MultiplayerMenu] Successfully joined session!");
            joinStatusText.text = "Joined! Waiting for the host to start...";
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            if (this != null) joinStatusText.text = "Could not join: " + e.Message;
        }
        finally
        {
            if (this != null) SetBusy(false);
        }
    }

    private void BackToMainMenu()
    {
        ShowPanel(mainMenuPanel);
    }

    private async void BackToMultiplayer()
    {
        if (busy) return;
        SetBusy(true);
        try
        {
            if (sessionManager != null) await sessionManager.LeaveSessionAsync();
        }
        catch (Exception e) { Debug.LogException(e); }
        finally
        {
            if (this != null)
            {
                joined = false;
                SetBusy(false);
                ShowPanel(multiplayerPanel);
            }
        }
    }

    private void OnDestroy()
    {
        if (hostButton != null)
            hostButton.onClick.RemoveListener(OpenHostPanel);

        if (joinButton != null)
            joinButton.onClick.RemoveListener(OpenJoinPanel);

        if (multiplayerBackButton != null)
            multiplayerBackButton.onClick.RemoveListener(BackToMainMenu);

        if (hostBackButton != null)
            hostBackButton.onClick.RemoveListener(BackToMultiplayer);

        if (startGameButton != null)
            startGameButton.onClick.RemoveListener(StartGame);

        if (joinBackButton != null)
            joinBackButton.onClick.RemoveListener(BackToMultiplayer);

        if (confirmJoinButton != null)
            confirmJoinButton.onClick.RemoveListener(JoinGame);

        if (sessionCodeInput != null)
            sessionCodeInput.onValueChanged.RemoveListener(OnSessionCodeChanged);
    }

    private void OpenJoinPanel()
    {
        if (busy) return;
        ShowPanel(joinGamePanel);
        sessionCodeInput.text = "";
        joinStatusText.text = "Enter your friend's session code.";
        UpdateJoinButtonState();
    }

    private void OnSessionCodeChanged(string _)
    {
        UpdateJoinButtonState();
    }

    private void UpdateJoinButtonState()
    {
        if (confirmJoinButton == null || sessionCodeInput == null) return;
        confirmJoinButton.interactable = !busy && !joined && !string.IsNullOrWhiteSpace(sessionCodeInput.text);
    }

    void SetBusy(bool value)
    {
        busy = value;
        hostBackButton.interactable = joinBackButton.interactable = !value;
        hostButton.interactable = joinButton.interactable = !value;
        sessionCodeInput.interactable = !value && !joined;
        startGameButton.interactable = !value && sessionManager != null && sessionManager.CanStartGame;
        UpdateJoinButtonState();
    }

}
