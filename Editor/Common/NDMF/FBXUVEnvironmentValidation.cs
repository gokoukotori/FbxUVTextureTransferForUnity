using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GokouKotori.FBXUVTextureTransfer.Editor.NDMF
{
    // Compute shaders are shared. TTT's backend setting applies only to TTT layers.
    internal static class FBXUVEnvironmentValidation
    {
        internal static void Validate(List<FBXUVTransferValidationIssue> issues, Object contextObject)
        {
            if (!SystemInfo.supportsComputeShaders)
            {
                Add(issues, "この環境は ComputeShader をサポートしていません。", contextObject);
            }
#if FBXUV_TTT_BETA_9
            if (contextObject is Component layer && FBXUVCanvasTargetUtility.TryFindCanvas(layer, out var canvas, out _, out _) && canvas.IsTSE)
                return;
            if (TexTransToolCompatibility.TryGetStatus(out var status, out var failure))
                ValidateCompatibilityStatus(issues, status, contextObject);
            else
                Add(issues, failure, contextObject);
#endif
        }

#if FBXUV_TTT_BETA_9
        internal static void ValidateCompatibilityStatus(
            List<FBXUVTransferValidationIssue> issues,
            TexTransToolCompatibilityStatus status,
            Object contextObject)
        {
            if (!TexTransToolCompatibility.TryIsVersionAtLeastMinimum(
                    status.Version,
                    out var isAtLeastMinimum,
                    out var versionFailure))
            {
                Add(issues, versionFailure, contextObject);
            }
            else if (!isAtLeastMinimum)
            {
                Add(issues,
                    $"TexTransTool {TexTransToolCompatibility.MinimumVersion} 以上が必要です。現在は {status.Version} です。",
                    contextObject);
            }

            if (!status.IsUnityBackend)
            {
                Add(issues, "TexTransTool の backend が WGPU です。このレイヤーは Unity backendだけをサポートします。", contextObject);
            }
        }
#endif

        private static void Add(List<FBXUVTransferValidationIssue> issues, string message, Object contextObject)
        {
            issues.Add(new FBXUVTransferValidationIssue(message, contextObject));
        }
    }
}
