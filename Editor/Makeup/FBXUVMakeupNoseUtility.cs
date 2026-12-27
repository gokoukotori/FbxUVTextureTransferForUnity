using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace GokouKotori.FBXUVTextureTransfer.Editor
{
    internal static class FBXUVMakeupNoseUtility
    {
        internal const string NoseLandmarkName = "鼻先";
        internal const string SuggestionDescription = "目と口の輪郭を自動で探し、その間で最も前に出た頂点を鼻先の候補にします。+Y が上、+Z が正面のモデル用です。表情やポーズは反映されないので、追加後に位置を確認してください。";

        internal static bool TrySuggest(FBXUVMakeupTransferLayer layer, out FBXUVMakeupLandmark landmark, out string error)
        {
            landmark = null;
            error = "FBX UV Makeup Transfer Layer がありません。";
            if (layer == null) return false;
            try
            {
                if (!TrySuggestSide(layer.sourceModelOrPrefab, layer.sourceRegion, out var source, out error))
                { error = "転送元: " + error; return false; }
                if (!TrySuggestSide(layer.targetModelOrPrefab, layer.targetRegion, out var target, out error))
                { error = "転送先: " + error; return false; }
                landmark = new FBXUVMakeupLandmark { name = NoseLandmarkName, sourceUv = source, targetUv = target };
                error = null;
                return true;
            }
            catch (Exception exception)
            {
                error = "鼻先候補のメッシュを読み取れません。" + FBXUVEditorNames.MakeupTransferEditor + "で顔のUV領域を選び直してください。 " + exception.Message;
                return false;
            }
        }

        internal static bool TryAdd(FBXUVMakeupTransferLayer layer, out int index, out string error)
        {
            index = -1;
            error = "FBX UV Makeup Transfer Layer がありません。";
            if (layer == null) return false;
            if (layer.landmarks != null && layer.landmarks.Count >= FBXUVMakeupWarp.MaxLandmarks)
            { error = "対応点の上限128点に達しています。"; return false; }
            if (layer.landmarks != null && layer.landmarks.Any(p => p != null && p.name == NoseLandmarkName))
            { error = "鼻先の対応点は追加済みです。既存の鼻先点を編集してください。"; return false; }
            if (!TrySuggest(layer, out var candidate, out error)) return false;
            if (layer.landmarks != null && layer.landmarks.Any(p => p != null &&
                ((p.sourceUv - candidate.sourceUv).sqrMagnitude <= 1e-12f || (p.targetUv - candidate.targetUv).sqrMagnitude <= 1e-12f)))
            { error = "鼻先候補が既存の転送元または転送先の対応点と重複・近接しています。既存点を編集してください。"; return false; }
            Undo.RecordObject(layer, "鼻先のメイク対応点を追加");
            if (layer.landmarks == null) layer.landmarks = new List<FBXUVMakeupLandmark>();
            index = layer.landmarks.Count;
            layer.landmarks.Add(candidate);
            EditorUtility.SetDirty(layer);
            PrefabUtility.RecordPrefabInstancePropertyModifications(layer);
            error = null;
            return true;
        }

        private static bool TrySuggestSide(GameObject reference, FBXUVTransferRegion region, out Vector2 tipUv, out string error)
        {
            tipUv = default;
            if (!FBXUVModelPrefabReferenceUtility.TryResolveRoot(reference, out var root, out error)) return false;
            error = "選んだ顔のUV領域と現在のメッシュを照合できません。" + FBXUVEditorNames.MakeupTransferEditor + "で顔のUV領域を選び直してください。";
            if (region == null || !FBXUVMeshUtility.IsMeshHashCurrent(region) || region.triangles == null || region.triangles.Count == 0) return false;
            var renderers = root.GetComponentsInChildren<Renderer>(true).Where(r =>
                (r is SkinnedMeshRenderer skin ? skin.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh) == region.mesh).ToArray();
            if (renderers.Length != 1)
            { error = "顔のメッシュを描画するRendererを特定できません。同じメッシュを複数の場所で使っている場合は、鼻先を手動で指定してください。"; return false; }
            if (!FBXUVMakeupLandmarkUtility.TryAnalyze(region, out var analysis, out error)) return false;
            // TryAnalyze retains only independent, closed degree-two boundary components.
            // Defects elsewhere in the face must not reject usable eye/mouth loops.
            if (!FBXUVMakeupLandmarkUtility.TrySuggestLoops(analysis, out var loops, out error))
            { error = "鼻先の候補を探すには、目と口の輪郭を自動で検出できる必要があります。" + error; return false; }

            var mesh = region.mesh;
            var indices = mesh.GetTriangles(region.subMeshIndex);
            var vertices = mesh.vertices;
            var uvs = new List<Vector2>(); mesh.GetUVs(region.uvChannel, uvs);
            var selected = new HashSet<int>(); var selectedTriangles = new HashSet<int>();
            foreach (var triangle in region.triangles)
            {
                if (triangle == null || triangle.index < 0 || triangle.index >= indices.Length / 3 || !selectedTriangles.Add(triangle.index))
                { error = "顔のUV領域の三角形の番号が無効です。" + FBXUVEditorNames.MakeupTransferEditor + "で顔のUV領域を選び直してください。"; return false; }
                for (var i = 0; i < 3; i++)
                {
                    var id = indices[triangle.index * 3 + i];
                    if (id < 0 || id >= vertices.Length || id >= uvs.Count || !Unit(uvs[id]) ||
                        (uvs[id] - triangle.GetPoint(i)).sqrMagnitude > 1e-12f)
                    { error = "保存した顔のUV座標が現在のメッシュと一致しません。" + FBXUVEditorNames.MakeupTransferEditor + "で顔のUV領域を選び直してください。"; return false; }
                    selected.Add(id);
                }
            }
            var ids = selected.OrderBy(i => i).ToArray();
            var transform = root.transform.worldToLocalMatrix * renderers[0].transform.localToWorldMatrix;
            var positions = new Vector3[vertices.Length];
            foreach (var id in ids)
            {
                positions[id] = transform.MultiplyPoint3x4(vertices[id]);
                if (!FBXUVMath.Finite(positions[id])) { error = "モデル内の顔の頂点の位置を計算できません。"; return false; }
            }
            if (!TryCentroid(analysis.ClosedLoops[loops.mouth], ids, uvs, positions, out var mouth, out error)
                || !TryCentroid(analysis.ClosedLoops[loops.eyeLeftUv], ids, uvs, positions, out var left, out error)
                || !TryCentroid(analysis.ClosedLoops[loops.eyeRightUv], ids, uvs, positions, out var right, out error)) return false;
            var eye = (left + right) * .5f;
            var width = Mathf.Abs(left.x - right.x); var height = eye.y - mouth.y;
            if (width <= 1e-6f || height < width * .1f || height > width * 2f
                || Mathf.Abs(left.y - right.y) > width * .2f || Mathf.Abs(left.z - right.z) > width * .2f
                || Mathf.Abs(mouth.x - eye.x) > width * .25f)
            { error = "目と口の位置から顔の向きを確認できません。+Y が上、+Z が正面でない場合は、鼻先を手動で指定してください。"; return false; }
            var candidates = ids.Where(id => Mathf.Abs((positions[id].x - eye.x) / width) <= .15f
                && (positions[id].y - mouth.y) / height >= .15f && (positions[id].y - mouth.y) / height <= .85f).ToArray();
            if (candidates.Length == 0)
            { error = "目と口の間に鼻先の候補となる頂点がありません。"; return false; }
            var tip = candidates.OrderByDescending(id => positions[id].z).ThenBy(id => id).First();
            var tipPosition = positions[tip];
            var yFraction = (tipPosition.y - mouth.y) / height;
            if (tipPosition.z <= Mathf.Max(eye.z, mouth.z) + width * .005f
                || Mathf.Abs((tipPosition.x - eye.x) / width) >= .149f || yFraction <= .151f || yFraction >= .849f)
            { error = "顔の中央に鼻先の突き出た部分が見つかりません。鼻先を手動で指定してください。"; return false; }
            foreach (var id in ids)
            {
                // A seam at the same spatial tip cannot select a unique makeup UV.
                var samePosition = (positions[id] - tipPosition).sqrMagnitude <= 1e-12f;
                var tiedCandidate = candidates.Contains(id) && Mathf.Abs(positions[id].z - tipPosition.z) <= 1e-7f;
                if ((samePosition || tiedCandidate) && (uvs[id] - uvs[tip]).sqrMagnitude > 1e-12f)
                { error = "UVの切れ目や、同じ位置まで前に出た頂点が複数あるため、鼻先を特定できません。鼻先を手動で指定してください。"; return false; }
            }
            tipUv = uvs[tip]; error = null; return true;
        }

        private static bool TryCentroid(List<Vector2> loop, int[] ids, List<Vector2> uvs, Vector3[] positions,
            out Vector3 center, out string error)
        {
            center = default;
            error = "目と口の輪郭に対応する頂点が元のメッシュに見つかりません。";
            var points = new List<Vector3>();
            foreach (var uv in loop)
            {
                var closest = -1; var distance = float.PositiveInfinity;
                foreach (var id in ids)
                {
                    var d = (uvs[id] - uv).sqrMagnitude;
                    if (d < distance) { distance = d; closest = id; }
                }
                if (closest < 0 || distance > 4e-12f) return false;
                foreach (var id in ids)
                    if ((uvs[id] - uv).sqrMagnitude <= 4e-12f && (positions[id] - positions[closest]).sqrMagnitude > 1e-10f)
                    { error = "目と口の輪郭上で、同じUV座標に複数の頂点があるため、鼻先の位置を特定できません。"; return false; }
                points.Add(positions[closest]);
            }
            double weight = 0, x = 0, y = 0, z = 0;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i]; var b = points[(i + 1) % points.Count];
                var length = Vector3.Distance(a, b);
                weight += length; x += (a.x + (double)b.x) * .5d * length;
                y += (a.y + (double)b.y) * .5d * length; z += (a.z + (double)b.z) * .5d * length;
            }
            if (weight <= 1e-12) return false;
            center = new Vector3((float)(x / weight), (float)(y / weight), (float)(z / weight));
            error = null; return true;
        }

        private static bool Unit(Vector2 p) => FBXUVMath.Finite(p.x) && FBXUVMath.Finite(p.y) && p.x >= 0 && p.x <= 1 && p.y >= 0 && p.y <= 1;
    }
}
