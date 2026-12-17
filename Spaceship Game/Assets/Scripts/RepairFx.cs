using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Shared pieces of the repair stations (hull piece, screw, asteroid shard): materials, meshes, sounds, vibrations.
/// The stations build their own look in code: their prefabs only hold the models and materials they use.
/// </summary>
public static class RepairFx
{
    public static readonly Color Yellow = new Color(1f, 0.8f, 0.2f);  // Like the cockpit tutorial's glows and hints
    public static readonly Color HotMetal = new Color(1f, 0.45f, 0.1f);

    /// <summary>Added light (see Custom/Repair Glow): the given color, its alpha is the strength. Texture: white if null.</summary>
    public static Material GlowMaterial(Color color, Texture texture = null)
    {
        var material = new Material(Resources.Load<Shader>("RepairGlow"));
        material.SetColor("_Color", color);
        if (texture != null)
            material.SetTexture("_MainTex", texture);
        return material;
    }

    static Texture2D s_Ring;

    /// <summary>A soft glowing ring (white, tint it), its middle empty: drawn around a task, it doesn't hide it.</summary>
    public static Texture2D Ring
    {
        get
        {
            if (s_Ring != null)
                return s_Ring;
            const int size = 256;
            s_Ring = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var r = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude / (size * 0.5f);
                var line = Mathf.Exp(-Mathf.Pow((r - 0.8f) / 0.045f, 2f));   // The ring
                var glow = Mathf.Exp(-Mathf.Pow((r - 0.8f) / 0.14f, 2f)) * 0.35f; // Its soft light
                s_Ring.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(line + glow) * Mathf.Clamp01((1f - r) * 8f)));
            }
            s_Ring.Apply();
            return s_Ring;
        }
    }

    /// <summary>A plain, lit material (URP Lit), e.g. the dark inside of a hole.</summary>
    public static Material LitMaterial(Color color, float smoothness = 0.2f, float metallic = 0f)
    {
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Metallic", metallic);
        return material;
    }

    /// <summary>The camera the player sees through (the space walk rig's, during a repair).</summary>
    /// <summary>Camera used instead (editor previews of the stations); null in the game.</summary>
    public static Camera PreviewCamera;

    public static Camera ViewCamera()
    {
        if (PreviewCamera != null)
            return PreviewCamera;
        foreach (var camera in Camera.allCameras)
            if (camera.GetComponentInParent<XROrigin>() != null)
                return camera;
        return Camera.main;
    }

    /// <summary>Vibrates the controller of the given hand (nothing without a controller).</summary>
    public static void Vibrate(IXRInteractor interactor, float amplitude, float duration)
    {
        if (interactor is Component component)
        {
            var haptics = component.GetComponentInParent<HapticImpulsePlayer>();
            if (haptics != null)
                haptics.SendHapticImpulse(amplitude, duration);
        }
    }

    /// <summary>A sound source on the station, heard from where it is.</summary>
    public static AudioSource Sound(GameObject owner)
    {
        var source = Tones.Source(owner);
        source.spatialBlend = 1f;
        source.minDistance = 1f;
        return source;
    }

    /// <summary>Material of the ship's outside closest to the given point (the station's spot): a piece of that hull.</summary>
    public static Material HullMaterial(Transform ship, Vector3 point)
    {
        Material best = null;
        var bestDistance = float.MaxValue;
        if (ship == null)
            return null;
        foreach (var renderer in ship.GetComponentsInChildren<MeshRenderer>())
        {
            if (renderer.sharedMaterial == null || renderer.GetComponentInParent<RepairTask>() != null || IsInside(renderer.transform, ship))
                continue;
            var distance = Vector3.Distance(renderer.bounds.ClosestPoint(point), point);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = renderer.sharedMaterial;
            }
        }
        return best;
    }

    // Cockpit inside, glows and displays (see RepairMission.IsInsideCockpit).
    public static bool IsInside(Transform part, Transform ship)
    {
        for (var t = part; t != null && t != ship; t = t.parent)
            if (t.name.Contains("_Interior") || t.name.Contains("Glow") || t.name.Contains("Halo") || t.name.Contains("Canopy"))
                return true;
        return false;
    }

    /// <summary>A child object showing the given mesh with the given material.</summary>
    public static GameObject Part(string name, Transform parent, Mesh mesh, Material material, Vector3 localPosition)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        return go;
    }

    // ---------------------------------------------------------------- Meshes (in the station's plane: x, z; y up)

    /// <summary>An irregular, jagged outline around the center (a torn piece): points in the xz plane.</summary>
    public static Vector3[] JaggedOutline(int points, float radius, float jag)
    {
        var outline = new Vector3[points];
        var turn = Random.Range(0f, 360f);
        for (var i = 0; i < points; i++)
        {
            var angle = (turn + 360f * (i + Random.Range(-0.25f, 0.25f)) / points) * Mathf.Deg2Rad;
            var r = radius * Random.Range(1f - jag, 1f);
            outline[i] = new Vector3(Mathf.Cos(angle) * r, 0f, Mathf.Sin(angle) * r);
        }
        return outline;
    }

    /// <summary>A flat shape filling the outline, facing up, at the given height.</summary>
    public static Mesh Flat(Vector3[] outline, float scale, float height)
    {
        var vertices = new List<Vector3> { new Vector3(0f, height, 0f) };
        var uv = new List<Vector2> { new Vector2(0.5f, 0.5f) };
        var triangles = new List<int>();
        for (var i = 0; i < outline.Length; i++)
        {
            var p = outline[i] * scale;
            vertices.Add(new Vector3(p.x, height, p.z));
            uv.Add(new Vector2(0.5f + p.x, 0.5f + p.z));
            triangles.AddRange(new[] { 0, 1 + (i + 1) % outline.Length, 1 + i });
        }
        return Build("Flat", vertices, uv, triangles);
    }

    /// <summary>A slab with the outline's shape (bottom at y = 0, top at the given thickness).</summary>
    public static Mesh Slab(Vector3[] outline, float thickness)
    {
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var triangles = new List<int>();
        var n = outline.Length;
        // Top and bottom (each its own center).
        foreach (var (height, up) in new[] { (thickness, true), (0f, false) })
        {
            var center = vertices.Count;
            vertices.Add(new Vector3(0f, height, 0f));
            uv.Add(new Vector2(0.5f, 0.5f));
            for (var i = 0; i < n; i++)
            {
                vertices.Add(new Vector3(outline[i].x, height, outline[i].z));
                uv.Add(new Vector2(0.5f + outline[i].x * 2f, 0.5f + outline[i].z * 2f));
            }
            for (var i = 0; i < n; i++)
            {
                var a = center + 1 + i;
                var b = center + 1 + (i + 1) % n;
                triangles.AddRange(up ? new[] { center, b, a } : new[] { center, a, b });
            }
        }
        // Edge (its own vertices, for sharp corners).
        for (var i = 0; i < n; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % n];
            var start = vertices.Count;
            vertices.AddRange(new[] { a, b, b + Vector3.up * thickness, a + Vector3.up * thickness });
            uv.AddRange(new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0.1f), new Vector2(0f, 0.1f) });
            triangles.AddRange(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
        }
        return Build("Slab", vertices, uv, triangles);
    }

    /// <summary>A thin band along the outline (a seam or a hot edge), facing up, at the given height.</summary>
    public static Mesh Band(Vector3[] outline, float scale, float width, float height)
    {
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var triangles = new List<int>();
        var n = outline.Length;
        for (var i = 0; i < n; i++)
        {
            var p = outline[i] * scale;
            var outward = new Vector3(p.x, 0f, p.z).normalized;
            vertices.Add(p - outward * (width * 0.5f) + Vector3.up * height);
            vertices.Add(p + outward * (width * 0.5f) + Vector3.up * height);
            uv.Add(new Vector2(i / (float)n, 0f));
            uv.Add(new Vector2(i / (float)n, 1f));
            var a = i * 2;
            var b = (i + 1) % n * 2;
            triangles.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
        }
        return Build("Band", vertices, uv, triangles);
    }

    /// <summary>
    /// A screw shaft: a cylinder along y (from 0 down to -length) with ridges (the thread), so it shows it goes in.
    /// </summary>
    public static Mesh Thread(float radius, float length, float pitch)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        const int sides = 20;
        var rows = Mathf.Max(2, Mathf.CeilToInt(length / (pitch * 0.5f)) + 1);
        for (var row = 0; row < rows; row++)
        {
            var y = -length * row / (rows - 1);
            var r = row % 2 == 0 ? radius : radius * 0.78f; // Crest, root, crest...
            for (var s = 0; s <= sides; s++)
            {
                var angle = 2f * Mathf.PI * s / sides;
                vertices.Add(new Vector3(Mathf.Cos(angle) * r, y, Mathf.Sin(angle) * r));
            }
        }
        for (var row = 0; row < rows - 1; row++)
        for (var s = 0; s < sides; s++)
        {
            var a = row * (sides + 1) + s;
            var b = a + sides + 1;
            triangles.AddRange(new[] { a, a + 1, b, a + 1, b + 1, b });
        }
        var mesh = Build("Thread", vertices, null, triangles);
        return mesh;
    }

    /// <summary>The outline with each edge cut in the given number of steps (to follow a curved surface).</summary>
    public static Vector2[] Subdivide(Vector3[] outline, int steps)
    {
        var ring = new Vector2[outline.Length * steps];
        for (var i = 0; i < outline.Length; i++)
        {
            var a = new Vector2(outline[i].x, outline[i].z);
            var b = new Vector2(outline[(i + 1) % outline.Length].x, outline[(i + 1) % outline.Length].z);
            for (var s = 0; s < steps; s++)
                ring[i * steps + s] = Vector2.Lerp(a, b, s / (float)steps);
        }
        return ring;
    }

    /// <summary>
    /// Walls along a ring (counterclockwise in the xz plane), each point from its top height down to its bottom height.
    /// Outward: seen from outside (the side of a piece); else from inside (the walls of a hole).
    /// </summary>
    public static Mesh Walls(Vector2[] ring, float[] top, float[] bottom, bool outward)
    {
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var triangles = new List<int>();
        for (var i = 0; i < ring.Length; i++)
        {
            var j = (i + 1) % ring.Length;
            var start = vertices.Count;
            vertices.AddRange(new[]
            {
                new Vector3(ring[i].x, bottom[i], ring[i].y), new Vector3(ring[j].x, bottom[j], ring[j].y),
                new Vector3(ring[j].x, top[j], ring[j].y), new Vector3(ring[i].x, top[i], ring[i].y),
            });
            uv.AddRange(new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) });
            triangles.AddRange(outward
                ? new[] { start, start + 2, start + 1, start, start + 3, start + 2 }
                : new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
        }
        return Build("Walls", vertices, uv, triangles);
    }

    /// <summary>A surface filling a ring (counterclockwise), each point at its height, facing up or down.</summary>
    public static Mesh Fan(Vector2[] ring, float[] heights, float centerHeight, bool up)
    {
        var vertices = new List<Vector3> { new Vector3(0f, centerHeight, 0f) };
        var uv = new List<Vector2> { new Vector2(0.5f, 0.5f) };
        var triangles = new List<int>();
        for (var i = 0; i < ring.Length; i++)
        {
            vertices.Add(new Vector3(ring[i].x, heights[i], ring[i].y));
            uv.Add(new Vector2(0.5f + ring[i].x * 2f, 0.5f + ring[i].y * 2f));
            var a = 1 + i;
            var b = 1 + (i + 1) % ring.Length;
            triangles.AddRange(up ? new[] { 0, b, a } : new[] { 0, a, b });
        }
        return Build("Fan", vertices, uv, triangles);
    }

    /// <summary>A thin band along a ring (counterclockwise), each point at its height (plus Lift), facing up.</summary>
    public static Mesh BandOn(Vector2[] ring, float[] heights, float width, float lift)
    {
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var triangles = new List<int>();
        for (var i = 0; i < ring.Length; i++)
        {
            var outward = ring[i].normalized * (width * 0.5f);
            var y = heights[i] + lift;
            vertices.Add(new Vector3(ring[i].x - outward.x, y, ring[i].y - outward.y));
            vertices.Add(new Vector3(ring[i].x + outward.x, y, ring[i].y + outward.y));
            uv.Add(new Vector2(i / (float)ring.Length, 0f));
            uv.Add(new Vector2(i / (float)ring.Length, 1f));
            var a = i * 2;
            var b = (i + 1) % ring.Length * 2;
            triangles.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
        }
        return Build("Band", vertices, uv, triangles);
    }

    /// <summary>A round tube along a path (a cable, a pipe).</summary>
    public static Mesh Tube(IList<Vector3> path, float radius)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        const int sides = 8;
        for (var p = 0; p < path.Count; p++)
        {
            var forward = (path[Mathf.Min(p + 1, path.Count - 1)] - path[Mathf.Max(p - 1, 0)]).normalized;
            var side = Vector3.Cross(forward, Mathf.Abs(forward.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var up = Vector3.Cross(side, forward);
            for (var s = 0; s <= sides; s++)
            {
                var angle = 2f * Mathf.PI * s / sides;
                vertices.Add(path[p] + (side * Mathf.Cos(angle) + up * Mathf.Sin(angle)) * radius);
            }
        }
        for (var p = 0; p < path.Count - 1; p++)
        for (var s = 0; s < sides; s++)
        {
            var a = p * (sides + 1) + s;
            var b = a + sides + 1;
            triangles.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
        }
        return Build("Tube", vertices, null, triangles);
    }

    /// <summary>The given meshes as one (same material).</summary>
    public static Mesh Combine(params Mesh[] meshes)
    {
        var parts = new CombineInstance[meshes.Length];
        for (var i = 0; i < meshes.Length; i++)
            parts[i] = new CombineInstance { mesh = meshes[i], transform = Matrix4x4.identity };
        var mesh = new Mesh { name = "Combined" };
        mesh.CombineMeshes(parts, true, true);
        foreach (var m in meshes)
            Discard(m);
        return mesh;
    }

    /// <summary>Destroys an object (also in edit mode, for previews).</summary>
    public static void Discard(Object o)
    {
        if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);
    }

    static Mesh Build(string name, List<Vector3> vertices, List<Vector2> uv, List<int> triangles)
    {
        var mesh = new Mesh { name = name };
        mesh.SetVertices(vertices);
        if (uv != null)
            mesh.SetUVs(0, uv);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        if (uv != null)
            mesh.RecalculateTangents();
        return mesh;
    }
}
