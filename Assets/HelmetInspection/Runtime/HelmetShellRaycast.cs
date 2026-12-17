using System.Collections.Generic;
using UnityEngine;

namespace HelmetInspection
{
    /// <summary>
    /// Ray queries against a helmet's visible shell mesh, without any collider. The helmet's physics
    /// collider is a box around the whole helmet (it keeps grabbing and child-safe collisions simple),
    /// so a physics ray "hits the helmet" several centimetres in front of the shell and even beside it.
    /// Capture practice and the scanner beam measure against the real surface with this instead.
    /// One bounding-volume tree per mesh, built on first use and shared.
    /// </summary>
    public static class HelmetShellRaycast
    {
        sealed class Tree
        {
            public Vector3[] a, e1, e2;                 // triangle corner and two edges (mesh space)
            public int[] order;                          // triangle order, leaves are runs of it
            public readonly List<Vector3> min = new List<Vector3>(), max = new List<Vector3>();
            public readonly List<int> left = new List<int>(), start = new List<int>(), count = new List<int>();
        }

        const int LeafSize = 8;
        static readonly Dictionary<Mesh, Tree> trees = new Dictionary<Mesh, Tree>();
        static readonly Dictionary<Transform, MeshFilter> shells = new Dictionary<Transform, MeshFilter>();
        static readonly Stack<int> stack = new Stack<int>(64);

        /// <summary>The helmet's scan shell: the child named "Shell Scan Mesh", otherwise its largest readable mesh.</summary>
        public static MeshFilter FindShell(Transform helmet)
        {
            if (helmet == null) return null;
            if (shells.TryGetValue(helmet, out var cached) && cached != null) return cached;
            MeshFilter best = null; int bestCount = -1;
            foreach (var filter in helmet.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                if (filter.name == "Shell Scan Mesh") { best = filter; break; }
                if (mesh.vertexCount > bestCount) { best = filter; bestCount = mesh.vertexCount; }
            }
            shells[helmet] = best;
            return best;
        }

        /// <summary>Builds the shell's tree now (scene start) instead of on the first query.</summary>
        public static void Prepare(MeshFilter shell) { if (shell != null && shell.sharedMesh != null) Get(shell.sharedMesh); }

        /// <summary>World-space ray (unit direction) against the shell; distances are world metres.</summary>
        public static bool Raycast(MeshFilter shell, Vector3 origin, Vector3 direction, float maxDistance,
            out Vector3 point, out Vector3 normal, out float distance)
        {
            point = normal = default; distance = float.PositiveInfinity;
            if (shell == null || shell.sharedMesh == null || direction.sqrMagnitude < 1e-8f) return false;
            var tree = Get(shell.sharedMesh);
            if (tree == null) return false;
            var t = shell.transform;
            direction.Normalize();
            // Mesh-space ray whose parameter is still the world distance (handles scale).
            var o = t.InverseTransformPoint(origin);
            var d = t.InverseTransformVector(direction);
            var inv = new Vector3(1f / NonZero(d.x), 1f / NonZero(d.y), 1f / NonZero(d.z));
            float best = maxDistance; int bestTri = -1;
            stack.Clear(); stack.Push(0);
            while (stack.Count > 0)
            {
                int n = stack.Pop();
                if (!Slab(o, inv, tree.min[n], tree.max[n], best)) continue;
                if (tree.left[n] < 0)
                {
                    int s = tree.start[n], end = s + tree.count[n];
                    for (int k = s; k < end; k++)
                    {
                        int i = tree.order[k];
                        if (Triangle(o, d, tree.a[i], tree.e1[i], tree.e2[i], out float hit) && hit < best) { best = hit; bestTri = i; }
                    }
                }
                else { stack.Push(tree.left[n]); stack.Push(tree.left[n] + 1); }
            }
            if (bestTri < 0) return false;
            distance = best;
            point = origin + direction * best;
            normal = t.TransformDirection(Vector3.Cross(tree.e1[bestTri], tree.e2[bestTri])).normalized;
            if (Vector3.Dot(normal, direction) > 0f) normal = -normal;   // the side facing the scanner
            return true;
        }

        static float NonZero(float v) => Mathf.Abs(v) < 1e-12f ? (v < 0 ? -1e-12f : 1e-12f) : v;

        static bool Slab(Vector3 o, Vector3 inv, Vector3 min, Vector3 max, float limit)
        {
            float t1 = (min.x - o.x) * inv.x, t2 = (max.x - o.x) * inv.x;
            float near = Mathf.Min(t1, t2), far = Mathf.Max(t1, t2);
            t1 = (min.y - o.y) * inv.y; t2 = (max.y - o.y) * inv.y;
            near = Mathf.Max(near, Mathf.Min(t1, t2)); far = Mathf.Min(far, Mathf.Max(t1, t2));
            t1 = (min.z - o.z) * inv.z; t2 = (max.z - o.z) * inv.z;
            near = Mathf.Max(near, Mathf.Min(t1, t2)); far = Mathf.Min(far, Mathf.Max(t1, t2));
            return far >= Mathf.Max(near, 0f) && near <= limit;
        }

        // Moller-Trumbore, two-sided
        static bool Triangle(Vector3 o, Vector3 d, Vector3 a, Vector3 e1, Vector3 e2, out float t)
        {
            t = 0;
            var p = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-14f) return false;
            float invDet = 1f / det;
            var s = o - a;
            float u = Vector3.Dot(s, p) * invDet;
            if (u < 0f || u > 1f) return false;
            var q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(d, q) * invDet;
            if (v < 0f || u + v > 1f) return false;
            t = Vector3.Dot(e2, q) * invDet;
            return t > 1e-5f;
        }

        static Tree Get(Mesh mesh)
        {
            if (trees.TryGetValue(mesh, out var tree)) return tree;
            if (!mesh.isReadable) { trees[mesh] = null; return null; }
            var vertices = mesh.vertices; var indices = mesh.triangles;
            int count = indices.Length / 3;
            tree = new Tree { a = new Vector3[count], e1 = new Vector3[count], e2 = new Vector3[count], order = new int[count] };
            var centre = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                var a = vertices[indices[3 * i]]; var b = vertices[indices[3 * i + 1]]; var c = vertices[indices[3 * i + 2]];
                tree.a[i] = a; tree.e1[i] = b - a; tree.e2[i] = c - a; tree.order[i] = i;
                centre[i] = (a + b + c) / 3f;
            }
            Build(tree, centre, 0, count);
            trees[mesh] = tree;
            return tree;
        }

        // Nodes are stored with both children next to each other (left, left + 1).
        static void Build(Tree tree, Vector3[] centre, int start, int count)
        {
            int root = Node(tree, start, count);
            var work = new Stack<int>(); work.Push(root);
            while (work.Count > 0)
            {
                int n = work.Pop();
                int s = tree.start[n], c = tree.count[n];
                if (c <= LeafSize) continue;
                var size = tree.max[n] - tree.min[n];
                int axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
                System.Array.Sort(tree.order, s, c, Comparer<int>.Create((x, y) => centre[x][axis].CompareTo(centre[y][axis])));
                int half = c / 2;
                int l = Node(tree, s, half);
                Node(tree, s + half, c - half);
                tree.left[n] = l;
                work.Push(l); work.Push(l + 1);
            }
        }

        static int Node(Tree tree, int start, int count)
        {
            var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
            for (int k = start; k < start + count; k++)
            {
                int i = tree.order[k];
                var a = tree.a[i]; var b = a + tree.e1[i]; var c = a + tree.e2[i];
                min = Vector3.Min(min, Vector3.Min(a, Vector3.Min(b, c)));
                max = Vector3.Max(max, Vector3.Max(a, Vector3.Max(b, c)));
            }
            tree.min.Add(min - Vector3.one * 1e-5f); tree.max.Add(max + Vector3.one * 1e-5f);
            tree.left.Add(-1); tree.start.Add(start); tree.count.Add(count);
            return tree.min.Count - 1;
        }
    }
}
