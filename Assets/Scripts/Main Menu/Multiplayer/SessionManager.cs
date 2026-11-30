
using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Netcode;
using Unity.Services.Core;
using Unity.Services.Authentication;
using Unity.Services.Multiplayer;

public class SessionManager : MonoBehaviour
{
    public static SessionManager Instance { get; private set; }

    public bool IsInitialized { get; private set; }
    public bool IsAuthenticated { get; private set; }

    public string PlayerId =>
        IsAuthenticated ? AuthenticationService.Instance.PlayerId : null;

    public string CurrentJoinCode =>
        currentSession != null ? currentSession.Code : null;

    public event Action<int> PlayerCountChanged;

    [SerializeField] private string gameplayScene = "Test Scene";

    private Task initializationTask;
    private ISession currentSession;
    private bool isLoadingGameplay;
    private NetworkManager subscribedNetwork;
    private Task leavingTask;

    public int PlayerCount => currentSession != null ? currentSession.PlayerCount : 0;
    public bool CanStartGame => currentSession != null && currentSession.IsHost &&
        subscribedNetwork != null && subscribedNetwork.IsHost &&
        subscribedNetwork.ConnectedClientsIds.Count >= 2 && PlayerCount >= 2 && !isLoadingGameplay;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        initializationTask = InitializeServices();
    }

    private async Task InitializeServices()
    {
        try
        {
            Debug.Log("[SessionManager] Initializing Unity Services...");

            await UnityServices.InitializeAsync();
            IsInitialized = true;

            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();

            IsAuthenticated = AuthenticationService.Instance.IsSignedIn;

            Debug.Log($"[SessionManager] Signed in! Player ID: {PlayerId}");
        }
        catch (Exception e)
        {
            IsInitialized = false;
            IsAuthenticated = false;
            Debug.LogError($"[SessionManager] Initialization failed: {e}");
        }
    }

    private async Task EnsureReady()
    {
        if (initializationTask != null)
            await initializationTask;

        if (!IsInitialized || !IsAuthenticated)
            throw new InvalidOperationException(
                "Unity Services or Authentication is not ready.");
    }

    private void PrepareNetworkManager()
    {
        if (NetworkManager.Singleton == null)
            throw new InvalidOperationException(
                "No NetworkManager found. Make sure it exists in the Main Menu scene.");

        // Keep the NetworkManager alive when NGO changes scenes.
        DontDestroyOnLoad(NetworkManager.Singleton.gameObject);
        if (subscribedNetwork != NetworkManager.Singleton)
        {
            UnsubscribeNetwork();
            subscribedNetwork = NetworkManager.Singleton;
            subscribedNetwork.OnClientConnectedCallback += OnNetworkPlayerChanged;
            subscribedNetwork.OnClientDisconnectCallback += OnNetworkPlayerChanged;
        }
    }

    public async Task<string> CreateHostSessionAsync()
    {
        await EnsureReady();
        PrepareNetworkManager();

        if (currentSession != null)
            throw new InvalidOperationException(
                "You are already in a multiplayer session.");

        Debug.Log("[SessionManager] Creating host session...");

        var options = new SessionOptions
        {
            MaxPlayers = 2
        }.WithRelayNetwork();

        currentSession = await MultiplayerService.Instance.CreateSessionAsync(options);
        currentSession.PlayerJoined += OnPlayerJoined;
        currentSession.PlayerHasLeft += OnPlayerJoined;
        isLoadingGameplay = false;
        PlayerCountChanged?.Invoke(currentSession.PlayerCount);
        return currentSession.Code;
    }

    public async Task JoinSessionAsync(string joinCode)
    {
        await EnsureReady();
        PrepareNetworkManager();

        if (currentSession != null)
            throw new InvalidOperationException(
                "You are already in a multiplayer session.");

        if (string.IsNullOrWhiteSpace(joinCode))
            throw new ArgumentException("Please enter a join code.");

        Debug.Log($"[SessionManager] Joining session with code: {joinCode}");

        currentSession =
            await MultiplayerService.Instance.JoinSessionByCodeAsync(
                joinCode.Trim().ToUpperInvariant());
        currentSession.PlayerJoined += OnPlayerJoined;
        currentSession.PlayerHasLeft += OnPlayerJoined;

        Debug.Log($"[SessionManager] Joined session: {currentSession.Id}");
        Debug.Log("[SessionManager] Waiting for the host to start the game...");
    }

    private void OnPlayerJoined(string playerId)
    {
        Debug.Log($"[SessionManager] Player joined: {playerId}");

        if (currentSession == null || !currentSession.IsHost)
            return;

        Debug.Log($"[SessionManager] Players in session: {currentSession.PlayerCount}");

        PlayerCountChanged?.Invoke(currentSession.PlayerCount);
    }

    public void StartGame()
    {
        if (currentSession == null || !currentSession.IsHost)
        {
            Debug.LogWarning("[SessionManager] Only the host can start the game.");
            return;
        }

        if (!CanStartGame)
        {
            Debug.LogWarning("[SessionManager] Waiting for another player.");
            return;
        }

        if (isLoadingGameplay)
            return;

        if (NetworkManager.Singleton == null ||
            NetworkManager.Singleton.SceneManager == null)
        {
            Debug.LogError("[SessionManager] Network scene management is unavailable.");
            return;
        }

        isLoadingGameplay = true;
        // Multiplayer is a separate run; it must never consume a pending
        // single-player load or write into the last selected save slot.
        SaveGames.ActiveSlot = 0;
        SaveGames.LaunchPending = false;
        SaveGames.PendingLoad = null;
        Time.timeScale = 1f;

        var status = NetworkManager.Singleton.SceneManager.LoadScene(
            gameplayScene,
            LoadSceneMode.Single);

        if (status != SceneEventProgressStatus.Started)
        {
            isLoadingGameplay = false;
            Debug.LogError($"[SessionManager] Scene load failed: {status}");
        }
    }

    void OnNetworkPlayerChanged(ulong _) => PlayerCountChanged?.Invoke(PlayerCount);

    public Task LeaveSessionAsync()
    {
        if (leavingTask != null && !leavingTask.IsCompleted) return leavingTask;
        leavingTask = LeaveSessionCore();
        return leavingTask;
    }

    async Task LeaveSessionCore()
    {
        var departing = currentSession;
        currentSession = null;
        isLoadingGameplay = false;
        if (departing != null)
        {
            departing.PlayerJoined -= OnPlayerJoined;
            departing.PlayerHasLeft -= OnPlayerJoined;
        }
        try { if (departing != null) await departing.LeaveAsync(); }
        finally
        {
            if (subscribedNetwork != null && subscribedNetwork.IsListening) subscribedNetwork.Shutdown();
            UnsubscribeNetwork();
            PlayerCountChanged?.Invoke(0);
        }
    }

    void UnsubscribeNetwork()
    {
        if (subscribedNetwork == null) return;
        subscribedNetwork.OnClientConnectedCallback -= OnNetworkPlayerChanged;
        subscribedNetwork.OnClientDisconnectCallback -= OnNetworkPlayerChanged;
        subscribedNetwork = null;
    }

    void OnDestroy()
    {
        if (Instance != this) return;
        if (currentSession != null)
        {
            currentSession.PlayerJoined -= OnPlayerJoined;
            currentSession.PlayerHasLeft -= OnPlayerJoined;
        }
        UnsubscribeNetwork();
        Instance = null;
    }
}
