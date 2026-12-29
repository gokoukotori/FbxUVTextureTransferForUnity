using UnityEngine;
#if FBXUV_TTT_BETA_9
using net.rs64.TexTransTool.MultiLayerImage;
#endif
#if FBXUV_TSE
using net.puk06.TexStackEditor;
#endif

namespace GokouKotori.FBXUVTextureTransfer
{
    internal readonly struct FBXUVCanvasTarget
    {
        internal readonly Component Host;
        internal readonly Texture2D TargetTexture;
        internal readonly int Width, Height;
        internal readonly bool IsTSE;

        internal FBXUVCanvasTarget(Component host, Texture2D texture, int width, int height, bool isTSE)
        {
            Host = host;
            TargetTexture = texture;
            Width = width;
            Height = height;
            IsTSE = isTSE;
        }

        internal string MissingTextureMessage => IsTSE
            ? "Canvasの対象テクスチャが未設定です。親 TSE Layer Stack の Target Texture を設定してください。"
            : "Canvasの対象テクスチャが未設定です。親 MultiLayerImageCanvas の Target Texture を設定してください。";
    }

    internal static class FBXUVCanvasTargetUtility
    {
        // Remember the first invalid intermediate parent for each host until we reach the nearest stack.
        internal static bool TryFindCanvas(Component layer, out FBXUVCanvasTarget canvas, out string error, out Object context)
        {
            canvas = default;
            context = layer;
            error = null;
#if FBXUV_TTT_BETA_9 || FBXUV_TSE
            var parent = layer == null ? null : layer.transform.parent;
            Transform invalid = null;
#if FBXUV_TSE
            Transform invalidTSE = null;
#endif
#if FBXUV_TTT_BETA_9
            Transform invalidTTT = null;
#endif
            for (var current = parent; current != null; current = current.parent)
            {
#if FBXUV_TSE
                if (current.TryGetComponent<TSELayerStack>(out var stack))
                {
#if FBXUV_TTT_BETA_9
                    if (current.GetComponent<MultiLayerImageCanvas>() != null)
                    {
                        error = "TSE Layer Stack と MultiLayerImageCanvas は別の GameObject に配置してください。";
                        context = current.gameObject;
                        return false;
                    }
#endif
                    var texture = stack.TargetTexture;
                    canvas = new FBXUVCanvasTarget(stack, texture, texture != null ? texture.width : 0,
                        texture != null ? texture.height : 0, true);
                    invalid = invalidTSE;
                    break;
                }
                if (invalidTSE == null && current.GetComponent<TSELayerFolder>() == null) invalidTSE = current;
#endif
#if FBXUV_TTT_BETA_9
                if (current.TryGetComponent<MultiLayerImageCanvas>(out var host))
                {
                    var texture = host.TargetTexture?.SelectTexture;
                    var description = host.tttImportedCanvasDescription;
                    canvas = new FBXUVCanvasTarget(host, texture,
                        description != null ? description.Width : texture != null ? NormalizePowerOfTwo(texture.width) : 0,
                        description != null ? description.Height : texture != null ? NormalizePowerOfTwo(texture.height) : 0, false);
                    invalid = invalidTTT;
                    break;
                }
                if (invalidTTT == null && current.GetComponent<LayerFolder>() == null) invalidTTT = current;
#endif
            }

            if (canvas.Host != null && invalid == null)
            {
                context = null;
                return true;
            }

            if (invalid != null)
            {
                context = invalid.gameObject;
                error = canvas.IsTSE
                    ? "レイヤーから TSE Layer Stack までの全ての中間親には TSE Layer Folder が必要です。"
                    : "レイヤーから MultiLayerImageCanvas までの全ての中間親には LayerFolder が必要です。";
                return false;
            }
#if FBXUV_TSE
            if (layer != null && (layer.GetComponent<TSEExternalToolLayer>() != null || layer.GetComponentInParent<TSELayerFolder>(true) != null))
            {
                error = "親階層に TSE Layer Stack がありません。";
                return false;
            }
#endif
#endif
#if FBXUV_TTT_BETA_9
            error = parent == null
                ? "レイヤーを MultiLayerImageCanvas または LayerFolder の子に配置してください。"
                : "親階層に MultiLayerImageCanvas がありません。";
#elif FBXUV_TSE
            error = "レイヤーを TSE Layer Stack または TSE Layer Folder の子に配置してください。";
#else
            error = "TexTransTool 1.1.0-beta.9 以上または TexStackEditor 1.6.0-beta.2 以上を導入してください。";
#endif
            return false;
        }

#if FBXUV_TTT_BETA_9
        private static int NormalizePowerOfTwo(int value)
        {
            if (Mathf.IsPowerOfTwo(value)) return value;
            var next = Mathf.NextPowerOfTwo(value);
            var closest = Mathf.ClosestPowerOfTwo(value);
            return Mathf.Abs(next - value) > Mathf.Abs(closest - value) ? closest : next;
        }
#endif

        internal static Texture2D ResolveTargetTexture(Component layer)
            => TryFindCanvas(layer, out var canvas, out _, out _) ? canvas.TargetTexture : null;
    }
}
