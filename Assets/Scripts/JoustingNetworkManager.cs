using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;
using UnityEngine.UI;

// This script handles everything related to connecting players together.
// It uses Unity's Lobby service so players can find each other by a
// session name instead of typing in an IP address.
public class JoustingNetworkManager : MonoBehaviour
{
    // Inspector References
    [Header("UI Panels")]
    [SerializeField] private GameObject lobbyPanel;       // The panel shown before the game starts
    [SerializeField] private GameObject gamePanel;        // The panel shown during gameplay

    [Header("Lobby UI")]
    [SerializeField] private TMP_InputField sessionNameInput;  // Player types a session/lobby name here
    [SerializeField] private TMP_Text statusText;              // Shows messages like "Waiting for player..."
    [SerializeField] private Button hostButton;                // Button to create a lobby as host
    [SerializeField] private Button joinButton;                // Button to join an existing lobby

    
    // Private state
    private Lobby currentLobby;       // Reference to the lobby we created or joined
    private float heartbeatTimer;     // Lobby heartbeat keeps the lobby alive on Unity servers
    private float lobbyPollTimer;     // How often we check if a second player has joined

    private const float HeartbeatInterval = 15f;  // Send a heartbeat every 15 seconds
    private const float LobbyPollInterval = 1.5f; // Check lobby status every 1.5 seconds

    
    private async void Start()
    {
        // Unity Services (Lobby, Authentication) must be initialized before use
        await InitializeUnityServices();

        // Set up button listeners
        hostButton.onClick.AddListener(OnHostClicked);
        joinButton.onClick.AddListener(OnJoinClicked);

        // Show the lobby panel first
        lobbyPanel.SetActive(true);
        gamePanel.SetActive(false);
    }

    private void Update()
    {
        HandleLobbyHeartbeat();  // Keep the lobby alive if we're the host
        HandleLobbyPolling();    // Check if the second player has joined
    }

    
    private async Task InitializeUnityServices()
    {
        // UnityServices.InitializeAsync() connects us to Unity's backend (Auth, Lobby, etc.)
        if (UnityServices.State == ServicesInitializationState.Uninitialized)
        {
            await UnityServices.InitializeAsync();
        }

        // Sign in anonymously (no account needed, Unity gives us a unique ID automatically)
        if (!AuthenticationService.Instance.IsSignedIn)
        {
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
            Debug.Log("Signed in as: " + AuthenticationService.Instance.PlayerId);
        }
    }

    
    // Host: Create a named lobby and start as a Host
    private async void OnHostClicked()
    {
        string lobbyName = sessionNameInput.text.Trim();

        // Make sure the player typed something
        if (string.IsNullOrEmpty(lobbyName))
        {
            statusText.text = "Please enter a session name!";
            return;
        }

        try
        {
            // IsPrivate = false means anyone can search for it by name
            var options = new CreateLobbyOptions { IsPrivate = false };

            // Create the lobby on Unity's servers — max 2 players for jousting
            currentLobby = await LobbyService.Instance.CreateLobbyAsync(lobbyName, 2, options);

            Debug.Log("Lobby created: " + currentLobby.Id);
            statusText.text = "Waiting for opponent to join...";

            // Start as host (this machine will act as both server and client)
            // NetworkManager.Singleton is the main Netcode object in the scene
            NetworkManager.Singleton.StartHost();
        }
        catch (LobbyServiceException e)
        {
            statusText.text = "Failed to create lobby: " + e.Message;
            Debug.LogError(e);
        }
    }

    
    // Join: Search for the named lobby and connect as a client
    private async void OnJoinClicked()
    {
        string lobbyName = sessionNameInput.text.Trim();

        if (string.IsNullOrEmpty(lobbyName))
        {
            statusText.text = "Please enter a session name!";
            return;
        }

        try
        {
            // QueryLobbies lets us search for lobbies by name
            var queryOptions = new QueryLobbiesOptions
            {
                Filters = new List<QueryFilter>
                {
                    // Filter: only return lobbies whose name exactly matches what the player typed
                    new QueryFilter(QueryFilter.FieldOptions.Name, lobbyName, QueryFilter.OpOptions.EQ)
                }
            };

            var response = await LobbyService.Instance.QueryLobbiesAsync(queryOptions);

            if (response.Results.Count == 0)
            {
                statusText.text = "No session found with that name!";
                return;
            }

            // Join the first matching lobby
            currentLobby = await LobbyService.Instance.JoinLobbyByIdAsync(response.Results[0].Id);

            statusText.text = "Joined! Connecting...";
            Debug.Log("Joined lobby: " + currentLobby.Id);

            // Start as a client (this machine will receive game state from the host)
            NetworkManager.Singleton.StartClient();
        }
        catch (LobbyServiceException e)
        {
            statusText.text = "Failed to join lobby: " + e.Message;
            Debug.LogError(e);
        }
    }

    
    // Heartbeat (keeps our lobby from expiring on Unity's servers)
    // Only the host needs to do this
    private async void HandleLobbyHeartbeat()
    {
        if (currentLobby == null) return;
        if (!IsLobbyHost()) return;

        heartbeatTimer += Time.deltaTime;
        if (heartbeatTimer >= HeartbeatInterval)
        {
            heartbeatTimer = 0f;
            await LobbyService.Instance.SendHeartbeatPingAsync(currentLobby.Id);
        }
    }

    
    // Polling (client checks the lobby to know when the host connects)
    // Once both players are in, we switch to the game panel
    private async void HandleLobbyPolling()
    {
        if (currentLobby == null) return;

        lobbyPollTimer += Time.deltaTime;
        if (lobbyPollTimer >= LobbyPollInterval)
        {
            lobbyPollTimer = 0f;
            currentLobby = await LobbyService.Instance.GetLobbyAsync(currentLobby.Id);

            // Once 2 players are in the lobby, hide lobby UI and show the game
            if (currentLobby.Players.Count >= 2)
            {
                lobbyPanel.SetActive(false);
                gamePanel.SetActive(true);
                currentLobby = null; // Stop polling, we're in the game
            }
        }
    }

    
    // Helper: check if this machine is the one who created the lobby
    private bool IsLobbyHost()
    {
        return currentLobby != null &&
               currentLobby.HostId == AuthenticationService.Instance.PlayerId;
    }
}