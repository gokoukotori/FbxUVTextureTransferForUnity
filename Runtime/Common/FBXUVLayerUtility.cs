using System;
#if FBXUV_TTT_BETA_9
using net.rs64.TexTransTool.MultiLayerImage;
#endif
#if FBXUV_TSE
using net.puk06.TexStackEditor;
using net.puk06.TexStackEditor.Interfaces;
#endif
using UnityEngine;

namespace GokouKotori.FBXUVTextureTransfer
{
    internal static class FBXUVLayerUtility
    {
        internal static bool HasExclusiveImplementation(MonoBehaviour layer)
        {
            var count = 0;
            foreach (var component in layer.GetComponents<MonoBehaviour>())
            {
                if (component is FBXUVTransferLayerBase
#if FBXUV_TTT_BETA_9
                    || component is IExternalToolCanBehaveAsLayer
#endif
#if FBXUV_TSE
                    || component is ITSEExternalLayerProvider
#endif
                    ) count++;
            }
            return count == 1;
        }

        internal static Type WrapperType(bool isTSE)
        {
#if FBXUV_TSE && FBXUV_TTT_BETA_9
            return isTSE ? typeof(TSEExternalToolLayer) : typeof(ExternalToolAsLayer);
#elif FBXUV_TTT_BETA_9
            return typeof(ExternalToolAsLayer);
#elif FBXUV_TSE
            return typeof(TSEExternalToolLayer);
#else
            return null;
#endif
        }

        internal static Component ConflictingLayer(Component layer, bool isTSE)
        {
#if FBXUV_TSE && FBXUV_TTT_BETA_9
            if (isTSE && layer.TryGetComponent<ExternalToolAsLayer>(out var ttt)) return ttt;
            if (!isTSE && layer.TryGetComponent<TSEExternalToolLayer>(out var tse)) return tse;
#endif
#if FBXUV_TSE
            if (WrapperType(isTSE) == typeof(TSEExternalToolLayer)
                && layer.TryGetComponent<TSELayerNode>(out var node) && !(node is TSEExternalToolLayer)) return node;
#endif
            return null;
        }

        internal static void EnsureExternalLayer(Component layer)
        {
            FBXUVCanvasTargetUtility.TryFindCanvas(layer, out var canvas, out _, out _);
            var type = WrapperType(canvas.IsTSE);
            if (type != null && layer.GetComponent(type) == null && ConflictingLayer(layer, canvas.IsTSE) == null)
                layer.gameObject.AddComponent(type);
        }

        internal static void LoadImage(RenderTexture destination, MonoBehaviour layer, Action<RenderTexture> render,
            string failureMessage, string fallbackMessage)
        {
            if (destination == null) return;
            try
            {
                FBXUVRenderTextureUtility.Clear(destination);
                render(destination);
            }
            catch (Exception exception)
            {
                try { FBXUVRenderTextureUtility.Clear(destination); }
                catch (Exception clearException) { Debug.LogError(fallbackMessage + "\n" + clearException, layer); }
                Debug.LogError(failureMessage + "\n" + exception, layer);
            }
        }
    }
}
