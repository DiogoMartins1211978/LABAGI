using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

public class CardSystem : MonoBehaviour
{
    public enum Mode { Exploration, Combat, DeckBuilder }

    [Header("Cards")]
    public List<CardData> collection = new List<CardData>();
    public List<CardData> deck = new List<CardData>();

    [Header("Rules")]
    public int deckSize = 8;
    public int minDeckRequired = 5;
    public int handSize = 4;

    [Header("Turns")]
    public bool autoStartNextTurn = false;
    public float nextTurnDelay = 0.5f;

    [Header("Movement & Camera Freeze")]
    [Tooltip("Freeze player movement and camera when in Deck Builder or Combat modes")]
    public bool freezePlayerInMenus = true;
    [Tooltip("Tag of the player object to find for freezing movement/camera")]
    public string playerTag = "Player";

    [Header("Input Action Names (Matches your Input Actions Asset)")]
    public string previousAction = "Previous";
    public string nextAction = "Next";
    public string confirmAction = "Interact";
    public string removeAction = "Remove";
    public string toggleModeAction = "ToggleDeck";

    [Header("Direct Hand Select Action Names")]
    public string slot1Action = "SelectSlot1";
    public string slot2Action = "SelectSlot2";
    public string slot3Action = "SelectSlot3";
    public string slot4Action = "SelectSlot4";

    public Mode CurrentMode { get; private set; } = Mode.Exploration;
    public bool IsPlayerTurn { get; private set; }
    public IReadOnlyList<CardInstance> Hand => hand;
    public CardData NextCard => queue.Count > 0 ? queue.Peek().Data : null;
    public int SelectedIndex => selected;

    public event Action TurnStarted;
    public event Action<CardData> CardPlayed;
    public event Action TurnEnded;
    public event Action StateChanged;

    readonly List<CardInstance> hand = new List<CardInstance>();
    readonly Queue<CardInstance> queue = new Queue<CardInstance>();
    int selected;
    float nextTurnTimer = -1f;

    readonly List<CardData> browsable = new List<CardData>();
    int browseIndex;
    bool bookDeckOpen;
    public bool IsBookDeckOpen => bookDeckOpen;
    public void SetBookDeckOpen(bool open) => bookDeckOpen = open && CurrentMode != Mode.Combat;

    [SerializeField] private PlayerHealth playerHealth;

    private Enemy activeEnemy;
    bool externalControls;

    public void ConfigureExternalControls(PlayerHealth health)
    {
        playerHealth = health;
        externalControls = true;
        // CombatController locks room movement; never disable tracked rig scripts.
        freezePlayerInMenus = false;
    }

    public void SelectRelativeCard(int direction)
    {
        if (!PauseMenuController.BlocksGameplayInput && CurrentMode == Mode.Combat) MoveSelection(direction);
    }

    public void PlaySelectedCard()
    {
        if (CurrentMode == Mode.Combat && hand.Count > 0 && queue.Count > 0) PlaySelected();
    }

    public void SetActiveEnemy(Enemy enemy)
    {
        activeEnemy = enemy;
    }

    [Serializable]
    public struct CardInstance
    {
        public CardData Data;
        public int Level;

        public CardInstance(CardData data, int level)
        {
            Data = data;
            Level = level;
        }
    }

    InputAction prev, next, confirm, remove, toggle;
    InputAction slot1, slot2, slot3, slot4;

    void Awake()
    {
        prev = Find(previousAction);
        next = Find(nextAction);
        confirm = Find(confirmAction);
        remove = Find(removeAction);
        toggle = Find(toggleModeAction);

        slot1 = Find(slot1Action);
        slot2 = Find(slot2Action);
        slot3 = Find(slot3Action);
        slot4 = Find(slot4Action);
    }

    void Start()
    {
        if (collection.Count == 0)
            Debug.LogWarning("[Cards] Collection is empty. Add CardData assets to Collection.");

        EnterExploration();
        //EnterCombat();
    }

    void Update()
    {
        if (PauseMenuController.BlocksGameplayInput) return;
        if (!externalControls && Pressed(toggle)) ToggleMode();

        if (CurrentMode == Mode.Combat)
        {
            if (!externalControls) PlayInput();
            TickNextTurnTimer();
        }
        else if (CurrentMode == Mode.DeckBuilder)
        {
            if (!externalControls) BuilderInput();
        }
    }

    void PlayInput()
    {
        if (Pressed(slot1)) SelectOrPlayIndex(0);
        if (Pressed(slot2)) SelectOrPlayIndex(1);
        if (Pressed(slot3)) SelectOrPlayIndex(2);
        if (Pressed(slot4)) SelectOrPlayIndex(3);

        if (Pressed(prev)) MoveSelection(-1);
        if (Pressed(next)) MoveSelection(+1);
        if (Pressed(confirm)) PlaySelected();
    }

    void BuilderInput()
    {
        if (Pressed(prev)) MoveBrowse(-1);
        if (Pressed(next)) MoveBrowse(+1);
        if (Pressed(confirm)) AddToDeck(CurrentBrowsed());
        if (Pressed(remove)) RemoveFromDeck(CurrentBrowsed());
    }

    public void EnterExploration()
    {
        CurrentMode = Mode.Exploration;
        IsPlayerTurn = false;
        nextTurnTimer = -1f;

        SetPlayerMovementEnabled(true);
        Debug.Log("[Cards] Entered Exploration Mode.");
        StateChanged?.Invoke();
    }

    public void EnterCombat()
    {
        bookDeckOpen = false;
        CurrentMode = Mode.Combat;

        hand.Clear();
        queue.Clear();
        nextTurnTimer = -1f;

        Dictionary<CardData, Queue<int>> ownedLevels = new Dictionary<CardData, Queue<int>>();

        foreach (CardData card in collection)
        {
            if (card == null) continue;

            if (!ownedLevels.ContainsKey(card))
                ownedLevels[card] = new Queue<int>();

            ownedLevels[card].Enqueue(ownedLevels[card].Count + 1);
        }

        List<CardInstance> shuffled = new List<CardInstance>();

        foreach (CardData card in deck)
        {
            if (card == null) continue;

            if (!ownedLevels.ContainsKey(card) || ownedLevels[card].Count == 0)
                continue;

            int level = ownedLevels[card].Dequeue();
            shuffled.Add(new CardInstance(card, level));
        }

        Shuffle(shuffled);

        for (int i = 0; i < shuffled.Count; i++)
        {
            if (i < handSize)
                hand.Add(shuffled[i]);
            else
                queue.Enqueue(shuffled[i]);
        }

        selected = 0;

        SetPlayerMovementEnabled(false);
        StartPlayerTurn();

        Debug.Log("[Cards] Entered Combat Mode.");
    }

    public void EnterBuilder()
    {
        if (CurrentMode == Mode.Combat)
        {
            Debug.Log("[Cards] Cannot open Deck Builder while in Combat.");
            return;
        }

        CurrentMode = Mode.DeckBuilder;
        IsPlayerTurn = false;
        nextTurnTimer = -1f;

        SetPlayerMovementEnabled(false);

        browsable.Clear();
        foreach (CardData c in collection)
            if (c != null && !browsable.Contains(c)) browsable.Add(c);
        browseIndex = Mathf.Clamp(browseIndex, 0, Mathf.Max(0, browsable.Count - 1));

        LogBuilder("Entered Deck Builder Mode.");
    }

    void ToggleMode()
    {
        if (CurrentMode == Mode.Combat) return;

        if (CurrentMode == Mode.Exploration)
        {
            EnterBuilder();
        }
        else if (CurrentMode == Mode.DeckBuilder)
        {
            if (deck.Count < minDeckRequired)
            {
                Debug.LogWarning($"[Cards] Cannot return to Exploration! Your deck has {deck.Count} cards, but you need at least {minDeckRequired} cards.");
                return;
            }

            EnterExploration();
        }
    }

    void SetPlayerMovementEnabled(bool enabled)
    {
        if (!freezePlayerInMenus) return;

        GameObject playerObj = GameObject.FindWithTag(playerTag);
        if (playerObj == null) playerObj = transform.root.gameObject;

        foreach (var mb in playerObj.GetComponentsInChildren<MonoBehaviour>())
        {
            string typeName = mb.GetType().Name.ToLower();
            if (mb != this && (typeName.Contains("move") || typeName.Contains("look") || typeName.Contains("controller") || typeName.Contains("player")))
            {
                mb.enabled = enabled;
            }
        }

        if (!enabled)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        else
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    public void StartPlayerTurn()
    {
        if (CurrentMode != Mode.Combat || hand.Count == 0) return;

        IsPlayerTurn = true;
        LogHand("Your turn - play one card");
        TurnStarted?.Invoke();
    }

    void TickNextTurnTimer()
    {
        if (nextTurnTimer < 0f) return;

        nextTurnTimer -= Time.deltaTime;
        if (nextTurnTimer < 0f)
        {
            nextTurnTimer = -1f;
            StartPlayerTurn();
        }
    }

    void MoveSelection(int dir)
    {
        if (hand.Count == 0) return;

        int nextIndex = (selected + dir + hand.Count) % hand.Count;
        SetSelection(nextIndex);
    }

    public void SelectOrPlayIndex(int index)
    {
        if (PauseMenuController.BlocksGameplayInput) return;
        if (index < 0 || index >= hand.Count) return;

        if (selected == index)
        {
            PlaySelected();
        }
        else
        {
            selected = index;
            LogHand($"Selected slot {index + 1}");
        }
    }

    void PlaySelected()
    {
        if (PauseMenuController.BlocksGameplayInput) return;

        if (!IsPlayerTurn)
        {
            Debug.Log("[Cards] It's not your turn.");
            return;
        }

        CardInstance playedCard = hand[selected];


        NetworkCombatManager networkCombat = NetworkCombatManager.Instance;

        if (networkCombat != null && networkCombat.IsLocalPlayerInMultiplayerCombat)
        {
            if (!networkCombat.TrySubmitCard(playedCard.Data, playedCard.Level))
            {
                Debug.LogWarning("[Cards] Multiplayer card submission failed.");
                return;
            }

            IsPlayerTurn = false;

            hand[selected] = queue.Dequeue();
            queue.Enqueue(playedCard);

            CardPlayed?.Invoke(playedCard.Data);

            LogHand($"Submitted {playedCard.Data.displayName}. Waiting for other player...");

            StateChanged?.Invoke();

            return;
        }


        IsPlayerTurn = false;

        playedCard.Data.OnPlay(playerHealth, activeEnemy, playedCard.Level);
        NetworkCombatManager.Instance?.TryBroadcastCardAudio(playedCard.Data, playedCard.Level);

        hand[selected] = queue.Dequeue();
        queue.Enqueue(playedCard);

        StateChanged?.Invoke();
        LogHand($"Played {playedCard.Data.displayName}");

        CardPlayed?.Invoke(playedCard.Data);
        TurnEnded?.Invoke();

        if (autoStartNextTurn)
            nextTurnTimer = nextTurnDelay;
    }

    public void SetSelection(int index)
    {
        if (PauseMenuController.BlocksGameplayInput) return;
        if (CurrentMode != Mode.Combat) return;
        if (index < 0 || index >= hand.Count) return;

        if (selected != index)
        {
            selected = index;
            CardData card = hand[index].Data;
            if (card != null && card.cardSound != null && playerHealth != null) card.PlayCardFeedback(null, hand[index].Level);
            LogHand($"Selected slot {index + 1} (Hover)");
        }
    }

    public void PlayIndexDirectly(int index)
    {
        if (PauseMenuController.BlocksGameplayInput) return;
        if (CurrentMode != Mode.Combat) return;
        if (index < 0 || index >= hand.Count) return;

        selected = index;
        PlaySelected();
    }

    CardData CurrentBrowsed() => browsable.Count > 0 ? browsable[browseIndex] : null;

    void MoveBrowse(int dir)
    {
        if (browsable.Count == 0) return;
        browseIndex = (browseIndex + dir + browsable.Count) % browsable.Count;
        LogBuilder("Browsing");
    }

    public void AddToDeck(CardData card)
    {
        if (PauseMenuController.BlocksGameplayInput && !bookDeckOpen) return;
        if (card == null) return;
        if (deck.Count >= deckSize) { Debug.Log($"[Cards] Deck full."); return; }
        if (Count(deck, card) >= Count(collection, card)) { Debug.Log($"[Cards] Don't own more copies."); return; }
        if (Count(deck, card) >= card.maxCopies) { Debug.Log($"[Cards] Copy limit reached."); return; }

        deck.Add(card);
        LogBuilder($"Added {card.displayName}");
    }

    public void RemoveFromDeck(CardData card)
    {
        if (PauseMenuController.BlocksGameplayInput && !bookDeckOpen) return;
        if (card == null) return;
        if (deck.Count <= minDeckRequired) return;
        if (deck.Remove(card)) LogBuilder($"Removed {card.displayName}");
        else Debug.Log($"[Cards] Not in deck.");
    }

    InputAction Find(string actionName)
    {
        if (string.IsNullOrEmpty(actionName)) return null;
        InputAction a = InputSystem.actions != null ? InputSystem.actions.FindAction(actionName) : null;
        if (a == null)
            Debug.LogWarning($"[Cards] Input Action '{actionName}' missing from Input System asset.");
        return a;
    }

    static bool Pressed(InputAction a) => a != null && a.WasPressedThisFrame();

    static int Count(List<CardData> list, CardData card)
    {
        int n = 0;
        foreach (CardData c in list) if (c == card) n++;
        return n;
    }

    static void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    void LogHand(string header)
    {
        var sb = new StringBuilder($"[Cards] {header}\nHand: ");

        for (int i = 0; i < hand.Count; i++)
        {
            sb.Append(i == selected ? "> " : "  ")
              .Append($"[{hand[i].Data.displayName} Lv.{hand[i].Level}] ");
        }

        Debug.Log(sb.ToString());
        StateChanged?.Invoke();
    }

    void LogBuilder(string header)
    {
        Debug.Log($"[Cards] {header}");
        StateChanged?.Invoke();
    }

    public int GetCardLevel(CardData card)
    {
        int count = 0;

        foreach (CardData ownedCard in collection)
        {
            if (ownedCard == card)
                count++;
        }

        return Mathf.Clamp(count, 1, 5);
    }

    public bool AddCardToCollection(CardData card)
    {
        if (card == null)
            return false;

        int currentLevel = Count(collection, card);

        if (currentLevel >= 5)
        {
            Debug.Log($"[Cards] {card.displayName} is already Mythic (Level 5).");
            return false;
        }

        collection.Add(card);

        int newLevel = currentLevel + 1;

        Debug.Log($"[Cards] Acquired {card.displayName}. New Level: {newLevel}");

        StateChanged?.Invoke();

        return true;
    }

    public int GetOwnedCardCount(CardData card)
    {
        return Count(collection, card);
    }
}
