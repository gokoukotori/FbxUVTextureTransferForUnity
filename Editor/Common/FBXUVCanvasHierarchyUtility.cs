using UnityEngine;

namespace GokouKotori.FBXUVTextureTransfer.Editor
{
    internal static class FBXUVCanvasHierarchyUtility
    {
        internal static bool TryFindCanvas(Component layer, out Component canvas, out string error, out Object context)
        {
            var found = FBXUVCanvasTargetUtility.TryFindCanvas(layer, out var target, out error, out context);
            canvas = found ? target.Host : null;
            return found;
        }

        internal static Texture2D ResolveTargetTexture(Component layer)
            => FBXUVCanvasTargetUtility.ResolveTargetTexture(layer);
    }
}
