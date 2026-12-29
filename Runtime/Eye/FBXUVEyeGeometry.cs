using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace GokouKotori.FBXUVTextureTransfer
{
    public enum FBXUVEyeTransferMethod
    {
        [InspectorName("従来型")] Conventional = 0,
        [InspectorName(FBXUVEyeTopology.MethodLabel)] Topology = 1
    }

    public enum FBXUVEyePupilMode
    {
        [InspectorName("別パーツあり")] Separate = 0,
        [InspectorName("別パーツなし（画像一体型）")] Integrated = 1
    }

    [Serializable]
    public sealed class FBXUVEyeRegion
    {
        public string rendererPath;
        public FBXUVTransferRegion region = new FBXUVTransferRegion();
    }

    [Serializable]
    public sealed class FBXUVEyeBinding
    {
        public string name = "Eye";
        public bool enabled = true;
        public FBXUVEyeTransferMethod transferMethod;
        public FBXUVEyePupilMode pupilMode;
        public FBXUVEyeRegion iris = new FBXUVEyeRegion();
        public FBXUVEyeRegion pupil = new FBXUVEyeRegion();
        public FBXUVEyeRegion target = new FBXUVEyeRegion();
        // Fractions of the target iris width/height; size and aspect are independent coefficients.
        public Vector2 pupilOffset;
        public float pupilScale = 1;
        public float pupilAspect = 1;
        public FBXUVEyeManualSettings manual = new FBXUVEyeManualSettings();
    }

    // Geometry comes from sharedMesh, never BakeMesh, texture alpha, or a posed skeleton.
    internal sealed class FBXUVEyeGeometry
    {
        internal Vector3[] Positions;
        internal Vector2[] Uvs;
        internal int[] Triangles;
        internal List<Vector3[]> Loops;

        internal static Renderer ResolveRenderer(GameObject root, FBXUVEyeRegion selection)
        {
            if (root == null || selection?.region?.mesh == null || selection.rendererPath == null)
                throw new ArgumentException("Model / Prefab とUV領域を選択してください。");
            var matches = FBXUVRendererMeshUtility.Collect(root).Where(item =>
                FBXUVRendererMeshUtility.RelativePath(root.transform, item.Renderer.transform) == selection.rendererPath && item.Mesh == selection.region.mesh)
                .Select(item => item.Renderer).ToArray();
            if (matches.Length != 1)
                throw new ArgumentException("選んだメッシュを描画するRendererを特定できません。UV領域を選び直してください。");
            return matches[0];
        }

        internal static FBXUVEyeGeometry Read(GameObject root, FBXUVEyeRegion selection, FBXUVMeshAnalysisCache cache)
        {
            var renderer = ResolveRenderer(root, selection);
            var region = selection.region;
            if (!FBXUVMeshUtility.IsMeshHashCurrent(region, cache) || region.triangles == null || region.triangles.Count == 0)
                throw new ArgumentException("メッシュまたはUVが変更されています。UV領域を選び直してください。");
            var live = cache.Get(region.mesh, region.subMeshIndex, region.uvChannel).GetTriangles();
            var indices = region.mesh.GetTriangles(region.subMeshIndex);
            var vertices = region.mesh.vertices;
            var matrix = root.transform.worldToLocalMatrix * MeshToWorld(renderer, region.mesh);
            var points = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            var seen = new HashSet<int>();
            foreach (var triangle in region.triangles)
            {
                if (triangle == null || triangle.index < 0 || triangle.index >= live.Count || !seen.Add(triangle.index))
                    throw new ArgumentException("UV領域の三角形が無効です。");
                for (var k = 0; k < 3; k++)
                {
                    var uv = triangle.GetPoint(k);
                    if (!FBXUVMakeupWarp.IsUnitUv(uv) || (uv - live[triangle.index].GetPoint(k)).sqrMagnitude > 1e-12f)
                        throw new ArgumentException("保存されたUVがメッシュと一致しません。UV領域を選び直してください。");
                    var p = matrix.MultiplyPoint3x4(vertices[indices[triangle.index * 3 + k]]);
                    if (!FBXUVMath.Finite(p.x) || !FBXUVMath.Finite(p.y) || !FBXUVMath.Finite(p.z)) throw new ArgumentException("メッシュの座標が不正です。");
                    tris.Add(points.Count); points.Add(p); uvs.Add(uv);
                }
            }
            var result = new FBXUVEyeGeometry { Positions = points.ToArray(), Uvs = uvs.ToArray(), Triangles = tris.ToArray() };
            result.Loops = Boundary(result.Positions);
            return result;
        }

        // Skinning places a mesh by its bones and bind poses and ignores the renderer's own transform,
        // which can be stale (RearAlice.prefab keeps -90 degrees X on Body). The shallowest bone's bind
        // pose gives the rest placement without following a posed eye or head bone. When the renderer
        // transform agrees with it, the transform is kept so consistent avatars stay bit-identical.
        private static Matrix4x4 MeshToWorld(Renderer renderer, Mesh mesh)
        {
            var placed = renderer.transform.localToWorldMatrix;
            if (!(renderer is SkinnedMeshRenderer skinned) || !mesh.HasVertexAttribute(VertexAttribute.BlendIndices)) return placed;
            var bones = skinned.bones;
            if (bones.Length == 0) return placed;
            var bindposes = mesh.bindposes;
            if (bones.Length != bindposes.Length) return placed;
            var best = -1; var bestDepth = int.MaxValue;
            for (var i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                var depth = 0;
                for (var parent = bones[i].parent; parent != null; parent = parent.parent) depth++;
                if (depth < bestDepth) { best = i; bestDepth = depth; }
            }
            if (best < 0) return placed;
            var bound = bones[best].localToWorldMatrix * bindposes[best];
            return Agrees(placed, bound, mesh.bounds) ? placed : bound;
        }

        // Float noise between the two placements is about 1e-7 of the mesh size; a stale transform is far larger.
        private static bool Agrees(Matrix4x4 placed, Matrix4x4 bound, Bounds bounds)
        {
            var tolerance = 1e-5f * Vector3.Distance(placed.MultiplyPoint3x4(bounds.min), placed.MultiplyPoint3x4(bounds.max));
            for (var corner = 0; corner < 8; corner++)
            {
                var p = new Vector3((corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                    (corner & 2) == 0 ? bounds.min.y : bounds.max.y, (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
                if (Vector3.Distance(placed.MultiplyPoint3x4(p), bound.MultiplyPoint3x4(p)) > tolerance) return false;
            }
            return true;
        }

        internal FBXUVEyeGeometry[] Split()
        {
            WeldPositions(Positions, out var vertices, out var ids, out _);
            var parents = Enumerable.Range(0, vertices.Count).ToArray();
            int Find(int id)
            {
                while (parents[id] != id) { parents[id] = parents[parents[id]]; id = parents[id]; }
                return id;
            }
            for (var i = 0; i < ids.Length; i += 3)
            {
                parents[Find(ids[i + 1])] = Find(ids[i]);
                parents[Find(ids[i + 2])] = Find(ids[i]);
            }
            var groups = new Dictionary<int, List<int>>();
            for (var i = 0; i < ids.Length; i += 3)
            {
                var id = Find(ids[i]);
                if (!groups.TryGetValue(id, out var corners)) groups.Add(id, corners = new List<int>());
                corners.Add(i); corners.Add(i + 1); corners.Add(i + 2);
            }
            // One UV island can contain both open and closed eyes, even with opposite winding.
            if (groups.Count == 1) return new[] { FrontSurface() };
            return groups.Values.OrderBy(corners => corners[0]).Select(corners => SelectCorners(corners).FrontSurface()).ToArray();
        }

        private FBXUVEyeGeometry SelectCorners(List<int> corners)
        {
            var points = corners.Select(i => Positions[i]).ToArray();
            return new FBXUVEyeGeometry
            {
                Positions = points,
                Uvs = corners.Select(i => Uvs[i]).ToArray(),
                Triangles = Enumerable.Range(0, corners.Count).ToArray(),
                Loops = Boundary(points)
            };
        }

        private FBXUVEyeGeometry FrontSurface()
        {
            if (Loops.Count != 0) return this;

            // For a closed shell the signed volume determines which winding points outwards.
            // Use a nearby origin to avoid cancellation on small eyes far from the model origin.
            var origin = Positions[0];
            double signedVolume6 = 0;
            var facing = new float[Positions.Length / 3];
            for (var i = 0; i < Positions.Length; i += 3)
            {
                var a = Positions[i];
                var normal = Vector3.Cross(Positions[i + 1] - a, Positions[i + 2] - a);
                signedVolume6 += Vector3.Dot(a - origin, normal);
                facing[i / 3] = normal.z;
            }

            // Only the +Z-facing surface participates in measurement, UV lookup and drawing.
            var corners = new List<int>();
            for (var i = 0; i < Positions.Length; i += 3)
            {
                if (facing[i / 3] * signedVolume6 <= 0) continue;
                corners.Add(i); corners.Add(i + 1); corners.Add(i + 2);
            }
            var front = SelectCorners(corners);
            if (front.Loops.Count != 1)
                throw new ArgumentException("立体の目を正面から見たときの輪郭を1つに特定できません。");
            return front;
        }

        // Weld spatial seams, while keeping the original per-corner UVs for sampling.
        private static List<Vector3[]> Boundary(Vector3[] points)
        {
            WeldPositions(points, out var vertices, out var ids, out _);
            var edges = new Dictionary<(int, int), (int Count, int Balance)>();
            for (var i = 0; i < ids.Length; i += 3)
            {
                for (var k = 0; k < 3; k++)
                {
                    var a = ids[i + k]; var b = ids[i + (k + 1) % 3];
                    if (a == b) throw new ArgumentException("選んだUV領域に、頂点が重なってつぶれた三角形があります。");
                    var key = a < b ? (a, b) : (b, a);
                    edges.TryGetValue(key, out var edge);
                    edges[key] = (edge.Count + 1, edge.Balance + (a < b ? 1 : -1));
                }
            }
            var boundary = new Dictionary<int, List<int>>();
            foreach (var edge in edges)
            {
                if (edge.Value.Count > 2) throw new ArgumentException("選択領域に分岐した面があります。");
                if (edge.Value.Count != 1) continue;
                var a = edge.Key.Item1; var b = edge.Key.Item2;
                if (!boundary.ContainsKey(a)) boundary[a] = new List<int>();
                if (!boundary.ContainsKey(b)) boundary[b] = new List<int>();
                boundary[a].Add(b); boundary[b].Add(a);
            }
            // All edges are paired. Defer silhouette extraction until the spatial parts are separate.
            if (boundary.Count == 0)
            {
                // On a consistently oriented shell each shared edge is traversed once in each direction.
                if (edges.Values.Any(edge => edge.Balance != 0))
                    throw new ArgumentException("立体の目に向きがそろっていない面があり、正面を特定できません。");
                return new List<Vector3[]>();
            }
            if (boundary.Count < 3 || boundary.Values.Any(v => v.Count != 2))
                throw new ArgumentException("閉じた目の輪郭を取得できません。");
            var remaining = new HashSet<int>(boundary.Keys); var loops = new List<Vector3[]>();
            while (remaining.Count > 0)
            {
                var first = remaining.Min(); var at = first; var previous = -1; var loop = new List<Vector3>();
                do
                {
                    if (!remaining.Remove(at)) throw new ArgumentException("目の輪郭が交差しています。");
                    loop.Add(vertices[at]); var neighbours = boundary[at];
                    var next = neighbours[0] == previous ? neighbours[1] : neighbours[0]; previous = at; at = next;
                } while (at != first);
                loops.Add(loop.ToArray());
            }
            return loops.OrderByDescending(loop => AreaVector(loop).sqrMagnitude).ToList();
        }

        internal static Vector3Int SpatialKey(Vector3 p) => new Vector3Int(
            Mathf.RoundToInt(p.x * 1000000), Mathf.RoundToInt(p.y * 1000000), Mathf.RoundToInt(p.z * 1000000));

        internal static void WeldPositions(Vector3[] points, out List<Vector3> vertices,
            out int[] cornerIds, out Dictionary<Vector3Int, int> vertexIds)
        {
            vertices = new List<Vector3>();
            vertexIds = new Dictionary<Vector3Int, int>();
            cornerIds = new int[points.Length];
            for (var i = 0; i < points.Length; i++)
            {
                var p = points[i]; var key = SpatialKey(p);
                if (!vertexIds.TryGetValue(key, out var id))
                { id = vertices.Count; vertexIds.Add(key, id); vertices.Add(p); }
                cornerIds[i] = id;
            }
        }

        private static Vector3 AreaVector(Vector3[] loop)
        {
            var area = Vector3.zero;
            for (var i = 0; i < loop.Length; i++) area += Vector3.Cross(loop[i] - loop[0], loop[(i + 1) % loop.Length] - loop[0]);
            return area;
        }
    }

    internal sealed class FBXUVEyeFrame
    {
        internal Vector3 Origin, Right, Up, Normal;
        internal Vector2 Center, Half;
        internal Vector2[] Contour;
        internal float Area;

        internal Vector3 Project(Vector3 p)
        {
            p -= Origin;
            return new Vector3((Vector3.Dot(p, Right) - Center.x) / Half.x,
                (Vector3.Dot(p, Up) - Center.y) / Half.y, Vector3.Dot(p, Normal));
        }

        internal static FBXUVEyeFrame Create(FBXUVEyeGeometry geometry, string label = "目")
        {
            var loop = geometry.Loops[0];
            var frame = new FBXUVEyeFrame { Origin = loop.Aggregate(Vector3.zero, (v, p) => v + p) / loop.Length };
            frame.Normal = FitNormal(loop, frame.Origin);
            if (frame.Normal.z < 0) frame.Normal = -frame.Normal;
            if (frame.Normal.z < .1f) throw new ArgumentException(label + "の正面を特定できません。Model / Prefab の +Z が顔の正面になる配置が必要です。");
            frame.Right = Vector3.Cross(Vector3.up, frame.Normal).normalized;
            frame.Up = Vector3.Cross(frame.Normal, frame.Right);
            var projected = loop.Select(p => new Vector2(Vector3.Dot(p - frame.Origin, frame.Right), Vector3.Dot(p - frame.Origin, frame.Up))).ToArray();
            var min = projected.Aggregate(Vector2.Min); var max = projected.Aggregate(Vector2.Max);
            frame.Center = (min + max) * .5f; frame.Half = (max - min) * .5f;
            if (frame.Half.x < 1e-6f || frame.Half.y < 1e-6f) throw new ArgumentException("目の輪郭の幅または高さが小さすぎます。");
            frame.Contour = projected.Select(p => new Vector2((p.x - frame.Center.x) / frame.Half.x, (p.y - frame.Center.y) / frame.Half.y)).ToArray();
            var signedArea = 0f;
            for (var i = 0; i < frame.Contour.Length; i++) signedArea += Cross(frame.Contour[i], frame.Contour[(i + 1) % frame.Contour.Length]);
            if (signedArea < 0) Array.Reverse(frame.Contour);
            frame.Area = Mathf.Abs(signedArea) * .5f * frame.Half.x * frame.Half.y;
            // A consistent polar order guarantees exactly one outer boundary intersection per ray.
            var totalAngle = 0f;
            for (var i = 0; i < frame.Contour.Length; i++)
            {
                var a = frame.Contour[i]; var b = frame.Contour[(i + 1) % frame.Contour.Length];
                var cross = Cross(a, b);
                if (cross <= 1e-8f) throw new ArgumentException("中心から見て目の輪郭が同じ方向に複数あります。別のUV領域を選択してください。");
                totalAngle += Mathf.Atan2(cross, Vector2.Dot(a, b));
            }
            if (Mathf.Abs(totalAngle - 2 * Mathf.PI) > .001f) throw new ArgumentException("目の輪郭が自己交差しています。");
            return frame;
        }

        // Small symmetric eigensolver: the least-variance axis is the fitted plane normal.
        private static Vector3 FitNormal(Vector3[] points, Vector3 origin)
        {
            var a = new double[3, 3]; var v = new double[3, 3];
            for (var i = 0; i < 3; i++) v[i, i] = 1;
            foreach (var p in points)
            {
                var d = p - origin;
                for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++) a[i, j] += (double)d[i] * d[j];
            }
            for (var iteration = 0; iteration < 32; iteration++)
            {
                var p = 0; var q = 1;
                for (var i = 0; i < 3; i++) for (var j = i + 1; j < 3; j++)
                    if (Math.Abs(a[i, j]) > Math.Abs(a[p, q])) { p = i; q = j; }
                if (Math.Abs(a[p, q]) < 1e-18) break;
                var angle = .5 * Math.Atan2(2 * a[p, q], a[q, q] - a[p, p]);
                var c = Math.Cos(angle); var s = Math.Sin(angle);
                var pp = a[p, p]; var qq = a[q, q]; var pq = a[p, q];
                for (var k = 0; k < 3; k++)
                {
                    if (k != p && k != q)
                    {
                        var kp = a[k, p]; var kq = a[k, q];
                        a[k, p] = a[p, k] = c * kp - s * kq;
                        a[k, q] = a[q, k] = s * kp + c * kq;
                    }
                    var vp = v[k, p]; var vq = v[k, q];
                    v[k, p] = c * vp - s * vq; v[k, q] = s * vp + c * vq;
                }
                a[p, p] = c * c * pp - 2 * s * c * pq + s * s * qq;
                a[q, q] = s * s * pp + 2 * s * c * pq + c * c * qq; a[p, q] = a[q, p] = 0;
            }
            var smallest = a[0, 0] < a[1, 1] ? 0 : 1; if (a[2, 2] < a[smallest, smallest]) smallest = 2;
            return new Vector3((float)v[0, smallest], (float)v[1, smallest], (float)v[2, smallest]).normalized;
        }

        internal static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        internal float Radius(Vector2 p)
        {
            // Vector2.normalized rounds small nonzero vectors to zero; match the shader instead.
            var direction = p.sqrMagnitude < 1e-16f ? Vector2.right : p / Mathf.Sqrt(p.sqrMagnitude);
            var distance = float.PositiveInfinity;
            for (var i = 0; i < Contour.Length; i++)
            {
                var a = Contour[i]; var edge = Contour[(i + 1) % Contour.Length] - a;
                var denominator = Cross(direction, edge); if (Mathf.Abs(denominator) < 1e-8f) continue;
                var t = Cross(a, edge) / denominator; var u = Cross(a, direction) / denominator;
                if (t > 0 && u >= -1e-5f && u <= 1 + 1e-5f) distance = Mathf.Min(distance, t);
            }
            return distance;
        }

        internal Vector2 MapTo(FBXUVEyeFrame other, Vector2 p) => p * (other.Radius(p) / Radius(p));
    }

    internal sealed class FBXUVEyeMapping
    {
        internal FBXUVEyeGeometry Iris, Pupil, Target;
        internal FBXUVEyeFrame SourceFrame, TargetFrame;
        internal Vector2 SourcePupilCenter, TargetPupilCenter, PupilScale;
        internal Vector2 MeasuredCenter, MeasuredSize;
        internal float MeasuredAspect;
        internal Vector3[] IrisCoordinates, TargetCoordinates;
        internal FBXUVEyeManualWarp ManualWarp;
        internal bool HasPupil => Pupil != null;
        internal bool HasTopologyPupilCenter;
        internal FBXUVEyeMapping[] Parts;
        internal int PartIndex;
        internal int PartCount = 1;
        internal IEnumerable<FBXUVEyeMapping> AllParts => Parts ?? Enumerable.Repeat(this, 1);

        internal static FBXUVEyeMapping Create(GameObject source, GameObject target, FBXUVEyeBinding binding, FBXUVMeshAnalysisCache cache)
        {
            if (binding == null) throw new ArgumentException("目の組み合わせが無効です。");
            if (!Enum.IsDefined(typeof(FBXUVEyeTransferMethod), binding.transferMethod)
                || !Enum.IsDefined(typeof(FBXUVEyePupilMode), binding.pupilMode))
                throw new ArgumentException("補正方式または瞳孔の構成が無効です。");
            var separatePupil = binding.pupilMode == FBXUVEyePupilMode.Separate;
            if (separatePupil && (!FBXUVMath.Finite(binding.pupilScale) || binding.pupilScale <= 0
                || !FBXUVMath.Finite(binding.pupilAspect) || binding.pupilAspect <= 0
                || !FBXUVMath.Finite(binding.pupilOffset.x) || !FBXUVMath.Finite(binding.pupilOffset.y)))
                throw new ArgumentException("瞳孔の倍率・縦横比には正の有限値、位置には有限値を指定してください。");
            var irises = FBXUVEyeGeometry.Read(source, binding.iris, cache).Split();
            var pupils = separatePupil ? FBXUVEyeGeometry.Read(source, binding.pupil, cache).Split() : null;
            var targets = FBXUVEyeGeometry.Read(target, binding.target, cache).Split();
            if (separatePupil && binding.iris.rendererPath == binding.pupil.rendererPath && binding.iris.region.mesh == binding.pupil.region.mesh
                && binding.iris.region.subMeshIndex == binding.pupil.region.subMeshIndex
                && binding.iris.region.triangles.Select(t => t.index).Intersect(binding.pupil.region.triangles.Select(t => t.index)).Any())
                throw new ArgumentException("虹彩と瞳孔には別の面を選択してください。同じUV領域は使用できません。");
            var sourceCenters = NormalizedCenters(irises);
            var targetCenters = NormalizedCenters(targets);
            var maps = new FBXUVEyeMapping[targets.Length];
            for (var i = 0; i < targets.Length; i++)
            {
                // Reuse the nearest source when only one side shares UVs or the counts differ.
                var sourceIndex = Enumerable.Range(0, irises.Length)
                    .OrderBy(j => (sourceCenters[j] - targetCenters[i]).sqrMagnitude)
                    .ThenBy(j => (Center(irises[j]) - Center(targets[i])).sqrMagnitude).First();
                var iris = irises[sourceIndex];
                var pupil = separatePupil ? MatchPupil(iris, irises, pupils) : null;
                maps[i] = CreatePart(iris, pupil, targets[i], binding, i, targets.Length);
            }
            if (maps.Length > 1) maps[0].Parts = maps;
            return maps[0];
        }

        private static FBXUVEyeGeometry MatchPupil(FBXUVEyeGeometry iris,
            FBXUVEyeGeometry[] irises, FBXUVEyeGeometry[] pupils)
        {
            var pupil = pupils.OrderBy(p => (Center(p) - Center(iris)).sqrMagnitude).First();
            var anchor = irises.OrderBy(p => (Center(p) - Center(pupil)).sqrMagnitude).First();
            if (anchor == iris) return pupil;
            // A single selected pupil can also serve both eyes when only the iris shares UVs.
            // Measure it against its own iris, then retain its aspect and relative area on the other side.
            var from = FBXUVEyeFrame.Create(anchor, "虹彩"); var to = FBXUVEyeFrame.Create(iris, "虹彩");
            var origin = Center(pupil);
            var center = from.MapTo(to, (Vector2)from.Project(origin));
            var scale = Mathf.Sqrt(to.Area / from.Area);
            var placed = to.Origin + to.Right * (center.x * to.Half.x + to.Center.x)
                + to.Up * (center.y * to.Half.y + to.Center.y)
                + to.Normal * Vector3.Dot(origin - from.Origin, from.Normal) * scale;
            Vector3 Transform(Vector3 point)
            {
                var delta = point - origin;
                return placed + (to.Right * Vector3.Dot(delta, from.Right)
                    + to.Up * Vector3.Dot(delta, from.Up) + to.Normal * Vector3.Dot(delta, from.Normal)) * scale;
            }
            return new FBXUVEyeGeometry
            {
                Positions = pupil.Positions.Select(Transform).ToArray(), Uvs = pupil.Uvs, Triangles = pupil.Triangles,
                Loops = pupil.Loops.Select(loop => loop.Select(Transform).ToArray()).ToList()
            };
        }

        private static Vector3 Center(FBXUVEyeGeometry geometry)
        {
            var bounds = new Bounds(geometry.Positions[0], Vector3.zero);
            foreach (var p in geometry.Positions) bounds.Encapsulate(p);
            return bounds.center;
        }

        private static Vector3[] NormalizedCenters(FBXUVEyeGeometry[] geometries)
        {
            var centers = geometries.Select(Center).ToArray();
            var min = centers.Aggregate(Vector3.Min); var max = centers.Aggregate(Vector3.Max);
            var size = max - min; var center = (max + min) * .5f;
            var half = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) * .5f;
            return centers.Select(p => half > 1e-6f ? (p - center) / half : Vector3.zero).ToArray();
        }

        private static FBXUVEyeMapping CreatePart(FBXUVEyeGeometry iris, FBXUVEyeGeometry pupil,
            FBXUVEyeGeometry target, FBXUVEyeBinding binding, int partIndex, int partCount)
        {
            var separatePupil = binding.pupilMode == FBXUVEyePupilMode.Separate;
            var map = new FBXUVEyeMapping { Iris = iris, Pupil = pupil, Target = target, PartIndex = partIndex, PartCount = partCount };
            if (map.Target.Loops.Count != 1 || (separatePupil && map.Pupil.Loops.Count != 1))
                throw new ArgumentException("瞳孔と転送先には穴のないUV領域を指定してください。");
            map.SourceFrame = FBXUVEyeFrame.Create(map.Iris, "虹彩"); map.TargetFrame = FBXUVEyeFrame.Create(map.Target, "転送先");
            ValidateProjection(map.Iris, map.SourceFrame, "虹彩");
            if (separatePupil) ValidateProjection(map.Pupil, map.SourceFrame, "瞳孔");
            ValidateProjection(map.Target, map.TargetFrame, "転送先");
            if (!separatePupil)
            {
                map.PupilScale = Vector2.one;
                if (binding.transferMethod == FBXUVEyeTransferMethod.Topology) FBXUVEyeTopology.Apply(map, binding);
                map.ManualWarp = FBXUVEyeManualWarp.Create(map, binding);
                return map;
            }
            var projected = map.Pupil.Positions.Select(p => (Vector2)map.SourceFrame.Project(p)).ToArray();
            var min = projected.Aggregate(Vector2.Min); var max = projected.Aggregate(Vector2.Max);
            map.SourcePupilCenter = (min + max) * .5f;
            if (map.SourcePupilCenter.magnitude > map.SourceFrame.Radius(map.SourcePupilCenter))
                throw new ArgumentException("瞳孔の中心が虹彩の外側にあります。同じ目のUV領域を選択してください。");
            map.MeasuredCenter = map.SourcePupilCenter * .5f + Vector2.one * .5f;
            map.MeasuredSize = (max - min) * .5f;
            map.MeasuredAspect = (max.x - min.x) * map.SourceFrame.Half.x / ((max.y - min.y) * map.SourceFrame.Half.y);
            var scale = Mathf.Sqrt(map.TargetFrame.Area / map.SourceFrame.Area) * binding.pupilScale;
            // sqrt(aspect) preserves area when the user changes only the aspect coefficient.
            var aspect = Mathf.Sqrt(binding.pupilAspect);
            map.PupilScale = new Vector2(scale * aspect * map.SourceFrame.Half.x / map.TargetFrame.Half.x,
                scale / aspect * map.SourceFrame.Half.y / map.TargetFrame.Half.y);
            map.TargetPupilCenter = map.SourceFrame.MapTo(map.TargetFrame, map.SourcePupilCenter) + binding.pupilOffset * 2;
            if (!FBXUVMath.Finite(map.MeasuredAspect) || map.MeasuredAspect <= 0)
                throw new ArgumentException("瞳孔の縦横比を計測できません。");
            if (!FBXUVMath.Finite(map.PupilScale.x) || !FBXUVMath.Finite(map.PupilScale.y)
                || map.PupilScale.x <= 0 || map.PupilScale.y <= 0
                || !FBXUVMath.Finite(map.TargetPupilCenter.x) || !FBXUVMath.Finite(map.TargetPupilCenter.y))
                throw new ArgumentException("瞳孔の補正値が計算できる範囲を超えています。");
            if (binding.transferMethod == FBXUVEyeTransferMethod.Topology) FBXUVEyeTopology.Apply(map, binding);
            map.ManualWarp = FBXUVEyeManualWarp.Create(map, binding);
            return map;
        }

        private static void ValidateProjection(FBXUVEyeGeometry geometry, FBXUVEyeFrame frame, string label)
        {
            for (var i = 0; i < geometry.Positions.Length; i += 3)
            {
                var a = frame.Project(geometry.Positions[i]); var b = frame.Project(geometry.Positions[i + 1]); var c = frame.Project(geometry.Positions[i + 2]);
                if (Mathf.Abs(FBXUVEyeFrame.Cross((Vector2)(b - a), (Vector2)(c - a))) < 1e-10f)
                    throw new ArgumentException(label + "を正面から見ると、つぶれて面積がほとんどない三角形があります。");
            }
        }
    }
}
