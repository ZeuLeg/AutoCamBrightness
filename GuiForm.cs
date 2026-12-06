using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace AutoCamBrightness;

internal sealed class GuiForm : Form
{
    private readonly AppConfig _config;
    private bool _busy;
    private bool _suppressEvents;
    private readonly System.Windows.Forms.Timer _brightnessDebounce = new() { Interval = 180 };
    private (int Value, bool Preview)? _pendingBrightness;
    private bool _brightnessWriting;

    // Top bar (Language selector)
    private Label _lblAppHeader = null!;
    private Label _lblLangCaption = null!;
    private ComboBox _cmbLanguage = null!;

    // Tabs
    private TabPage _tabQuick = null!;
    private TabPage _tabCalib = null!;
    private TabPage _tabAdvanced = null!;

    // Tab 1: Quick Control
    private Button _btnAutoAdjust = null!;
    private Button _btnMeasureOnly = null!;
    private GroupBox _grpStatus = null!;
    private Label _lblHeadline = null!;
    private Label _lblMetrics = null!;
    private GroupBox _grpManualSlider = null!;
    private TrackBar _trkLiveBrightness = null!;
    private Label _lblLiveBrightnessVal = null!;
    private GroupBox _grpIntegration = null!;
    private CheckBox _chkQuickStartupWake = null!;
    private CheckBox _chkQuickPeriodic = null!;
    private NumericUpDown _numQuickMinutes = null!;
    private Label _lblQuickMinutesSuffix = null!;
    private Button _btnApplySchedule = null!;
    private Label _lblTaskBadge = null!;
    private Button _btnCreateHotkey = null!;
    private Label _lblFooter = null!;

    // Tab 2: Manual Calibration
    private Label _lblCalibModeCaption = null!;
    private ComboBox _cmbCalibMode = null!;
    private GroupBox _grpCapture = null!;
    private Button _btnCaptureCurrentLight = null!;
    private NumericUpDown _numCapturedValue = null!;
    private Label _lblCapturedUnit = null!;
    private TextBox _txtPointNote = null!;
    private Label _lblTargetBrCaption = null!;
    private TrackBar _trkPointBrightness = null!;
    private NumericUpDown _numPointBrightness = null!;
    private CheckBox _chkLivePreviewOnDrag = null!;
    private Button _btnAddOrUpdatePoint = null!;
    private DataGridView _gridCurve = null!;
    private Panel _pnlCurveChart = null!;
    private double? _lastMeasuredSensorY;
    private double? _lastMeasuredLux;
    private Button _btnDeletePoint = null!;
    private Button _btnResetCurve = null!;
    private Button _btnSaveCurve = null!;
    private Label _lblCalibHint = null!;

    // Tab 3: Advanced Settings
    private Label _hdrSensor = null!;
    private Label _lblCameraSelect = null!;
    private ComboBox _cmbCamera = null!;
    private CheckBox _chkFixedExposure = null!;
    private Label _lblExposureStep = null!;
    private NumericUpDown _numExposureStep = null!;
    private CheckBox _chkLockBacklightWb = null!;
    private CheckBox _chkWaitStable = null!;
    private Label _lblStabilityThreshold = null!;
    private NumericUpDown _numStabilityThreshold = null!;
    private Label _lblWarmupFrames = null!;
    private NumericUpDown _numWarmupFrames = null!;
    private Label _lblSampleFrames = null!;
    private NumericUpDown _numSampleFrames = null!;
    private Label _lblPeripheryWeight = null!;
    private NumericUpDown _numPeripheryWeight = null!;

    private Label _hdrBehavior = null!;
    private Label _lblMinBrightness = null!;
    private NumericUpDown _numMinBrightness = null!;
    private Label _lblMaxBrightness = null!;
    private NumericUpDown _numMaxBrightness = null!;
    private Label _lblMinThreshold = null!;
    private NumericUpDown _numMinThreshold = null!;
    private ComboBox _cmbTransition = null!;
    private ComboBox _cmbBatteryMode = null!, _cmbSaverMode = null!;
    private NumericUpDown _numBatteryCeiling = null!;
    private Label _lblBatteryMode = null!, _lblSaverMode = null!, _lblBatteryCeiling = null!;
    private Label _lblTransition = null!;
    private Label _lblWakeDelay = null!;
    private NumericUpDown _numWakeDelay = null!;
    private Label _lblCooldown = null!;
    private NumericUpDown _numCooldown = null!;

    private Label _hdrPeriodic = null!;
    private CheckBox _chkPeriodicEnabled = null!;
    private Label _lblPeriodicInterval = null!;
    private NumericUpDown _numPeriodicInterval = null!;
    private CheckBox _chkPeriodicPauseBattery = null!;
    private Label _lblIdleSkip = null!;
    private NumericUpDown _numIdleSkip = null!;
    private CheckBox _chkRespectOverride = null!;
    private Label _lblOverridePause = null!;
    private NumericUpDown _numOverridePause = null!;

    private Label _hdrLuxModel = null!;
    private Label _lblLuxScaleK = null!;
    private NumericUpDown _numLuxScaleK = null!;
    private Label _lblLuxGamma = null!;
    private NumericUpDown _numLuxGamma = null!;

    private Button _btnSaveAdv = null!;
    private Button _btnOpenLog = null!;
    private Button _btnOpenConfig = null!;
    private Label _lblAdvStatus = null!;

    public GuiForm(AppConfig config)
    {
        _config = config;

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(640, 620);
        Size = new Size(660, 645);
        Font = new Font("Segoe UI", 9F, FontStyle.Regular);

        var topBar = BuildTopHeaderBar();

        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Padding = new Point(12, 6)
        };

        _tabQuick = new TabPage();
        _tabCalib = new TabPage();
        _tabAdvanced = new TabPage();

        BuildQuickTab(_tabQuick);
        BuildCalibrationTab(_tabCalib);
        BuildAdvancedTab(_tabAdvanced);

        tabs.TabPages.Add(_tabQuick);
        tabs.TabPages.Add(_tabCalib);
        tabs.TabPages.Add(_tabAdvanced);

        Controls.Add(tabs);
        Controls.Add(topBar);

        LoadConfigIntoControls();
        ApplyLocalization();
        RefreshCurrentScreenBrightnessSlider();
        Shown += OnFormFirstShown;
        _brightnessDebounce.Tick += async (_, _) => await FlushBrightnessRequestAsync();
        FormClosing += (_, e) =>
        {
            if (_busy || _brightnessWriting || _pendingBrightness is not null)
            {
                e.Cancel = true;
                _lblHeadline.Text = I18n.T("Waiting for the brightness request to finish.",
                    "Parlaklık isteğinin tamamlanması bekleniyor.");
            }
        };
        FormClosed += (_, _) => _brightnessDebounce.Dispose();
    }

    private Panel BuildTopHeaderBar()
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 38,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(12, 5, 12, 4)
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165F));

        _lblAppHeader = new Label
        {
            Text = "AutoCamBrightness",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI Semibold", 10.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(35, 95, 190)
        };

        _lblLangCaption = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 0, 6, 0)
        };

        _cmbLanguage = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill
        };
        _cmbLanguage.Items.AddRange(["Auto (System)", "English", "Türkçe"]);
        _cmbLanguage.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _config.Language = _cmbLanguage.SelectedIndex switch
            {
                1 => "en",
                2 => "tr",
                _ => "auto"
            };
            I18n.ApplyLanguageSetting(_config.Language);
            if (!SaveConfig()) return;
            ApplyLocalization();
        };

        bar.Controls.Add(_lblAppHeader, 0, 0);
        bar.Controls.Add(_lblLangCaption, 1, 0);
        bar.Controls.Add(_cmbLanguage, 2, 0);

        var wrapper = new Panel { Dock = DockStyle.Top, Height = 38 };
        wrapper.Controls.Add(bar);
        return wrapper;
    }

    private void BuildQuickTab(TabPage page)
    {
        page.Padding = new Padding(16);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 6
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 8F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 134F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));

        _btnAutoAdjust = new Button
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(40, 108, 214),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Semibold", 10.5F, FontStyle.Bold),
            Margin = new Padding(0, 0, 8, 0),
            Cursor = Cursors.Hand
        };
        _btnAutoAdjust.FlatAppearance.BorderSize = 0;
        _btnAutoAdjust.Click += async (_, _) => await RunActionAsync(applyBrightness: true);

        _btnMeasureOnly = new Button
        {
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.System,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            Margin = new Padding(4, 0, 0, 0),
            Cursor = Cursors.Hand
        };
        _btnMeasureOnly.Click += async (_, _) => await RunActionAsync(applyBrightness: false);

        _grpStatus = new GroupBox
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12)
        };
        var statusInner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        statusInner.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
        statusInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _lblHeadline = new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold),
            AutoEllipsis = true
        };

        _lblMetrics = new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9F, FontStyle.Regular)
        };

        statusInner.Controls.Add(_lblHeadline, 0, 0);
        statusInner.Controls.Add(_lblMetrics, 0, 1);
        _grpStatus.Controls.Add(statusInner);

        _grpManualSlider = new GroupBox
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 6, 10, 6)
        };
        var sliderPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        sliderPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        sliderPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64F));

        _trkLiveBrightness = new TrackBar
        {
            Minimum = 0,
            Maximum = 100,
            TickFrequency = 10,
            Dock = DockStyle.Fill
        };
        _lblLiveBrightnessVal = new Label
        {
            Text = "--%",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold)
        };
        _trkLiveBrightness.Scroll += (_, _) =>
        {
            if (_suppressEvents) return;
            QueueBrightness(_trkLiveBrightness.Value, preview: false);
        };

        sliderPanel.Controls.Add(_trkLiveBrightness, 0, 0);
        sliderPanel.Controls.Add(_lblLiveBrightnessVal, 1, 0);
        _grpManualSlider.Controls.Add(sliderPanel);

        _grpIntegration = new GroupBox
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 6, 12, 6)
        };
        var integLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3
        };
        integLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        integLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 175F));
        integLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
        integLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
        integLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _chkQuickStartupWake = new CheckBox
        {
            Dock = DockStyle.Fill,
            AutoSize = false
        };

        _btnCreateHotkey = new Button
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(6, 2, 0, 2),
            Cursor = Cursors.Hand
        };
        _btnCreateHotkey.Click += (_, _) => CreateHotkeyFromGui();

        var periodicRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0)
        };

        _chkQuickPeriodic = new CheckBox
        {
            AutoSize = true,
            Margin = new Padding(0, 7, 4, 0)
        };
        _numQuickMinutes = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 240,
            Value = 5,
            Width = 62,
            Margin = new Padding(2, 5, 6, 0)
        };
        _lblQuickMinutesSuffix = new Label
        {
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 0)
        };

        _chkQuickPeriodic.CheckedChanged += (_, _) =>
        {
            _numQuickMinutes.Enabled = _chkQuickPeriodic.Checked;
            if (_suppressEvents) return;
            _suppressEvents = true;
            _chkPeriodicEnabled.Checked = _chkQuickPeriodic.Checked;
            UpdatePeriodicControlsEnabled();
            _suppressEvents = false;
        };

        _numQuickMinutes.ValueChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _suppressEvents = true;
            _numPeriodicInterval.Value = _numQuickMinutes.Value;
            _suppressEvents = false;
        };

        periodicRow.Controls.Add(_chkQuickPeriodic);
        periodicRow.Controls.Add(_numQuickMinutes);
        periodicRow.Controls.Add(_lblQuickMinutesSuffix);

        _btnApplySchedule = new Button
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(36, 132, 84),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold),
            Margin = new Padding(6, 3, 0, 3),
            Cursor = Cursors.Hand
        };
        _btnApplySchedule.FlatAppearance.BorderSize = 0;
        _btnApplySchedule.Click += (_, _) => ApplyQuickScheduleSettings();

        _lblTaskBadge = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI Semibold", 8.5F, FontStyle.Bold)
        };

        integLayout.Controls.Add(_chkQuickStartupWake, 0, 0);
        integLayout.Controls.Add(_btnCreateHotkey, 1, 0);
        integLayout.Controls.Add(periodicRow, 0, 1);
        integLayout.Controls.Add(_btnApplySchedule, 1, 1);
        integLayout.SetColumnSpan(_lblTaskBadge, 2);
        integLayout.Controls.Add(_lblTaskBadge, 0, 2);
        _grpIntegration.Controls.Add(integLayout);

        _lblFooter = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = SystemColors.GrayText
        };

        layout.Controls.Add(_btnAutoAdjust, 0, 0);
        layout.Controls.Add(_btnMeasureOnly, 1, 0);
        layout.SetColumnSpan(_grpStatus, 2);
        layout.Controls.Add(_grpStatus, 0, 2);
        layout.SetColumnSpan(_grpManualSlider, 2);
        layout.Controls.Add(_grpManualSlider, 0, 3);
        layout.SetColumnSpan(_grpIntegration, 2);
        layout.Controls.Add(_grpIntegration, 0, 4);
        layout.SetColumnSpan(_lblFooter, 2);
        layout.Controls.Add(_lblFooter, 0, 5);

        page.Controls.Add(layout);
    }

    private void BuildCalibrationTab(TabPage page)
    {
        page.Padding = new Padding(12);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 172F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));

        var modeBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 0)
        };
        _lblCalibModeCaption = new Label
        {
            AutoSize = true,
            Margin = new Padding(0, 5, 8, 0),
            Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold)
        };
        _cmbCalibMode = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 415
        };
        _cmbCalibMode.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _config.Mode = _cmbCalibMode.SelectedIndex == 0
                ? CalibrationMode.DirectSensorY
                : CalibrationMode.EstimatedLux;
            if (!SaveConfig()) return;
            RefreshCalibrationGridFromConfig();
        };
        modeBar.Controls.Add(_lblCalibModeCaption);
        modeBar.Controls.Add(_cmbCalibMode);

        _grpCapture = new GroupBox
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 8, 10, 8)
        };
        var capGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 3
        };
        capGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190F));
        capGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105F));
        capGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        capGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165F));
        capGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
        capGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
        capGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _btnCaptureCurrentLight = new Button
        {
            Dock = DockStyle.Fill,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold)
        };
        _btnCaptureCurrentLight.Click += async (_, _) => await CapturePointFromCameraAsync();

        _numCapturedValue = new NumericUpDown
        {
            DecimalPlaces = 1,
            Minimum = 0,
            Maximum = 10000,
            Increment = 1.0M,
            Dock = DockStyle.Fill,
            Margin = new Padding(6, 5, 4, 4)
        };

        var notePanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        _lblCapturedUnit = new Label
        {
            AutoSize = true,
            Margin = new Padding(2, 8, 4, 0)
        };
        _txtPointNote = new TextBox
        {
            Width = 105,
            Margin = new Padding(0, 5, 0, 0)
        };
        notePanel.Controls.Add(_lblCapturedUnit);
        notePanel.Controls.Add(_txtPointNote);

        _chkLivePreviewOnDrag = new CheckBox
        {
            Checked = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(4, 4, 0, 0)
        };

        _lblTargetBrCaption = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };

        _numPointBrightness = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 100,
            Value = 70,
            Dock = DockStyle.Fill,
            Margin = new Padding(6, 8, 4, 4)
        };

        _trkPointBrightness = new TrackBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 70,
            TickFrequency = 10,
            Dock = DockStyle.Fill
        };

        _trkPointBrightness.Scroll += (_, _) =>
        {
            _numPointBrightness.Value = _trkPointBrightness.Value;
            // ValueChanged handles live preview once, not twice per slider event.
        };

        _numPointBrightness.ValueChanged += (_, _) =>
        {
            int v = (int)_numPointBrightness.Value;
            if (_trkPointBrightness.Value != v)
            {
                _trkPointBrightness.Value = v;
            }
            if (_chkLivePreviewOnDrag.Checked && !_suppressEvents)
            {
                QueueBrightness(v, preview: true);
            }
        };

        _chkLivePreviewOnDrag.CheckedChanged += (_, _) =>
        {
            if (!_chkLivePreviewOnDrag.Checked && _pendingBrightness is { Preview: true })
            {
                _pendingBrightness = null;
                _brightnessDebounce.Stop();
                UpdateBrightnessControlAvailability();
            }
        };

        _btnAddOrUpdatePoint = new Button
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(36, 132, 84),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(4, 4, 0, 4)
        };
        _btnAddOrUpdatePoint.FlatAppearance.BorderSize = 0;
        _btnAddOrUpdatePoint.Click += (_, _) => AddOrUpdateCalibrationPoint();

        _lblCalibHint = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = SystemColors.GrayText,
            Font = new Font("Segoe UI", 8.25F, FontStyle.Regular)
        };

        capGrid.Controls.Add(_btnCaptureCurrentLight, 0, 0);
        capGrid.Controls.Add(_numCapturedValue, 1, 0);
        capGrid.Controls.Add(notePanel, 2, 0);
        capGrid.Controls.Add(_chkLivePreviewOnDrag, 3, 0);

        capGrid.Controls.Add(_lblTargetBrCaption, 0, 1);
        capGrid.Controls.Add(_numPointBrightness, 1, 1);
        capGrid.Controls.Add(_trkPointBrightness, 2, 1);
        capGrid.Controls.Add(_btnAddOrUpdatePoint, 3, 1);

        capGrid.SetColumnSpan(_lblCalibHint, 4);
        capGrid.Controls.Add(_lblCalibHint, 0, 2);
        _grpCapture.Controls.Add(capGrid);

        _gridCurve = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = true,
            AllowUserToDeleteRows = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            RowHeadersVisible = false,
            BackgroundColor = SystemColors.Window,
            Margin = new Padding(0, 0, 6, 0)
        };
        _gridCurve.CellEndEdit += (_, _) => _pnlCurveChart?.Invalidate();

        _pnlCurveChart = new DoubleBufferedPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(248, 250, 253),
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(6, 0, 0, 0)
        };
        _pnlCurveChart.Paint += OnPaintCurveChart;
        _pnlCurveChart.Resize += (_, _) => _pnlCurveChart.Invalidate();

        var curveSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        curveSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56F));
        curveSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44F));
        curveSplit.Controls.Add(_gridCurve, 0, 0);
        curveSplit.Controls.Add(_pnlCurveChart, 1, 0);

        var bottomBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 0)
        };

        _btnSaveCurve = new Button
        {
            Width = 140,
            Height = 30,
            BackColor = Color.FromArgb(40, 108, 214),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };
        _btnSaveCurve.FlatAppearance.BorderSize = 0;
        _btnSaveCurve.Click += (_, _) => SaveGridToConfig(showToast: true);

        _btnResetCurve = new Button
        {
            Width = 160,
            Height = 30,
            Margin = new Padding(0, 0, 8, 0)
        };
        _btnResetCurve.Click += (_, _) => ResetCurveToDefaults();

        _btnDeletePoint = new Button
        {
            Width = 135,
            Height = 30,
            Margin = new Padding(0, 0, 8, 0)
        };
        _btnDeletePoint.Click += (_, _) => DeleteSelectedGridRow();

        bottomBar.Controls.Add(_btnSaveCurve);
        bottomBar.Controls.Add(_btnResetCurve);
        bottomBar.Controls.Add(_btnDeletePoint);

        root.Controls.Add(modeBar, 0, 0);
        root.Controls.Add(_grpCapture, 0, 1);
        root.Controls.Add(curveSplit, 0, 2);
        root.Controls.Add(bottomBar, 0, 3);

        page.Controls.Add(root);
    }

    private void BuildAdvancedTab(TabPage page)
    {
        page.Padding = new Padding(12);

        var scrollPanel = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Padding = new Padding(4)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));

        int row = 0;
        Label AddHeader()
        {
            var lbl = new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI Semibold", 9.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(35, 95, 190),
                Margin = new Padding(0, row == 0 ? 2 : 12, 0, 4)
            };
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(lbl, 0, row);
            grid.SetColumnSpan(lbl, 2);
            row++;
            return lbl;
        }

        Label AddRow(Control control)
        {
            var lbl = new Label
            {
                AutoSize = true,
                Margin = new Padding(0, 6, 8, 4)
            };
            control.Margin = new Padding(0, 3, 0, 3);
            control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(lbl, 0, row);
            grid.Controls.Add(control, 1, row);
            row++;
            return lbl;
        }

        void AddCheckRow(CheckBox chk)
        {
            chk.AutoSize = true;
            chk.Margin = new Padding(0, 4, 0, 4);
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(chk, 0, row);
            grid.SetColumnSpan(chk, 2);
            row++;
        }

        _hdrSensor = AddHeader();

        _cmbCamera = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        _lblCameraSelect = AddRow(_cmbCamera);

        _chkFixedExposure = new CheckBox();
        AddCheckRow(_chkFixedExposure);

        _numExposureStep = new NumericUpDown { Minimum = -11, Maximum = -1, Value = -5 };
        _lblExposureStep = AddRow(_numExposureStep);

        _chkLockBacklightWb = new CheckBox();
        AddCheckRow(_chkLockBacklightWb);

        _chkWaitStable = new CheckBox();
        AddCheckRow(_chkWaitStable);

        _numStabilityThreshold = new NumericUpDown { DecimalPlaces = 1, Increment = 0.2M, Minimum = 0.2M, Maximum = 10.0M, Value = 1.2M };
        _lblStabilityThreshold = AddRow(_numStabilityThreshold);

        _numWarmupFrames = new NumericUpDown { Minimum = 2, Maximum = 40, Value = 10 };
        _lblWarmupFrames = AddRow(_numWarmupFrames);

        _numSampleFrames = new NumericUpDown { Minimum = 1, Maximum = 25, Value = 6 };
        _lblSampleFrames = AddRow(_numSampleFrames);

        _numPeripheryWeight = new NumericUpDown { Minimum = 0, Maximum = 100, Increment = 5, Value = 75 };
        _lblPeripheryWeight = AddRow(_numPeripheryWeight);

        _hdrBehavior = AddHeader();

        _numMinBrightness = new NumericUpDown { Minimum = 0, Maximum = 100, Value = 10 };
        _lblMinBrightness = AddRow(_numMinBrightness);

        _numMaxBrightness = new NumericUpDown { Minimum = 0, Maximum = 100, Value = 100 };
        _lblMaxBrightness = AddRow(_numMaxBrightness);

        _numMinThreshold = new NumericUpDown { Minimum = 0, Maximum = 25, Value = 2 };
        _lblMinThreshold = AddRow(_numMinThreshold);

        _cmbTransition = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        _lblTransition = AddRow(_cmbTransition);

        _cmbBatteryMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        _lblBatteryMode = AddRow(_cmbBatteryMode);
        _numBatteryCeiling = new NumericUpDown { Minimum = 1, Maximum = 100, Value = 40 };
        _lblBatteryCeiling = AddRow(_numBatteryCeiling);
        _cmbSaverMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        _lblSaverMode = AddRow(_cmbSaverMode);
        _cmbBatteryMode.SelectedIndexChanged += (_, _) =>
            _numBatteryCeiling.Enabled = _cmbBatteryMode.SelectedIndex == (int)BatteryBrightnessMode.Eco;

        _numWakeDelay = new NumericUpDown { Minimum = 0, Maximum = 15000, Increment = 100, Value = 1200 };
        _lblWakeDelay = AddRow(_numWakeDelay);

        _numCooldown = new NumericUpDown { Minimum = 0, Maximum = 300, Value = 12 };
        _lblCooldown = AddRow(_numCooldown);

        _hdrPeriodic = AddHeader();

        _chkPeriodicEnabled = new CheckBox();
        AddCheckRow(_chkPeriodicEnabled);

        _numPeriodicInterval = new NumericUpDown { Minimum = 1, Maximum = 240, Value = 5 };
        _lblPeriodicInterval = AddRow(_numPeriodicInterval);

        _chkPeriodicPauseBattery = new CheckBox();
        AddCheckRow(_chkPeriodicPauseBattery);

        _numIdleSkip = new NumericUpDown { Minimum = 0, Maximum = 240, Value = 10 };
        _lblIdleSkip = AddRow(_numIdleSkip);

        _chkRespectOverride = new CheckBox();
        AddCheckRow(_chkRespectOverride);

        _numOverridePause = new NumericUpDown { Minimum = 1, Maximum = 600, Increment = 5, Value = 30 };
        _lblOverridePause = AddRow(_numOverridePause);

        _chkPeriodicEnabled.CheckedChanged += (_, _) => UpdatePeriodicControlsEnabled();
        _chkRespectOverride.CheckedChanged += (_, _) => UpdatePeriodicControlsEnabled();

        _hdrLuxModel = AddHeader();

        _numLuxScaleK = new NumericUpDown { DecimalPlaces = 3, Increment = 0.5M, Minimum = 1.0M, Maximum = 100.0M, Value = 15.427M };
        _lblLuxScaleK = AddRow(_numLuxScaleK);

        _numLuxGamma = new NumericUpDown { DecimalPlaces = 4, Increment = 0.01M, Minimum = 0.1M, Maximum = 1.5M, Value = 0.2936M };
        _lblLuxGamma = AddRow(_numLuxGamma);

        var bottomPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 42,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 6, 0, 0)
        };

        _btnSaveAdv = new Button
        {
            Width = 185,
            Height = 30,
            BackColor = Color.FromArgb(40, 108, 214),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };
        _btnSaveAdv.FlatAppearance.BorderSize = 0;
        _btnSaveAdv.Click += (_, _) => SaveAdvancedSettings();

        _btnOpenLog = new Button
        {
            Width = 135,
            Height = 30,
            Margin = new Padding(0, 0, 8, 0)
        };
        _btnOpenLog.Click += (_, _) => OpenFileInNotepad(Path.Combine(AppConfig.AppDirectory, "last_runs.log"));

        _btnOpenConfig = new Button
        {
            Width = 120,
            Height = 30,
            Margin = new Padding(0, 0, 8, 0)
        };
        _btnOpenConfig.Click += (_, _) => OpenFileInNotepad(AppConfig.ConfigPath);

        _lblAdvStatus = new Label
        {
            AutoSize = true,
            ForeColor = Color.FromArgb(30, 130, 75),
            Margin = new Padding(0, 6, 12, 0)
        };

        bottomPanel.Controls.Add(_btnSaveAdv);
        bottomPanel.Controls.Add(_btnOpenLog);
        bottomPanel.Controls.Add(_btnOpenConfig);
        bottomPanel.Controls.Add(_lblAdvStatus);

        scrollPanel.Controls.Add(grid);
        page.Controls.Add(scrollPanel);
        page.Controls.Add(bottomPanel);
    }

    private void ApplyLocalization()
    {
        _suppressEvents = true;
        try
        {
            Text = I18n.T(
                "AutoCamBrightness — Control & Calibration",
                "AutoCamBrightness — Kontrol ve Kalibrasyon");

            _lblLangCaption.Text = I18n.T("Language:", "Dil:");
            int langIdx = _config.Language switch
            {
                "en" => 1,
                "tr" => 2,
                _ => 0
            };
            _cmbLanguage.Items[0] = I18n.T("Auto (System)", "Otomatik (Sistem)");
            _cmbLanguage.SelectedIndex = langIdx;

            _tabQuick.Text = I18n.T("Quick Control", "Hızlı Kontrol");
            _tabCalib.Text = I18n.T("Manual Calibration", "Manuel Kalibrasyon");
            _tabAdvanced.Text = I18n.T("Advanced Settings", "Gelişmiş Ayarlar");

            // Tab 1
            _btnAutoAdjust.Text = I18n.T("Auto-Adjust Brightness Now", "Parlaklığı Şimdi Otomatik Ayarla");
            _btnMeasureOnly.Text = I18n.T("Measure Only (Test)", "Sadece Işığı Ölç (Test)");
            _grpStatus.Text = I18n.T("Latest Measurement & Status", "Son Ölçüm ve Durum");
            _lblHeadline.Text = I18n.T(
                "Ready. Click the button above to measure ambient light.",
                "Hazır. Ölçüm yapmak için yukarıdaki butona basın.");
            _lblMetrics.Text = I18n.T(
                "Sensor luminance, estimated lux, and calculated brightness appear here after measurement.\nUse the 'Manual Calibration' tab to customize the brightness curve for your room.",
                "Aktif kalibrasyon modu ve sensör detayları ölçüm sonrasında burada gösterilir.\nOdaya göre ince ayar yapmak için üstteki 'Manuel Kalibrasyon' sekmesini kullanabilirsiniz.");
            _grpManualSlider.Text = I18n.T("Live Screen Brightness Slider", "Anlık Manuel Ekran Parlaklığı Kontrolü");
            _grpIntegration.Text = I18n.T("Automatic Adjustment & Schedule Options", "Otomatik Ayarlama ve Zamanlama Seçenekleri");
            _chkQuickStartupWake.Text = I18n.T(
                "Auto-adjust at PC startup & wake from sleep/hibernate",
                "Bilgisayar açılışında ve uykudan / hazırda beklemeden uyanınca otomatik ayarla");
            _chkQuickPeriodic.Text = I18n.T("Auto-adjust every", "Her");
            _lblQuickMinutesSuffix.Text = I18n.T("minutes while PC is in use", "dakikada bir ortamı ölçüp otomatik ayarla");
            _btnApplySchedule.Text = I18n.T("Save Auto Schedule", "Otomatik Ayarı Uygula");
            _btnCreateHotkey.Text = I18n.T("Add Ctrl+Alt+B Hotkey", "Ctrl+Alt+B Kısayolu");
            RefreshTaskStatusBadge();
            _lblFooter.Text = I18n.T(
                "Tip: Closing this window exits completely (zero background usage). Hotkey: Ctrl + Alt + B",
                "İpucu: Bu pencereyi kapattığınızda uygulama arka planda çalışmaz. Klavye kısayolu: Ctrl + Alt + B");

            // Tab 2
            _lblCalibModeCaption.Text = I18n.T("Calibration Mode:", "Kalibrasyon Modu:");
            int modeIdx = _config.Mode == CalibrationMode.DirectSensorY ? 0 : 1;
            _cmbCalibMode.Items.Clear();
            _cmbCalibMode.Items.Add(I18n.T(
                "Direct Camera Sensor (Y: 0–255 → Brightness %) [Recommended]",
                "Doğrudan Kamera Sensörü (Y: 0–255 → % Parlaklık) [Önerilen - En Kararlı]"));
            _cmbCalibMode.Items.Add(I18n.T(
                "Estimated Lux Curve (Lux → Brightness %)",
                "Tahmini Lux Eğrisi (Lux → % Parlaklık)"));
            _cmbCalibMode.SelectedIndex = modeIdx;

            _grpCapture.Text = I18n.T(
                "Measure Current Lighting & Add / Update Calibration Point",
                "Bulunduğunuz Ortamı Ölçerek Kalibrasyon Noktası Ekle / Güncelle");
            _btnCaptureCurrentLight.Text = I18n.T("1. Measure Current Light", "1. Şu Anki Işığı Ölç");
            _txtPointNote.PlaceholderText = I18n.T("e.g. 44 Lux Room", "Örn: 44 Lux Oda");
            _chkLivePreviewOnDrag.Text = I18n.T("Live preview slider", "Sürgüde canlı önizle");
            _lblTargetBrCaption.Text = I18n.T("Desired Brightness (%):", "İstediğiniz Parlaklık (%):");
            _btnAddOrUpdatePoint.Text = I18n.T("2. Add / Save Point", "2. Eğriye Ekle / Kaydet");
            _lblCalibHint.ForeColor = SystemColors.GrayText;
            _lblCalibHint.Text = I18n.T(
                "How to calibrate: Set your room lighting -> click '1. Measure Current Light' -> drag the slider to pick your preferred screen brightness -> click '2. Add / Save Point'. (3–4 points for dark, dim, normal, and bright are enough.)",
                "Nasıl kalibre edilir: Odayı istediğiniz ışığa getirin -> '1. Şu Anki Işığı Ölç'e basın -> Sürgüyle gözünüze en rahat gelen parlaklığı seçin -> '2. Eğriye Ekle / Kaydet'e basın. (Karanlık, normal ve aydınlık için 3-4 nokta yeterlidir.)");

            _btnSaveCurve.Text = I18n.T("Save Table", "Tabloyu Kaydet");
            _btnResetCurve.Text = I18n.T("Reset Default Curve", "Varsayılan Eğriye Dön");
            _btnDeletePoint.Text = I18n.T("Delete Selected", "Seçili Satırı Sil");

            // Tab 3
            _hdrSensor.Text = I18n.T("Camera Sensor Stability & Exposure", "Kamera Sensör Kararlılığı ve Pozlama");
            _lblCameraSelect.Text = I18n.T("Camera Device:", "Kullanılacak Kamera:");
            PopulateCameraDropdown();
            _chkFixedExposure.Text = I18n.T(
                "Use Fixed Manual Exposure (Recommended — prevents Auto-Exposure drift)",
                "Sabit Manuel Pozlama kullan (Önerilen — Otomatik Pozlama yanılgısını önler)");
            _lblExposureStep.Text = I18n.T(
                "Fixed Exposure Step (Log2 sec; -5 = 1/32s, -4 brighter, -6 darker):",
                "Sabit Pozlama Adımı (Log2 sn; -5 = 1/32sn, -4 daha aydınlık, -6 daha kısık):");
            _chkLockBacklightWb.Text = I18n.T(
                "Lock Backlight Compensation & Auto White Balance during capture",
                "Ölçüm sırasında Arka Işık Telafisi ve Otomatik Beyaz Dengesini kilitle");
            _chkWaitStable.Text = I18n.T(
                "Wait for exposure to stabilize before sampling frames",
                "Pozlama oturana kadar bekle (Kareler arası fark dengelenmeden ölçüm alma)");
            _lblStabilityThreshold.Text = I18n.T(
                "Exposure Stability Threshold (max ΔY between frames):",
                "Pozlama Kararlılık Eşiği (ΔY fark sınırı):");
            _lblWarmupFrames.Text = I18n.T("Warm-up Frames (discarded initially):", "Isınma (Çöpe Atılan İlk) Kare Sayısı:");
            _lblSampleFrames.Text = I18n.T("Sampled Frames (averaged):", "Ortalaması Alınan Örnek Kare Sayısı:");
            _lblPeripheryWeight.Text = I18n.T(
                "Periphery / Ceiling Weight (% — mitigates screen reflection):",
                "Çevre / Tavan Bölgesi Ağırlığı (% — Ekran yansıması koruması):");

            _hdrBehavior.Text = I18n.T("Brightness Limits & Runtime Behavior", "Parlaklık Sınırları ve Çalışma Davranışı");
            _lblMinBrightness.Text = I18n.T("Minimum Screen Brightness (%):", "Minimum Ekran Parlaklığı (%):");
            _lblMaxBrightness.Text = I18n.T("Maximum Screen Brightness (%):", "Maksimum Ekran Parlaklığı (%):");
            _lblMinThreshold.Text = I18n.T(
                "Minimum Change Threshold (% — ignore smaller changes):",
                "Minimum Değişim Eşiği (% — Fark bundan küçükse dokunma):");
            _lblTransition.Text = I18n.T("Brightness transition:", "Parlaklık geçişi:");
            int transitionIndex = _cmbTransition.SelectedIndex >= 0 ? _cmbTransition.SelectedIndex : (int)_config.EffectiveTransitionMode;
            _cmbTransition.Items.Clear();
            _cmbTransition.Items.AddRange(I18n.IsTr
                ? new object[] { "Anında", "Hızlı", "Doğal (5–20 sn)", "Çok yavaş (15–30 sn)" }
                : new object[] { "Instant", "Fast", "Natural (5–20 s)", "Subtle (15–30 s)" });
            _cmbTransition.SelectedIndex = Math.Clamp(transitionIndex, 0, 3);
            _lblBatteryMode.Text = I18n.T("On battery power:", "Pil kullanırken:");
            _lblBatteryCeiling.Text = I18n.T("Battery maximum brightness (%):", "Pilde maksimum parlaklık (%):");
            _lblSaverMode.Text = I18n.T("Windows Energy Saver:", "Windows Enerji Tasarrufu:");
            int batteryIndex = _cmbBatteryMode.SelectedIndex < 0 ? (int)_config.BatteryMode : _cmbBatteryMode.SelectedIndex;
            int saverIndex = _cmbSaverMode.SelectedIndex < 0 ? (int)_config.EnergySaverMode : _cmbSaverMode.SelectedIndex;
            _cmbBatteryMode.Items.Clear();
            _cmbBatteryMode.Items.AddRange(I18n.IsTr
                ? new object[] { "Normal", "Enerji tasarruflu", "Otomatik ayarlamayı durdur" }
                : new object[] { "Normal", "Energy-efficient", "Pause automatic adjustment" });
            _cmbSaverMode.Items.Clear();
            _cmbSaverMode.Items.AddRange(I18n.IsTr
                ? new object[] { "Otomatik ayarlamayı durdur", "Yalnızca azalt", "Normal" }
                : new object[] { "Pause automatic adjustment", "Dim only", "Normal" });
            _cmbBatteryMode.SelectedIndex = Math.Clamp(batteryIndex, 0, 2);
            _cmbSaverMode.SelectedIndex = Math.Clamp(saverIndex, 0, 2);
            _lblWakeDelay.Text = I18n.T("Startup / Wake Delay (ms):", "Açılış / Uykudan Uyanış Gecikmesi (ms):");
            _lblCooldown.Text = I18n.T("Auto-Trigger Cooldown (sec):", "Otomatik Tetikleme Cooldown Süresi (sn):");

            _hdrPeriodic.Text = I18n.T("Periodic Measurement (adapts to changing light)", "Periyodik Ölçüm (değişen ışığa uyum sağlar)");
            _chkPeriodicEnabled.Text = I18n.T(
                "Re-measure periodically while the PC is in use (webcam LED blinks briefly each time)",
                "Bilgisayar kullanılırken periyodik olarak yeniden ölç (her ölçümde kamera ışığı kısa süre yanar)");
            _lblPeriodicInterval.Text = I18n.T("Measurement interval (minutes):", "Ölçüm aralığı (dakika):");
            _chkPeriodicPauseBattery.Text = I18n.T("Pause periodic measurement on battery power", "Pil modundayken periyodik ölçümü duraklat");
            _lblIdleSkip.Text = I18n.T("Skip if no keyboard/mouse input for (min, 0 = never):", "Klavye/fare kullanılmıyorsa atla (dk, 0 = hiç atlama):");
            _chkRespectOverride.Text = I18n.T(
                "Respect manual changes (if I change brightness myself, pause automatic adjustments)",
                "Manuel ayarıma saygı göster (parlaklığı kendim değiştirirsem otomatik ayarı duraklat)");
            _lblOverridePause.Text = I18n.T("Pause duration after manual change (minutes):", "Manuel değişiklikten sonra duraklatma süresi (dakika):");

            _hdrLuxModel.Text = I18n.T("Lux Conversion Coefficients (Y = K × Lux^Gamma)", "Lux Dönüşüm Katsayıları (Y = K × Lux^Gamma)");
            _lblLuxScaleK.Text = I18n.T("Lux Scale Factor (K):", "Lux Ölçek Katsayısı (K):");
            _lblLuxGamma.Text = I18n.T("Lux Gamma Exponent (Gamma):", "Lux Gama Üssü (Gamma):");

            _btnSaveAdv.Text = I18n.T("Save Advanced Settings", "Gelişmiş Ayarları Kaydet");
            _btnOpenLog.Text = I18n.T("Open Log File", "Log Dosyasını Aç");
            _btnOpenConfig.Text = I18n.T("Open config.json", "config.json Aç");

            RefreshCalibrationGridFromConfig();
            RefreshCurrentScreenBrightnessSlider();
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void LoadConfigIntoControls()
    {
        _suppressEvents = true;
        try
        {
            _chkFixedExposure.Checked = _config.UseFixedExposureIfSupported;
            _numExposureStep.Value = Math.Clamp(_config.FixedExposureLog2Sec, -11, -1);
            _chkLockBacklightWb.Checked = _config.LockBacklightAndWhiteBalance;
            _chkWaitStable.Checked = _config.WaitForStableExposure;
            _numStabilityThreshold.Value = (decimal)Math.Clamp(_config.StabilityThresholdY, 0.2, 10.0);
            _numWarmupFrames.Value = Math.Clamp(_config.WarmupFrames, 2, 40);
            _numSampleFrames.Value = Math.Clamp(_config.SampleFrames, 1, 25);
            _numPeripheryWeight.Value = Math.Clamp(_config.PeripheryWeightPercent, 0, 100);

            _numMinBrightness.Value = Math.Clamp(_config.MinBrightness, 0, 100);
            _numMaxBrightness.Value = Math.Clamp(_config.MaxBrightness, 0, 100);
            _numMinThreshold.Value = Math.Clamp(_config.MinChangeThreshold, 0, 25);
            if (_cmbTransition.Items.Count > 0) _cmbTransition.SelectedIndex = (int)_config.EffectiveTransitionMode;
            if (_cmbBatteryMode.Items.Count > 0) _cmbBatteryMode.SelectedIndex = (int)_config.BatteryMode;
            if (_cmbSaverMode.Items.Count > 0) _cmbSaverMode.SelectedIndex = (int)_config.EnergySaverMode;
            _numBatteryCeiling.Value = _config.BatteryMaxBrightness;
            _numWakeDelay.Value = Math.Clamp(_config.WakeDelayMs, 0, 15000);
            _numCooldown.Value = Math.Clamp(_config.CooldownSeconds, 0, 300);
            _chkPeriodicEnabled.Checked = _config.PeriodicEnabled;
            _numPeriodicInterval.Value = Math.Clamp(_config.PeriodicIntervalMinutes, 1, 240);
            _chkQuickPeriodic.Checked = _config.PeriodicEnabled;
            _numQuickMinutes.Value = Math.Clamp(_config.PeriodicIntervalMinutes, 1, 240);
            _numQuickMinutes.Enabled = _config.PeriodicEnabled;
            // Scheduler state is refreshed separately.
            _chkPeriodicPauseBattery.Checked = _config.PeriodicPauseOnBattery;
            _numIdleSkip.Value = Math.Clamp(_config.PeriodicSkipWhenIdleMinutes, 0, 240);
            _chkRespectOverride.Checked = _config.RespectManualOverride;
            _numOverridePause.Value = Math.Clamp(_config.ManualOverridePauseMinutes, 1, 600);
            UpdatePeriodicControlsEnabled();
            _numLuxScaleK.Value = (decimal)Math.Clamp(_config.LuxCalibrationScaleK, 1.0, 100.0);
            _numLuxGamma.Value = (decimal)Math.Clamp(_config.LuxCalibrationGamma, 0.1, 1.5);
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void RefreshCalibrationGridFromConfig()
    {
        _gridCurve.Columns.Clear();
        _gridCurve.Rows.Clear();

        if (_config.Mode == CalibrationMode.DirectSensorY)
        {
            _lblCapturedUnit.Text = I18n.T("Sensor Y | Note:", "Sensör Y | Not:");
            _numCapturedValue.Maximum = 255;

            _gridCurve.Columns.Add("ColX", I18n.T("Camera Sensor Y (0 - 255)", "Kamera Sensör Y (0 - 255)"));
            _gridCurve.Columns.Add("ColBr", I18n.T("Target Brightness (%)", "Hedef Ekran Parlaklığı (%)"));
            _gridCurve.Columns.Add("ColNote", I18n.T("Note / Lux Reference", "Not / Telefon Lux Karşılığı"));

            foreach (var pt in _config.SensorCurve)
            {
                _gridCurve.Rows.Add(pt.SensorY.ToString("0.0", CultureInfo.InvariantCulture), pt.Brightness.ToString(), pt.Note);
            }
        }
        else
        {
            _lblCapturedUnit.Text = I18n.T("Est. Lux | Note:", "Tahmini Lux | Not:");
            _numCapturedValue.Maximum = 10000;

            _gridCurve.Columns.Add("ColX", I18n.T("Ambient Light (Lux)", "Ortam Işığı (Lux)"));
            _gridCurve.Columns.Add("ColBr", I18n.T("Target Brightness (%)", "Hedef Ekran Parlaklığı (%)"));
            _gridCurve.Columns.Add("ColNote", I18n.T("Note (Optional)", "Açıklama (Opsiyonel)"));

            foreach (var pt in _config.LuxBrightnessCurve)
            {
                _gridCurve.Rows.Add(pt.Lux.ToString("0.0", CultureInfo.InvariantCulture), pt.Brightness.ToString(), "");
            }
        }

        _pnlCurveChart?.Invalidate();
    }

    private bool SaveConfig()
    {
        try
        {
            if (_config.TrySave(out string? error)) return true;
            MessageBox.Show(this, error ?? "Configuration could not be saved.",
                "AutoCamBrightness", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex) when (AtomicJsonFile.IsStorageError(ex))
        {
            MessageBox.Show(this, ex.Message, "AutoCamBrightness",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        return false;
    }

    private bool SaveGridToConfig(bool showToast)
    {
        if (_config.Mode == CalibrationMode.DirectSensorY)
        {
            var list = new List<SensorCalibrationPoint>();
            foreach (DataGridViewRow row in _gridCurve.Rows)
            {
                if (row.IsNewRow) continue;
                string? sY = Convert.ToString(row.Cells[0].Value)?.Replace(',', '.');
                string? sBr = Convert.ToString(row.Cells[1].Value);
                string note = Convert.ToString(row.Cells[2].Value) ?? "";

                if (double.TryParse(sY, NumberStyles.Float, CultureInfo.InvariantCulture, out double y) &&
                    int.TryParse(sBr, out int br))
                {
                    list.Add(new SensorCalibrationPoint(Math.Round(Math.Clamp(y, 0, 255), 1), Math.Clamp(br, 0, 100), note));
                }
            }

            if (list.Count > 0)
            {
                _config.SensorCurve = list.OrderBy(p => p.SensorY).ToList();
            }
        }
        else
        {
            var list = new List<LuxCurvePoint>();
            foreach (DataGridViewRow row in _gridCurve.Rows)
            {
                if (row.IsNewRow) continue;
                string? sLx = Convert.ToString(row.Cells[0].Value)?.Replace(',', '.');
                string? sBr = Convert.ToString(row.Cells[1].Value);

                if (double.TryParse(sLx, NumberStyles.Float, CultureInfo.InvariantCulture, out double lx) &&
                    int.TryParse(sBr, out int br))
                {
                    list.Add(new LuxCurvePoint(Math.Round(Math.Max(0, lx), 1), Math.Clamp(br, 0, 100)));
                }
            }

            if (list.Count > 0)
            {
                _config.LuxBrightnessCurve = list.OrderBy(p => p.Lux).ToList();
            }
        }

        if (!SaveConfig()) return false;
        RefreshCalibrationGridFromConfig();

        if (showToast)
        {
            _lblCalibHint.ForeColor = Color.FromArgb(30, 130, 75);
            _lblCalibHint.Text = I18n.T(
                $"Saved ({DateTime.Now:HH:mm:ss}) — Calibration curve written to config.json.",
                $"Kaydedildi ({DateTime.Now:HH:mm:ss}) — Kalibrasyon eğrisi config.json dosyasına yazıldı.");
        }
        return true;
    }

    private void AddOrUpdateCalibrationPoint()
    {
        if (!SaveGridToConfig(showToast: false)) return;

        double val = (double)_numCapturedValue.Value;
        int br = (int)_numPointBrightness.Value;
        string note = _txtPointNote.Text.Trim();

        if (_config.Mode == CalibrationMode.DirectSensorY)
        {
            var existing = _config.SensorCurve.FirstOrDefault(p => Math.Abs(p.SensorY - val) <= 1.2);
            if (existing is not null)
            {
                existing.SensorY = Math.Round(val, 1);
                existing.Brightness = br;
                if (!string.IsNullOrEmpty(note)) existing.Note = note;
            }
            else
            {
                _config.SensorCurve.Add(new SensorCalibrationPoint(Math.Round(val, 1), br, note));
            }
        }
        else
        {
            var existing = _config.LuxBrightnessCurve.FirstOrDefault(p => Math.Abs(p.Lux - val) <= 1.5);
            if (existing is not null)
            {
                existing.Lux = Math.Round(val, 1);
                existing.Brightness = br;
            }
            else
            {
                _config.LuxBrightnessCurve.Add(new LuxCurvePoint(Math.Round(val, 1), br));
            }
        }

        if (br < _config.MinBrightness)
        {
            _config.MinBrightness = br;
            _numMinBrightness.Value = br;
        }
        if (br > _config.MaxBrightness)
        {
            _config.MaxBrightness = br;
            _numMaxBrightness.Value = br;
        }

        if (!SaveConfig()) return;
        RefreshCalibrationGridFromConfig();

        _lblCalibHint.ForeColor = Color.FromArgb(30, 130, 75);
        _lblCalibHint.Text = I18n.T(
            $"Point saved: {val:0.0} → {br}%. You can repeat under another lighting condition.",
            $"Nokta eklendi ve kaydedildi: {val:0.0} → %{br}. Farklı bir ışık ortamı için işlemi tekrarlayabilirsiniz.");
    }

    private void DeleteSelectedGridRow()
    {
        if (_gridCurve.SelectedRows.Count > 0)
        {
            var row = _gridCurve.SelectedRows[0];
            if (!row.IsNewRow && _gridCurve.Rows.Count > 2)
            {
                _gridCurve.Rows.Remove(row);
                SaveGridToConfig(showToast: true);
            }
        }
    }

    private void ResetCurveToDefaults()
    {
        if (_config.Mode == CalibrationMode.DirectSensorY)
        {
            _config.SensorCurve = AppConfig.CreateDefaultSensorCurve();
        }
        else
        {
            _config.LuxBrightnessCurve = new AppConfig().LuxBrightnessCurve;
        }
        if (!SaveConfig()) return;
        RefreshCalibrationGridFromConfig();
        _lblCalibHint.ForeColor = Color.FromArgb(30, 130, 75);
        _lblCalibHint.Text = I18n.T(
            "Default curve restored and saved.",
            "Varsayılan eğri yüklendi ve kaydedildi.");
    }

    private void UpdatePeriodicControlsEnabled()
    {
        bool on = _chkPeriodicEnabled.Checked;
        _numPeriodicInterval.Enabled = on;
        _chkPeriodicPauseBattery.Enabled = on;
        _numIdleSkip.Enabled = on;
        _chkRespectOverride.Enabled = on;
        _numOverridePause.Enabled = on && _chkRespectOverride.Checked;
        if (!_suppressEvents)
        {
            _suppressEvents = true;
            _chkQuickPeriodic.Checked = on;
            _numQuickMinutes.Enabled = on;
            _suppressEvents = false;
        }
    }

    private bool SaveAdvancedSettings(bool applySchedule = true)
    {
        bool periodicChanged =
            _config.PeriodicEnabled != _chkPeriodicEnabled.Checked ||
            _config.PeriodicIntervalMinutes != (int)_numPeriodicInterval.Value ||
            _config.PeriodicPauseOnBattery != _chkPeriodicPauseBattery.Checked;

        _config.PeriodicEnabled = _chkPeriodicEnabled.Checked;
        _config.PeriodicIntervalMinutes = (int)_numPeriodicInterval.Value;
        _suppressEvents = true;
        _chkQuickPeriodic.Checked = _config.PeriodicEnabled;
        _numQuickMinutes.Value = _config.PeriodicIntervalMinutes;
        _numQuickMinutes.Enabled = _config.PeriodicEnabled;
        _suppressEvents = false;
        _config.PeriodicPauseOnBattery = _chkPeriodicPauseBattery.Checked;
        _config.PeriodicSkipWhenIdleMinutes = (int)_numIdleSkip.Value;
        _config.RespectManualOverride = _chkRespectOverride.Checked;
        _config.ManualOverridePauseMinutes = (int)_numOverridePause.Value;
        _config.CameraNameFilter = _cmbCamera.SelectedIndex <= 0
            ? ""
            : Convert.ToString(_cmbCamera.SelectedItem) ?? "";
        _config.UseFixedExposureIfSupported = _chkFixedExposure.Checked;
        _config.FixedExposureLog2Sec = (int)_numExposureStep.Value;
        _config.LockBacklightAndWhiteBalance = _chkLockBacklightWb.Checked;
        _config.WaitForStableExposure = _chkWaitStable.Checked;
        _config.StabilityThresholdY = (double)_numStabilityThreshold.Value;
        _config.WarmupFrames = (int)_numWarmupFrames.Value;
        _config.SampleFrames = (int)_numSampleFrames.Value;
        _config.PeripheryWeightPercent = (int)_numPeripheryWeight.Value;

        int minB = (int)_numMinBrightness.Value;
        int maxB = Math.Max(minB, (int)_numMaxBrightness.Value);
        _numMaxBrightness.Value = maxB;

        _config.MinBrightness = minB;
        _config.MaxBrightness = maxB;
        _config.MinChangeThreshold = (int)_numMinThreshold.Value;
        _config.TransitionMode = (BrightnessTransitionMode)Math.Clamp(_cmbTransition.SelectedIndex, 0, 3);
        _config.SmoothTransition = _config.TransitionMode != BrightnessTransitionMode.Instant;
        _config.BatteryMode = (BatteryBrightnessMode)Math.Clamp(_cmbBatteryMode.SelectedIndex, 0, 2);
        _config.BatteryMaxBrightness = (int)_numBatteryCeiling.Value;
        _config.EnergySaverMode = (EnergySaverBrightnessMode)Math.Clamp(_cmbSaverMode.SelectedIndex, 0, 2);
        _config.WakeDelayMs = (int)_numWakeDelay.Value;
        _config.CooldownSeconds = (int)_numCooldown.Value;
        _config.LuxCalibrationScaleK = (double)_numLuxScaleK.Value;
        _config.LuxCalibrationGamma = (double)_numLuxGamma.Value;

        if (!SaveConfig()) return false;
        string status = I18n.T($"Saved ({DateTime.Now:HH:mm:ss})", $"Kaydedildi ({DateTime.Now:HH:mm:ss})");
        _lblAdvStatus.ForeColor = Color.FromArgb(30, 130, 75);

        if (applySchedule && periodicChanged)
        {
            if (TaskSchedulerHelper.ApplyPeriodicTask(_config, out string? taskErr))
            {
                status += _config.PeriodicEnabled
                    ? I18n.T($" — periodic every {_config.PeriodicIntervalMinutes} min", $" — her {_config.PeriodicIntervalMinutes} dk'da bir ölçüm aktif")
                    : I18n.T(" — periodic disabled", " — periyodik ölçüm kapatıldı");
            }
            else
            {
                _lblAdvStatus.ForeColor = Color.Crimson;
                status = I18n.T($"Saved, but task update failed: {taskErr}", $"Kaydedildi, ancak görev güncellenemedi: {taskErr}");
            }
        }

        _lblAdvStatus.Text = status;
        RefreshTaskStatusBadge();
        return true;
    }

    // A single UI-thread queue coalesces slider events. Only the newest pending
    // value is applied after any in-flight write finishes.
    private void QueueBrightness(int value, bool preview)
    {
        if (_busy || _suppressEvents) return;
        _pendingBrightness = (value, preview);
        if (preview)
            _lblCalibHint.Text = I18n.T("Preview pending...", "Önizleme bekliyor...");
        else
            _lblLiveBrightnessVal.Text = "...";
        _brightnessDebounce.Stop();
        if (!_brightnessWriting) _brightnessDebounce.Start();
        UpdateBrightnessControlAvailability();
    }

    private void UpdateBrightnessControlAvailability()
    {
        bool canMeasure = !_busy && !_brightnessWriting && _pendingBrightness is null;
        _btnAutoAdjust.Enabled = canMeasure;
        _btnMeasureOnly.Enabled = canMeasure;
        _btnCaptureCurrentLight.Enabled = canMeasure;
        _trkLiveBrightness.Enabled = !_busy;
        _trkPointBrightness.Enabled = !_busy;
        _numPointBrightness.Enabled = !_busy;
    }

    private async Task FlushBrightnessRequestAsync()
    {
        _brightnessDebounce.Stop();
        if (_brightnessWriting || _busy || _pendingBrightness is not { } request) return;
        _pendingBrightness = null;
        _brightnessWriting = true;
        UpdateBrightnessControlAvailability();
        try
        {
            int pause = _config.RespectManualOverride ? _config.ManualOverridePauseMinutes : 0;
            var result = await Task.Run(() =>
            {
                if (CameraMeasurementGate.TryAcquire(out var lease, CameraMeasurementGate.OperationMutexName) != CameraGateStatus.Acquired)
                    return (ok: false, applied: -1, error: (string?)"Another adjustment is active.", stateError: (string?)null);
                using (lease)
                {
                    bool ok = BrightnessController.TrySetBrightness(request.Value, null, false,
                        out int applied, out string? error);
                    string? stateError = null;
                    if (ok && !Program.RecordAppliedBrightness(applied, out stateError, pause))
                        stateError ??= "Manual pause could not be saved.";
                    return (ok, applied, error, stateError);
                }
            });
            if (_pendingBrightness is not null || IsDisposed) return;
            if (result.ok)
            {
                bool previous = _suppressEvents;
                _suppressEvents = true;
                try
                {
                    _trkLiveBrightness.Value = Math.Clamp(result.applied, 0, 100);
                    _lblLiveBrightnessVal.Text = I18n.IsTr ? $"%{result.applied}" : $"{result.applied}%";
                }
                finally { _suppressEvents = previous; }
                if (request.Preview)
                    _lblCalibHint.Text = I18n.T($"Preview brightness: {result.applied}%", $"Önizleme parlaklığı: %{result.applied}");
                if (result.stateError is not null)
                {
                    _lblHeadline.Text = I18n.T("Brightness changed, but manual pause could not be saved.",
                        "Parlaklık değişti, ancak manuel duraklatma kaydedilemedi.");
                    _lblMetrics.Text = result.stateError;
                }
            }
            else
            {
                _lblLiveBrightnessVal.Text = "--%";
                string message = result.error ?? I18n.T("Brightness not verified.", "Parlaklık doğrulanamadı.");
                if (request.Preview) _lblCalibHint.Text = message;
                else
                {
                    _lblHeadline.Text = I18n.T("Brightness could not be verified.", "Parlaklık doğrulanamadı.");
                    _lblMetrics.Text = message;
                }
            }
        }
        finally
        {
            _brightnessWriting = false;
            if (!IsDisposed)
            {
                UpdateBrightnessControlAvailability();
                if (_pendingBrightness is not null) _brightnessDebounce.Start();
            }
        }
    }

    private async Task CapturePointFromCameraAsync()
    {
        if (_busy || _brightnessWriting || _pendingBrightness is not null) return;
        _busy = true;
        UpdateBrightnessControlAvailability();
        _btnCaptureCurrentLight.Text = I18n.T("Measuring...", "Ölçülüyor...");

        try
        {
            if (!SaveAdvancedSettings(applySchedule: false)) return;
            var cfgSnapshot = _config.Snapshot();
            var res = await Task.Run(() =>
            {
                bool ok = WebcamLightSensor.TryMeasure(cfgSnapshot, out var m, out string? err);
                return (ok, m, err);
            });

            if (!res.ok || res.m is null)
            {
                _lblCalibHint.ForeColor = Color.Crimson;
                _lblCalibHint.Text = I18n.T(
                    $"Camera measurement failed: {res.err}",
                    $"Kamera ölçümü başarısız: {res.err}");
                return;
            }

            _lastMeasuredSensorY = res.m.EffectiveY;
            _lastMeasuredLux = res.m.EstimatedLux;
            _pnlCurveChart?.Invalidate();

            if (_config.Mode == CalibrationMode.DirectSensorY)
            {
                _numCapturedValue.Value = (decimal)Math.Clamp(res.m.EffectiveY, 0, 255);
                if (string.IsNullOrWhiteSpace(_txtPointNote.Text) || _txtPointNote.Text.StartsWith('~'))
                {
                    _txtPointNote.Text = $"~{res.m.EstimatedLux:0} Lux";
                }
            }
            else
            {
                _numCapturedValue.Value = (decimal)Math.Clamp(res.m.EstimatedLux, 0, 10000);
            }

            if (BrightnessController.TryGetBrightness(out int curBr, out _))
            {
                _suppressEvents = true;
                _numPointBrightness.Value = Math.Clamp(curBr, 0, 100);
                _trkPointBrightness.Value = Math.Clamp(curBr, 0, 100);
                _suppressEvents = false;
            }

            _lblCalibHint.ForeColor = Color.FromArgb(35, 95, 190);
            _lblCalibHint.Text = I18n.T(
                $"Measured: Effective Y = {res.m.EffectiveY:F1} (Periphery={res.m.PeripheryMeanY:F1}, Center={res.m.CenterMeanY:F1}, ~{res.m.EstimatedLux:F1} Lux). Adjust the slider and click '2. Add / Save Point'.",
                $"Ölçüldü: Efektif Y = {res.m.EffectiveY:F1} (Çevre={res.m.PeripheryMeanY:F1}, Merkez={res.m.CenterMeanY:F1}, ~{res.m.EstimatedLux:F1} Lux). Şimdi sürgüden istediğiniz parlaklığı seçip '2. Eğriye Ekle'ye basın.");
        }
        finally
        {
            _btnCaptureCurrentLight.Text = I18n.T("1. Measure Current Light", "1. Şu Anki Işığı Ölç");
            _busy = false;
            UpdateBrightnessControlAvailability();
        }
    }

    private async Task RunActionAsync(bool applyBrightness)
    {
        if (_busy || _brightnessWriting || _pendingBrightness is not null) return;
        _busy = true;
        UpdateBrightnessControlAvailability();
        _lblHeadline.Text = I18n.T("Measuring ambient light via webcam...", "Webcam ile ortam ışığı ölçülüyor...");

        try
        {
            var cfgSnapshot = _config.Snapshot();
            var result = await Task.Run(() => ExecuteMeasurementWithReading(cfgSnapshot, applyBrightness));
            if (result.Measurement is not null)
            {
                _lastMeasuredSensorY = result.Measurement.EffectiveY;
                _lastMeasuredLux = result.Measurement.EstimatedLux;
                _pnlCurveChart?.Invalidate();
            }
            _lblHeadline.Text = result.Headline;
            _lblMetrics.Text = result.Details;
            RefreshCurrentScreenBrightnessSlider();
        }
        finally
        {
            _busy = false;
            UpdateBrightnessControlAvailability();
        }
    }

    private static (string Headline, string Details, LightMeasurement? Measurement) ExecuteMeasurementWithReading(AppConfig config, bool applyBrightness)
    {
        if (CameraMeasurementGate.TryAcquire(out var operation, CameraMeasurementGate.OperationMutexName) != CameraGateStatus.Acquired)
            return (I18n.T("Another adjustment is active.", "Başka bir ayarlama çalışıyor."), "", null);
        using var operationLease = operation;
        var power = PowerPolicy.Read();
        var decision = config.DecidePower(power);
        if (applyBrightness && !decision.Allowed)
            return (I18n.T("Automatic adjustment paused by power policy.", "Güç politikası otomatik ayarlamayı durdurdu."), decision.Reason, null);
        int beforeCapture = -1;
        if (applyBrightness)
        {
            try { _ = RunState.Load(); }
            catch (Exception ex) when (AtomicJsonFile.IsStorageError(ex))
            { return (I18n.T("Runtime state unavailable.", "Çalışma durumu okunamadı."), ex.Message, null); }
            if (!BrightnessController.TryGetBrightness(out beforeCapture, out _))
                return (I18n.T("Cannot read brightness before measurement.", "Ölçüm öncesi parlaklık okunamadı."), "", null);
        }
        if (!WebcamLightSensor.TryMeasure(config, out var m, out string? camErr) || m is null)
        {
            return (
                I18n.T("Error: Webcam measurement failed.", "Hata: Kamera ölçümü yapılamadı."),
                camErr ?? I18n.T("Unknown error.", "Bilinmeyen hata."),
                null);
        }

        int target = config.EvaluateTargetBrightness(m);
        bool gotCur = BrightnessController.TryGetBrightness(out int cur, out _);
        string fromStr = gotCur ? (I18n.IsTr ? $"%{cur}" : $"{cur}%") : "?";
        string toStr = I18n.IsTr ? $"%{target}" : $"{target}%";

        string modeLabel = config.Mode == CalibrationMode.DirectSensorY
            ? I18n.T("Direct Sensor Y Curve", "Doğrudan Sensör Y Eğrisi")
            : I18n.T("Estimated Lux Curve", "Tahmini Lux Eğrisi");

        string details = I18n.IsTr
            ? $"Efektif Sensör Y : {m.EffectiveY:F1} / 255   (Çevre Y: {m.PeripheryMeanY:F1} | Merkez Y: {m.CenterMeanY:F1} | Ham Ort: {m.RawMeanY:F1})\n" +
              $"Tahmini Işık     : ~{m.EstimatedLux:F1} Lux   (Gürültü: {m.TemporalNoise:F2} | Koyu Piksel: {m.DarkPixelRatio:P0})\n" +
              $"Kalibrasyon Modu : {modeLabel}  →  Hesaplanan Hedef: {toStr}\n" +
              $"Kamera           : {m.CameraName} ({m.Width}x{m.Height}, Pozlama: {m.ExposureValue}, Süre: {m.ElapsedMs} ms)"
            : $"Effective Sensor Y: {m.EffectiveY:F1} / 255   (Periphery Y: {m.PeripheryMeanY:F1} | Center Y: {m.CenterMeanY:F1} | Raw Avg: {m.RawMeanY:F1})\n" +
              $"Estimated Light   : ~{m.EstimatedLux:F1} Lux   (Noise: {m.TemporalNoise:F2} | Dark Pixels: {m.DarkPixelRatio:P0})\n" +
              $"Calibration Mode  : {modeLabel}  →  Calculated Target: {toStr}\n" +
              $"Camera            : {m.CameraName} ({m.Width}x{m.Height}, Exposure: {m.ExposureValue}, Time: {m.ElapsedMs} ms)";

        if (!applyBrightness)
        {
            return (
                I18n.T(
                    $"Test Measurement Complete — Target: {toStr} (Current: {fromStr})",
                    $"Test Ölçümü Tamamlandı — Hesaplanan Hedef: {toStr} (Mevcut: {fromStr})"),
                details,
                m);
        }

        var constraint = decision.Constraint(power, gotCur ? cur : null);
        if (!gotCur || beforeCapture != cur || constraint is null || !PowerPolicy.IsUnchanged(constraint, PowerPolicy.Read()))
            return (I18n.T("Automatic adjustment cancelled.", "Otomatik ayarlama iptal edildi."),
                I18n.T("Power or brightness status is unavailable or changed.", "Güç veya parlaklık durumu okunamadı ya da değişti."), m);
        target = Math.Min(target, constraint.Ceiling);
        if (!BrightnessController.TrySetAutomaticBrightness(target, cur, config.EffectiveTransitionMode, constraint, out int applied, out string? setErr))
        {
            return (
                I18n.T("Error: Failed to apply screen brightness.", "Hata: Parlaklık uygulanamadı."),
                $"{setErr}\n\n{details}",
                m);
        }

        if (!Program.RecordAppliedBrightness(applied, out string? stateError))
        {
            return (I18n.T("Brightness changed, but runtime state could not be saved.",
                    "Parlaklık değişti, ancak çalışma durumu kaydedilemedi."),
                $"{stateError}\n\n{details}", m);
        }
        string appliedStr = I18n.IsTr ? $"%{applied}" : $"{applied}%";
        Program.WriteLogEntry(config, $"[OK] Trigger=gui-button | Mode={config.Mode} | EffectiveY={m.EffectiveY:F1} (~{m.EstimatedLux:F1} Lux) | Brightness: {cur}% -> {applied}% | Requested={target}% | Elapsed={m.ElapsedMs}ms");
        return (
            I18n.T(
                $"Screen Brightness Verified: {fromStr} → {appliedStr}",
                $"Ekran Parlaklığı {fromStr} → {appliedStr} Olarak Doğrulandı"),
            details,
            m);
    }

    private void PopulateCameraDropdown()
    {
        _cmbCamera.Items.Clear();
        _cmbCamera.Items.Add(I18n.T("Auto (Physical Camera)", "Otomatik (Fiziksel Kamera)"));

        var cams = WebcamLightSensor.ListCameraNames();
        int selectedIdx = 0;
        if (!string.IsNullOrWhiteSpace(_config.CameraNameFilter))
        {
            string filter = _config.CameraNameFilter.Trim();
            int exact = cams.FindIndex(c => c.Equals(filter, StringComparison.OrdinalIgnoreCase));
            if (exact >= 0)
            {
                selectedIdx = exact + 1;
            }
            else
            {
                var partial = cams.Select((name, index) => (name, index))
                    .Where(c => c.name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (partial.Length == 1)
                    selectedIdx = partial[0].index + 1;
                else
                {
                    // Preserve an unavailable/ambiguous explicit preference instead
                    // of silently replacing it with an unrelated camera.
                    cams.Insert(0, filter);
                    selectedIdx = 1;
                }
            }
        }
        foreach (string name in cams) _cmbCamera.Items.Add(name);
        _cmbCamera.SelectedIndex = selectedIdx;
    }

    private void OnFormFirstShown(object? sender, EventArgs e)
    {
        var mainStatus = TaskSchedulerHelper.QueryTask(TaskSchedulerHelper.MainTaskName);
        if (mainStatus.Presence == TaskPresence.Unknown)
        {
            _lblHeadline.Text = I18n.T("Task status unknown; automatic registration skipped.", "Görev durumu bilinmiyor; otomatik kurulum atlandı.");
            return;
        }
        bool mainExists = mainStatus.Exists;

        // Opening a portable build or another checkout must not silently
        // redirect a task installed by an existing copy.
        if (mainExists && !TaskSchedulerHelper.PointsToCurrentExe(TaskSchedulerHelper.MainTaskName, mainStatus))
        {
            _lblHeadline.Text = I18n.T(
                "A scheduled task points to another executable. Apply scheduling settings explicitly to update it.",
                "Zamanlanmış görev başka bir uygulama konumunu kullanıyor. Güncellemek için zamanlama ayarlarını açıkça uygula.");
            return;
        }

        if (!mainExists && !_config.FirstRunPromptShown)
        {
            _config.FirstRunPromptShown = true;
            if (!SaveConfig()) return;

            string promptMsg = I18n.T(
                "Would you like to enable automatic brightness adjustment at Windows startup and when waking from sleep/hibernate?\n\n(No background process stays running — you can remove this anytime with one click.)",
                "Windows açıldığında ve uyku / hazırda bekleme modundan uyandığında ekran parlaklığının otomatik ayarlanmasını etkinleştirmek ister misiniz?\n\n(Arka planda sürekli çalışan bir süreç kalmaz — istediğiniz an tek tıkla kaldırabilirsiniz.)");
            string promptTitle = I18n.T("Enable Automatic Startup & Wake?", "Otomatik Başlatma Etkinleştirilsin mi?");

            var answer = MessageBox.Show(
                this,
                promptMsg,
                promptTitle,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (answer == DialogResult.Yes)
            {
                InstallTasksFromGui();
            }
        }
    }

    private void RefreshTaskStatusBadge()
    {
        var main = TaskSchedulerHelper.QueryTask(TaskSchedulerHelper.MainTaskName);
        var periodic = TaskSchedulerHelper.QueryTask(TaskSchedulerHelper.PeriodicTaskName);
        bool known = main.Presence != TaskPresence.Unknown && periodic.Presence != TaskPresence.Unknown;
        bool prevSuppress = _suppressEvents;
        _suppressEvents = true;
        if (main.Presence != TaskPresence.Unknown)
            _chkQuickStartupWake.Checked = main.Presence == TaskPresence.Enabled;
        _suppressEvents = prevSuppress;
        _btnApplySchedule.Enabled = known;
        _lblTaskBadge.ForeColor = known && (main.Presence == TaskPresence.Enabled || periodic.Presence == TaskPresence.Enabled)
            ? Color.FromArgb(26, 125, 70) : Color.FromArgb(160, 95, 20);
        string Format(TaskQueryResult result) => result.Presence switch
        {
            TaskPresence.Missing => I18n.T("Off", "Kapalı"),
            TaskPresence.Disabled => I18n.T("Disabled", "Devre dışı"),
            TaskPresence.Enabled => I18n.T("Registered", "Tanımlı"),
            _ => I18n.T("Unknown", "Bilinmiyor")
        };
        _lblTaskBadge.Text = I18n.T("Startup/Wake: ", "Açılış/Uyku: ") + Format(main) +
            "   |   " + I18n.T("Periodic: ", "Periyodik: ") + Format(periodic);
    }

    private void ApplyQuickScheduleSettings()
    {
        bool wantStartup = _chkQuickStartupWake.Checked;
        _config.PeriodicEnabled = _chkQuickPeriodic.Checked;
        _config.PeriodicIntervalMinutes = (int)_numQuickMinutes.Value;

        _suppressEvents = true;
        _chkPeriodicEnabled.Checked = _config.PeriodicEnabled;
        _numPeriodicInterval.Value = _config.PeriodicIntervalMinutes;
        UpdatePeriodicControlsEnabled();
        _suppressEvents = false;

        if (!SaveConfig()) return;

        bool okMain = true;
        string? err1 = null;
        if (wantStartup)
        {
            okMain = TaskSchedulerHelper.InstallMainTask(out err1);
        }
        else
        {
            okMain = TaskSchedulerHelper.DeleteTask(TaskSchedulerHelper.MainTaskName, out err1);
        }

        string? err2 = null;
        bool okPer = okMain && TaskSchedulerHelper.ApplyPeriodicTask(_config, out err2);
        RefreshTaskStatusBadge();

        if (okMain && okPer)
        {
            _lblHeadline.Text = I18n.T(
                "Automatic schedule settings saved and applied.",
                "Otomatik zamanlama ayarları kaydedildi ve uygulandı.");
        }
        else
        {
            _lblHeadline.Text = I18n.T(
                $"Schedule update error: {err1 ?? err2}",
                $"Zamanlama güncelleme hatası: {err1 ?? err2}");
        }
    }

    private void InstallTasksFromGui()
    {
        bool okMain = TaskSchedulerHelper.InstallMainTask(out string? err1);
        string? err2 = null;
        bool okPer = okMain && TaskSchedulerHelper.ApplyPeriodicTask(_config, out err2);
        RefreshTaskStatusBadge();

        if (okMain && okPer)
        {
            _lblHeadline.Text = I18n.T(
                "Scheduled task installed/updated successfully.",
                "Otomatik görev başarıyla kuruldu / güncellendi.");
        }
        else
        {
            _lblHeadline.Text = I18n.T(
                $"Task setup error: {err1 ?? err2}",
                $"Görev kurulum hatası: {err1 ?? err2}");
        }
    }

    private void CreateHotkeyFromGui()
    {
        if (TaskSchedulerHelper.CreateHotkeyShortcut("Ctrl+Alt+B", out _, out string? err))
        {
            _lblHeadline.Text = I18n.T(
                "Instant hotkey registered: Ctrl + Alt + B",
                "Anlık klavye kısayolu tanımlandı: Ctrl + Alt + B");
        }
        else
        {
            _lblHeadline.Text = I18n.T(
                $"Shortcut error: {err}",
                $"Kısayol hatası: {err}");
        }
    }

    private void OnPaintCurveChart(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = _pnlCurveChart.ClientRectangle;
        if (rect.Width < 80 || rect.Height < 80) return;

        int padL = 34, padR = 14, padT = 22, padB = 26;
        var plot = new Rectangle(padL, padT, rect.Width - padL - padR, rect.Height - padT - padB);
        if (plot.Width <= 10 || plot.Height <= 10) return;

        bool isSensor = _config.Mode == CalibrationMode.DirectSensorY;
        double maxX = isSensor
            ? Math.Max(100.0, _config.SensorCurve.Count > 0 ? Math.Min(255.0, _config.SensorCurve[^1].SensorY * 1.15) : 255.0)
            : Math.Max(100.0, _config.LuxBrightnessCurve.Count > 0 ? _config.LuxBrightnessCurve[^1].Lux * 1.15 : 150.0);

        using var gridPen = new Pen(Color.FromArgb(225, 230, 238), 1f);
        using var axisFont = new Font("Segoe UI", 7.25f);
        using var axisBrush = new SolidBrush(Color.FromArgb(105, 115, 130));

        for (int pct = 0; pct <= 100; pct += 25)
        {
            float y = plot.Bottom - (pct / 100f) * plot.Height;
            g.DrawLine(gridPen, plot.Left, y, plot.Right, y);
            g.DrawString($"{pct}%", axisFont, axisBrush, 2, y - 6);
        }

        string title = isSensor
            ? I18n.T("Curve Preview (Sensor Y → %)", "Eğri Önizleme (Sensör Y → %)")
            : I18n.T("Curve Preview (Lux → %)", "Eğri Önizleme (Lux → %)");
        using var titleFont = new Font("Segoe UI Semibold", 8f, FontStyle.Bold);
        using var titleBrush = new SolidBrush(Color.FromArgb(45, 75, 135));
        g.DrawString(title, titleFont, titleBrush, padL - 2, 4);

        g.DrawString("0", axisFont, axisBrush, plot.Left - 3, plot.Bottom + 4);
        string maxLabel = $"{maxX:0}" + (isSensor ? " Y" : " lx");
        var sz = g.MeasureString(maxLabel, axisFont);
        g.DrawString(maxLabel, axisFont, axisBrush, plot.Right - sz.Width + 4, plot.Bottom + 4);

        // Sample evaluated curve smoothly across X
        var curvePts = new PointF[65];
        for (int i = 0; i <= 64; i++)
        {
            double xVal = (i / 64.0) * maxX;
            int br = isSensor ? _config.EvaluateDirectSensorY(xVal) : _config.EvaluateLux(xVal);
            float px = plot.Left + (float)(xVal / maxX) * plot.Width;
            float py = plot.Bottom - (br / 100f) * plot.Height;
            curvePts[i] = new PointF(px, py);
        }

        using var curvePen = new Pen(Color.FromArgb(40, 108, 214), 2.2f);
        g.DrawLines(curvePen, curvePts);

        // Draw control nodes
        using var nodeBrush = new SolidBrush(Color.FromArgb(40, 108, 214));
        using var whitePen = new Pen(Color.White, 1.5f);
        if (isSensor)
        {
            foreach (var pt in _config.SensorCurve)
            {
                if (pt.SensorY > maxX) continue;
                float px = plot.Left + (float)(pt.SensorY / maxX) * plot.Width;
                float py = plot.Bottom - (Math.Clamp(pt.Brightness, _config.MinBrightness, _config.MaxBrightness) / 100f) * plot.Height;
                g.FillEllipse(nodeBrush, px - 4, py - 4, 8, 8);
                g.DrawEllipse(whitePen, px - 4, py - 4, 8, 8);
            }
        }
        else
        {
            foreach (var pt in _config.LuxBrightnessCurve)
            {
                if (pt.Lux > maxX) continue;
                float px = plot.Left + (float)(pt.Lux / maxX) * plot.Width;
                float py = plot.Bottom - (Math.Clamp(pt.Brightness, _config.MinBrightness, _config.MaxBrightness) / 100f) * plot.Height;
                g.FillEllipse(nodeBrush, px - 4, py - 4, 8, 8);
                g.DrawEllipse(whitePen, px - 4, py - 4, 8, 8);
            }
        }

        // Highlight latest measurement if available
        double? liveX = isSensor ? _lastMeasuredSensorY : _lastMeasuredLux;
        if (liveX.HasValue)
        {
            double clampedX = Math.Clamp(liveX.Value, 0, maxX);
            int liveBr = isSensor ? _config.EvaluateDirectSensorY(liveX.Value) : _config.EvaluateLux(liveX.Value);
            float lx = plot.Left + (float)(clampedX / maxX) * plot.Width;
            float ly = plot.Bottom - (liveBr / 100f) * plot.Height;
            using var liveBrush = new SolidBrush(Color.FromArgb(235, 110, 30));
            g.FillEllipse(liveBrush, lx - 5.5f, ly - 5.5f, 11, 11);
            g.DrawEllipse(whitePen, lx - 5.5f, ly - 5.5f, 11, 11);
        }
    }

    private sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    private void RefreshCurrentScreenBrightnessSlider()
    {
        if (BrightnessController.TryGetBrightness(out int cur, out _))
        {
            _suppressEvents = true;
            _trkLiveBrightness.Value = Math.Clamp(cur, 0, 100);
            _lblLiveBrightnessVal.Text = I18n.IsTr ? $"%{cur}" : $"{cur}%";
            _suppressEvents = false;
        }
    }

    private static void OpenFileInNotepad(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                File.WriteAllText(path, "");
            }
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch errors
        }
    }
}
