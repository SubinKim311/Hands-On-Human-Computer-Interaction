using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Endless asteroid field around the ship.
/// - Asteroids fill the space all around the ship. Their density varies smoothly (noise), so there are thick areas
///   and more open corridors, like a real asteroid field. They slowly turn on themselves but never move.
/// - Giant asteroids are spread further away, so the field looks deep.
/// - Coins are placed near asteroids (hugging one, in a gap between two, or along an arc around one),
///   plus a few easy ones in open space.
/// Asteroids always keep enough room between them for the ship to fly through.
/// Objects ahead appear at the edge of the field, growing from nothing as they get closer, and are removed behind.
/// </summary>
public class SpaceFieldGenerator : MonoBehaviour
{
    enum Kind { Asteroid, Giant, Coin }

    [Header("References")]
    [SerializeField] Transform m_Ship;
    [SerializeField] GameObject m_CoinPrefab;
    [SerializeField] GameObject[] m_AsteroidPrefabs;

    [Header("Asteroid field")]
    [Tooltip("Asteroids exist up to this distance from the ship, in meters.")]
    [SerializeField] float m_FieldRadius = 900f;
    [Tooltip("Number of asteroids kept around the ship.")]
    [SerializeField] int m_AsteroidCount = 2500;
    [SerializeField] float m_MinAsteroidScale = 2.5f;
    [SerializeField] float m_MaxAsteroidScale = 16f;
    [Tooltip("Higher = more small asteroids and fewer big ones (1 = all sizes equally likely).")]
    [SerializeField] float m_SmallAsteroidBias = 2f;
    [Tooltip("Free space always kept between two asteroids, so the ship can fly between them, in meters.")]
    [SerializeField] float m_Clearance = 20f;
    [Tooltip("Size of the thicker and emptier areas of the field, in meters.")]
    [SerializeField] float m_DensityScale = 500f;
    [Tooltip("Density of the emptiest areas compared to the thickest ones (0 = empty, 1 = same everywhere).")]
    [Range(0f, 1f)]
    [SerializeField] float m_MinDensity = 0.15f;
    [Tooltip("Asteroids slowly turn on themselves (never move): speed of the smallest ones, in degrees per second. Bigger ones turn slower.")]
    [SerializeField] float m_MaxSpinSpeed = 8f;

    [Header("Giant asteroids")]
    [Tooltip("Giant asteroids exist up to this distance from the ship, in meters.")]
    [SerializeField] float m_GiantRadius = 2000f;
    [SerializeField] int m_GiantCount = 40;
    [SerializeField] float m_MinGiantScale = 20f;
    [SerializeField] float m_MaxGiantScale = 30f;

    [Header("Coins")]
    [SerializeField] int m_CoinCount = 130;
    [Tooltip("Size of the coins compared to the prefab.")]
    [SerializeField] float m_CoinScale = 10f;
    [Tooltip("Part of the coins placed in open space, easy to catch.")]
    [Range(0f, 1f)]
    [SerializeField] float m_EasyCoinRatio = 0.3f;
    [Tooltip("Coins spin on themselves, in degrees per second.")]
    [SerializeField] float m_CoinSpinSpeed = 120f;
    [Tooltip("How much the coin glow pulses (0 = steady glow, 1 = goes from dark to twice as bright).")]
    [Range(0f, 1f)]
    [SerializeField] float m_CoinGlowPulse = 0.5f;
    [Tooltip("Glow pulses per second.")]
    [SerializeField] float m_CoinGlowSpeed = 1.5f;
    [Tooltip("Soft halo drawn around each coin (yellow center, orange edge). Optional.")]
    [SerializeField] Material m_CoinHaloMaterial;
    [Tooltip("Halo size compared to the coin.")]
    [SerializeField] float m_CoinHaloSize = 3f;
    [Tooltip("New coins appear inside the field (not at its edge): they grow from nothing over this time, in seconds.")]
    [SerializeField] float m_CoinAppearTime = 3f;

    [Header("Spawning")]
    [Tooltip("Empty area around the ship when the game starts, in meters.")]
    [SerializeField] float m_SafeRadius = 80f;
    [Tooltip("Objects grow from nothing over this distance at the edge of the field, in meters.")]
    [SerializeField] float m_FadeDistance = 150f;
    [Tooltip("Placement tries per frame, to avoid freezes.")]
    [SerializeField] int m_SpawnAttemptsPerFrame = 20;

    class SpaceObject
    {
        public Kind kind;
        public Transform transform;
        public Vector3 position;
        public Vector3 fullScale;
        public float radius;
        public float fade = 1f; // Last scale factor applied (0 to 1)
        public float age;       // Time since the object was created, in seconds
        public Vector3 spinAxis;
        public float spinSpeed;
    }

    readonly List<SpaceObject> m_Objects = new List<SpaceObject>();
    Vector3 m_LastShipPosition;
    Vector3 m_NoiseOffset;
    float m_CoinRadius;
    Material m_CoinMaterial;      // Copy of the coin material shared by all spawned coins, so their glow can pulse
    Color m_CoinEmission;         // Glow color set in the coin material
    Material m_HaloMaterial;      // Copy of the halo material, pulsing with the coins
    float m_HaloIntensity;        // Halo intensity set in the halo material
    Mesh m_QuadMesh;

    SpaceshipController m_Controller;

    // How much faster than at the start the ship can fly (1: not faster).
    float SpeedFactor => m_Controller != null ? Mathf.Max(1f, m_Controller.SpeedMultiplier) : 1f;

    void Start()
    {
        m_LastShipPosition = m_Ship.position;
        m_Controller = m_Ship.GetComponentInParent<SpaceshipController>();
        m_NoiseOffset = new Vector3(Random.Range(0f, 1000f), Random.Range(0f, 1000f), Random.Range(0f, 1000f));
        m_CoinRadius = GetRadius(m_CoinPrefab) * m_CoinScale;

        // The glow (emission) comes from the coin material; a runtime copy lets it pulse without changing the asset.
        m_CoinMaterial = new Material(m_CoinPrefab.GetComponentInChildren<Renderer>().sharedMaterial);
        m_CoinEmission = m_CoinMaterial.GetColor("_EmissionColor");
        m_CoinMaterial.EnableKeyword("_EMISSION"); // Unity sometimes drops this keyword from the asset when it reimports it

        if (m_CoinHaloMaterial != null)
        {
            m_HaloMaterial = new Material(m_CoinHaloMaterial);
            m_HaloIntensity = m_HaloMaterial.GetFloat("_Intensity");
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_QuadMesh = quad.GetComponent<MeshFilter>().sharedMesh;
            Destroy(quad);
        }

        // The camera must see the whole field, or far objects would be cut off.
        if (Camera.main != null)
            Camera.main.farClipPlane = Mathf.Max(Camera.main.farClipPlane, m_GiantRadius * 1.1f);

        // Fill the whole space at startup, away from the ship.
        for (var i = 0; i < m_GiantCount * 10 && Count(Kind.Giant) < m_GiantCount; i++)
            TryAddAsteroid(RandomPointAround(m_GiantRadius), Kind.Giant);
        for (var i = 0; i < m_AsteroidCount * 10 && Count(Kind.Asteroid) < m_AsteroidCount; i++)
            TryAddAsteroid(RandomPointAround(m_FieldRadius), Kind.Asteroid);
        for (var i = 0; i < m_CoinCount * 10 && Count(Kind.Coin) < m_CoinCount; i++)
            TryAddCoins(Vector3.zero);

        // Objects present at startup are already there: no growing.
        foreach (var spaceObject in m_Objects)
            spaceObject.age = m_CoinAppearTime;
        UpdateObjects();
    }

    void Update()
    {
        var travel = m_Ship.position - m_LastShipPosition;
        m_LastShipPosition = m_Ship.position;

        UpdateObjects();

        // All coins glow together, softly pulsing to catch the eye.
        var pulse = 1f + m_CoinGlowPulse * Mathf.Sin(Time.time * m_CoinGlowSpeed * 2f * Mathf.PI);
        m_CoinMaterial.SetColor("_EmissionColor", m_CoinEmission * pulse);
        if (m_HaloMaterial != null)
            m_HaloMaterial.SetFloat("_Intensity", m_HaloIntensity * pulse);

        // Replace the missing objects at the edge of the field, on the side the ship is flying toward. The faster the
        // ship (see SpaceshipController's speed over time), the more objects leave the field: more tries per frame.
        // Coins get their own tries: at high speed the asteroids are never all replaced, coins must still come.
        var attempts = Mathf.CeilToInt(m_SpawnAttemptsPerFrame * SpeedFactor);
        var coins = Count(Kind.Coin);
        for (var i = 0; i < Mathf.CeilToInt(attempts * 0.25f) && coins < m_CoinCount; i++)
            coins += TryAddCoins(travel);
        var asteroids = Count(Kind.Asteroid);
        var giants = Count(Kind.Giant);
        for (var i = 0; i < attempts; i++)
        {
            if (asteroids < m_AsteroidCount)
            {
                if (TryAddAsteroid(m_Ship.position + RandomDirectionAhead(travel) * (m_FieldRadius * 0.98f), Kind.Asteroid))
                    asteroids++;
            }
            else if (giants < m_GiantCount)
            {
                if (TryAddAsteroid(m_Ship.position + RandomDirectionAhead(travel) * (m_GiantRadius * 0.98f), Kind.Giant))
                    giants++;
            }
            else
            {
                break;
            }
        }
    }

    /// <summary>Removes objects left behind and makes objects near the edge of the field smaller.</summary>
    void UpdateObjects()
    {
        for (var i = m_Objects.Count - 1; i >= 0; i--)
        {
            var spaceObject = m_Objects[i];

            // Collected coins destroy themselves.
            if (spaceObject.transform == null)
            {
                m_Objects.RemoveAt(i);
                continue;
            }

            var limit = spaceObject.kind == Kind.Giant ? m_GiantRadius : m_FieldRadius;
            var fadeDistance = spaceObject.kind == Kind.Giant ? m_FadeDistance * 3f : m_FadeDistance;
            var distance = Vector3.Distance(spaceObject.position, m_Ship.position);
            if (distance > limit)
            {
                Destroy(spaceObject.transform.gameObject);
                m_Objects.RemoveAt(i);
                continue;
            }

            var fade = Mathf.Clamp01((limit - distance) / fadeDistance);

            // Coins are created inside the field, where the distance fade doesn't apply: they also grow over time
            // (faster when the ship is faster, or they would still be tiny when it reaches them).
            spaceObject.age += Time.deltaTime;
            var appearTime = m_CoinAppearTime / SpeedFactor;
            if (spaceObject.kind == Kind.Coin && appearTime > 0f && spaceObject.age < appearTime)
            {
                var t = spaceObject.age / appearTime;
                fade *= t * t * (3f - 2f * t); // Smooth start and end
            }

            if (!Mathf.Approximately(fade, spaceObject.fade))
            {
                spaceObject.fade = fade;
                spaceObject.transform.localScale = spaceObject.fullScale * fade;
            }

            // Slow rotation on itself: the asteroid stays where it is.
            if (spaceObject.spinSpeed > 0f)
                spaceObject.transform.Rotate(spaceObject.spinAxis, spaceObject.spinSpeed * Time.deltaTime, Space.World);
        }
    }

    int Count(Kind kind)
    {
        var count = 0;
        foreach (var spaceObject in m_Objects)
        {
            if (spaceObject.kind == kind)
                count++;
        }
        return count;
    }

    /// <summary>Random point in the sphere around the ship, outside the safe area (used at startup).</summary>
    Vector3 RandomPointAround(float radius)
    {
        var direction = Random.onUnitSphere;
        var distance = Mathf.Lerp(m_SafeRadius, radius, Mathf.Pow(Random.value, 1f / 3f)); // Even spread in volume
        return m_Ship.position + direction * distance;
    }

    /// <summary>Random direction on the side the ship is flying toward (any direction if the ship doesn't move).</summary>
    static Vector3 RandomDirectionAhead(Vector3 travel)
    {
        var direction = Random.onUnitSphere;
        if (Vector3.Dot(direction, travel) < 0f)
            direction = -direction;
        return direction;
    }

    /// <summary>Field density at this point, from the noise: 1 in thick areas, Min Density in open ones.</summary>
    float Density(Vector3 position)
    {
        var p = position / m_DensityScale + m_NoiseOffset;
        var noise = (Mathf.PerlinNoise(p.x, p.y) + Mathf.PerlinNoise(p.y, p.z) + Mathf.PerlinNoise(p.z, p.x)) / 3f;
        var t = Mathf.InverseLerp(0.35f, 0.65f, noise);
        return Mathf.Lerp(m_MinDensity, 1f, t * t * (3f - 2f * t));
    }

    bool TryAddAsteroid(Vector3 position, Kind kind)
    {
        // Fewer asteroids in the open areas of the field (giants are spread evenly).
        if (kind == Kind.Asteroid && Random.value > Density(position))
            return false;

        var scale = kind == Kind.Giant
            ? Random.Range(m_MinGiantScale, m_MaxGiantScale)
            : Mathf.Lerp(m_MinAsteroidScale, m_MaxAsteroidScale, Mathf.Pow(Random.value, m_SmallAsteroidBias));
        var prefab = m_AsteroidPrefabs[Random.Range(0, m_AsteroidPrefabs.Length)];
        var radius = GetRadius(prefab) * scale;

        // Always leave room for the ship between asteroids, and never cover a coin.
        foreach (var other in m_Objects)
        {
            var minDistance = other.kind == Kind.Coin ? radius + other.radius : radius + other.radius + m_Clearance;
            if (Vector3.Distance(position, other.position) < minDistance)
                return false;
        }

        var asteroid = Add(kind, prefab, position, Random.rotation, scale, radius);
        asteroid.spinAxis = Random.onUnitSphere;
        asteroid.spinSpeed = Random.Range(0.2f, 1f) * m_MaxSpinSpeed * Mathf.Sqrt(m_MinAsteroidScale / scale);
        return true;
    }

    /// <summary>
    /// Places one group of coins: an easy one in open space, or a tricky one near an asteroid.
    /// At startup (no travel) coins go anywhere; later, only ahead of the ship. Returns the number of coins added.
    /// </summary>
    int TryAddCoins(Vector3 travel)
    {
        if (Random.value < m_EasyCoinRatio)
        {
            var position = travel == Vector3.zero
                ? RandomPointAround(m_FieldRadius)
                : m_Ship.position + RandomDirectionAhead(travel) * Random.Range(0.6f, 0.95f) * m_FieldRadius;
            return TryAddCoin(position, m_CoinRadius + 2f * m_Clearance) ? 1 : 0;
        }

        var rock = RandomAsteroidFor(travel);
        if (rock == null)
            return 0;

        switch (Random.Range(0, 3))
        {
            case 0: // Close to the surface of an asteroid
            {
                var distance = rock.radius + m_CoinRadius * Random.Range(1.2f, 1.8f);
                return TryAddCoin(rock.position + Random.onUnitSphere * distance, m_CoinRadius * 0.8f) ? 1 : 0;
            }
            case 1: // In the passage between two close asteroids
            {
                var other = NearestAsteroid(rock);
                if (other == null)
                    return 0;
                var toOther = other.position - rock.position;
                var gap = toOther.magnitude - rock.radius - other.radius;
                if (gap > m_Clearance * 3f)
                    return 0;
                var position = rock.position + toOther.normalized * (rock.radius + gap * 0.5f);
                return TryAddCoin(position, m_CoinRadius * 0.8f) ? 1 : 0;
            }
            default: // 3 to 5 coins along an arc around an asteroid
            {
                var orbit = rock.radius + m_CoinRadius * 1.5f;
                var axis = Random.onUnitSphere;
                var start = Vector3.Cross(axis, Random.onUnitSphere).normalized;
                var step = Random.Range(25f, 35f);
                var added = 0;
                var count = Random.Range(3, 6);
                for (var i = 0; i < count; i++)
                {
                    var direction = Quaternion.AngleAxis(i * step, axis) * start;
                    if (TryAddCoin(rock.position + direction * orbit, m_CoinRadius * 0.8f))
                        added++;
                }
                return added;
            }
        }
    }

    /// <summary>A random asteroid to place coins around: anywhere at startup, later only far enough ahead of the ship.</summary>
    SpaceObject RandomAsteroidFor(Vector3 travel)
    {
        for (var attempt = 0; attempt < 10 && m_Objects.Count > 0; attempt++)
        {
            var candidate = m_Objects[Random.Range(0, m_Objects.Count)];
            if (candidate.kind != Kind.Asteroid)
                continue;
            if (travel == Vector3.zero)
                return candidate;

            var toRock = candidate.position - m_Ship.position;
            if (Vector3.Dot(toRock, travel) > 0f && toRock.magnitude > m_FieldRadius * 0.5f)
                return candidate;
        }
        return null;
    }

    SpaceObject NearestAsteroid(SpaceObject rock)
    {
        SpaceObject nearest = null;
        var best = float.MaxValue;
        foreach (var other in m_Objects)
        {
            if (other == rock || other.kind == Kind.Coin)
                continue;
            var gap = Vector3.Distance(rock.position, other.position) - other.radius;
            if (gap < best)
            {
                best = gap;
                nearest = other;
            }
        }
        return nearest;
    }

    /// <summary>Adds a coin if it is far enough from every asteroid (extra distance past the surface) and other coin.</summary>
    bool TryAddCoin(Vector3 position, float distanceFromAsteroids)
    {
        if (Vector3.Distance(position, m_Ship.position) < m_SafeRadius)
            return false;

        foreach (var other in m_Objects)
        {
            var minDistance = other.kind == Kind.Coin ? 2f * m_CoinRadius : other.radius + distanceFromAsteroids;
            if (Vector3.Distance(position, other.position) < minDistance)
                return false;
        }

        var coin = Add(Kind.Coin, m_CoinPrefab, position, m_CoinPrefab.transform.rotation, m_CoinScale, m_CoinRadius);

        // Glowing material shared by all coins.
        foreach (var coinRenderer in coin.transform.GetComponentsInChildren<Renderer>())
            coinRenderer.sharedMaterial = m_CoinMaterial;

        // Spin like a classic game coin: around an axis lying in the coin's face (not the thin axis).
        var meshFilter = coin.transform.GetComponentInChildren<MeshFilter>();
        var size = meshFilter.sharedMesh.bounds.size;
        var localAxis = size.x <= size.y && size.x <= size.z ? (size.y >= size.z ? Vector3.up : Vector3.forward)
            : size.y <= size.z ? (size.x >= size.z ? Vector3.right : Vector3.forward)
            : (size.x >= size.y ? Vector3.right : Vector3.up);
        coin.spinAxis = meshFilter.transform.TransformDirection(localAxis);
        coin.spinSpeed = m_CoinSpinSpeed;

        // Halo: a camera-facing glow centered on the coin (the shader ignores the coin's rotation).
        if (m_HaloMaterial != null)
        {
            var halo = new GameObject("Halo");
            halo.transform.SetParent(coin.transform, false);
            var coinScale = coin.fullScale.x; // Halo size follows the coin, including its growth at the edge of the field
            halo.transform.localScale = Vector3.one * (2f * m_CoinRadius * m_CoinHaloSize / coinScale);
            halo.AddComponent<MeshFilter>().sharedMesh = m_QuadMesh;
            var haloRenderer = halo.AddComponent<MeshRenderer>();
            haloRenderer.sharedMaterial = m_HaloMaterial;
            haloRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            haloRenderer.receiveShadows = false;
        }
        return true;
    }

    SpaceObject Add(Kind kind, GameObject prefab, Vector3 position, Quaternion rotation, float scale, float radius)
    {
        var instance = Instantiate(prefab, position, rotation, transform);
        instance.transform.localScale = Vector3.zero; // Sized by UpdateObjects, depending on the distance to the ship
        var spaceObject = new SpaceObject
        {
            kind = kind,
            transform = instance.transform,
            position = position,
            fullScale = prefab.transform.localScale * scale,
            radius = radius,
            fade = 0f,
        };
        m_Objects.Add(spaceObject);
        return spaceObject;
    }

    /// <summary>Size of the prefab's sphere collider, in meters, at its original scale.</summary>
    static float GetRadius(GameObject prefab)
    {
        var sphere = prefab.GetComponentInChildren<SphereCollider>();
        var scale = sphere.transform.lossyScale;
        return (sphere.radius + sphere.center.magnitude) * Mathf.Max(scale.x, scale.y, scale.z);
    }
}
