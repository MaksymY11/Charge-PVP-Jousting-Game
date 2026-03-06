using System.Collections;
using TMPro;
using Unity.Netcode;
using UnityEngine;

// Manages overall game state: rounds, scoring, and win conditions.
// Inherits from NetworkBehaviour to sync game state across the network.
public class JoustingGameManager : NetworkBehaviour
{
    // Singleton lets other scripts access this manager via JoustingGameManager.Instance
    public static JoustingGameManager Instance { get; private set; }

    // Inspector References
    [Header("UI")]
    [SerializeField] private TMP_Text scoreText;
    [SerializeField] private TMP_Text statusText;

    [Header("Spawn Points")]
    [SerializeField] private Transform spawnPointP1;
    [SerializeField] private Transform spawnPointP2;

    [Header("Player Prefab")]
    [SerializeField] private GameObject jousterPrefab;

    [Header("Settings")]
    [SerializeField] private int roundsToWin = 3;
    [SerializeField] private float roundResetDelay = 2f;

    // NetworkVariable automatically syncs its value from the server to all clients whenever it changes

    public NetworkVariable<int> CurrentRound = new NetworkVariable<int>(
        1,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<int> ScoreP1 = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<int> ScoreP2 = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<bool> RoundActive = new NetworkVariable<bool>(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Private state (server only)
    private PlayerJouster playerOne;
    private PlayerJouster playerTwo;

    private void Awake()
    {
        // Only one GameManager should ever exist
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    // OnNetworkSpawn runs after networking is ready.
    // We subscribe to NetworkVariable change events so UI updates automatically.
    public override void OnNetworkSpawn()
    {
        // These fire on ALL clients when the server changes the value
        ScoreP1.OnValueChanged += OnScoreChanged;
        ScoreP2.OnValueChanged += OnScoreChanged;
        CurrentRound.OnValueChanged += OnRoundChanged;

        if (IsServer)
            StartCoroutine(WaitForPlayersAndStart());

        UpdateScoreUI(0, 0);
    }

    public override void OnNetworkDespawn()
    {
        ScoreP1.OnValueChanged -= OnScoreChanged;
        ScoreP2.OnValueChanged -= OnScoreChanged;
        CurrentRound.OnValueChanged -= OnRoundChanged;
    }

    // Waits for both players to connect before starting the game
    // ConnectedClientsIds is a server-only list of connected client IDs
    private IEnumerator WaitForPlayersAndStart()
    {
        ShowStatusClientRpc("Waiting for players...");
        while (NetworkManager.Singleton.ConnectedClientsIds.Count < 2)
        {
            yield return new WaitForSeconds(0.5f);
        }

        SpawnPlayers();
        yield return new WaitForSeconds(1f);
        StartRound();
    }

    // Spawns both player prefabs into the scene.
    // Only the server spawns networked objects — Netcode replicates them on all clients automatically.
    private void SpawnPlayers()
    {
        var clientIds = NetworkManager.Singleton.ConnectedClientsIds;

        for (int i = 0; i < clientIds.Count && i < 2; i++)
        {
            ulong clientId = clientIds[i];

            Vector3 spawnPos = (i == 0) ? spawnPointP1.position : spawnPointP2.position;
            float facingDir = (i == 0) ? 1f : -1f; // P1 moves negative X, P2 moves positive X

            // Pass correct rotation to Instantiate so it spawns already facing the right way
            Quaternion spawnRot = Quaternion.Euler(0f, (facingDir > 0) ? 0f : 180f, 0f);
            GameObject jousterObj = Instantiate(jousterPrefab, spawnPos, spawnRot);

            // SpawnAsPlayerObject tells Netcode this is the player object for client [clientId]
            // It replicates it on all clients and sets ownership
            NetworkObject netObj = jousterObj.GetComponent<NetworkObject>();
            netObj.SpawnAsPlayerObject(clientId);

            PlayerJouster jouster = jousterObj.GetComponent<PlayerJouster>();
            if (i == 0) playerOne = jouster;
            else playerTwo = jouster;

            jouster.FacingDirection.Value = facingDir;
        }
    }

    // Resets positions and signals players to charge
    private void StartRound()
    {
        if (!IsServer) return;

        RoundActive.Value = true;

        playerOne?.ResetForNewRound(spawnPointP1.position, 1f);
        playerTwo?.ResetForNewRound(spawnPointP2.position, -1f);

        // ClientRpc tells ALL clients to show the round announcement
        ShowStatusClientRpc($"Round {CurrentRound.Value} - CHARGE!");
    }

    // Called by PlayerJouster when a player gets knocked off (server only)
    public void OnPlayerKnockedOff(PlayerJouster knockedPlayer)
    {
        if (!IsServer) return;
        if (!RoundActive.Value) return;

        RoundActive.Value = false;

        bool p1Won = (knockedPlayer == playerTwo);

        if (p1Won) ScoreP1.Value++;
        else ScoreP2.Value++;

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
            CurrentRound.Value++;
            StartCoroutine(NextRoundAfterDelay());
        }
    }

    private IEnumerator NextRoundAfterDelay()
    {
        yield return new WaitForSeconds(roundResetDelay);
        StartRound();
    }

    // Called when any player hits a boundary wall — reset round with no points awarded
    public void OnBoundaryHit()
    {
        if (!IsServer) return;
        if (!RoundActive.Value) return;

        RoundActive.Value = false;
        ShowStatusClientRpc("Miss! Resetting round...");
        StartCoroutine(NextRoundAfterDelay());
    }

    private IEnumerator EndMatch()
    {
        yield return new WaitForSeconds(roundResetDelay + 1f);
        ShowStatusClientRpc("Thanks for playing! Restart to play again.");
        UnlockCursorClientRpc();
    }

    // ClientRpc: unlock cursor on all clients when match ends
    [ClientRpc]
    private void UnlockCursorClientRpc()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    // ClientRpc: Server tells ALL clients to update the status text
    [ClientRpc]
    private void ShowStatusClientRpc(string message)
    {
        if (statusText != null)
            statusText.text = message;
    }

    // Fire on ALL clients when NetworkVariable values change
    // The (oldVal, newVal) parameters are required by Netcode's event system
    private void OnScoreChanged(int oldVal, int newVal)
    {
        UpdateScoreUI(ScoreP1.Value, ScoreP2.Value);
    }

    private void OnRoundChanged(int oldVal, int newVal)
    {
        // Round change is handled by ShowStatusClientRpc
    }

    private void UpdateScoreUI(int p1Score, int p2Score)
    {
        if (scoreText != null)
            scoreText.text = $"P1: {p1Score}    P2: {p2Score}";
    }
}