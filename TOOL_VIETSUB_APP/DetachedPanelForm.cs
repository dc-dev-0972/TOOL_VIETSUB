using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.WinForms;

namespace TOOL_VIETSUB_APP;

internal sealed class DetachedPanelForm : Form
{
    private const int WmMoving = 0x0216;
    private const int WmSizing = 0x0214;
    private const int WmExitSizeMove = 0x0232;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DockTargetPadding = 28;
    private static readonly Color DarkBackColor = Color.FromArgb(14, 14, 17);
    private static readonly Color LightBackColor = Color.FromArgb(244, 245, 247);

    private readonly Func<Rectangle?> _dockTargetProvider;
    private readonly Action<string, bool> _dockCandidateChanged;
    private readonly Action<string> _dockRequested;
    private bool _dockCandidate;
    private bool _moving;
    private bool _sizing;
    private bool _isLightTheme;

    internal DetachedPanelForm(
        string panelId,
        string title,
        Size initialSize,
        Size minimumSize,
        Rectangle initialBounds,
        Func<Rectangle?> dockTargetProvider,
        Action<string, bool> dockCandidateChanged,
        Action<string> dockRequested,
        bool isLightTheme = false)
    {
        PanelId = panelId;
        _dockTargetProvider = dockTargetProvider;
        _dockCandidateChanged = dockCandidateChanged;
        _dockRequested = dockRequested;
        _isLightTheme = isLightTheme;

        var surfaceColor = isLightTheme ? LightBackColor : DarkBackColor;

        Text = $"{title} · TOOL VIETSUB";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.Sizable;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = minimumSize;
        Size = initialSize;
        Bounds = initialBounds;
        BackColor = surfaceColor;
        ShowInTaskbar = true;

        WebView = new WebView2
        {
            Dock = DockStyle.Fill,
            BackColor = surfaceColor,
            DefaultBackgroundColor = surfaceColor,
        };
        Controls.Add(WebView);
        HandleCreated += (_, _) => ApplyTitleBarTheme();
    }

    internal string PanelId { get; }

    internal WebView2 WebView { get; }

    internal void ApplyTheme(bool isLightTheme)
    {
        _isLightTheme = isLightTheme;
        var surfaceColor = isLightTheme ? LightBackColor : DarkBackColor;
        BackColor = surfaceColor;
        WebView.BackColor = surfaceColor;
        WebView.DefaultBackgroundColor = surfaceColor;
        ApplyTitleBarTheme();
    }

    private void ApplyTitleBarTheme()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        try
        {
            var useDarkMode = _isLightTheme ? 0 : 1;
            _ = DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkMode, ref useDarkMode, sizeof(int));
        }
        catch
        {
            // Older Windows builds may ignore DWMWA_USE_IMMERSIVE_DARK_MODE.
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WmMoving)
        {
            _moving = true;
            _sizing = false;
            UpdateDockCandidate();
        }
        else if (message.Msg == WmSizing)
        {
            _sizing = true;
            _moving = false;
            SetDockCandidate(false);
        }
        else if (message.Msg == WmExitSizeMove)
        {
            var shouldDock = _moving && !_sizing && _dockCandidate;
            _moving = false;
            _sizing = false;
            SetDockCandidate(false);

            if (shouldDock && !IsDisposed && !Disposing)
            {
                BeginInvoke(new Action(() => _dockRequested(PanelId)));
            }
        }

        base.WndProc(ref message);
    }

    protected override void OnFormClosed(FormClosedEventArgs eventArgs)
    {
        SetDockCandidate(false);
        WebView.Dispose();
        base.OnFormClosed(eventArgs);
    }

    private void UpdateDockCandidate()
    {
        var target = _dockTargetProvider();
        if (target is null)
        {
            SetDockCandidate(false);
            return;
        }

        var expandedTarget = target.Value;
        expandedTarget.Inflate(DockTargetPadding, DockTargetPadding);
        SetDockCandidate(expandedTarget.Contains(Cursor.Position));
    }

    private void SetDockCandidate(bool active)
    {
        if (_dockCandidate == active)
        {
            return;
        }

        _dockCandidate = active;
        _dockCandidateChanged(PanelId, active);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int attributeValue,
        int attributeSize);
}
