using Brio.Game.Clips;
using Brio.Game.GPose;
using Brio.Game.Stage;
using Brio.UI.Controls.Editors;
using Brio.UI.Controls.Stateless;
using Brio.UI.Theming;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace Brio.UI.Windows.Specialized;

public class TimelineWindow : Window
{
    private const float NameWidth = 150;
    private const float RulerHeight = 22;
    private const float RowHeight = 44;
    private const float RowPadding = 9;
    private const float AddButtonSize = 22;
    private const float EdgeWidth = 6;
    private const float InspectorWidth = 330;

    private const uint TrackBackground = 0xFF2A2A2A;
    private const uint TrackBackgroundAlt = 0xFF323232;
    private const uint ClipColor = 0xFF8A6A3C;
    private const uint ClipHoverColor = 0xFFA07E4A;
    private const uint ClipOutline = 0xFF4A3820;
    private const uint SelectedColor = 0xFF3C8AD8;
    private const uint SelectedHoverColor = 0xFF4E9CE8;
    private const uint SelectedOutline = 0xFF1C4A7A;
    private const uint PlayheadColor = 0xFF4040FF;
    private const uint TextColor = 0xFFFFFFFF;

    private readonly GPoseService _gPoseService;
    private readonly ClipTimelineService _service;
    private readonly ClipInspector _inspector;
    private readonly string _saveFolder;

    private float _pixelsPerSecond = 60;
    private ClipTrack? _selectedTrack;
    private AnimationClip? _selectedClip;
    private CameraKey? _selectedKey;
    private readonly HashSet<AnimationClip> _selection = [];
    private readonly Dictionary<AnimationClip, double> _groupOrigins = [];
    private (double Min, double Max) _groupRange;
    private bool _dragged;
    private Vector2? _marqueeFrom;
    private double _dragOrigin;
    private double _dragPressTime;
    private string _saveName = "";
    private string? _selectedFile;

    private ClipTimeline Timeline => _service.Timeline;

    public TimelineWindow(GPoseService gPoseService, ClipTimelineService service, IDalamudPluginInterface pluginInterface) : base($"{Brio.Name} - TIMELINE ###brio_timeline_window")
    {
        Namespace = "brio_timeline_namespace";

        _gPoseService = gPoseService;
        _service = service;
        _inspector = new ClipInspector(service);
        _saveFolder = Path.Combine(pluginInterface.GetPluginConfigDirectory(), "Data", "Timelines");

        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(800, 300),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };
    }

    public override bool DrawConditions() => _gPoseService.IsGPosing && base.DrawConditions();

    public override void Draw()
    {
        DrawToolbar();
        ImGui.Separator();

        var avail = ImGui.GetContentRegionAvail();
        var clipSelected = _selectedClip != null && _selectedTrack != null && _selectedTrack.Clips.Contains(_selectedClip);
        var keySelected = _selectedKey != null && Timeline.Camera?.Keys.Contains(_selectedKey) == true;
        var showInspector = clipSelected || keySelected;
        _service.SelectedClip = clipSelected ? _selectedClip : null;
        var tracksWidth = showInspector ? avail.X - InspectorWidth * ImGuiHelpers.GlobalScale - ImGui.GetStyle().ItemSpacing.X : avail.X;

        using(var child = ImRaii.Child("##clip_tracks", new Vector2(tracksWidth, avail.Y), true, ImGuiWindowFlags.HorizontalScrollbar))
        {
            if(child.Success)
                DrawTracks();
        }

        if(!showInspector)
            return;

        ImGui.SameLine();
        using(var inspector = ImRaii.Child("##clip_inspector", new Vector2(0, avail.Y), true))
        {
            if(!inspector.Success)
                return;

            if(keySelected && _selectedKey is { } key && Timeline.Camera is { } camera)
                DrawKeyInspector(camera, key);
            else if(_selectedTrack is { } track && _selectedClip is { } clip && Timeline.Tracks.Contains(track) && track.Clips.Contains(clip))
                _inspector.Draw(track, clip);
        }
    }

    private void DrawToolbar()
    {
        if(ImBrio.FontIconButton("##timeline_play", _service.IsPlaying ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play, _service.IsPlaying ? "Pause" : "Play"))
        {
            if(_service.IsPlaying)
                _service.Pause();
            else
                _service.Play();
        }

        ImGui.SameLine();
        if(ImBrio.FontIconButton("##timeline_stop", FontAwesomeIcon.Stop, "Stop and go to the start"))
            _service.Stop();

        ImGui.SameLine();
        ImGui.Text($"{_service.CurrentTime:F2} / {Timeline.Length:F2} s");

        ImGui.SameLine();
        if(IconToggle("##timeline_loop", FontAwesomeIcon.Redo, Timeline.Loop, "Loop the timeline"))
            Timeline.Loop = !Timeline.Loop;

        ImGui.SameLine();
        if(IconToggle("##timeline_snap", FontAwesomeIcon.Magnet, Timeline.Snap, "Snap clips and keys to the step"))
            Timeline.Snap = !Timeline.Snap;

        ImGui.SameLine();
        var step = (float)Timeline.SnapStep;
        ImGui.SetNextItemWidth(60);
        if(ImGui.DragFloat("###timeline_snap_step", ref step, 0.05f, 0.05f, 10, "%.2f s"))
            Timeline.SnapStep = Math.Max(0.05, step);
        if(ImGui.IsItemHovered())
            ImGui.SetTooltip("Snap step");

        ImGui.SameLine();
        if(ImBrio.FontIconButton("##timeline_zoom_out", FontAwesomeIcon.SearchMinus, "Zoom out"))
            _pixelsPerSecond = Math.Max(10, _pixelsPerSecond / 1.25f);
        ImGui.SameLine();
        if(ImBrio.FontIconButton("##timeline_zoom_in", FontAwesomeIcon.SearchPlus, "Zoom in"))
            _pixelsPerSecond = Math.Min(300, _pixelsPerSecond * 1.25f);

        ImGui.SameLine();
        DrawAddTrack();

        ImGui.SameLine();
        DrawFiles();

        ImGui.SameLine();
        if(IconToggle("##timeline_trace", FontAwesomeIcon.Bug, _service.Trace.IsRecording,
            $"Record per-frame diagnostics to a file (stops by itself after 6000 frames)\nLast: {_service.Trace.LastFile ?? "none"}"))
        {
            if(_service.Trace.IsRecording)
                _service.Trace.Stop();
            else
                _service.Trace.Start();
        }
    }

    private static bool IconToggle(string id, FontAwesomeIcon icon, bool on, string tooltip)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Button, ThemeManager.CurrentTheme.Accent.AccentColor, on);
        return ImBrio.FontIconButton(id, icon, tooltip);
    }

    private void DrawAddTrack()
    {
        if(ImBrio.FontIconButton("##timeline_add_track", FontAwesomeIcon.Plus, "Add a track"))
            ImGui.OpenPopup("timeline_add_track_popup");

        using var popup = ImRaii.Popup("timeline_add_track_popup");
        if(!popup.Success)
            return;

        foreach(var actor in _service.Actors())
        {
            if(Timeline.Tracks.Any(t => t.ActorName == actor.FriendlyName))
                continue;

            if(ImGui.Selectable(actor.FriendlyName))
                Timeline.Tracks.Add(new ClipTrack { ActorName = actor.FriendlyName });
        }

        if(Timeline.Camera != null)
            return;

        ImGui.Separator();
        using(ImRaii.Disabled(_service.FreeCamera == null))
        {
            if(ImGui.Selectable("Camera"))
                Timeline.Camera = new CameraTrack();
        }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && _service.FreeCamera == null)
            ImGui.SetTooltip("Switch to a free camera first");
    }

    private void DrawFiles()
    {
        ImGui.SetNextItemWidth(120);
        using(var combo = ImRaii.Combo("###timeline_files", _selectedFile ?? "Saved"))
        {
            if(combo.Success && Directory.Exists(_saveFolder))
            {
                foreach(var file in Directory.EnumerateFiles(_saveFolder, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>().Order())
                {
                    if(ImGui.Selectable(file, file == _selectedFile))
                        _selectedFile = _saveName = file;
                }
            }
        }

        ImGui.SameLine();
        using(ImRaii.Disabled(_selectedFile == null))
        {
            if(ImBrio.FontIconButton("##timeline_load", FontAwesomeIcon.FolderOpen, "Load the chosen timeline") && _selectedFile != null
                && _service.LoadJson(File.ReadAllText(Path.Combine(_saveFolder, $"{_selectedFile}.json"))))
            {
                _selectedClip = null;
                _selectedKey = null;
            }
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(100);
        ImGui.InputText("###timeline_save_name", ref _saveName, 64);
        ImGui.SameLine();
        using(ImRaii.Disabled(string.IsNullOrWhiteSpace(_saveName)))
        {
            if(ImBrio.FontIconButton("##timeline_save", FontAwesomeIcon.Save, "Save under this name"))
            {
                Directory.CreateDirectory(_saveFolder);
                File.WriteAllText(Path.Combine(_saveFolder, $"{_saveName.Trim()}.json"), _service.SaveJson());
            }
        }
    }

    private void DrawTracks()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pps = _pixelsPerSecond * scale;
        var rowHeight = RowHeight * scale;
        var rulerHeight = RulerHeight * scale;
        var nameWidth = NameWidth * scale;

        var origin = ImGui.GetCursorScreenPos();
        var visibleSeconds = Math.Ceiling(Timeline.Length) + 10;
        var timeWidth = (float)visibleSeconds * pps;
        var rows = Timeline.Tracks.Count + (Timeline.Camera != null ? 1 : 0);
        var height = rulerHeight + Math.Max(1, rows) * rowHeight;
        ImGui.Dummy(new Vector2(nameWidth + timeWidth + 20 * scale, height));

        var draw = ImGui.GetWindowDrawList();
        var x0 = origin.X + nameWidth;
        var stickyX = ImGui.GetWindowPos().X + ImGui.GetStyle().WindowPadding.X;
        double TimeAt(float x) => Math.Clamp((x - x0) / pps, 0, visibleSeconds);

        DrawTrackNames(origin, stickyX, nameWidth, rulerHeight, rowHeight);

        for(var i = 0; i < Timeline.Tracks.Count; i++)
        {
            var track = Timeline.Tracks[i];
            var top = origin.Y + rulerHeight + i * rowHeight;
            draw.AddRectFilled(new Vector2(x0, top), new Vector2(x0 + timeWidth, top + rowHeight), i % 2 == 0 ? TrackBackground : TrackBackgroundAlt);

            foreach(var clip in track.Ordered().ToList())
                DrawClip(draw, track, clip, x0, top, pps, rowHeight);

            ImGui.SetCursorScreenPos(new Vector2(x0, top));
            ImGui.InvisibleButton($"##track_row_{i}", new Vector2(Math.Max(1, timeWidth), rowHeight));
            if(ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                var time = Timeline.SnapTime(TimeAt(ImGui.GetMousePos().X));
                if(ClipMath.AddAt(track, time, 3) is { } added)
                    Select(track, added);
            }
            HandleEmptySpace(origin.Y + rulerHeight, rowHeight, TimeAt);
        }

        if(Timeline.Camera is { } camera)
            DrawCameraRow(draw, camera, x0, origin.Y + rulerHeight + Timeline.Tracks.Count * rowHeight, timeWidth, pps, rowHeight, TimeAt);

        DrawRuler(draw, origin, x0, timeWidth, rulerHeight, pps, TimeAt);

        var playheadX = x0 + (float)_service.CurrentTime * pps;
        draw.AddLine(new Vector2(playheadX, origin.Y), new Vector2(playheadX, origin.Y + height), PlayheadColor, 2 * scale);

        if(_marqueeFrom is { } from && _dragged)
        {
            var mouse = ImGui.GetMousePos();
            draw.AddRectFilled(Vector2.Min(from, mouse), Vector2.Max(from, mouse), 0x40D88A3C);
            draw.AddRect(Vector2.Min(from, mouse), Vector2.Max(from, mouse), SelectedColor);
        }

        if(ImGui.IsWindowFocused() && ImGui.IsKeyPressed(ImGuiKey.Delete))
        {
            if(_selectedKey != null)
                Timeline.Camera?.Keys.Remove(_selectedKey);
            foreach(var track in Timeline.Tracks)
                track.Clips.RemoveAll(_selection.Contains);
            _selection.Clear();
            _selectedClip = null;
            _selectedKey = null;
            _service.MarkDirty();
        }
    }

    private void HandleEmptySpace(float rowsTop, float rowHeight, Func<float, double> timeAt)
    {
        if(ImGui.IsItemActivated())
        {
            _marqueeFrom = ImGui.GetMousePos();
            _dragged = false;
        }

        if(_marqueeFrom is not { } from)
            return;

        if(ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4))
        {
            _dragged = true;
            var mouse = ImGui.GetMousePos();
            var (min, max) = (Vector2.Min(from, mouse), Vector2.Max(from, mouse));
            var (startTime, endTime) = (timeAt(min.X), timeAt(max.X));

            _selection.Clear();
            for(var i = 0; i < Timeline.Tracks.Count; i++)
            {
                var pad = RowPadding * ImGuiHelpers.GlobalScale;
                var top = rowsTop + i * rowHeight;
                if(top + rowHeight - pad < min.Y || top + pad > max.Y)
                    continue;
                foreach(var clip in Timeline.Tracks[i].Clips.Where(c => c.End > startTime && c.Start < endTime))
                    _selection.Add(clip);
            }

            if(_selectedClip == null || !_selection.Contains(_selectedClip))
                _selectedClip = _selection.FirstOrDefault();
            _selectedTrack = Timeline.Tracks.FirstOrDefault(t => _selectedClip != null && t.Clips.Contains(_selectedClip));
            _selectedKey = null;
        }

        if(ImGui.IsItemDeactivated())
        {
            _marqueeFrom = null;
            _dragged = false;
        }
    }

    private void DrawRuler(ImDrawListPtr draw, Vector2 origin, float x0, float timeWidth, float rulerHeight, float pps, Func<float, double> timeAt)
    {
        draw.AddRectFilled(new Vector2(x0, origin.Y), new Vector2(x0 + timeWidth, origin.Y + rulerHeight), 0xFF1E1E1E);

        var labelEvery = pps >= 60 ? 1 : pps >= 25 ? 2 : 5;
        var endX = x0 + (float)Timeline.Length * pps;
        draw.AddRectFilled(new Vector2(x0, origin.Y + rulerHeight - 3), new Vector2(endX, origin.Y + rulerHeight), 0xFF5A8A3C);

        for(var second = 0; second <= (int)(timeWidth / pps); second++)
        {
            var x = x0 + second * pps;
            var major = second % labelEvery == 0;
            draw.AddLine(new Vector2(x, origin.Y + rulerHeight * (major ? 0.35f : 0.7f)), new Vector2(x, origin.Y + rulerHeight), 0xFF888888);
            if(major)
                draw.AddText(new Vector2(x + 2, origin.Y), 0xFFBBBBBB, $"{second}");
        }

        ImGui.SetCursorScreenPos(new Vector2(x0, origin.Y));
        ImGui.InvisibleButton("##timeline_ruler", new Vector2(Math.Max(1, timeWidth), rulerHeight));
        if(ImGui.IsItemActive())
            _service.Seek(timeAt(ImGui.GetMousePos().X));
    }

    private void DrawTrackNames(Vector2 origin, float stickyX, float nameWidth, float rulerHeight, float rowHeight)
    {
        var draw = ImGui.GetWindowDrawList();
        ClipTrack? remove = null;

        for(var i = 0; i < Timeline.Tracks.Count; i++)
        {
            var track = Timeline.Tracks[i];
            var top = origin.Y + rulerHeight + i * rowHeight;
            var bound = _service.ActorFor(track) != null;

            draw.AddRectFilled(new Vector2(stickyX, top), new Vector2(stickyX + nameWidth - 4, top + rowHeight), 0xFF202020);
            draw.AddText(new Vector2(stickyX + 4, top + (rowHeight - ImGui.GetTextLineHeight()) / 2), bound ? TextColor : 0xFF6666FF, track.ActorName);

            var addSize = AddButtonSize * ImGuiHelpers.GlobalScale;
            ImGui.SetCursorScreenPos(new Vector2(stickyX + nameWidth - 8 - addSize, top + (rowHeight - addSize) / 2));
            if(ImGui.Button($"+###track_add_{i}", new Vector2(addSize, addSize)))
            {
                var end = track.Clips.Select(c => c.End).DefaultIfEmpty(0).Max();
                if(ClipMath.AddAt(track, end, 3) is { } added)
                    Select(track, added);
                _service.MarkDirty();
            }
            if(ImGui.IsItemHovered())
                ImGui.SetTooltip("Add a clip at the end of this track");

            ImGui.SetCursorScreenPos(new Vector2(stickyX, top));
            ImGui.InvisibleButton($"##track_name_{i}", new Vector2(nameWidth - 4, rowHeight));
            if(ImGui.IsItemHovered())
                ImGui.SetTooltip(bound ? "Right-click to change the actor or remove the track" : "This actor is not in the scene. Right-click to pick another.");
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right))
                ImGui.OpenPopup($"track_menu_{i}");

            using var popup = ImRaii.Popup($"track_menu_{i}");
            if(!popup.Success)
                continue;

            foreach(var actor in _service.Actors())
            {
                if(ImGui.Selectable($"Use {actor.FriendlyName}"))
                {
                    track.ActorName = actor.FriendlyName;
                    _service.MarkDirty();
                }
            }

            ImGui.Separator();
            if(ImGui.Selectable("Remove track"))
                remove = track;
        }

        if(remove != null)
        {
            Timeline.Tracks.Remove(remove);
            if(_selectedTrack == remove)
                _selectedClip = null;
        }

        if(Timeline.Camera != null)
            DrawCameraName(draw, origin.Y + rulerHeight + Timeline.Tracks.Count * rowHeight, stickyX, nameWidth, rowHeight);
    }

    private void DrawCameraName(ImDrawListPtr draw, float top, float stickyX, float nameWidth, float rowHeight)
    {
        var hasCamera = _service.FreeCamera != null;
        draw.AddRectFilled(new Vector2(stickyX, top), new Vector2(stickyX + nameWidth - 4, top + rowHeight), 0xFF202020);
        draw.AddText(new Vector2(stickyX + 4, top + (rowHeight - ImGui.GetTextLineHeight()) / 2), hasCamera ? TextColor : 0xFF6666FF, "Camera");

        var addSize = AddButtonSize * ImGuiHelpers.GlobalScale;
        ImGui.SetCursorScreenPos(new Vector2(stickyX + nameWidth - 8 - addSize, top + (rowHeight - addSize) / 2));
        using(ImRaii.Disabled(!hasCamera))
        {
            if(ImGui.Button("+###camera_key_add", new Vector2(addSize, addSize)))
                AddCameraKey(_service.CurrentTime);
        }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(hasCamera ? "Key the free camera as it is now, at the playhead" : "Switch to a free camera first");

        ImGui.SetCursorScreenPos(new Vector2(stickyX, top));
        ImGui.InvisibleButton("##camera_name", new Vector2(nameWidth - 8 - addSize - 4, rowHeight));
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup("camera_track_menu");

        using var popup = ImRaii.Popup("camera_track_menu");
        if(popup.Success && ImGui.Selectable("Remove camera track"))
        {
            Timeline.Camera = null;
            _selectedKey = null;
        }
    }

    private void DrawCameraRow(ImDrawListPtr draw, CameraTrack camera, float x0, float top, float timeWidth, float pps, float rowHeight, Func<float, double> timeAt)
    {
        var scale = ImGuiHelpers.GlobalScale;
        draw.AddRectFilled(new Vector2(x0, top), new Vector2(x0 + timeWidth, top + rowHeight), Timeline.Tracks.Count % 2 == 0 ? TrackBackground : TrackBackgroundAlt);

        var ordered = camera.Ordered().ToList();
        for(var i = 1; i < ordered.Count; i++)
        {
            var y = top + rowHeight / 2;
            draw.AddLine(new Vector2(x0 + (float)ordered[i - 1].Time * pps, y), new Vector2(x0 + (float)ordered[i].Time * pps, y), ClipOutline, 2 * scale);
        }

        foreach(var key in ordered)
            DrawCameraKey(draw, camera, key, x0, top, pps, rowHeight);

        ImGui.SetCursorScreenPos(new Vector2(x0, top));
        ImGui.InvisibleButton("##camera_row", new Vector2(Math.Max(1, timeWidth), rowHeight));
        if(ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && _service.FreeCamera != null)
            AddCameraKey(Timeline.SnapTime(timeAt(ImGui.GetMousePos().X)));
        HandleEmptySpace(top - Timeline.Tracks.Count * rowHeight, rowHeight, timeAt);
    }

    private void DrawCameraKey(ImDrawListPtr draw, CameraTrack camera, CameraKey key, float x0, float top, float pps, float rowHeight)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var size = 7 * scale;
        var center = new Vector2(x0 + (float)key.Time * pps, top + rowHeight / 2);
        var id = key.Id.ToString("N");

        ImGui.SetCursorScreenPos(center - new Vector2(size, size));
        ImGui.InvisibleButton($"##camera_key_{id}", new Vector2(size * 2, size * 2));
        var hovered = ImGui.IsItemHovered();

        if(ImGui.IsItemActivated())
        {
            SelectKey(key);
            _dragOrigin = key.Time;
            _dragPressTime = ImGui.GetMousePos().X / pps;
        }
        if(ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 1))
        {
            key.Time = Math.Max(0, Timeline.SnapTime(_dragOrigin + ImGui.GetMousePos().X / pps - _dragPressTime));
            _service.MarkDirty();
        }

        if(ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            SelectKey(key);
            ImGui.OpenPopup($"camera_key_menu_{id}");
        }

        using(var popup = ImRaii.Popup($"camera_key_menu_{id}"))
        {
            if(popup.Success)
            {
                using(ImRaii.Disabled(_service.FreeCamera == null))
                {
                    if(ImGui.Selectable("Set from camera") && _service.FreeCamera is { } free)
                        ClipTimelineService.ReadCamera(free).WriteTo(key);
                }

                if(ImGui.Selectable("Delete"))
                {
                    camera.Keys.Remove(key);
                    _selectedKey = null;
                    _service.MarkDirty();
                }
            }
        }

        var selected = key == _selectedKey;
        var fill = selected ? (hovered ? SelectedHoverColor : SelectedColor) : (hovered ? ClipHoverColor : ClipColor);
        var points = new[] { center + new Vector2(0, -size), center + new Vector2(size, 0), center + new Vector2(0, size), center + new Vector2(-size, 0) };
        draw.AddQuadFilled(points[0], points[1], points[2], points[3], fill);
        draw.AddQuad(points[0], points[1], points[2], points[3], selected ? SelectedOutline : ClipOutline, 2 * scale);
    }

    private void AddCameraKey(double time)
    {
        if(Timeline.Camera is not { } camera || _service.FreeCamera is not { } free)
            return;

        SelectKey(CameraMath.SetKey(camera, time, ClipTimelineService.ReadCamera(free)));
    }

    private void DrawKeyInspector(CameraTrack camera, CameraKey key)
    {
        ImGui.Text("Camera key");
        ImGui.Separator();

        var time = (float)key.Time;
        if(ImGui.DragFloat("Time (s)###camera_key_time", ref time, 0.05f, 0, 3600, "%.2f"))
        {
            key.Time = Math.Max(0, Timeline.SnapTime(time));
            _service.MarkDirty();
        }

        using(var combo = ImRaii.Combo("Ease to next###camera_key_ease", key.Ease.ToString()))
        {
            if(combo.Success)
            {
                foreach(var curve in Enum.GetValues<TweenCurve>())
                {
                    if(ImGui.Selectable(curve.ToString(), curve == key.Ease))
                    {
                        key.Ease = curve;
                        _service.MarkDirty();
                    }
                }
            }
        }

        using(ImRaii.Disabled(_service.FreeCamera == null))
        {
            if(ImGui.Button("Set from camera###camera_key_set") && _service.FreeCamera is { } free)
                ClipTimelineService.ReadCamera(free).WriteTo(key);
        }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Overwrite this key with the free camera as it is now");

        ImGui.SameLine();
        if(ImGui.Button("Go to key###camera_key_goto"))
            _service.Seek(key.Time);

        ImGui.SameLine();
        if(ImGui.Button("Delete###camera_key_delete"))
        {
            camera.Keys.Remove(key);
            _selectedKey = null;
            _service.MarkDirty();
        }
    }

    private void SelectKey(CameraKey key)
    {
        _selectedKey = key;
        _selectedClip = null;
        _selection.Clear();
    }

    private void DrawClip(ImDrawListPtr draw, ClipTrack track, AnimationClip clip, float x0, float top, float pps, float rowHeight)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var edge = EdgeWidth * scale;
        var left = x0 + (float)clip.Start * pps;
        var right = x0 + (float)clip.End * pps;
        var min = new Vector2(left, top + RowPadding * scale);
        var max = new Vector2(right, top + rowHeight - RowPadding * scale);
        var id = clip.Id.ToString("N");

        ImGui.SetCursorScreenPos(new Vector2(left, min.Y));
        ImGui.InvisibleButton($"##clip_left_{id}", new Vector2(edge, max.Y - min.Y));
        HandleDrag(track, clip, DragPart.Left, x0, pps);

        ImGui.SetCursorScreenPos(new Vector2(right - edge, min.Y));
        ImGui.InvisibleButton($"##clip_right_{id}", new Vector2(edge, max.Y - min.Y));
        HandleDrag(track, clip, DragPart.Right, x0, pps);

        ImGui.SetCursorScreenPos(new Vector2(left + edge, min.Y));
        ImGui.InvisibleButton($"##clip_body_{id}", new Vector2(Math.Max(1, right - left - 2 * edge), max.Y - min.Y));
        var hovered = ImGui.IsItemHovered();
        HandleDrag(track, clip, DragPart.Body, x0, pps);

        if(ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            Select(track, clip);
            ImGui.OpenPopup($"clip_menu_{id}");
        }

        using(var popup = ImRaii.Popup($"clip_menu_{id}"))
        {
            if(popup.Success)
            {
                if(ImGui.Selectable("Duplicate after"))
                {
                    if(ClipMath.AddAt(track, clip.End, clip.Length) is { } slot)
                    {
                        track.Clips.Remove(slot);
                        var copy = clip.DuplicateAt(slot.Start, slot.Length);
                        track.Clips.Add(copy);
                        Select(track, copy);
                        _service.MarkDirty();
                    }
                }

                if(ImGui.Selectable("Delete"))
                {
                    track.Clips.Remove(clip);
                    _selectedClip = null;
                    _service.MarkDirty();
                }
            }
        }

        var selected = _selection.Contains(clip);
        var fill = selected ? (hovered ? SelectedHoverColor : SelectedColor) : (hovered ? ClipHoverColor : ClipColor);
        draw.AddRectFilled(min, max, fill, 4 * scale);
        draw.AddRect(min, max, selected ? SelectedOutline : ClipOutline, 4 * scale, ImDrawFlags.None, 2 * scale);

        var label = clip.Animation == 0 ? "(no animation)" : $"{clip.Animation}  x{clip.Speed:0.##}";
        if(clip.Playback != null)
            label += $"  {clip.Playback.Mode}";
        draw.PushClipRect(min, max, true);
        draw.AddText(new Vector2(left + edge + 2, min.Y + 4 * scale), TextColor, label);
        draw.PopClipRect();
    }

    private enum DragPart { Left, Body, Right }

    private void HandleDrag(ClipTrack track, AnimationClip clip, DragPart part, float x0, float pps)
    {
        if(ImGui.IsItemHovered() && part != DragPart.Body)
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);

        var group = part == DragPart.Body && _selection.Count > 1 && _selection.Contains(clip);
        if(ImGui.IsItemActivated())
        {
            _dragged = false;
            if(group)
            {
                _selectedTrack = track;
                _selectedClip = clip;
                _groupOrigins.Clear();
                foreach(var selected in _selection)
                    _groupOrigins[selected] = selected.Start;
                _groupRange = ClipMath.GroupRange(Timeline, _selection);
            }
            else
            {
                Select(track, clip);
            }
            _dragOrigin = part == DragPart.Right ? clip.End : clip.Start;
            _dragPressTime = ImGui.GetMousePos().X / pps;
        }

        if(ImGui.IsItemDeactivated() && group && !_dragged)
            Select(track, clip);

        if(!ImGui.IsItemActive() || !ImGui.IsMouseDragging(ImGuiMouseButton.Left, 1))
            return;

        _dragged = true;
        var target = Timeline.SnapTime(_dragOrigin + ImGui.GetMousePos().X / pps - _dragPressTime);
        switch(part)
        {
            case DragPart.Left:
                ClipMath.ResizeStart(track, clip, target);
                break;
            case DragPart.Right:
                ClipMath.ResizeEnd(track, clip, target);
                break;
            case DragPart.Body when group && _groupOrigins.ContainsKey(clip):
                var delta = Math.Clamp(target - _groupOrigins[clip], _groupRange.Min, _groupRange.Max);
                foreach(var (moving, start) in _groupOrigins)
                    moving.Start = start + delta;
                break;
            default:
                if(SwapIfPastNeighbour(track, clip, (ImGui.GetMousePos().X - x0) / pps))
                    _dragOrigin = clip.Start - (ImGui.GetMousePos().X / pps - _dragPressTime);
                else
                    ClipMath.MoveTo(track, clip, target);
                break;
        }

        _service.MarkDirty();
    }

    private static bool SwapIfPastNeighbour(ClipTrack track, AnimationClip clip, double pointer)
    {
        var ordered = track.Ordered().ToList();
        var index = ordered.IndexOf(clip);
        var next = index + 1 < ordered.Count ? ordered[index + 1] : null;
        var previous = index > 0 ? ordered[index - 1] : null;

        if(next != null && pointer > next.Start + next.Length / 2)
            return ClipMath.SwapWithNeighbour(track, clip, later: true) != null;
        if(previous != null && pointer < previous.Start + previous.Length / 2)
            return ClipMath.SwapWithNeighbour(track, clip, later: false) != null;
        return false;
    }

    private void Select(ClipTrack track, AnimationClip clip)
    {
        _selectedTrack = track;
        _selectedClip = clip;
        _selectedKey = null;
        _selection.Clear();
        _selection.Add(clip);
    }
}
