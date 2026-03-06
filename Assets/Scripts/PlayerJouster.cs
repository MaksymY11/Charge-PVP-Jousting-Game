using Unity.Netcode;
using UnityEngine;

// NetworkBehaviour is like MonoBehaviour but with networking built in.
// Any script that needs to sync data over the network must inherit from NetworkBehaviour.
public class PlayerJouster : NetworkBehaviour
{
    // Inspector References
    [Header("Child Objects")]
    [SerializeField] private Transform lanceTransform;  // The lance object to rotate for aiming
    [SerializeField] private Transform lancePoint;      // The tip of the lance (trigger collider)
    [SerializeField] private Transform cameraMount;     // Empty GameObject where FPS camera attaches

    [Header("Movement Settings")]
    [SerializeField] private float chargeAcceleration = 8f;  // How fast horse speeds up holding W
    [SerializeField] private float deceleration = 4f;        // How fast horse slows on release
    [SerializeField] private float maxSpeed = 10f;           // Maximum charge speed

    [Header("Lance Aiming Settings")]
    [SerializeField] private float lanceAimSpeed = 120f;  // Degrees per second lance can rotate
    [SerializeField] private float lanceMaxAngleH = 45f;  // Max horizontal aim angle (left/right)
    [SerializeField] private float lanceMaxAngleV = 30f;  // Max vertical aim angle (up/down)

    // NetworkVariable automatically syncs its value from the server to all clients whenever it changes

    // Tracks this player's score (wins) across the network
    public NetworkVariable<int> Score = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Tracks whether this player has been knocked off their horse
    public NetworkVariable<bool> IsKnockedOff = new NetworkVariable<bool>(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Tracks which direction this player faces (-1 = negative X, 1 = positive X)
    public NetworkVariable<float> FacingDirection = new NetworkVariable<float>(
        1f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Lance aim angles synced so opponent can see where you're aiming
    // X = horizontal angle, Y = vertical angle
    public NetworkVariable<Vector2> LanceAngles = new NetworkVariable<Vector2>(
        Vector2.zero,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // Private state
    private Rigidbody rb;
    private float currentSpeed = 0f;      // Current movement speed along X
    private float lanceAngleH = 0f;       // Current horizontal lance aim angle
    private float lanceAngleV = 0f;       // Current vertical lance aim angle
    private float lanceHitCooldown = 0f;  // Prevents double-hits
    private bool isCharging = false;      // Is the player currently holding charge

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
    }

    // OnNetworkSpawn is called by Netcode when this object is spawned on the network.
    // It's like Start() but guaranteed to run AFTER networking is set up.
    public override void OnNetworkSpawn()
    {
        rb.constraints = RigidbodyConstraints.FreezeRotation |
                         RigidbodyConstraints.FreezePositionY |
                         RigidbodyConstraints.FreezePositionZ;

        // Attach the scene camera to this player's camera mount if we own this jouster
        // IsOwner checks if THIS client owns this player object
        if (IsOwner)
        {
            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                mainCam.transform.SetParent(cameraMount);
                mainCam.transform.localPosition = Vector3.zero;
                mainCam.transform.localRotation = Quaternion.identity;
            }
        }

        // Subscribe to LanceAngles changes so we can visually update the lance on all clients
        LanceAngles.OnValueChanged += OnLanceAnglesChanged;
    }

    public override void OnNetworkDespawn()
    {
        LanceAngles.OnValueChanged -= OnLanceAnglesChanged;
    }

    // IsOwner checks if THIS client owns this player object.
    // We only read input for the player we own
    private void Update()
    {
        if (!IsOwner) return;
        if (!IsSpawned) return;
        if (IsKnockedOff.Value) return;

        HandleMovement();
        HandleLanceAim();

        if (lanceHitCooldown > 0f)
            lanceHitCooldown -= Time.deltaTime;
    }

    // Handle forward charge movement (no retreat)
    private void HandleMovement()
    {
        if (Input.GetKey(KeyCode.W))
        {
            // Accelerate up to max speed
            currentSpeed = Mathf.MoveTowards(currentSpeed, maxSpeed, chargeAcceleration * Time.deltaTime);
            isCharging = true;
        }
        else
        {
            // Decelerate to zero when W is released (but never go negative)
            currentSpeed = Mathf.MoveTowards(currentSpeed, 0f, deceleration * Time.deltaTime);
            isCharging = false;
        }

        // Send movement to server — server moves the object, NetworkTransform syncs to all clients
        MoveServerRpc(currentSpeed * FacingDirection.Value);
    }

    // Handle mouse aiming for the lance
    private void HandleLanceAim()
    {
        // Mouse delta gives us how much the mouse moved this frame
        float mouseX = Input.GetAxis("Mouse X") * lanceAimSpeed * Time.deltaTime;
        float mouseY = Input.GetAxis("Mouse Y") * lanceAimSpeed * Time.deltaTime;

        // Accumulate angles and clamp within allowed range
        lanceAngleH = Mathf.Clamp(lanceAngleH + mouseX, -lanceMaxAngleH, lanceMaxAngleH);
        lanceAngleV = Mathf.Clamp(lanceAngleV - mouseY, -lanceMaxAngleV, lanceMaxAngleV);

        // Send new angles to server so they sync to all clients via NetworkVariable
        UpdateLanceAnglesServerRpc(new Vector2(lanceAngleH, lanceAngleV));
    }

    // ServerRpc (runs ON THE SERVER, called by the client)
    // RequireOwnership = true means only the owner of this object can call it
    [ServerRpc(RequireOwnership = true)]
    private void MoveServerRpc(float moveSpeed)
    {
        // Move by directly setting position on the server.
        // NetworkTransform will then sync the new position to all clients.
        transform.position += new Vector3(moveSpeed * Time.deltaTime, 0f, 0f);
    }

    // ServerRpc: client sends updated lance angles to server, server updates NetworkVariable
    [ServerRpc(RequireOwnership = true)]
    private void UpdateLanceAnglesServerRpc(Vector2 angles)
    {
        LanceAngles.Value = angles;
    }

    // Fires on ALL clients when LanceAngles NetworkVariable changes
    // Updates the visual rotation of the lance so everyone sees the correct aim
    private void OnLanceAnglesChanged(Vector2 oldAngles, Vector2 newAngles)
    {
        if (lanceTransform == null) return;
        // Rotate lance: horizontal (Y axis) and vertical (Z axis) relative to horse forward
        // Lance runs along X axis with base rotation (0,0,90)
        // Horizontal aim rotates around Z, vertical aim rotates around X
        // Lance points along X at rest with rotation (0,0,90)
        // Horizontal aim (mouse X) rotates around Y, vertical (mouse Y) rotates around Z
        Quaternion baseRot = Quaternion.Euler(0f, 0f, 90f);
        Quaternion aimRot = Quaternion.Euler(0f, newAngles.x, -newAngles.y);
        lanceTransform.localRotation = aimRot * baseRot;
    }

    // Lance Collision (called when the lance tip enters another collider)
    private void OnTriggerEnter(Collider other)
    {
        if (!IsOwner) return;
        if (lanceHitCooldown > 0f) return;

        // Check if we hit a boundary wall — trigger a no-point round reset
        if (other.CompareTag("Boundary"))
        {
            HitBoundaryServerRpc();
            return;
        }

        if (!isCharging) return;  // Lance only counts while charging

        PlayerJouster otherPlayer = other.GetComponent<PlayerJouster>();
        if (otherPlayer == null) return;
        if (otherPlayer.OwnerClientId == OwnerClientId) return;  // Don't hit yourself

        lanceHitCooldown = 1f;

        // Tell the server that we hit the other player
        // We pass the other player's NetworkObjectId so the server can find them
        RegisterHitServerRpc(otherPlayer.NetworkObjectId);
    }

    // ServerRpc: Client tells the server it hit a boundary wall
    [ServerRpc(RequireOwnership = true)]
    private void HitBoundaryServerRpc()
    {
        JoustingGameManager.Instance.OnBoundaryHit();
    }

    // ServerRpc: Client tells the server if someone was hit
    // Server validates and processes the hit
    [ServerRpc(RequireOwnership = true)]
    private void RegisterHitServerRpc(ulong hitPlayerNetworkId)
    {
        if (NetworkManager.Singleton.SpawnManager.SpawnedObjects
            .TryGetValue(hitPlayerNetworkId, out NetworkObject hitNetObj))
        {
            PlayerJouster hitPlayer = hitNetObj.GetComponent<PlayerJouster>();
            if (hitPlayer != null && !hitPlayer.IsKnockedOff.Value)
            {
                hitPlayer.IsKnockedOff.Value = true;
                Score.Value += 1;

                // Tell ALL clients to play the knock-off effect via ClientRpc
                KnockOffClientRpc(hitPlayerNetworkId);

                // Tell the game manager a hit occurred
                JoustingGameManager.Instance.OnPlayerKnockedOff(hitPlayer);
            }
        }
    }

    // ClientRpc (runs on ALL clients, called by the server)
    // Used to visually knock the player off their horse on every screen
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
                float knockDir = hitNetObj.GetComponent<PlayerJouster>().FacingDirection.Value;
                hitRb.AddForce(new Vector3(0f, 6f, knockDir * 5f), ForceMode.Impulse);
            }
        }
    }

    // Called by JoustingGameManager to reset for a new round
    public void ResetForNewRound(Vector3 spawnPosition, float facingDir)
    {
        if (!IsServer) return;

        transform.position = spawnPosition;
        transform.rotation = Quaternion.Euler(0f, (facingDir > 0) ? 0f : 180f, 0f);

        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;

        rb.constraints = RigidbodyConstraints.FreezeRotation |
                         RigidbodyConstraints.FreezePositionY |
                         RigidbodyConstraints.FreezePositionZ;

        // Reset lance aim angles
        LanceAngles.Value = Vector2.zero;
        IsKnockedOff.Value = false;
        FacingDirection.Value = facingDir;
        currentSpeed = 0f;
    }
}