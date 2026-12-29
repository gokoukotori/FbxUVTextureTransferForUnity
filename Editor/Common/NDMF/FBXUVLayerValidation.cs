using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GokouKotori.FBXUVTextureTransfer.Editor.NDMF
{
    // Checks every transfer layer shares: avatar root, host wrapper, parent canvas and its
    // TargetTexture, Model / Prefab roots, and whether a selected target mesh uses the canvas texture.
    internal static class FBXUVLayerValidation
    {
        internal struct Placement
        {
            internal GameObject AvatarRoot;
            internal Texture TargetTexture;
        }

        // The issues of one layer and what the common checks found. Each validator adds its own checks to it.
        internal sealed class Context
        {
            private readonly Object layer;

            internal Context(Object layer)
            {
                this.layer = layer;
            }

            internal List<FBXUVTransferValidationIssue> Issues { get; } = new List<FBXUVTransferValidationIssue>();
            internal GameObject AvatarRoot { get; set; }
            internal Texture TargetTexture { get; set; }
            internal bool SourceValid { get; set; }
            internal GameObject SourceRoot { get; set; }
            internal bool TargetValid { get; set; }
            internal GameObject TargetRoot { get; set; }

            internal void Add(string message) => Add(message, layer);

            internal void Add(string message, Object contextObject)
            {
                Issues.Add(new FBXUVTransferValidationIssue(message, contextObject != null ? contextObject : layer));
            }
        }

        // The checks every transfer layer starts with, in this order: the environment (unless the build checks it once),
        // the placement, then the Source and Target Model / Prefab roots. False when there is no layer; Issues then holds
        // missingLayerMessage.
        //
        // useResolvedRootsForBuild: during a build, point the layer at the resolved Model / Prefab asset roots. A build
        // clone may have remapped a prefab self reference to the clone itself. The eye and body layers read the base
        // geometry of these roots when they render, so they need the asset roots before CanRender (true). The texture and
        // makeup layers render from their saved regions and keep the references as they are (false).
        internal static bool TryBegin(
            FBXUVTransferLayerBase layer,
            string missingLayerMessage,
            string layerName,
            bool environment,
            GameObject buildRoot,
            bool useResolvedRootsForBuild,
            out Context checks)
        {
            checks = new Context(layer);
            if (layer == null)
            {
                checks.Issues.Add(new FBXUVTransferValidationIssue(missingLayerMessage, null));
                return false;
            }

            if (environment) FBXUVEnvironmentValidation.Validate(checks.Issues, layer);
            var placement = ValidatePlacement(layer, layerName, checks.Issues);
            checks.AvatarRoot = placement.AvatarRoot;
            checks.TargetTexture = placement.TargetTexture;
            checks.SourceValid = TryResolveModelRoot(layer.SourceModelOrPrefab, "転送元", buildRoot, layer, checks.Issues, out var sourceRoot);
            checks.SourceRoot = sourceRoot;
            checks.TargetValid = TryResolveModelRoot(layer.TargetModelOrPrefab, "転送先", buildRoot, layer, checks.Issues, out var targetRoot);
            checks.TargetRoot = targetRoot;
            if (useResolvedRootsForBuild && buildRoot != null && checks.SourceValid && checks.TargetValid)
            {
                layer.SourceModelOrPrefab = sourceRoot;
                layer.TargetModelOrPrefab = targetRoot;
            }

            return true;
        }

        internal static Placement ValidatePlacement(
            MonoBehaviour layer,
            string layerName,
            ICollection<FBXUVTransferValidationIssue> issues)
        {
            var placement = new Placement();
            if (!FBXUVAvatarRootResolver.TryResolve(layer, out placement.AvatarRoot, out var avatarRootError))
            {
                issues.Add(new FBXUVTransferValidationIssue(avatarRootError, layer));
            }

            var found = FBXUVCanvasTargetUtility.TryFindCanvas(layer, out var canvas, out var canvasError, out var context);
            var wrapper = FBXUVLayerUtility.WrapperType(canvas.IsTSE);
            var conflict = FBXUVLayerUtility.ConflictingLayer(layer, canvas.IsTSE);
            if (found && conflict != null)
            {
                issues.Add(new FBXUVTransferValidationIssue($"転送レイヤーと {conflict.GetType().Name} は別の GameObject に配置してください。", conflict));
            }
            else if (wrapper != null && layer.GetComponents(wrapper).Length != 1)
            {
                issues.Add(new FBXUVTransferValidationIssue($"同じ GameObject に {wrapper.Name} がちょうど1つ必要です。", layer));
            }

            if (!FBXUVLayerUtility.HasExclusiveImplementation(layer))
            {
                issues.Add(new FBXUVTransferValidationIssue(
                    $"同じ GameObject の ExternalTool実装は {layerName} 1つだけにしてください。転送レイヤーは機能ごとに別の GameObject に配置します。",
                    layer));
            }

            if (!found)
            {
                issues.Add(new FBXUVTransferValidationIssue(canvasError, context));
                return placement;
            }

            placement.TargetTexture = canvas.TargetTexture;
            if (placement.TargetTexture == null)
            {
                issues.Add(new FBXUVTransferValidationIssue(canvas.MissingTextureMessage, canvas.Host));
            }

            return placement;
        }

        // label is "転送元" or "転送先".
        internal static bool TryResolveModelRoot(
            GameObject reference,
            string label,
            GameObject buildAvatarRoot,
            Object contextObject,
            ICollection<FBXUVTransferValidationIssue> issues,
            out GameObject root)
        {
            root = null;
            if (reference == null)
            {
                issues.Add(new FBXUVTransferValidationIssue(
                    $"{label} Model / Prefab が未設定です。コンポーネントの「{label} Model / Prefab」にProject内のModelまたはPrefabのルートを指定してください。",
                    contextObject));
                return false;
            }

            if (FBXUVModelPrefabReferenceUtility.TryResolveRootForBuild(reference, buildAvatarRoot, out root, out var error))
            {
                return true;
            }

            issues.Add(new FBXUVTransferValidationIssue($"{label} Model / Prefab が無効です: {error}", reference));
            return false;
        }

        // True when a Renderer under root draws the mesh / submesh with a material that uses texture.
        internal static bool UsesTargetTexture(GameObject root, Texture texture, Mesh mesh, int subMeshIndex)
        {
            return root != null && texture != null && mesh != null && FBXUVTargetMeshCollector.Collect(root, texture)
                .Any(candidate => candidate.Mesh == mesh && candidate.SubMeshIndices.Contains(subMeshIndex));
        }
    }
}
