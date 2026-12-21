using BilibiliDownloader.Application.DTOs;
using System.Globalization;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Domain.Entities;
using BilibiliDownloader.Domain.Enums;
using BilibiliDownloader.WinForms.Presentation;
using Microsoft.Extensions.Logging;

namespace BilibiliDownloader.WinForms.Forms;

public sealed class ChannelDownloadForm : Form
{
    private readonly IChannelScanService _scanService;
    private readonly IChannelCatalogService _catalogService;
    private readonly IChannelDownloadCoordinator _downloadCoordinator;
    private readonly ISettingsService _settingsService;
    private readonly ILogger<ChannelDownloadForm> _logger;
    private readonly ComboBox _savedChannels = new();
    private readonly TextBox _channelInput = new();
    private readonly ComboBox _scanMode = new();
    private readonly Button _scanButton = UiTheme.CreatePrimaryButton("QUÉT KÊNH");
    private readonly Button _stopButton = UiTheme.CreateSecondaryButton("Dừng");
    private readonly TextBox _filterTextBox = new();
    private readonly Button _selectAllButton = UiTheme.CreateSecondaryButton("Chọn tất cả");
    private readonly Button _clearSelectionButton = UiTheme.CreateSecondaryButton("Bỏ chọn");
    private readonly ComboBox _qualityCombo = new();
    private readonly TextBox _outputFolder = new();
    private readonly Button _browseButton = UiTheme.CreateSecondaryButton("Chọn thư mục");
    private readonly DataGridView _grid = new();
    private readonly ProgressBar _progressBar = new();
    private readonly Label _statusLabel = UiTheme.CreateLabel("Sẵn sàng");
    private readonly Label _selectionLabel = UiTheme.CreateLabel("Đã chọn: 0");
    private readonly Button _downloadAllButton = UiTheme.CreatePrimaryButton("TẢI TOÀN BỘ KÊNH");
    private readonly Button _downloadButton = UiTheme.CreatePrimaryButton("TẢI VIDEO ĐÃ CHỌN");
    private readonly System.Windows.Forms.Timer _filterTimer = new() { Interval = 300 };
    private readonly HashSet<Guid> _selectedIds = [];
    private IReadOnlyList<ChannelCatalogItem> _items = [];
    private Guid? _currentChannelId;
    private CancellationTokenSource? _scanCancellation;
    private bool _loadingChannels;
    private bool _scanImmediately;
    private bool _isClosing;

    public ChannelDownloadForm(
        IChannelScanService scanService,
        IChannelCatalogService catalogService,
        IChannelDownloadCoordinator downloadCoordinator,
        ISettingsService settingsService,
        ILogger<ChannelDownloadForm> logger)
    {
        _scanService = scanService;
        _catalogService = catalogService;
        _downloadCoordinator = downloadCoordinator;
        _settingsService = settingsService;
        _logger = logger;
        InitializeComponent();
        WireEvents();
    }

    public void ConfigureInitialScan(string? channelInput, bool scanImmediately)
    {
        if (Visible)
        {
            throw new InvalidOperationException("Không thể thay đổi đầu vào sau khi cửa sổ đã hiển thị.");
        }

        _channelInput.Text = channelInput?.Trim() ?? string.Empty;
        _scanImmediately = scanImmediately && !string.IsNullOrWhiteSpace(_channelInput.Text);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var settings = await _settingsService.GetAsync().ConfigureAwait(true);
            _outputFolder.Text = settings.DownloadFolder;
            await ReloadSavedChannelsAsync().ConfigureAwait(true);
            if (_scanImmediately)
            {
                _scanImmediately = false;
                await ScanAsync().ConfigureAwait(true);
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Unable to initialize the channel download window");
            if (_isClosing || IsDisposed || Disposing || !IsHandleCreated)
            {
                return;
            }
            ErrorDialog.Show(this, exception, "Không thể mở tính năng tải theo kênh.");
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _isClosing = true;
        _scanCancellation?.Cancel();
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _isClosing = true;
        _scanCancellation?.Cancel();
        _filterTimer.Dispose();
        _downloadCoordinator.PlanChanged -= DownloadCoordinatorPlanChanged;
        base.OnFormClosed(e);
    }

    private void InitializeComponent()
    {
        Text = "Tải toàn bộ video theo kênh Bilibili";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(1040, 680);
        ClientSize = new Size(1240, 780);
        BackColor = UiTheme.Background;
        Font = new Font("Segoe UI", 9F);
        AutoScaleMode = AutoScaleMode.Dpi;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(20)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));

        var title = UiTheme.CreateLabel("TẢI VIDEO THEO KÊNH", 16F, FontStyle.Bold);
        title.ForeColor = UiTheme.PrimaryDark;
        title.Dock = DockStyle.Fill;
        title.TextAlign = ContentAlignment.MiddleLeft;
        root.Controls.Add(title, 0, 0);
        root.Controls.Add(CreateScanRow(), 0, 1);
        root.Controls.Add(CreateFilterRow(), 0, 2);
        root.Controls.Add(CreateGrid(), 0, 3);
        root.Controls.Add(CreateFooter(), 0, 4);
        Controls.Add(root);
    }

    private Control CreateScanRow()
    {
        _savedChannels.DropDownStyle = ComboBoxStyle.DropDownList;
        _savedChannels.Dock = DockStyle.Fill;
        _channelInput.Dock = DockStyle.Fill;
        _channelInput.PlaceholderText = "https://space.bilibili.com/<UID>/video hoặc UID";
        _scanMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _scanMode.Items.AddRange(
        [
            new ScanModeChoice("Quét toàn bộ", ChannelScanMode.Full),
            new ScanModeChoice("Đồng bộ video mới", ChannelScanMode.Incremental),
            new ScanModeChoice("Quét lại dữ liệu lỗi", ChannelScanMode.Repair)
        ]);
        _scanMode.SelectedIndex = 0;
        _scanButton.Dock = DockStyle.Fill;
        _stopButton.Dock = DockStyle.Fill;
        _stopButton.Enabled = false;

        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, Padding = new Padding(0, 5, 0, 5) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        row.Controls.Add(_savedChannels, 0, 0);
        row.Controls.Add(_channelInput, 1, 0);
        row.Controls.Add(_scanMode, 2, 0);
        row.Controls.Add(_scanButton, 3, 0);
        row.Controls.Add(_stopButton, 4, 0);
        return row;
    }

    private Control CreateFilterRow()
    {
        _filterTextBox.Dock = DockStyle.Fill;
        _filterTextBox.PlaceholderText = "Lọc theo tiêu đề, phần hoặc BVID";
        _selectAllButton.Dock = DockStyle.Fill;
        _clearSelectionButton.Dock = DockStyle.Fill;
        _qualityCombo.Dock = DockStyle.Fill;
        _qualityCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _qualityCombo.DataSource = Enum.GetValues<VideoQuality>();
        _outputFolder.Dock = DockStyle.Fill;
        _outputFolder.ReadOnly = true;
        _browseButton.Dock = DockStyle.Fill;

        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, Padding = new Padding(0, 5, 0, 5) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
        row.Controls.Add(_filterTextBox, 0, 0);
        row.Controls.Add(_selectAllButton, 1, 0);
        row.Controls.Add(_clearSelectionButton, 2, 0);
        row.Controls.Add(_qualityCombo, 3, 0);
        row.Controls.Add(_outputFolder, 4, 0);
        row.Controls.Add(_browseButton, 5, 0);
        return row;
    }

    private Control CreateGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.BackgroundColor = UiTheme.Surface;
        _grid.BorderStyle = BorderStyle.FixedSingle;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.MultiSelect = false;
        _grid.ReadOnly = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.VirtualMode = true;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            HeaderText = "Chọn",
            Width = 56,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Video",
            Width = 390,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Phần",
            Width = 260,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "BVID",
            Width = 130,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Ngày đăng",
            Width = 120,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Trạng thái",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            MinimumWidth = 120,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        return _grid;
    }

    private Control CreateFooter()
    {
        _progressBar.Dock = DockStyle.Top;
        _progressBar.Height = 8;
        _statusLabel.Dock = DockStyle.Fill;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _selectionLabel.Dock = DockStyle.Fill;
        _selectionLabel.TextAlign = ContentAlignment.MiddleRight;
        _downloadAllButton.Dock = DockStyle.Fill;
        _downloadAllButton.Enabled = false;
        _downloadButton.Dock = DockStyle.Fill;
        _downloadButton.Enabled = false;

        var textRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Padding = new Padding(0, 10, 0, 0) };
        textRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        textRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        textRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        textRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
        textRow.Controls.Add(_statusLabel, 0, 0);
        textRow.Controls.Add(_selectionLabel, 1, 0);
        textRow.Controls.Add(_downloadAllButton, 2, 0);
        textRow.Controls.Add(_downloadButton, 3, 0);
        var panel = new Panel { Dock = DockStyle.Fill };
        panel.Controls.Add(textRow);
        panel.Controls.Add(_progressBar);
        return panel;
    }

    private void WireEvents()
    {
        _scanButton.Click += async (_, _) => await ScanAsync().ConfigureAwait(true);
        _stopButton.Click += (_, _) => _scanCancellation?.Cancel();
        _savedChannels.SelectedIndexChanged += async (_, _) => await SavedChannelChangedAsync().ConfigureAwait(true);
        _filterTextBox.TextChanged += (_, _) =>
        {
            _filterTimer.Stop();
            _filterTimer.Start();
        };
        _filterTimer.Tick += async (_, _) =>
        {
            _filterTimer.Stop();
            await ReloadItemsAsync().ConfigureAwait(true);
        };
        _selectAllButton.Click += (_, _) => SelectAllVisible();
        _clearSelectionButton.Click += (_, _) => ClearSelection();
        _browseButton.Click += (_, _) => BrowseOutputFolder();
        _downloadAllButton.Click += async (_, _) => await CreateFullChannelPlanAsync().ConfigureAwait(true);
        _downloadButton.Click += async (_, _) =>
            await CreatePlanAsync(_selectedIds.ToArray()).ConfigureAwait(true);
        _grid.CellValueNeeded += GridCellValueNeeded;
        _grid.CellValuePushed += GridCellValuePushed;
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty)
            {
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        };
        _downloadCoordinator.PlanChanged += DownloadCoordinatorPlanChanged;
    }

    private async Task ScanAsync()
    {
        if (_scanCancellation is not null)
        {
            return;
        }

        _scanCancellation = new CancellationTokenSource();
        SetScanBusy(true);
        try
        {
            var mode = (_scanMode.SelectedItem as ScanModeChoice)?.Mode ?? ChannelScanMode.Full;
            var progress = new Progress<ChannelScanProgressDto>(value =>
            {
                if (_isClosing || IsDisposed || Disposing || !IsHandleCreated)
                {
                    return;
                }

                _statusLabel.Text = value.Message;
                _progressBar.Style = value.TotalPages > 0
                    ? ProgressBarStyle.Continuous
                    : ProgressBarStyle.Marquee;
                _progressBar.Maximum = Math.Max(1, value.TotalPages);
                _progressBar.Value = Math.Clamp(value.PagesScanned, 0, _progressBar.Maximum);
            });
            var result = await _scanService.ScanAsync(
                _channelInput.Text,
                mode,
                progress,
                _scanCancellation.Token).ConfigureAwait(true);
            _currentChannelId = result.ChannelCatalogId;
            _channelInput.Text = result.Channel.CanonicalUrl;
            _statusLabel.Text = $"{result.Channel.DisplayName} · {result.PartsDiscovered:N0} phần · {result.NewItems:N0} mới";
            await ReloadSavedChannelsAsync(result.ChannelCatalogId).ConfigureAwait(true);
            await ReloadItemsAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            if (_isClosing || IsDisposed || Disposing)
            {
                return;
            }
            _statusLabel.Text = "Đã dừng quét kênh.";
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Channel scan failed from UI");
            if (_isClosing || IsDisposed || Disposing || !IsHandleCreated)
            {
                return;
            }
            ErrorDialog.Show(this, exception, "Không thể quét kênh Bilibili.");
            _statusLabel.Text = "Quét kênh thất bại.";
        }
        finally
        {
            var cancellation = _scanCancellation;
            _scanCancellation = null;
            cancellation?.Dispose();
            if (!_isClosing && !IsDisposed && !Disposing)
            {
                SetScanBusy(false);
            }
        }
    }

    private async Task ReloadSavedChannelsAsync(Guid? selectChannelId = null)
    {
        _loadingChannels = true;
        try
        {
            var channels = await _catalogService.GetChannelsAsync().ConfigureAwait(true);
            var selectedId = selectChannelId ?? _currentChannelId;
            _savedChannels.BeginUpdate();
            _savedChannels.Items.Clear();
            _savedChannels.Items.Add(new ChannelChoice(null, "Kênh đã lưu...", null));
            foreach (var channel in channels)
            {
                _savedChannels.Items.Add(new ChannelChoice(
                    channel.Id,
                    $"{channel.DisplayName} [{channel.RemoteChannelId}]",
                    channel.CanonicalUrl));
            }

            _savedChannels.SelectedIndex = 0;
            if (selectedId is not null)
            {
                for (var index = 1; index < _savedChannels.Items.Count; index++)
                {
                    if ((_savedChannels.Items[index] as ChannelChoice)?.Id == selectedId)
                    {
                        _savedChannels.SelectedIndex = index;
                        break;
                    }
                }
            }

            _savedChannels.EndUpdate();
        }
        finally
        {
            _loadingChannels = false;
        }
    }

    private async Task SavedChannelChangedAsync()
    {
        if (_loadingChannels || _savedChannels.SelectedItem is not ChannelChoice { Id: not null } choice)
        {
            return;
        }

        _currentChannelId = choice.Id;
        _channelInput.Text = choice.CanonicalUrl ?? string.Empty;
        _selectedIds.Clear();
        await ReloadItemsAsync().ConfigureAwait(true);
    }

    private async Task ReloadItemsAsync()
    {
        if (_currentChannelId is not Guid channelId)
        {
            _items = [];
        }
        else
        {
            _items = await _catalogService.GetItemsAsync(
                channelId,
                _filterTextBox.Text).ConfigureAwait(true);
        }

        _grid.RowCount = _items.Count;
        _grid.Invalidate();
        UpdateSelectionState();
    }

    private void GridCellValueNeeded(object? sender, DataGridViewCellValueEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _items.Count)
        {
            return;
        }

        var item = _items[e.RowIndex];
        e.Value = e.ColumnIndex switch
        {
            0 => _selectedIds.Contains(item.Id),
            1 => item.Title,
            2 => item.IsMultipart ? $"P{item.PageNumber:00} · {item.PartTitle}" : item.PartTitle,
            3 => item.Bvid,
            4 => item.PublishedAtUtc?.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.CurrentCulture) ?? "—",
            5 => FormatState(item.CatalogState),
            _ => null
        };
    }

    private void GridCellValuePushed(object? sender, DataGridViewCellValueEventArgs e)
    {
        if (e.ColumnIndex != 0 || e.RowIndex < 0 || e.RowIndex >= _items.Count)
        {
            return;
        }

        var item = _items[e.RowIndex];
        if (e.Value is true)
        {
            _selectedIds.Add(item.Id);
        }
        else
        {
            _selectedIds.Remove(item.Id);
        }

        UpdateSelectionState();
    }

    private void SelectAllVisible()
    {
        foreach (var item in _items)
        {
            _selectedIds.Add(item.Id);
        }

        _grid.InvalidateColumn(0);
        UpdateSelectionState();
    }

    private void ClearSelection()
    {
        _selectedIds.Clear();
        _grid.InvalidateColumn(0);
        UpdateSelectionState();
    }

    private void UpdateSelectionState()
    {
        _selectionLabel.Text = $"Đã chọn: {_selectedIds.Count:N0}";
        var idle = _scanCancellation is null;
        _downloadAllButton.Enabled = idle && _currentChannelId is not null;
        _downloadButton.Enabled = idle && _currentChannelId is not null && _selectedIds.Count > 0;
    }

    private void BrowseOutputFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Chọn thư mục gốc lưu video theo kênh",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = _outputFolder.Text
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _outputFolder.Text = dialog.SelectedPath;
        }
    }

    private async Task CreateFullChannelPlanAsync()
    {
        if (_currentChannelId is not Guid channelId)
        {
            return;
        }

        try
        {
            var allItems = await _catalogService.GetItemsAsync(
                channelId,
                maximumCount: 100_000).ConfigureAwait(true);
            if (allItems.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "Kênh chưa có video trong catalog. Hãy quét kênh trước.",
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            await CreatePlanAsync(allItems.Select(item => item.Id).ToArray()).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Unable to load the full channel catalog");
            ErrorDialog.Show(this, exception, "Không thể tải toàn bộ catalog của kênh.");
        }
    }

    private async Task CreatePlanAsync(IReadOnlyList<Guid> catalogItemIds)
    {
        if (_currentChannelId is not Guid channelId || catalogItemIds.Count == 0)
        {
            return;
        }

        var answer = MessageBox.Show(
            this,
            $"Tạo kế hoạch tải {catalogItemIds.Count:N0} phần video?\n\nCác video đã tải thành công sẽ được bỏ qua.",
            "Xác nhận tải theo kênh",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (answer != DialogResult.Yes)
        {
            return;
        }

        try
        {
            _downloadAllButton.Enabled = false;
            _downloadButton.Enabled = false;
            var quality = _qualityCombo.SelectedItem is VideoQuality selected
                ? selected
                : VideoQuality.BestAvailable;
            var planId = await _downloadCoordinator.CreatePlanAsync(new ChannelDownloadPlanRequestDto
            {
                ChannelId = channelId,
                CatalogItemIds = catalogItemIds,
                RequestedQuality = quality,
                OutputDirectory = _outputFolder.Text,
                SkipCompleted = true
            }).ConfigureAwait(true);
            _statusLabel.Text = $"Đã tạo kế hoạch {planId.ToString()[..8]} · downloader đang xử lý nền.";
            ClearSelection();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Unable to create channel download plan");
            ErrorDialog.Show(this, exception, "Không thể tạo kế hoạch tải theo kênh.");
        }
        finally
        {
            UpdateSelectionState();
        }
    }

    private void DownloadCoordinatorPlanChanged(object? sender, ChannelDownloadPlan plan)
    {
        if (IsDisposed || !IsHandleCreated || plan.ChannelId != _currentChannelId)
        {
            return;
        }

        void Update() => _statusLabel.Text =
            $"Kế hoạch: {plan.Status} · {plan.CompletedItems:N0}/{plan.TotalItems:N0} hoàn tất · {plan.FailedItems:N0} lỗi";
        if (InvokeRequired)
        {
            BeginInvoke(Update);
        }
        else
        {
            Update();
        }
    }

    private void SetScanBusy(bool busy)
    {
        _scanButton.Enabled = !busy;
        _stopButton.Enabled = busy;
        _savedChannels.Enabled = !busy;
        _channelInput.Enabled = !busy;
        _scanMode.Enabled = !busy;
        _downloadAllButton.Enabled = false;
        _downloadButton.Enabled = false;
        _progressBar.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        if (!busy)
        {
            _progressBar.Value = 0;
            UpdateSelectionState();
        }
    }

    private static string FormatState(ChannelCatalogState state) => state switch
    {
        ChannelCatalogState.Completed => "Đã tải",
        ChannelCatalogState.Failed => "Lỗi",
        ChannelCatalogState.MissingOutput => "Thiếu file",
        _ => "Chưa tải"
    };

    private sealed record ScanModeChoice(string Label, ChannelScanMode Mode)
    {
        public override string ToString() => Label;
    }

    private sealed record ChannelChoice(Guid? Id, string Label, string? CanonicalUrl)
    {
        public override string ToString() => Label;
    }
}
