namespace LiteShot.Overlay;

/// <summary>
/// Screen recording (experimental, see Recording/RecordingPlugin.cs): the overlay picks what to record the way it picks
/// an area to scroll. Drag an area or click a window and recording starts; Enter takes the whole screen under the pointer.
/// </summary>
internal sealed partial class CaptureOverlay
{
    bool pickForRecording;

    /// <summary>Opened by the record hotkey or the tray menu.</summary>
    public void PickForRecording()
    {
        pickForRecording = true;
        LongFlash("Drag an area to record, click a window, or press Enter for this screen", mouse);
    }

    bool HandleRecordKey(Keys k)
    {
        if (!pickForRecording || k is not (Keys.Enter or Keys.Space)) return false;
        StartRecordingPicked(wholeScreen: !hasSel);
        return true;
    }

    void StartRecordingPicked(bool wholeScreen)
    {
        if (closing) return;
        if (host == null) { ShowFlash("Recording needs the tray app"); return; }
        var area = wholeScreen ? monitors[MonitorIndexAt(mouse)] : hasSel ? sel : hoverWindow ?? Rectangle.Empty;
        if (area.Width < Px(32) || area.Height < Px(32)) { ShowFlash("Select a bigger area to record"); return; }
        var screen = new Rectangle(area.X + virt.X, area.Y + virt.Y, area.Width, area.Height);
        CloseOverlay();
        host.StartRecording(screen);
    }
}
