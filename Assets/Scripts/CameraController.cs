using Unity.Netcode;
using UnityEngine;

public class CameraController : MonoBehaviour
{
    // Inspector Settings
    [Header("Tracking Settings")]
    [SerializeField] private float smoothSpeed = 5f;    // How smoothly the camera follows
    [SerializeField] private float minZoom = 8f;        // How close the camera gets
    [SerializeField] private float maxZoom = 16f;       // How far the camera gets
    [SerializeField] private float zoomLimiter = 10f;   // How spread apart players must be for max zoom
    [SerializeField] private Vector3 offset = new Vector3(0f, 6f, -12f); // Camera offset from midpoint
    
    // Private state
    private Transform p1Transform; // P1's position
    private Transform p2Transform; // P2's position

    // We find the players here because they spawn after the camera,
    // so we can't grab them in Start()
    private void Update()
    {
        FindPlayers();

        // Only move the camera if both players are in the scene
        if (p1Transform == null || p2Transform == null) return;

        MoveCamera();
        ZoomCamera();
    }

    // Find both player objects in the scene by looking for PlayerJouster
    // components. We search every frame until both are found, then stop.
    
    private void FindPlayers()
    {
        if (p1Transform != null && p2Transform != null) return; // Already found both

        // Find all PlayerJouster scripts currently in the scene
        PlayerJouster[] jousters = FindObjectsByType<PlayerJouster>(FindObjectsSortMode.None);

        foreach (PlayerJouster j in jousters)
        {
            // OwnerClientId 0 = host (P1), 1 = joining player (P2)
            if (j.OwnerClientId == 0) p1Transform = j.transform;
            else p2Transform = j.transform;
        }
    }

    
    // Move the camera to the midpoint between both players
    private void MoveCamera()
    {
        // Midpoint is the average position of both players
        Vector3 midpoint = (p1Transform.position + p2Transform.position) / 2f;

        // Target position = midpoint + our offset (camera is above and behind)
        Vector3 targetPos = midpoint + offset;

        // Smoothly interpolate toward the target (Lerp = Linear Interpolation)
        // This prevents the camera from snapping and makes it feel smooth
        transform.position = Vector3.Lerp(transform.position, targetPos, smoothSpeed * Time.deltaTime);
    }

    
    // Zoom the camera out when players are far apart, in when close
    private void ZoomCamera()
    {
        // Calculate how far apart the two players are
        float distance = Vector3.Distance(p1Transform.position, p2Transform.position);

        // Mapping distance to a zoom value between min and max zoom
        // Mathf.Lerp(a, b, t) returns a value between a and b based on t (0 to 1)
        float t = Mathf.Clamp01(distance / zoomLimiter);
        float targetZoom = Mathf.Lerp(minZoom, maxZoom, t);

        // Apply zoom by changing the Z component of the offset
        // (moving camera further back = zooming out)
        Vector3 currentOffset = offset;
        currentOffset.z = -targetZoom;

        Vector3 midpoint = (p1Transform.position + p2Transform.position) / 2f;
        Vector3 targetPos = midpoint + currentOffset;

        transform.position = Vector3.Lerp(transform.position, targetPos, smoothSpeed * Time.deltaTime);
    }
}