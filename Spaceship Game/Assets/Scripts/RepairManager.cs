using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

// Spawns 1 to 5 repair stations at random places on the ship's surface each play.
// With a Preferred Point (where the asteroid hit), they are placed as close to it as there is room.
// A station is never placed where it would go into another part of the ship (it couldn't be used).
public class RepairManager : MonoBehaviour
{
    public GameObject[] stationPrefabs;
    public Collider shipCollider;
    public int minCount = 1;
    public int maxCount = 5;
    public float minSpacing = 1f;
    public float surfaceOffset = 0f;
    public float clearanceLift = 0.05f; // the station's bottom may touch the ship up to this height (its base on the surface)
    public float headroom = 0.3f;       // free space needed above the station, for the hands
    public float groundRadius = 0.18f;  // the ship must be under the station all around, this far from its center...
    public float groundTolerance = 0.05f; // ...at most this far above or below its plane (nearly flat)
    public UnityEvent onAllRepaired;

    // World point to place the stations near (where the asteroid hit); null = anywhere.
    [System.NonSerialized] public Vector3? preferredPoint;

    public int CompletedCount { get; private set; }
    public int TotalCount => tasks.Count;
    public IReadOnlyList<RepairTask> Tasks => tasks;

    readonly List<RepairTask> tasks = new List<RepairTask>();

    void Start()
    {
        int count = Random.Range(minCount, maxCount + 1);
        var placed = new List<Vector3>();
        Physics.SyncTransforms(); // the ship's collider is where the ship is now, for the checks below

        // Places on the ship's surface to try, the closest to the preferred point first (random order without one).
        var candidates = SurfacePoints(count * 60);
        if (preferredPoint.HasValue)
        {
            var target = preferredPoint.Value;
            candidates.Sort((a, b) => Vector3.Distance(a.point, target).CompareTo(Vector3.Distance(b.point, target)));
        }

        foreach (var (point, normal) in candidates)
        {
            if (placed.Count >= count)
                break;
            if (placed.Exists(p => Vector3.Distance(p, point) < minSpacing))
                continue;
            if (!SolidGround(point, normal))
                continue;

            var prefab = stationPrefabs[Random.Range(0, stationPrefabs.Length)];
            var rotation = Quaternion.FromToRotation(Vector3.up, normal)
                         * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            // Parent to the ship root, not the Hull: the Hull's scale would stretch the station.
            var station = Instantiate(prefab, point + normal * surfaceOffset, rotation, shipCollider.transform.parent);

            // The station must not go into another part of the ship (wing, engine...), or it can't be reached.
            if (HitsShip(station))
            {
                // Gone right away, not at the end of the frame: a station may have changed the ship (the hull piece
                // cuts a hole in it), which must be undone before the next one is tried.
                DestroyImmediate(station);
                continue;
            }

            placed.Add(point);

            // Its moving parts (lever, wheel, fuse) must not bump into the ship's surface.
            foreach (var c in station.GetComponentsInChildren<Collider>())
                Physics.IgnoreCollision(c, shipCollider);

            foreach (var task in station.GetComponentsInChildren<RepairTask>())
            {
                tasks.Add(task);
                task.onCompleted += OnTaskCompleted;
            }
        }

        Debug.Log($"Repair: {TotalCount} tasks to do.");
    }

    // Points of the ship's outer surface: rays from random directions toward the ship's center, plus (with a preferred
    // point) rays toward the preferred point from around it, so there are many candidates near it.
    List<(Vector3 point, Vector3 normal)> SurfacePoints(int rays)
    {
        var result = new List<(Vector3, Vector3)>();
        var bounds = shipCollider.bounds;
        float distance = bounds.extents.magnitude * 2f + 1f;

        for (int i = 0; i < rays; i++)
        {
            var target = bounds.center;
            var direction = Random.onUnitSphere;
            if (preferredPoint.HasValue && i % 2 == 0)
            {
                // Toward the preferred point, from its outer side (away from the ship's center).
                target = preferredPoint.Value + Random.insideUnitSphere * 0.5f;
                var outward = (target - bounds.center).normalized;
                if (Vector3.Dot(direction, outward) < 0f)
                    direction = -direction;
            }

            var origin = target + direction * distance;
            if (shipCollider.Raycast(new Ray(origin, target - origin), out var hit, distance * 2f))
                result.Add((hit.point, hit.normal));
        }
        return result;
    }

    // True if there is ship all around the point, nearly flat (not the edge of a part, a thin gun barrel or a sharp
    // corner, where the station would hang in the void): rays down from a ring around it all find the surface close to
    // the point's plane, facing about the same way.
    bool SolidGround(Vector3 point, Vector3 normal)
    {
        const float lift = 0.1f;
        var side = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        var forward = Vector3.Cross(normal, side);
        for (int i = 0; i < 8; i++)
        {
            var angle = i * Mathf.PI / 4f;
            var origin = point + (side * Mathf.Cos(angle) + forward * Mathf.Sin(angle)) * groundRadius + normal * lift;
            if (!shipCollider.Raycast(new Ray(origin, -normal), out var hit, lift + groundTolerance * 2f))
                return false;
            if (Mathf.Abs(hit.distance - lift) > groundTolerance || Vector3.Dot(hit.normal, normal) < 0.7f)
                return false;
        }
        return true;
    }

    // True if the station's box (from just above the surface to a bit above its top, for the hands) touches the ship.
    bool HitsShip(GameObject station)
    {
        var t = station.transform;
        var renderers = station.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return false;

        // Station's size in its own space (up = away from the ship's surface).
        var min = Vector3.positiveInfinity;
        var max = Vector3.negativeInfinity;
        foreach (var r in renderers)
        {
            var b = r.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(i % 2 == 0 ? b.min.x : b.max.x, (i / 2) % 2 == 0 ? b.min.y : b.max.y, i / 4 == 0 ? b.min.z : b.max.z);
                var local = t.InverseTransformPoint(corner);
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
            }
        }
        min.y = Mathf.Max(min.y, clearanceLift);
        max.y += headroom;
        if (max.y <= min.y)
            return false;

        var center = t.TransformPoint((min + max) / 2f);
        var halfSize = Vector3.Scale((max - min) / 2f, t.lossyScale);
        foreach (var hit in Physics.OverlapBox(center, halfSize, t.rotation, ~0, QueryTriggerInteraction.Ignore))
            if (hit == shipCollider)
                return true;
        return false;
    }

    void OnTaskCompleted()
    {
        CompletedCount++;
        Debug.Log($"Repair: {CompletedCount}/{TotalCount} done.");

        if (CompletedCount == TotalCount)
            onAllRepaired.Invoke();
    }
}
