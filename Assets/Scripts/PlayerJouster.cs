using Unity.Netcode;
using UnityEngine;

// NetworkBehaviour is like MonoBehaviour but with networking built in.
// Any script that needs to sync data over the network must inherit from NetworkBehaviour.
public class PlayerJouster : NetworkBehaviour
{
    // Inspector References
    [Header("Child Objects")]
    [SerializeField] private Transform lancePoint;  // The tip of the lance (collider)

    [Header("Movement Settings")]
    [SerializeField] private float chargeSpeed = 6f;   // How fast the horse moves when charging
    [SerializeField] private float retreatSpeed = 3f;  // How fast the horse moves when retreating

    
    // A NetworkVariable automatically syncs its value from the server
    // to all clients whenever it changes
    
    // Tracks this player's score (wins) across the network
    // NetworkVariable<int> means all clients always see the same score value
    public NetworkVariable<int> Score = new NetworkVariable<int>(
        0,                                              // Default value
        NetworkVariableReadPermission.Everyone,         // Everyone can READ the score
        NetworkVariableWritePermission.Server           // Only the SERVER can WRITE the score
    );

    // Tracks whether this player has been knocked off their horse
    public NetworkVariable<bool> IsKnockedOff = new NetworkVariable<bool>(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Tracks which direction this player faces (-1 = left, 1 = right)
    // Set once at spawn and never changes
    public NetworkVariable<float> FacingDirection = new NetworkVariable<float>(
        1f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    
    // Private state
    private Rigidbody rb;
    private bool isCharging = false;    // Is the player currently holding charge
    private float lanceHitCooldown = 0f; // Prevents double-hits

    // Input keys — Player 1 uses WASD, Player 2 uses Arrow Keys
    // Get assigned in SetupInput() based on which client this is
    private KeyCode chargeKey;
    private KeyCode retreatKey;

    
    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
    }

    // OnNetworkSpawn is called by Netcode when this object is spawned on the network.
    // It's like Start() but guaranteed to run AFTER networking is set up.
    public override void OnNetworkSpawn()
    {
        // Assign input keys based on which player this is
        // OwnerClientId is the ID of the client who owns this player object
        // Client 0 = host (P1), Client 1 = joining player (P2)
        if (OwnerClientId == 0)
        {
            chargeKey = KeyCode.W;
            retreatKey = KeyCode.S;
        }
        else
        {
            chargeKey = KeyCode.UpArrow;
            retreatKey = KeyCode.DownArrow;
        }

        // Lock rotation so the horse doesn't tip over from physics
        // and freeze Y/Z position so movement is only along X axis
        rb.constraints = RigidbodyConstraints.FreezeRotation |
                         RigidbodyConstraints.FreezePositionY |
                         RigidbodyConstraints.FreezePositionZ;
    }

    
    // IsOwner checks if THIS client owns this player object.
    // We only read input for the player we own
    private void Update()
    {
        if (!IsOwner) return;           // Don't control someone else's horse
        if (!IsSpawned) return;         // Don't run before networking is ready
        if (IsKnockedOff.Value) return; // Can't move if knocked off

        HandleInput();

        // Reduce the hit cooldown timer each frame
        if (lanceHitCooldown > 0f)
            lanceHitCooldown -= Time.deltaTime;
    }

    
    // Handle player input and send movement to the server via RPC
    private void HandleInput()
    {
        float move = 0f;

        if (Input.GetKey(chargeKey))
        {
            move = FacingDirection.Value * chargeSpeed;   // Charge toward opponent
            isCharging = true;
        }
        else if (Input.GetKey(retreatKey))
        {
            move = -FacingDirection.Value * retreatSpeed; // Retreat away
            isCharging = false;
        }
        else
        {
            isCharging = false;
        }

        // Send our intended movement to the server.
        MoveServerRpc(move, isCharging);
    }

    
    // ServerRpc (runs ON THE SERVER, called by the client)
    // RequireOwnership = true means only the owner of this object can call it
    [ServerRpc(RequireOwnership = true)]
    private void MoveServerRpc(float moveSpeed, bool charging)
    {
        // Move by directly setting position on the server.
        // NetworkTransform will then sync the new position to all clients.
        transform.position += new Vector3(moveSpeed * Time.deltaTime, 0f, 0f);
    }

    
    // Lance Collision (called when the lance tip enters another collider)
    // This runs on whichever machine detects the collision.
    // We then tell the server to process the hit officially.
    private void OnTriggerEnter(Collider other)
    {
        // Only process if we own this jouster (our lance hit someone)
        if (!IsOwner) return;
        if (lanceHitCooldown > 0f) return; // Ignore if on cooldown
        if (!isCharging) return;            // Lance only counts while charging

        // Check if we hit the other player's horse/body
        PlayerJouster otherPlayer = other.GetComponent<PlayerJouster>();
        if (otherPlayer == null) return;
        if (otherPlayer.OwnerClientId == OwnerClientId) return; // Don't hit yourself

        lanceHitCooldown = 1f; // 1 second cooldown to prevent double hits

        // Tell the server that we hit the other player.
        // We pass the other player's NetworkObjectId so the server can find them.
        RegisterHitServerRpc(otherPlayer.NetworkObjectId);
    }

    
    // ServerRpc: Client tells the server if someone was hti
    // Server validates and processes the hit
    [ServerRpc(RequireOwnership = true)]
    private void RegisterHitServerRpc(ulong hitPlayerNetworkId)
    {
        // Find the hit player's NetworkObject on the server
        if (NetworkManager.Singleton.SpawnManager.SpawnedObjects
            .TryGetValue(hitPlayerNetworkId, out NetworkObject hitNetObj))
        {
            PlayerJouster hitPlayer = hitNetObj.GetComponent<PlayerJouster>();
            if (hitPlayer != null && !hitPlayer.IsKnockedOff.Value)
            {
                // Mark the hit player as knocked off
                hitPlayer.IsKnockedOff.Value = true;

                // Add a point to the hitting player's score
                Score.Value += 1;

                // Tell ALL clients to play the knock-off effect via ClientRpc
                KnockOffClientRpc(hitPlayerNetworkId);

                // Tell the game manager a hit occurred
                JoustingGameManager.Instance.OnPlayerKnockedOff(hitPlayer);
            }
        }
    }

    
    // ClientRpc (a function that runs on all clients, called by the server)
    // Used to visually knock the player off their horse on every screen.
    [ClientRpc]
    private void KnockOffClientRpc(ulong hitPlayerNetworkId)
    {
        if (NetworkManager.Singleton.SpawnManager.SpawnedObjects
            .TryGetValue(hitPlayerNetworkId, out NetworkObject hitNetObj))
        {
            Rigidbody hitRb = hitNetObj.GetComponent<Rigidbody>();
            if (hitRb != null)
            {
                // Unfreeze rotation so the player can tumble off
                hitRb.constraints = RigidbodyConstraints.None;
                // Apply a knock-back force — direction depends on who got hit
                float knockDir = hitNetObj.GetComponent<PlayerJouster>().FacingDirection.Value;
                hitRb.AddForce(new Vector3(-knockDir * 5f, 6f, 0f), ForceMode.Impulse);
            }
        }
    }

    
    // Called by JoustingGameManager to reset for a new round
    public void ResetForNewRound(Vector3 spawnPosition, float facingDir)
    {
        // Only the server should call this
        if (!IsServer) return;

        // Reset position and rotation
        transform.position = spawnPosition;
        transform.rotation = Quaternion.Euler(0f, (facingDir > 0) ? 0f : 180f, 0f);

        // Clear all physics momentum
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;

        // Re-freeze constraints so horse can't tip over again
        rb.constraints = RigidbodyConstraints.FreezeRotation |
                         RigidbodyConstraints.FreezePositionY |
                         RigidbodyConstraints.FreezePositionZ;

        IsKnockedOff.Value = false;
        FacingDirection.Value = facingDir;
    }
}