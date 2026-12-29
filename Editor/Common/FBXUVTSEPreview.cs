#if FBXUV_TSE
using System.Collections.Concurrent;
using System.Collections.Generic;
using nadena.dev.ndmf.preview;
using net.puk06.TexStackEditor;
using UnityEditor;
using UnityEngine;

namespace GokouKotori.FBXUVTextureTransfer.Editor
{
    // TSE observes its own layer node, but not the provider or its input textures.
    [InitializeOnLoad]
    internal sealed class FBXUVTSEPreview : AssetPostprocessor
    {
        private const double DragInterval = 0.1;
        private static readonly ConcurrentQueue<(FBXUVTransferLayerBase layer, bool dragging)> Changes = new();
        private static readonly HashSet<TSEExternalToolLayer> Pending = new();
        private static readonly HashSet<TSEExternalToolLayer> Drafts = new();
        private static double nextDragUpdate;

        static FBXUVTSEPreview()
        {
            // OnValidate can run on a loading thread. Even Unity's object null check belongs in Flush.
            FBXUVTransferLayerBase.PreviewChanged += (layer, dragging) => Changes.Enqueue((layer, dragging));
            ObjectChangeEvents.changesPublished += OnChanges;
            EditorApplication.update += Flush;
        }

        // Also catches edits made via Undo.RecordObject in the transfer windows and their Undo/Redo.
        private static void OnChanges(ref ObjectChangeEventStream stream)
        {
            for (var i = 0; i < stream.length; i++)
            {
                if (stream.GetEventType(i) != ObjectChangeKind.ChangeGameObjectOrComponentProperties) continue;
                stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out var change);
                if (EditorUtility.InstanceIDToObject(change.instanceId) is FBXUVTransferLayerBase layer)
                    Changes.Enqueue((layer, false));
            }
        }

        private static void Flush()
        {
            while (Changes.TryDequeue(out var change))
            {
                if (change.layer == null || !change.layer.gameObject.scene.IsValid()
                    || !change.layer.TryGetComponent<TSEExternalToolLayer>(out var node)) continue;
                if (change.dragging) Drafts.Add(node);
                else Pending.Add(node);
            }

            if (Drafts.Count != 0 && EditorApplication.timeSinceStartup >= nextDragUpdate)
            {
                Pending.UnionWith(Drafts);
                Drafts.Clear();
                nextDragUpdate = EditorApplication.timeSinceStartup + DragInterval;
            }
            foreach (var node in Pending)
            {
                // A commit or cancellation supersedes any delayed draft.
                Drafts.Remove(node);
                if (node != null) ChangeNotifier.NotifyObjectUpdate(node);
            }
            Pending.Clear();
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets,
            string[] movedAssets, string[] movedFromAssetPaths, bool didDomainReload)
        {
            if (didDomainReload || importedAssets.Length == 0) return;
            var imported = new HashSet<string>(importedAssets);
            bool Changed(Object asset) => asset != null && imported.Contains(AssetDatabase.GetAssetPath(asset));

            foreach (var node in Object.FindObjectsByType<TSEExternalToolLayer>(FindObjectsSortMode.None))
            {
                if (!node.TryGetComponent<FBXUVTransferLayerBase>(out var layer)) continue;
                if (Changed(layer.TransferTexture) || Changed(layer.sourceModelOrPrefab) || Changed(layer.targetModelOrPrefab)
                    || (layer is FBXUVBodyOverlayTransferLayer body && Changed(body.sourceBodyTexture))
                    || Changed(FBXUVCanvasHierarchyUtility.ResolveTargetTexture(layer)))
                    Changes.Enqueue((layer, false));
            }
        }
    }
}
#endif
