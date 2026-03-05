using System.Collections;
using TMPro;
using Unity.Netcode;
using UnityEngine;

// This script manages the overall game state (rounds, scoring, and win conditions)
// It inherits from NetworkBehaviour because it needs to sync game state across the network.
public class JoustingGameManager : NetworkBehaviour
{
    public static JoustingGameManager Instance { get; private set; }
    // Inspector References
    [Header("UI")]
    [SerializeField] private TMP_Text scoreText;     // Shows "P1: 1  P2: 0"
    [SerializeField] private TMP_Text statusText;    // Shows "Round 1!", "Player 1 Wins!" etc.

    [Header("Spawn Points")]
    [SerializeField] private Transform spawnPointP1; // Where Player 1 spawns (left side)
    [SerializeField] private Transform spawnPointP2; // Where Player 2 spawns (right side)

    [Header("Player Prefab")]
    [SerializeField] private GameObject jousterPrefab; // The horse+rider prefab

    [Header("Settings")]
    [SerializeField] private int roundsToWin = 3;        // First to 3 wins the match
    [SerializeField] private float roundResetDelay = 2f; // Seconds before next round starts

    // Network Variables — synced to all clients automatically

    // Current round number, visible to all players
    public NetworkVariable<int> CurrentRound = new NetworkVariable<int>(
        1,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Score for Player 1 (host, client ID 0)
    public NetworkVariable<int> ScoreP1 = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Score for Player 2 (joining client, client ID 1)
    public NetworkVariable<int> ScoreP2 = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Whether the game is currently active (between rounds it's false)
    public NetworkVariable<bool> RoundActive = new NetworkVariable<bool>(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    private PlayerJouster playerOne;  // Reference to Player 1's jouster script
    private PlayerJouster playerTwo;  // Reference to Player 2's jouster script

    private void Awake()
    {
        // Set up singleton — only one GameManager should ever exist
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    // OnNetworkSpawn runs after networking is ready.
    // We subscribe to NetworkVariable change events here so the UI
    // updates automatically whenever scores or round numbers change.
    public override void OnNetworkSpawn()
    {
        // Subscribe to NetworkVariable change events
        // These fire on ALL clients when the server changes the value
        ScoreP1.OnValueChanged += OnScoreChanged;
        ScoreP2.OnValueChanged += OnScoreChanged;
        CurrentRound.OnValueChanged += OnRoundChanged;

        // If we're the server (host), wait for both players then start
        if (IsServer)
        {
            StartCoroutine(WaitForPlayersAndStart());
        }

        // Update UI immediately with starting values
        UpdateScoreUI(0, 0);
    }

    // Clean up event subscriptions when this object is destroyed
    public override void OnNetworkDespawn()
    {
        ScoreP1.OnValueChanged -= OnScoreChanged;
        ScoreP2.OnValueChanged -= OnScoreChanged;
        CurrentRound.OnValueChanged -= OnRoundChanged;
    }

    // Wait for both players to connect before starting the game.
    // ConnectedClientsIds is a server-only list of connected client IDs.
    private IEnumerator WaitForPlayersAndStart()
    {
        // Keep checking until 2 players are connected
        ShowStatusClientRpc("Waiting for players...");
        while (NetworkManager.Singleton.ConnectedClientsIds.Count < 2)
        {
            yield return new WaitForSeconds(0.5f);
        }

        // Spawn both players into the scene
        SpawnPlayers();
        yield return new WaitForSeconds(1f);

        // Start Round 1
        StartRound();
    }

    // Spawn both player prefabs into the scene.
    // Only the server spawns networked objects — Netcode then
    // replicates them on all clients automatically.
    private void SpawnPlayers()
    {
        var clientIds = NetworkManager.Singleton.ConnectedClientsIds;

        for (int i = 0; i < clientIds.Count && i < 2; i++)
        {
            ulong clientId = clientIds[i];

            // Choose spawn position and facing direction based on player index
            Vector3 spawnPos = (i == 0) ? spawnPointP1.position : spawnPointP2.position;
            float facingDir = (i == 0) ? 1f : -1f; // P1 faces right, P2 faces left

            // Instantiate the prefab on the server
            GameObject jousterObj = Instantiate(jousterPrefab, spawnPos, Quaternion.identity);

            // Netcode replicates player objects on all clients and sets ownership
            NetworkObject netObj = jousterObj.GetComponent<NetworkObject>();
            netObj.SpawnAsPlayerObject(clientId);

            // Store references to each player script
            PlayerJouster jouster = jousterObj.GetComponent<PlayerJouster>();
            if (i == 0) playerOne = jouster;
            else playerTwo = jouster;

            // Set the facing direction via NetworkVariable
            jouster.FacingDirection.Value = facingDir;

            // Rotate the GameObject to face the correct direction
            jousterObj.transform.rotation = Quaternion.Euler(0f, (facingDir > 0) ? 0f : 180f, 0f);
        }
    }

    
    // Start a new round (reset positions and signal players to charge)
    private void StartRound()
    {
        if (!IsServer) return;

        RoundActive.Value = true;

        // Reset both players to their starting positions
        playerOne?.ResetForNewRound(spawnPointP1.position, 1f);
        playerTwo?.ResetForNewRound(spawnPointP2.position, -1f);

        // Tell all clients to show the round announcement
        ShowStatusClientRpc($"Round {CurrentRound.Value} - CHARGE!");
    }


    public void OnPlayerKnockedOff(PlayerJouster knockedPlayer)
    {
        if (!IsServer) return;
        if (!RoundActive.Value) return; // Ignore if round already ended

        RoundActive.Value = false;

        // Figure out who won this round
        bool p1Won = (knockedPlayer == playerTwo); // If P2 was knocked off, P1 won

        if (p1Won) ScoreP1.Value++;
        else ScoreP2.Value++;

        // Check if either player has won the match
        if (ScoreP1.Value >= roundsToWin)
        {
            ShowStatusClientRpc("Player 1 wins the match!");
            StartCoroutine(EndMatch());
        }
        else if (ScoreP2.Value >= roundsToWin)
        {
            ShowStatusClientRpc("Player 2 wins the match!");
            StartCoroutine(EndMatch());
        }
        else
        {
            // No winner yet — start next round after a delay
            CurrentRound.Value++;
            StartCoroutine(NextRoundAfterDelay());
        }
    }

    
    // Delay, then reset for the next round
    private IEnumerator NextRoundAfterDelay()
    {
        yield return new WaitForSeconds(roundResetDelay);
        StartRound();
    }

  
    // End the match (show final result and stop the game)
    private IEnumerator EndMatch()
    {
        yield return new WaitForSeconds(roundResetDelay + 1f);
        ShowStatusClientRpc("Thanks for playing! Restart to play again.");
    }

    
    // ClientRpc: Server tells ALL clients to update the status text.
    // We show "Round 1 - CHARGE!" on every screen at once.
    [ClientRpc]
    private void ShowStatusClientRpc(string message)
    {
        if (statusText != null)
            statusText.text = message;
    }

    
    // These run on ALL clients when the NetworkVariable values change.
    // The (oldVal, newVal) parameters are required by Netcode's event system.
    private void OnScoreChanged(int oldVal, int newVal)
    {
        UpdateScoreUI(ScoreP1.Value, ScoreP2.Value);
    }

    private void OnRoundChanged(int oldVal, int newVal)
    {
        // Round change is handled by ShowStatusClientRpc
    }

    
    // Update the score display (runs locally on each client)
    private void UpdateScoreUI(int p1Score, int p2Score)
    {
        if (scoreText != null)
            scoreText.text = $"P1: {p1Score}    P2: {p2Score}";
    }
}