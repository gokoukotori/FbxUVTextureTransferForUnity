using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GokouKotori.FBXUVTextureTransfer.Editor
{
    internal sealed class FBXUVEyeManualEditor : IDisposable
    {
        internal int Tool => tool;
        internal readonly Rect[] imageScreenRects = new Rect[2];
        internal readonly FBXUVPreviewViewport[] Viewports = { new FBXUVPreviewViewport(), new FBXUVPreviewViewport() };

        // Resets both images to the whole texture.
        internal void ShowAllImages()
        {
            foreach (var viewport in Viewports) viewport.ShowAll();
        }
        private string state, error;
        private FBXUVEyeMapping baselineMap;
        private FBXUVEyeManualWarp coordinates, previewWarp;
        private FBXUVEyeManualWarp[] partCoordinates, partPreviewWarps;
        private int activePart;
        private FBXUVEyeManualSettings draft;
        private RenderTexture before, after;
        private int selected = -1, tool, dragControl;
        private bool validDraft, showPins = true, showOutline = true, showGrid, compare;
        private FBXUVEyeTextureTransferLayer layer;
        private FBXUVEyeBinding eye;
        private Action changed, repaint;

        internal void Draw(FBXUVEyeTextureTransferLayer owner, FBXUVEyeBinding binding, float width, Action onChanged, Action onRepaint)
        {
            layer = owner; eye = binding; changed = onChanged; repaint = onRepaint;
            var key = EditorJsonUtility.ToJson(layer);
            if (state != key) { Reset(); state = key; Prepare(); }
            var settings = draft ?? eye.manual ?? new FBXUVEyeManualSettings();
            using (new EditorGUI.DisabledScope(dragControl != 0))
            {
                var enabled = EditorGUILayout.ToggleLeft(FBXUVManualCorrectionLabels.Enable, settings.enabled);
                if (enabled != settings.enabled)
                {
                    var candidate = settings.Copy(); candidate.enabled = enabled;
                    var rendered = TryPreview(candidate);
                    if (!enabled || rendered) Commit(candidate);
                }
                // Without pins the tools stay usable: the first pin turns the correction on.
                var locked = !CanAddPins(settings);
                if (locked) tool = 0;
                using (new EditorGUI.DisabledScope(locked)) tool = GUILayout.Toolbar(tool, FBXUVManualCorrectionLabels.Tools);
                if (locked) EditorGUILayout.HelpBox(FBXUVManualCorrectionLabels.PinsLockedMessage, MessageType.Info);
            }
            EditorGUILayout.HelpBox(eye.pupilMode == FBXUVEyePupilMode.Separate
                ? "虹彩を補正中。目の外周と別パーツの瞳孔は固定です。瞳孔は下の「自動配置からの調整」で変更します。"
                : "画像一体型：瞳孔・ハイライトを含む絵柄を補正します。目の外周は固定です。", MessageType.Info);
            if (baselineMap != null)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawImage(0, "転送元・虹彩", layer.sourceTexture, width);
                    DrawImage(1, compare ? "手補正前" : "補正結果", compare ? before : after, width);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    showOutline = GUILayout.Toggle(showOutline, FBXUVManualCorrectionLabels.Outline); showPins = GUILayout.Toggle(showPins, "ピン");
                    showGrid = GUILayout.Toggle(showGrid, "変形の格子");
                    compare = GUILayout.RepeatButton(FBXUVManualCorrectionLabels.Compare);
                    if (GUILayout.Button("全体")) ShowAllImages();
                    if (GUILayout.Button("目を拡大")) FrameEyes();
                }
                DrawSelected(settings);
            }
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox("未反映：" + error, MessageType.Warning);
            using (new EditorGUI.DisabledScope(dragControl != 0 || (settings.pins?.Count ?? 0) == 0))
                if (GUILayout.Button(FBXUVManualCorrectionLabels.ResetAll)) RequestResetAll();
            EditorGUILayout.HelpBox("結果画像でクリックしてピンを追加し、ドラッグで移動します。最初のピンを追加すると手補正が有効になります。元画像側では補正ピンの参照位置を調整できます。固定ピンは現在の一点を保持します。スクロールで拡大、中ボタンで移動。Escでドラッグを取り消します。\n表示はこのレイヤー単体です。他レイヤー・Shaderを含む仕上がりは NDMF プレビューで確認してください。", MessageType.None);
        }

        private static bool CanAddPins(FBXUVEyeManualSettings settings) => settings.enabled || settings.pins == null || settings.pins.Count == 0;

        // The button's entry point: nothing saved or a drag in progress does nothing; otherwise asks first. Use after Draw.
        internal bool RequestResetAll()
        {
            if (layer == null || eye == null || dragControl != 0) return false;
            var saved = eye.manual;
            var count = saved?.pins?.Count ?? 0;
            if (count == 0 || !FBXUVResetConfirmation.Confirm(count)) return false;
            var candidate = new FBXUVEyeManualSettings { enabled = saved.enabled };
            candidate.BindRegions(eye); TryPreview(candidate);
            selected = -1; Commit(candidate);
            return true;
        }

        private void Prepare()
        {
            try
            {
                baselineMap = Map(new FBXUVEyeManualSettings());
                partCoordinates = baselineMap.AllParts.Select(p => new FBXUVEyeManualWarp(p)).ToArray();
                partPreviewWarps = new FBXUVEyeManualWarp[partCoordinates.Length];
                SelectPart(partCoordinates.Length - 1);
                before = Render(baselineMap);
                FrameEyes();
                if (!TryPreview(eye.manual ?? new FBXUVEyeManualSettings())) after = Render(baselineMap);
            }
            catch (Exception e) { error = e.Message; }
        }

        private FBXUVEyeMapping Map(FBXUVEyeManualSettings settings)
        {
            var binding = new FBXUVEyeBinding
            {
                name = eye.name, enabled = eye.enabled, transferMethod = eye.transferMethod, pupilMode = eye.pupilMode,
                iris = eye.iris, pupil = eye.pupil, target = eye.target,
                pupilOffset = eye.pupilOffset, pupilScale = eye.pupilScale, pupilAspect = eye.pupilAspect, manual = settings
            };
            return FBXUVEyeMapping.Create(layer.sourceModelOrPrefab, layer.targetModelOrPrefab, binding, new FBXUVMeshAnalysisCache());
        }

        private RenderTexture Render(FBXUVEyeMapping mapping)
        {
            var texture = FBXUVCanvasHierarchyUtility.ResolveTargetTexture(layer);
            var scale = texture == null ? 1 : Mathf.Min(1, 1024f / Mathf.Max(texture.width, texture.height));
            var rt = new RenderTexture(texture == null ? 512 : Mathf.Max(1, Mathf.RoundToInt(texture.width * scale)),
                texture == null ? 512 : Mathf.Max(1, Mathf.RoundToInt(texture.height * scale)), 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                { enableRandomWrite = true, hideFlags = HideFlags.HideAndDontSave, name = "手補正プレビュー" };
            try
            {
                if (layer.sourceTexture == null || layer.ResolveEyeShader() == null || layer.ResolvePixelProcessShader() == null
                    || !SystemInfo.supportsComputeShaders || !layer.ResolveEyeShader().isSupported)
                    throw new InvalidOperationException("転送元テクスチャまたは描画環境を確認してください。");
                rt.Create(); FBXUVRenderTextureUtility.Clear(rt);
                FBXUVEyeTextureTransferRenderer.Render(layer, rt, new[] { mapping });
                return rt;
            }
            catch { Destroy(rt); throw; }
        }

        private bool TryPreview(FBXUVEyeManualSettings candidate)
        {
            try
            {
                var mapping = Map(candidate);
                var result = Render(mapping);
                Destroy(after); after = result;
                partPreviewWarps = mapping.AllParts.Select(p => p.ManualWarp).ToArray();
                SelectPart(activePart); error = null;
                if (dragControl != 0 && ReferenceEquals(candidate, draft) && eye.enabled)
                {
                    layer.SetPreviewDraft(destination =>
                    {
                        if (layer.TryPrepare(out var mappings, out _, eye, mapping))
                            FBXUVEyeTextureTransferRenderer.Render(layer, destination, mappings);
                    });
                }
                return true;
            }
            catch (Exception e) { error = e.Message; return false; }
        }

        internal static void SaveSettings(FBXUVEyeTextureTransferLayer owner, FBXUVEyeBinding binding, FBXUVEyeManualSettings settings)
        {
            Undo.RecordObject(owner, "手補正を変更");
            binding.manual = settings.Copy();
            EditorUtility.SetDirty(owner); PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
        }

        private void Commit(FBXUVEyeManualSettings settings)
        {
            SaveSettings(layer, eye, settings);
            draft = null; state = EditorJsonUtility.ToJson(layer); changed(); repaint();
        }

        private void DrawSelected(FBXUVEyeManualSettings settings)
        {
            if (settings.pins == null || selected < 0 || selected >= settings.pins.Count) return;
            var pin = settings.pins[selected]; if (pin == null) return;
            var coordinates = Coordinates(pin);
            EditorGUILayout.LabelField($"選択中：{(pin.fixedPoint ? "固定" : "補正")}ピン {selected + 1}", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(dragControl != 0 || !settings.enabled))
            {
                EditorGUI.BeginChangeCheck();
                var radius = EditorGUILayout.Slider(new GUIContent("影響範囲", "目の幅・高さを1とした半径。外周・瞳孔の手前までに制限されます。"), pin.radius * .5f, .005f, 1);
                var offset = (pin.position - pin.origin) * .5f;
                using (new EditorGUI.DisabledScope(pin.fixedPoint)) offset = EditorGUILayout.Vector2Field("移動量（目の幅・高さ比）", offset);
                if (EditorGUI.EndChangeCheck())
                {
                    var candidate = settings.Copy(); candidate.pins[selected].radius = radius * 2;
                    if (!pin.fixedPoint) candidate.pins[selected].position = pin.origin + offset * 2;
                    if (TryPreview(candidate)) Commit(candidate);
                }
                EditorGUILayout.LabelField("実際の影響範囲", (coordinates.EffectiveRadius(pin.position, pin.radius) * .5f).ToString("F3"));
            }
            using (new EditorGUI.DisabledScope(dragControl != 0))
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(pin.fixedPoint))
                    if (GUILayout.Button(FBXUVManualCorrectionLabels.ResetMove))
                    {
                        var candidate = settings.Copy(); candidate.pins[selected].position = pin.origin;
                        if (TryPreview(candidate)) Commit(candidate);
                    }
                if (GUILayout.Button(FBXUVManualCorrectionLabels.DeletePin))
                {
                    var candidate = settings.Copy(); candidate.pins.RemoveAt(selected);
                    if (TryPreview(candidate) || candidate.pins.Count == 0) { selected = -1; Commit(candidate); }
                }
            }
        }

        private void DrawImage(int index, string label, Texture texture, float width)
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(width)))
            {
                EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
                var rect = GUILayoutUtility.GetRect(width, Mathf.Min(width, 440), GUILayout.ExpandWidth(false));
                var control = GUIUtility.GetControlID(72011 + index, FocusType.Passive, rect);
                GUI.BeginGroup(rect);
                var local = new Rect(Vector2.zero, rect.size);
                EditorGUI.DrawRect(local, new Color(.16f, .16f, .16f));
                var image = Viewports[index].ImageRect(local);
                imageScreenRects[index] = new Rect(GUIUtility.GUIToScreenPoint(image.position), image.size);
                if (texture != null) GUI.DrawTexture(image, texture, ScaleMode.StretchToFill, true);
                if (Event.current.type == EventType.Repaint)
                {
                    Handles.BeginGUI(); var old = Handles.color;
                    if (showOutline)
                    {
                        Handles.color = Color.cyan;
                        foreach (var part in baselineMap.AllParts)
                        {
                            var geometry = index == 0 ? part.Iris : part.Target;
                            foreach (var loop in geometry.Loops)
                            {
                                var points = loop.Select(p => geometry.Uvs[Array.IndexOf(geometry.Positions, p)]).ToArray();
                                for (var i = 0; i < points.Length; i++) Handles.DrawLine(FBXUVPreviewViewport.ToGui(image, points[i]), FBXUVPreviewViewport.ToGui(image, points[(i + 1) % points.Length]));
                            }
                        }
                    }
                    if (index == 1 && showGrid) DrawGrid(image);
                    if (showPins) DrawPins(index, image);
                    Handles.color = old; Handles.EndGUI();
                }
                HandleInput(index, local, image, control);
                GUI.EndGroup();
            }
        }

        private void DrawPins(int index, Rect image)
        {
            var settings = draft ?? eye.manual;
            if (settings?.pins == null) return;
            for (var i = 0; i < settings.pins.Count; i++)
            {
                var pin = settings.pins[i]; if (pin == null || !PinUv(index, pin, out var uv)) continue;
                var coordinates = Coordinates(pin);
                var point = FBXUVPreviewViewport.ToGui(image, uv);
                var color = i == selected && !string.IsNullOrEmpty(error) ? Color.red : i == selected ? Color.yellow : Color.white;
                Handles.color = color;
                if (pin.fixedPoint) EditorGUI.DrawRect(new Rect(point.x - 4, point.y - 4, 8, 8), color);
                else Handles.DrawSolidDisc(point, Vector3.forward, 4);
                GUI.Label(new Rect(point.x + 6, point.y - 10, 40, 20), (i + 1).ToString());
                if (index == 1 && i == selected)
                {
                    if (coordinates.TryTargetUv(pin.origin, out var origin)) Handles.DrawDottedLine(FBXUVPreviewViewport.ToGui(image, origin), point, 3);
                    var radius = coordinates.EffectiveRadius(pin.position, pin.radius);
                    Vector3? last = null;
                    for (var k = 0; k <= 64; k++)
                    {
                        var a = k * Mathf.PI * 2 / 64;
                        if (!coordinates.TryTargetUv(pin.position + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, out var edge)) { last = null; continue; }
                        var next = FBXUVPreviewViewport.ToGui(image, edge); if (last.HasValue) Handles.DrawLine(last.Value, next); last = next;
                    }
                }
            }
        }

        private void DrawGrid(Rect image)
        {
            Handles.color = new Color(1, 1, 1, .35f);
            for (var part = 0; part < partCoordinates.Length; part++)
            {
                var coordinates = partCoordinates[part]; var warp = partPreviewWarps[part];
                for (var axis = 0; axis < 2; axis++)
                    for (var row = -8; row <= 8; row++)
                    {
                        Vector3? last = null;
                        for (var col = -32; col <= 32; col++)
                        {
                            var p = axis == 0 ? new Vector2(row / 8f, col / 32f) : new Vector2(col / 32f, row / 8f);
                            if (!compare && warp != null) p = warp.Forward(p);
                            if (!coordinates.TryTargetUv(p, out var uv)) { last = null; continue; }
                            var next = FBXUVPreviewViewport.ToGui(image, uv); if (last.HasValue) Handles.DrawLine(last.Value, next); last = next;
                        }
                    }
            }
        }

        private FBXUVEyeManualWarp Coordinates(FBXUVEyeManualPin pin) => partCoordinates[
            pin.targetComponent < 0 ? partCoordinates.Length - 1 : Mathf.Min(pin.targetComponent, partCoordinates.Length - 1)];

        private void SelectPart(int part)
        {
            activePart = part;
            coordinates = partCoordinates[part]; previewWarp = partPreviewWarps[part];
        }

        private bool LocateTarget(Vector2 uv, out Vector2 point)
        {
            // The last part is also the one visible where the selected UVs overlap.
            for (var part = partCoordinates.Length - 1; part >= 0; part--)
                if (partCoordinates[part].TryTargetPoint(uv, out point)) { SelectPart(part); return true; }
            point = default; return false;
        }

        private bool PinUv(int index, FBXUVEyeManualPin pin, out Vector2 uv)
        {
            var coordinates = Coordinates(pin);
            return index == 0 ? coordinates.TrySourceUv(pin.origin, out uv)
                : coordinates.TryTargetUv(compare ? pin.origin : pin.position, out uv);
        }

        private void HandleInput(int index, Rect rect, Rect image, int control)
        {
            var e = Event.current;
            if (dragControl != 0 && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            { CancelDrag(); e.Use(); repaint(); return; }
            if (e.type == EventType.MouseUp && dragControl == control)
            {
                StopDrag();
                if (validDraft) Commit(draft); else { draft = null; TryPreview(eye.manual ?? new FBXUVEyeManualSettings()); }
                e.Use(); repaint(); return;
            }
            if (e.type == EventType.MouseDrag && dragControl == control)
            {
                var uv = FBXUVPreviewViewport.ToUv(image, e.mousePosition);
                Vector2 point;
                var coordinates = Coordinates(draft.pins[selected]);
                var located = index == 0 ? coordinates.TryPointFromSourceUv(uv, out point) : coordinates.TryTargetPoint(uv, out point);
                if (!located) { validDraft = false; error = "目の領域外には移動できません。"; }
                else
                {
                    if (index == 0) draft.pins[selected].origin = point; else draft.pins[selected].position = point;
                    validDraft = TryPreview(draft);
                }
                e.Use(); repaint(); return;
            }
            if (!rect.Contains(e.mousePosition)) return;
            // Wheel and middle-drag are navigation; HandleInput ignores them while a pin drag holds the hot control.
            if (Viewports[index].HandleInput(rect)) repaint();
            else if (e.type == EventType.MouseDown && e.button == 0 && dragControl == 0 && !compare)
            {
                var settings = eye.manual ?? new FBXUVEyeManualSettings();
                var adding = tool != 0 && index == 1 && CanAddPins(settings);
                // The first pin turns the correction on. With saved pins, the switch stays where the user put it.
                if (!settings.enabled && !adding) return;
                if (adding)
                {
                    if (LocateTarget(FBXUVPreviewViewport.ToUv(image, e.mousePosition), out var point) && coordinates.CanPlace(point))
                    {
                        var candidate = settings.Copy();
                        candidate.enabled = true;
                        if (candidate.pins.Count == 0) candidate.BindRegions(eye);
                        candidate.pins.Add(new FBXUVEyeManualPin { position = point, origin = previewWarp?.Inverse(point) ?? point, fixedPoint = tool == 2, targetComponent = activePart });
                        if (TryPreview(candidate)) { selected = candidate.pins.Count - 1; tool = 0; Commit(candidate); }
                    }
                    else error = "虹彩の内部を選んでください。外周と別パーツの瞳孔にはピンを置けません。";
                }
                else
                {
                    selected = -1;
                    if (settings.pins != null)
                        for (var i = 0; i < settings.pins.Count; i++)
                            if (settings.pins[i] != null && PinUv(index, settings.pins[i], out var uv)
                                && Vector2.Distance(FBXUVPreviewViewport.ToGui(image, uv), e.mousePosition) < 10) { selected = i; break; }
                    if (selected >= 0 && !settings.pins[selected].fixedPoint)
                    {
                        draft = settings.Copy(); validDraft = TryPreview(draft);
                        dragControl = control; GUIUtility.hotControl = control;
                    }
                }
                e.Use(); repaint();
            }
        }

        internal void CancelDrag()
        {
            if (dragControl == 0) return;
            StopDrag();
            draft = null;
            if (layer != null && eye != null && baselineMap != null) TryPreview(eye.manual ?? new FBXUVEyeManualSettings());
        }

        private void StopDrag()
        {
            if (dragControl == 0) return;
            if (layer != null) layer.ClearPreviewDraft();
            if (GUIUtility.hotControl == dragControl) GUIUtility.hotControl = 0;
            dragControl = 0;
        }

        internal void FrameEyes()
        {
            Viewports[0].Frame(eye.iris.region.bounds);
            Viewports[1].Frame(eye.target.region.bounds);
        }

        private static void Destroy(RenderTexture rt) { if (rt != null) { rt.Release(); Object.DestroyImmediate(rt); } }
        internal void Reset()
        {
            StopDrag();
            draft = null; state = null; baselineMap = null; coordinates = previewWarp = null;
            selected = -1; compare = false; partCoordinates = partPreviewWarps = null; activePart = 0;
            Destroy(before); Destroy(after); before = after = null; error = null;
        }
        public void Dispose() => Reset();
    }
}
