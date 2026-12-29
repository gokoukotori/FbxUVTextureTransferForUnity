using UnityEditor;
using UnityEngine;

namespace GokouKotori.FBXUVTextureTransfer.Editor
{
    // Inspector parts shared by the transfer layers: the Model / Prefab fields and the parent canvas texture.
    internal static class FBXUVLayerInspectorGUI
    {
        private static readonly GUIContent SourceModelLabel = new GUIContent("転送元 Model / Prefab");
        private static readonly GUIContent TargetModelLabel = new GUIContent("転送先 Model / Prefab");

        // targetAutoResolutionError is the reason the target could not be filled from the parent avatar (OnEnable);
        // it is cleared once a target is set.
        internal static void DrawModelFields(SerializedObject serializedLayer, ref string targetAutoResolutionError)
        {
            DrawModelField(serializedLayer.FindProperty("sourceModelOrPrefab"), SourceModelLabel);
            var target = serializedLayer.FindProperty("targetModelOrPrefab");
            DrawModelField(target, TargetModelLabel);
            if (target.objectReferenceValue != null) targetAutoResolutionError = null;
            if (!string.IsNullOrEmpty(targetAutoResolutionError))
            {
                EditorGUILayout.HelpBox($"転送先を自動決定できません: {targetAutoResolutionError}", MessageType.Warning);
            }
        }

        internal static void DrawCanvasTarget(Component layer)
        {
            EditorGUILayout.Space(6f);
            if (!FBXUVCanvasTargetUtility.TryFindCanvas(layer, out var canvas, out var error, out _))
            {
                EditorGUILayout.HelpBox(error, MessageType.Error);
#if FBXUV_TSE && FBXUV_TTT_BETA_9
                if (canvas.Host == null)
                    EditorGUILayout.HelpBox("TSE を使う場合は TSE Layer Stack またはその中の TSE Layer Folder の子に配置してください。", MessageType.Info);
#endif
                return;
            }

            var wrapper = FBXUVLayerUtility.WrapperType(canvas.IsTSE);
            var conflict = FBXUVLayerUtility.ConflictingLayer(layer, canvas.IsTSE);
            if (conflict != null)
            {
                EditorGUILayout.HelpBox($"転送レイヤーと {conflict.GetType().Name} は別の GameObject に配置してください。", MessageType.Error);
            }
            else if (wrapper != null && layer.GetComponent(wrapper) == null)
            {
                if (GUILayout.Button($"{wrapper.Name} を追加")) Undo.AddComponent(layer.gameObject, wrapper);
            }

            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("Canvasの対象テクスチャ", canvas.TargetTexture, typeof(Texture), false);
            }

            EditorGUILayout.HelpBox(
                canvas.IsTSE
                    ? "親 TSE Layer Stack の Target Texture に合わせて転送します。元の画像を残す場合は最下層に Base Texture Layer を追加してください。"
                    : "適用先は Canvasの対象テクスチャ（親 MultiLayerImageCanvas の Target Texture）だけです。転送先ごとに MultiLayerImageCanvas とレイヤーを1対1で配置してください。",
                MessageType.Info);
        }

        private static void DrawModelField(SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginChangeCheck();
            var selected = EditorGUILayout.ObjectField(label, property.objectReferenceValue, typeof(GameObject), false);
            if (EditorGUI.EndChangeCheck()) property.objectReferenceValue = selected;

            if (!FBXUVModelPrefabReferenceUtility.TryResolveRoot(property.objectReferenceValue as GameObject, out _, out var error))
            {
                EditorGUILayout.HelpBox(error, MessageType.Error);
            }
        }
    }
}
