using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Cuts a piece out of the ship's real surface, along an outline (see HullPatchTask): the ship's meshes around the spot
/// get a hole of that shape (a modified copy, put back by Restore), and the cut-out part becomes the piece, with the
/// very same look (materials, texture coordinates, curve) as the hull it came from.
/// Works in the station's space: the outline is in its xz plane, y is away from the hull.
/// </summary>
public class HullCut
{
    /// <summary>The cut-out surface (station space), one submesh per material (Materials). Null if nothing was cut.</summary>
    public Mesh Piece;
    public Material[] Materials;
    /// <summary>True if the cut part is mostly glass (canopy): no structure under it, just a hole.</summary>
    public bool Glass;

    readonly List<MeshFilter> m_Changed = new List<MeshFilter>();

    // Each ship part cut by one or more holes at once: its own mesh, kept until the last of them is restored (two cuts
    // on the same part, restored in any order, must never leave it with a deleted copy, i.e. invisible).
    class Shared
    {
        public Mesh Original;
        public int Users;
        public readonly List<Mesh> Copies = new List<Mesh>();
    }

    static readonly Dictionary<MeshFilter, Shared> s_Cuts = new Dictionary<MeshFilter, Shared>();
    readonly List<Vector3> m_PieceTriangles = new List<Vector3>(); // Station space, 3 per triangle (for heights)

    // A vertex being clipped: its attributes in the mesh's own space, and its place in the station's plane.
    struct V
    {
        public Vector3 Position, Normal;
        public Vector4 Tangent;
        public Vector2 Uv, Uv2;
        public Vector2 Plane;   // Station space x, z

        public static V Lerp(V a, V b, float t) => new V
        {
            Position = Vector3.Lerp(a.Position, b.Position, t),
            Normal = Vector3.Lerp(a.Normal, b.Normal, t),
            Tangent = Vector4.Lerp(a.Tangent, b.Tangent, t),
            Uv = Vector2.Lerp(a.Uv, b.Uv, t),
            Uv2 = Vector2.Lerp(a.Uv2, b.Uv2, t),
            Plane = Vector2.Lerp(a.Plane, b.Plane, t),
        };
    }

    // A half-plane of the station's plane: points with Dot(p - Point, Normal) >= 0 are in.
    struct Half
    {
        public Vector2 Point, Normal;
        public Half(Vector2 point, Vector2 normal) { Point = point; Normal = normal; }
        public float Side(Vector2 p) => Vector2.Dot(p - Point, Normal);
    }

    /// <summary>
    /// Cuts the ship's outside surface (meshes under Ship, not the Skip ones) inside the outline (station plane,
    /// counterclockwise around the station's center), on parts at most Max Height above or below the station.
    /// </summary>
    public static HullCut Cut(Transform ship, Transform station, Vector3[] outline, float maxHeight, System.Func<Transform, bool> skip)
    {
        var cut = new HullCut();
        var points = new Vector2[outline.Length];
        var radius = 0f;
        for (var i = 0; i < outline.Length; i++)
        {
            points[i] = new Vector2(outline[i].x, outline[i].z);
            radius = Mathf.Max(radius, points[i].magnitude);
        }

        // The outline as wedges from the center (inside) and the sectors beyond each edge (outside): all convex.
        var inside = new List<Half[]>();
        var outside = new List<Half[]>();
        for (var i = 0; i < points.Length; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Length];
            inside.Add(new[] { new Half(Vector2.zero, Left(a)), new Half(a, Left(b - a)), new Half(b, Left(-b)) });
            outside.Add(new[] { new Half(Vector2.zero, Left(a)), new Half(Vector2.zero, -Left(b)), new Half(a, -Left(b - a)) });
        }

        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tangents = new List<Vector4>();
        var pieceTriangles = new Dictionary<Material, List<int>>();
        var glassArea = 0f;
        var totalArea = 0f;

        foreach (var filter in ship.GetComponentsInChildren<MeshFilter>())
        {
            var renderer = filter.GetComponent<MeshRenderer>();
            var mesh = filter.sharedMesh;
            if (renderer == null || !renderer.enabled || mesh == null || !mesh.isReadable || skip(filter.transform))
                continue;
            if (Vector3.Distance(renderer.bounds.ClosestPoint(station.position), station.position) > radius * 1.5f)
                continue;

            var toStation = station.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            var normalToStation = toStation.inverse.transpose;
            var mirrored = toStation.determinant < 0f;
            var meshVertices = mesh.vertices;
            var meshNormals = mesh.normals;
            var meshTangents = mesh.tangents;
            var meshUv = mesh.uv;
            var meshUv2 = mesh.uv2;
            var local = new Vector3[meshVertices.Length];
            for (var i = 0; i < local.Length; i++)
                local[i] = toStation.MultiplyPoint3x4(meshVertices[i]);

            // New mesh data: the original vertices, plus the ones made by the cut.
            List<Vector3> newVertices = null, newNormals = null;
            List<Vector4> newTangents = null;
            List<Vector2> newUv = null, newUv2 = null;
            var newTriangles = new List<int>[mesh.subMeshCount];
            var changed = false;

            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                var material = s < renderer.sharedMaterials.Length ? renderer.sharedMaterials[s] : null;
                var triangles = mesh.GetTriangles(s);
                if (material == null || mesh.GetTopology(s) != MeshTopology.Triangles)
                {
                    newTriangles[s] = new List<int>(triangles); // Not cut
                    continue;
                }
                var kept = new List<int>(triangles.Length);
                for (var t = 0; t < triangles.Length; t += 3)
                {
                    int i0 = triangles[t], i1 = triangles[t + 1], i2 = triangles[t + 2];
                    Vector3 p0 = local[i0], p1 = local[i1], p2 = local[i2];
                    var facing = Vector3.Cross(p1 - p0, p2 - p0);
                    if (mirrored)
                        facing = -facing;
                    var near = Mathf.Abs(p0.y) < maxHeight || Mathf.Abs(p1.y) < maxHeight || Mathf.Abs(p2.y) < maxHeight;
                    var overlaps = Mathf.Max(p0.x, p1.x, p2.x) > -radius && Mathf.Min(p0.x, p1.x, p2.x) < radius &&
                                   Mathf.Max(p0.z, p1.z, p2.z) > -radius && Mathf.Min(p0.z, p1.z, p2.z) < radius;
                    if (!near || !overlaps || facing.y <= facing.magnitude * 0.2f)
                    {
                        kept.Add(i0); kept.Add(i1); kept.Add(i2);
                        continue;
                    }

                    var triangle = new[] { Make(i0), Make(i1), Make(i2) };
                    V Make(int i) => new V
                    {
                        Position = meshVertices[i],
                        Normal = meshNormals.Length > i ? meshNormals[i] : Vector3.up,
                        Tangent = meshTangents.Length > i ? meshTangents[i] : Vector4.zero,
                        Uv = meshUv.Length > i ? meshUv[i] : Vector2.zero,
                        Uv2 = meshUv2.Length > i ? meshUv2[i] : Vector2.zero,
                        Plane = new Vector2(local[i].x, local[i].z),
                    };

                    var insideParts = new List<List<V>>();
                    foreach (var wedge in inside)
                    {
                        var part = Clip(triangle, wedge);
                        if (part.Count >= 3)
                            insideParts.Add(part);
                    }
                    if (insideParts.Count == 0)
                    {
                        kept.Add(i0); kept.Add(i1); kept.Add(i2);
                        continue;
                    }

                    // Cut: the parts outside stay on the ship (new vertices), the parts inside go to the piece.
                    if (!changed)
                    {
                        changed = true;
                        newVertices = new List<Vector3>(meshVertices);
                        newNormals = new List<Vector3>(meshNormals);
                        newTangents = new List<Vector4>(meshTangents);
                        newUv = new List<Vector2>(meshUv);
                        newUv2 = new List<Vector2>(meshUv2);
                    }
                    foreach (var sector in outside)
                    {
                        var part = Clip(triangle, sector);
                        for (var k = 1; k + 1 < part.Count; k++)
                            foreach (var v in new[] { part[0], part[k], part[k + 1] })
                            {
                                kept.Add(newVertices.Count);
                                newVertices.Add(v.Position);
                                if (meshNormals.Length > 0) newNormals.Add(v.Normal);
                                if (meshTangents.Length > 0) newTangents.Add(v.Tangent);
                                if (meshUv.Length > 0) newUv.Add(v.Uv);
                                if (meshUv2.Length > 0) newUv2.Add(v.Uv2);
                            }
                    }

                    if (!pieceTriangles.TryGetValue(material, out var list))
                        pieceTriangles[material] = list = new List<int>();
                    var isGlass = material != null && (material.renderQueue >= 2500 || material.name.Contains("Glass"));
                    foreach (var part in insideParts)
                        for (var k = 1; k + 1 < part.Count; k++)
                        {
                            var corners = mirrored ? new[] { part[0], part[k + 1], part[k] } : new[] { part[0], part[k], part[k + 1] };
                            var p = new Vector3[3];
                            for (var c = 0; c < 3; c++)
                            {
                                var v = corners[c];
                                p[c] = toStation.MultiplyPoint3x4(v.Position);
                                list.Add(vertices.Count);
                                vertices.Add(p[c]);
                                normals.Add(normalToStation.MultiplyVector(v.Normal).normalized);
                                var tangent = toStation.MultiplyVector(new Vector3(v.Tangent.x, v.Tangent.y, v.Tangent.z)).normalized;
                                tangents.Add(new Vector4(tangent.x, tangent.y, tangent.z, mirrored ? -v.Tangent.w : v.Tangent.w));
                                uvs.Add(v.Uv);
                                cut.m_PieceTriangles.Add(p[c]);
                            }
                            var area = Vector3.Cross(p[1] - p[0], p[2] - p[0]).magnitude * 0.5f;
                            totalArea += area;
                            if (isGlass)
                                glassArea += area;
                        }
                }
                newTriangles[s] = kept;
            }

            if (!changed)
                continue;
            var copy = new Mesh { name = mesh.name + " (cut)", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            copy.SetVertices(newVertices);
            if (meshNormals.Length > 0) copy.SetNormals(newNormals);
            if (meshTangents.Length > 0) copy.SetTangents(newTangents);
            if (meshUv.Length > 0) copy.SetUVs(0, newUv);
            if (meshUv2.Length > 0) copy.SetUVs(1, newUv2);
            copy.subMeshCount = mesh.subMeshCount;
            for (var s = 0; s < mesh.subMeshCount; s++)
                copy.SetTriangles(newTriangles[s], s);
            copy.RecalculateBounds();
            if (!s_Cuts.TryGetValue(filter, out var shared))
                s_Cuts[filter] = shared = new Shared { Original = mesh };
            shared.Users++;
            shared.Copies.Add(copy);
            cut.m_Changed.Add(filter);
            filter.sharedMesh = copy;
        }

        if (vertices.Count == 0)
            return cut;

        cut.Piece = new Mesh { name = "Hull Piece", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        cut.Piece.SetVertices(vertices);
        cut.Piece.SetNormals(normals);
        cut.Piece.SetTangents(tangents);
        cut.Piece.SetUVs(0, uvs);
        cut.Piece.subMeshCount = pieceTriangles.Count;
        cut.Materials = new Material[pieceTriangles.Count];
        var index = 0;
        foreach (var pair in pieceTriangles)
        {
            cut.Materials[index] = pair.Key;
            cut.Piece.SetTriangles(pair.Value, index++);
        }
        cut.Piece.RecalculateBounds();
        cut.Glass = glassArea > totalArea * 0.5f;
        return cut;
    }

    /// <summary>Height of the cut surface (station space) above the given point of the plane (0 where there is none).</summary>
    public float HeightAt(Vector2 p)
    {
        var best = float.MaxValue;
        var height = 0f;
        for (var i = 0; i + 2 < m_PieceTriangles.Count; i += 3)
        {
            Vector3 a = m_PieceTriangles[i], b = m_PieceTriangles[i + 1], c = m_PieceTriangles[i + 2];
            var w = Barycentric(p, new Vector2(a.x, a.z), new Vector2(b.x, b.z), new Vector2(c.x, c.z));
            var outside = -Mathf.Min(w.x, Mathf.Min(w.y, w.z)); // <= 0 inside the triangle
            if (outside < best)
            {
                best = outside;
                height = a.y * w.x + b.y * w.y + c.y * w.z;
            }
        }
        return height;
    }

    /// <summary>
    /// Puts the ship's meshes back as they were (no hole). A part with another hole still open keeps it until that
    /// one is restored too.
    /// </summary>
    public void Restore()
    {
        foreach (var filter in m_Changed)
        {
            if (!s_Cuts.TryGetValue(filter, out var shared) || --shared.Users > 0)
                continue;
            if (filter != null)
                filter.sharedMesh = shared.Original;
            foreach (var copy in shared.Copies)
                RepairFx.Discard(copy);
            s_Cuts.Remove(filter);
        }
        m_Changed.Clear();
    }

    static Vector2 Left(Vector2 d) => new Vector2(-d.y, d.x);

    static List<V> Clip(V[] triangle, Half[] planes)
    {
        var polygon = new List<V>(triangle);
        foreach (var plane in planes)
        {
            if (polygon.Count == 0)
                break;
            var result = new List<V>(polygon.Count + 2);
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                var sa = plane.Side(a.Plane);
                var sb = plane.Side(b.Plane);
                if (sa >= 0f)
                    result.Add(a);
                if ((sa >= 0f) != (sb >= 0f))
                    result.Add(V.Lerp(a, b, sa / (sa - sb)));
            }
            polygon = result;
        }
        return polygon;
    }

    static Vector3 Barycentric(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        var v0 = b - a;
        var v1 = c - a;
        var v2 = p - a;
        var d = v0.x * v1.y - v1.x * v0.y;
        if (Mathf.Abs(d) < 1e-9f)
            return new Vector3(-1f, -1f, -1f);
        var v = (v2.x * v1.y - v1.x * v2.y) / d;
        var w = (v0.x * v2.y - v2.x * v0.y) / d;
        return new Vector3(1f - v - w, v, w);
    }
}
