#if FBXUV_TSE
using net.puk06.TexStackEditor.Interfaces;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace GokouKotori.FBXUVTextureTransfer
{
    public abstract partial class FBXUVTransferLayerBase : ITSEExternalLayerProvider
    {
        // TSE places a layer at its native pixel size. Only the intermediate image may be downscaled.
        Vector2Int ITSEExternalLayerProvider.GetExternalLayerTextureSize()
        {
            return FBXUVCanvasTargetUtility.TryFindCanvas(this, out var canvas, out _, out _)
                && canvas.IsTSE && canvas.TargetTexture != null
                ? new Vector2Int(canvas.Width, canvas.Height) : Vector2Int.one;
        }

        void ITSEExternalLayerProvider.RenderExternalLayerTexture(RenderTexture destination)
        {
            FBXUVLayerUtility.LoadImage(destination, this, RenderTSE, LoadImageFailureMessage, LoadImageFallbackFailureMessage);
        }

        private void RenderTSE(RenderTexture destination)
        {
            if (!IsEnabledInHierarchy || !FBXUVCanvasTargetUtility.TryFindCanvas(this, out var canvas, out _, out _)
                || !canvas.IsTSE || canvas.TargetTexture == null) return;

            var source = TransferTexture;
            if (source == null) return;
            var decode = GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat);
            if (!decode && previewDraft == null)
            {
                RenderPrepared(destination);
                return;
            }

            // The draft callback lives only on the edited instance. Build clones use the saved settings.
            var scale = previewDraft == null ? 1f : Mathf.Min(1f, 1024f / Mathf.Max(destination.width, destination.height));
            var raw = FBXUVRenderTextureUtility.GetColorTemporary(destination,
                Mathf.Max(1, Mathf.RoundToInt(destination.width * scale)),
                Mathf.Max(1, Mathf.RoundToInt(destination.height * scale)), "FBXUV TSE");
            using var state = FBXUVRenderStateScope.Capture();
            try
            {
                FBXUVRenderTextureUtility.Clear(raw);
                if (previewDraft != null) previewDraft(raw);
                else RenderPrepared(raw);

                var shader = FBXUVTextureTransferResources.LoadPixelProcessShader();
                var kernel = shader.FindKernel("WriteTSELayer");
                shader.SetTexture(kernel, "_Source", raw);
                shader.SetTexture(kernel, "_Destination", destination);
                shader.SetInts("_DestinationSize", destination.width, destination.height);
                shader.SetBool("_DecodeSRGB", decode);
                shader.Dispatch(kernel, (destination.width + 7) / 8, (destination.height + 7) / 8, 1);
            }
            finally
            {
                FBXUVRenderTextureUtility.ReleaseTemporary(raw);
            }
        }
    }
}
#endif
