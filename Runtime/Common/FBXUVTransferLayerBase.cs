using System;
using nadena.dev.ndmf;
#if FBXUV_TTT_BETA_9
using net.rs64.TexTransTool.MultiLayerImage;
#endif
using UnityEngine;

namespace GokouKotori.FBXUVTextureTransfer
{
    // Keep the existing serialized components as the providers for both hosts.
    public abstract partial class FBXUVTransferLayerBase : MonoBehaviour, INDMFEditorOnly
#if FBXUV_TTT_BETA_9
        , IExternalToolCanBehaveAsImageLayerV1
#endif
    {
        public GameObject sourceModelOrPrefab;
        public GameObject targetModelOrPrefab;

        public GameObject SourceModelOrPrefab { get { return sourceModelOrPrefab; } set { sourceModelOrPrefab = value; } }
        public GameObject TargetModelOrPrefab { get { return targetModelOrPrefab; } set { targetModelOrPrefab = value; } }

        // Apply on Play can evaluate layers from an earlier Awake before this component's OnEnable runs.
        // Keep explicit component and hierarchy disabling semantics without depending on lifecycle callbacks.
        public bool IsEnabledInHierarchy => enabled && gameObject.activeInHierarchy;

        internal Texture2D TransferTexture => this switch
        {
            FBXUVTextureTransferLayer texture => texture.defaultSourceTexture,
            FBXUVMakeupTransferLayer makeup => makeup.makeupTexture,
            FBXUVEyeTextureTransferLayer eye => eye.sourceTexture,
            FBXUVBodyOverlayTransferLayer body => body.overlayTexture,
            _ => null
        };

        // Logged with the exception when rendering fails, and when even the transparent fallback fails.
        private protected abstract string LoadImageFailureMessage { get; }
        private protected abstract string LoadImageFallbackFailureMessage { get; }

        public bool HasExclusiveExternalToolImplementation() => FBXUVLayerUtility.HasExclusiveImplementation(this);

        // TTT consumes the raw straight RGBA output directly.
        public void LoadImage(RenderTexture writeDistentionTexture)
        {
            FBXUVLayerUtility.LoadImage(writeDistentionTexture, this, RenderIfReady,
                LoadImageFailureMessage, LoadImageFallbackFailureMessage);
        }

        [NonSerialized] private Action<RenderTexture> previewDraft;
        internal static event Action<FBXUVTransferLayerBase, bool> PreviewChanged;

        internal void SetPreviewDraft(Action<RenderTexture> render)
        {
            previewDraft = render;
            PreviewChanged?.Invoke(this, true);
        }

        internal void ClearPreviewDraft()
        {
            if (previewDraft == null) return;
            previewDraft = null;
            PreviewChanged?.Invoke(this, false);
        }

        // Prepares the transfer and draws it into the cleared destination. Returns without drawing when the settings
        // cannot render. Called only while the layer is enabled in the hierarchy.
        private protected abstract void RenderPrepared(RenderTexture destination);

        // Fills serialized lists and settings left null by older data or by a script edit (OnValidate only).
        private protected virtual void NormalizeSerializedFields()
        {
        }

        // Assigns the package's shaders to the shader fields that are still empty.
        private protected virtual void AssignMissingResources()
        {
        }

        protected void Reset()
        {
            FBXUVLayerUtility.EnsureExternalLayer(this);
            AssignMissingResources();
        }

        protected void OnValidate()
        {
            NormalizeSerializedFields();
            AssignMissingResources();
            PreviewChanged?.Invoke(this, false);
        }

        private void RenderIfReady(RenderTexture destination)
        {
            if (!IsEnabledInHierarchy) return;
            RenderPrepared(destination);
        }
    }
}
