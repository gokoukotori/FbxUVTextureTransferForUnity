using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using UnityEngine;

namespace GokouKotori.FBXUVTextureTransfer.Editor.NDMF
{
    // Both hosts consume the transfer during Transforming. Keep providers until their wrappers are removed.
    internal abstract class FBXUVLayerNDMFPlugin<TPlugin, TLayer> : Plugin<TPlugin>
        where TPlugin : Plugin<TPlugin>, new()
        where TLayer : FBXUVTransferLayerBase
    {
        private const string TexTransToolPlugin = "net.rs64.tex-trans-tool";
        private const string TexStackEditorPlugin = "net.puk06.tex-stack-editor";

        protected abstract string ValidationPassName { get; }
        protected abstract string CleanupPassName { get; }

        // Per-layer build validation without the environment checks, which run once per build.
        protected abstract IEnumerable<FBXUVTransferValidationIssue> ValidateForBuild(TLayer layer, GameObject avatarRoot);

        protected sealed override void Configure()
        {
            InPhase(BuildPhase.Resolving).BeforePlugin(TexTransToolPlugin).Run(ValidationPassName, Validate);
            InPhase(BuildPhase.Optimizing).AfterPlugin(TexTransToolPlugin).AfterPlugin(TexStackEditorPlugin)
                .Run(CleanupPassName, RemoveLayers);
        }

        private void Validate(BuildContext context)
        {
            var layers = context.AvatarRootObject.GetComponentsInChildren<TLayer>(true)
                .Where(layer => layer.IsEnabledInHierarchy)
                .ToArray();
            if (layers.Length == 0) return;

            // In a mixed avatar a TSE layer must not suppress the TTT backend check.
            var environmentIssues = new List<FBXUVTransferValidationIssue>();
            var tttLayer = layers.FirstOrDefault(layer =>
                FBXUVCanvasTargetUtility.TryFindCanvas(layer, out var canvas, out _, out _) && !canvas.IsTSE);
            FBXUVEnvironmentValidation.Validate(environmentIssues, tttLayer ?? layers[0]);
            Report(environmentIssues);
            foreach (var layer in layers)
            {
                Report(ValidateForBuild(layer, context.AvatarRootObject));
            }
        }

        private static void RemoveLayers(BuildContext context)
        {
            foreach (var layer in context.AvatarRootObject.GetComponentsInChildren<TLayer>(true))
            {
                Object.DestroyImmediate(layer);
            }
        }

        private static void Report(IEnumerable<FBXUVTransferValidationIssue> issues)
        {
            foreach (var issue in issues)
            {
                using (ErrorReport.WithContextObject(issue.ContextObject))
                {
                    ErrorReport.ReportError(new FBXUVTransferValidationError(issue.Message));
                }
            }
        }
    }
}
