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

// This script handles connecting players together via Unity Lobby.
// Players find each other by session name instead of entering an IP address.
public class JoustingNetworkManager : MonoBehaviour
{
    // Inspector References
    [Header("UI Panels")]
    [SerializeField] private GameObject lobbyPanel;
    [SerializeField] private GameObject gamePanel;

    [Header("Lobby UI")]
    [SerializeField] private TMP_InputField sessionNameInput;
    [SerializeField] private TMP_InputField ipInput;
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private Button hostButton;
    [SerializeField] private Button joinButton;

    // Private state
    private Lobby currentLobby;
    private float heartbeatTimer;
    private float lobbyPollTimer;

    private const float HeartbeatInterval = 15f;
    private const float LobbyPollInterval = 1.5f;

    private async void Start()
    {
        await InitializeUnityServices();

        hostButton.onClick.AddListener(OnHostClicked);
        joinButton.onClick.AddListener(OnJoinClicked);

        lobbyPanel.SetActive(true);
        gamePanel.SetActive(false);
    }

    private void Update()
    {
        HandleLobbyHeartbeat();
        HandleLobbyPolling();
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

    // Host: Create a named lobby and start as NetworkManager Host
    private async void OnHostClicked()
    {
        string lobbyName = sessionNameInput.text.Trim();

        if (string.IsNullOrEmpty(lobbyName))
        {
            statusText.text = "Please enter a session name!";
            return;
        }

        try
        {
            // IsPrivate = false means anyone can search for it by name
            var options = new CreateLobbyOptions { IsPrivate = false };

            // Max 2 players for jousting
            currentLobby = await LobbyService.Instance.CreateLobbyAsync(lobbyName, 2, options);

            Debug.Log("Lobby created: " + currentLobby.Id);
            statusText.text = "Waiting for opponent to join...";

            // Set the host IP on UnityTransport so clients can connect to this machine
            var transport = NetworkManager.Singleton.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>();
            transport.SetConnectionData("0.0.0.0", 7777); // 0.0.0.0 means listen on all interfaces

            // StartHost makes this machine act as both server and client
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
            var queryOptions = new QueryLobbiesOptions
            {
                Filters = new List<QueryFilter>
                {
                    // Only return lobbies whose name exactly matches what the player typed
                    new QueryFilter(QueryFilter.FieldOptions.Name, lobbyName, QueryFilter.OpOptions.EQ)
                }
            };

            var response = await LobbyService.Instance.QueryLobbiesAsync(queryOptions);

            if (response.Results.Count == 0)
            {
                statusText.text = "No session found with that name!";
                return;
            }

            currentLobby = await LobbyService.Instance.JoinLobbyByIdAsync(response.Results[0].Id);

            statusText.text = "Joined! Connecting...";
            Debug.Log("Joined lobby: " + currentLobby.Id);

            // Get the IP from the input field and connect to the host
            string hostIP = ipInput.text.Trim();
            if (string.IsNullOrEmpty(hostIP))
            {
                statusText.text = "Please enter the host IP!";
                return;
            }

            var transport = NetworkManager.Singleton.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>();
            transport.SetConnectionData(hostIP, 7777);

            // StartClient makes this machine receive game state from the host
            NetworkManager.Singleton.StartClient();
        }
        catch (LobbyServiceException e)
        {
            statusText.text = "Failed to join lobby: " + e.Message;
            Debug.LogError(e);
        }
    }

    // Keeps our lobby from expiring on Unity's servers (host only)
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

    // Polls lobby status until a second player joins, then switches to game panel
    private async void HandleLobbyPolling()
    {
        if (currentLobby == null) return;

        lobbyPollTimer += Time.deltaTime;
        if (lobbyPollTimer >= LobbyPollInterval)
        {
            lobbyPollTimer = 0f;
            currentLobby = await LobbyService.Instance.GetLobbyAsync(currentLobby.Id);

            if (currentLobby.Players.Count >= 2)
            {
                lobbyPanel.SetActive(false);
                gamePanel.SetActive(true);
                currentLobby = null;

                // Lock and hide cursor so mouse controls lance without moving off screen
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }
    }

    // Returns true if this machine created the lobby
    private bool IsLobbyHost()
    {
        return currentLobby != null &&
               currentLobby.HostId == AuthenticationService.Instance.PlayerId;
    }
}