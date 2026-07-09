using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AudioCompressor.Models;
using AudioCompressor.Services;

namespace AudioCompressor
{
    public sealed class MainForm : Form
    {
        private readonly FfmpegService _service = new FfmpegService();

        private AudioFileInfo _currentInfo;
        private CompressionPlan _currentPlan;
        private CancellationTokenSource _operationCts;
        private string _lastOutputPath;

        private Panel _dropPanel;
        private Label _toolStatusLabel;
        private TextBox _youtubeUrlTextBox;
        private TextBox _inputPathTextBox;
        private TextBox _outputFolderTextBox;
        private Label _formatValueLabel;
        private Label _codecValueLabel;
        private Label _durationValueLabel;
        private Label _bitrateValueLabel;
        private Label _sampleRateValueLabel;
        private Label _channelsValueLabel;
        private Label _fileSizeValueLabel;
        private TrimRangeSelector _trimRangeSelector;
        private Label _trimRangeValueLabel;
        private Label _trimSummaryLabel;
        private Label _previewStatusLabel;
        private TrackBar _compressionTrackBar;
        private NumericUpDown _compressionNumeric;
        private CheckBox _qualityGuardCheckBox;
        private Label _targetSummaryLabel;
        private Label _warningLabel;
        private Label _outputPreviewLabel;
        private Button _downloadYoutubeButton;
        private Button _browseInputButton;
        private Button _browseOutputButton;
        private Button _previewButton;
        private Button _resetTrimButton;
        private Button _zoomInButton;
        private Button _zoomOutButton;
        private Button _zoomFitButton;
        private Button _compressButton;
        private Button _cancelButton;
        private Button _openFolderButton;
        private ProgressBar _progressBar;
        private Label _progressStatusLabel;
        private TextBox _logTextBox;
        private System.Windows.Forms.Timer _previewTimer;
        private Process _previewProcess;
        private bool _syncingTrimControls;
        private bool _isBusy;
        private PreviewState _previewState;
        private DateTime _previewStartedAtUtc;
        private double _previewSelectionStartSeconds;
        private double _previewSelectionEndSeconds;
        private double _previewElapsedBeforePauseSeconds;

        private enum PreviewState
        {
            Stopped,
            Playing,
            Paused
        }

        public MainForm()
        {
            Text = "Audio Compressor v1.1";
            MinimumSize = new Size(980, 720);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(245, 247, 250);
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point, 0);

            _previewTimer = new System.Windows.Forms.Timer();
            _previewTimer.Interval = 60;

            BuildUi();
            HookEvents();
            RefreshToolStatus();
            UpdateCompressionPreview();
            ToggleRunningState(false);
        }

        private void BuildUi()
        {
            var scrollPanel = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = BackColor,
            };

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 1,
                RowCount = 7,
                Padding = new Padding(16),
                BackColor = BackColor,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
            };

            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            root.Controls.Add(BuildHeaderPanel(), 0, 0);
            root.Controls.Add(BuildInputGroup(), 0, 1);
            root.Controls.Add(BuildMetadataGroup(), 0, 2);
            root.Controls.Add(BuildTrimGroup(), 0, 3);
            root.Controls.Add(BuildCompressionGroup(), 0, 4);
            root.Controls.Add(BuildActionGroup(), 0, 5);
            root.Controls.Add(BuildLogGroup(), 0, 6);

            scrollPanel.Controls.Add(root);
            Controls.Add(scrollPanel);
        }

        private Control BuildHeaderPanel()
        {
            var panel = CreateSurfacePanel();
            panel.Padding = new Padding(18, 18, 18, 12);

            var title = new Label
            {
                AutoSize = true,
                Text = "Audio Compressor v1.1",
                Font = new Font("Segoe UI Semibold", 22F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(22, 30, 42),
                Dock = DockStyle.Top,
            };

            var subtitle = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(860, 0),
                Text = "Import a YouTube video as MP3 or load a local audio file, then trim, preview, and compress it while keeping the same file type.",
                Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(82, 92, 108),
                Dock = DockStyle.Top,
                Margin = new Padding(0, 10, 0, 8),
            };

            _toolStatusLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(860, 0),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point),
                Dock = DockStyle.Top,
            };

            panel.Controls.Add(_toolStatusLabel);
            panel.Controls.Add(subtitle);
            panel.Controls.Add(title);
            return panel;
        }

        private Control BuildInputGroup()
        {
            var group = CreateGroupBox("1. Create Or Select Source Audio");
            group.AutoSize = true;
            group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var layout = CreateSingleColumnLayout();

            layout.Controls.Add(CreateFieldLabel("Import from YouTube"));
            var youtubeRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 2,
                AutoSize = true,
            };
            youtubeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            youtubeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _youtubeUrlTextBox = new TextBox
            {
                Dock = DockStyle.Top,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
            };
            _downloadYoutubeButton = CreateButton("Import URL", true);
            _downloadYoutubeButton.Margin = new Padding(12, 0, 0, 0);
            youtubeRow.Controls.Add(_youtubeUrlTextBox, 0, 0);
            youtubeRow.Controls.Add(_downloadYoutubeButton, 1, 0);
            layout.Controls.Add(youtubeRow);

            layout.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(860, 0),
                ForeColor = Color.FromArgb(82, 92, 108),
                Text = "Paste a YouTube URL and the app will download the video audio as MP3 into the current folder: " + GetYoutubeImportFolder() + ". You can skip this and load a local MP3 or audio file below.",
                Margin = new Padding(0, 6, 0, 10),
            });

            _dropPanel = new Panel
            {
                Height = 126,
                Dock = DockStyle.Top,
                BackColor = Color.FromArgb(236, 244, 255),
                BorderStyle = BorderStyle.FixedSingle,
                AllowDrop = true,
                Margin = new Padding(0, 0, 0, 12),
            };

            var dropLabel = new Label
            {
                AutoSize = true,
                Text = "Skip YouTube import and load a local audio file here",
                Font = new Font("Segoe UI Semibold", 11F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(26, 51, 100),
                Location = new Point(18, 16),
            };

            var dropHint = new Label
            {
                AutoSize = true,
                Text = "Existing MP3 files go straight to trim. MP3, M4A, AAC, FLAC, OGG, OPUS, WMA, WAV and MP2 are supported.",
                ForeColor = Color.FromArgb(82, 92, 108),
                Location = new Point(18, 44),
            };

            _browseInputButton = CreateButton("Browse Audio", false);
            _browseInputButton.Location = new Point(18, 70);

            _dropPanel.Controls.Add(dropLabel);
            _dropPanel.Controls.Add(dropHint);
            _dropPanel.Controls.Add(_browseInputButton);
            layout.Controls.Add(_dropPanel);

            layout.Controls.Add(CreateFieldLabel("Selected file"));
            _inputPathTextBox = CreateReadOnlyTextBox();
            layout.Controls.Add(_inputPathTextBox);

            layout.Controls.Add(CreateFieldLabel("Output folder"));
            var outputRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 2,
                AutoSize = true,
            };
            outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _outputFolderTextBox = CreateReadOnlyTextBox();
            _browseOutputButton = CreateButton("Choose Folder", false);
            _browseOutputButton.Margin = new Padding(12, 0, 0, 0);
            outputRow.Controls.Add(_outputFolderTextBox, 0, 0);
            outputRow.Controls.Add(_browseOutputButton, 1, 0);
            layout.Controls.Add(outputRow);

            layout.Controls.Add(CreateFieldLabel("Output preview"));
            _outputPreviewLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(860, 0),
                ForeColor = Color.FromArgb(44, 56, 72),
                Text = "Import or select an audio file to preview the output name.",
            };
            layout.Controls.Add(_outputPreviewLabel);

            group.Controls.Add(layout);
            return group;
        }

        private Control BuildMetadataGroup()
        {
            var group = CreateGroupBox("Loaded Audio Details");
            group.AutoSize = true;
            group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 4,
                RowCount = 2,
                Padding = new Padding(12),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
            };

            for (var i = 0; i < 4; i++)
            {
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            }

            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            AddValueCard(grid, 0, 0, "Format", out _formatValueLabel);
            AddValueCard(grid, 1, 0, "Codec", out _codecValueLabel);
            AddValueCard(grid, 2, 0, "Duration", out _durationValueLabel);
            AddValueCard(grid, 3, 0, "Bitrate", out _bitrateValueLabel);
            AddValueCard(grid, 0, 1, "Sample rate", out _sampleRateValueLabel);
            AddValueCard(grid, 1, 1, "Channels", out _channelsValueLabel);
            AddValueCard(grid, 2, 1, "File size", out _fileSizeValueLabel);
            group.Controls.Add(grid);
            return group;
        }

        private Control BuildTrimGroup()
        {
            var group = CreateGroupBox("2. Trim And Preview");
            group.AutoSize = true;
            group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var layout = CreateSingleColumnLayout();

            layout.Controls.Add(CreateFieldLabel("Trim selection"));
            _trimRangeSelector = new TrimRangeSelector
            {
                Dock = DockStyle.Top,
                Margin = new Padding(0, 0, 0, 8),
            };
            layout.Controls.Add(_trimRangeSelector);

            _trimRangeValueLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(860, 0),
                ForeColor = Color.FromArgb(44, 56, 72),
                Text = "Start 00:00:00 | End 00:00:00",
            };
            layout.Controls.Add(_trimRangeValueLabel);

            var previewRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0, 8, 0, 0),
            };

            _previewButton = CreateButton("Play Preview", true);
            _resetTrimButton = CreateButton("Reset Trim", false);
            _zoomInButton = CreateButton("Zoom In (+)", false);
            _zoomOutButton = CreateButton("Zoom Out (-)", false);
            _zoomFitButton = CreateButton("Zoom to Fit", false);
            previewRow.Controls.Add(_previewButton);
            previewRow.Controls.Add(_resetTrimButton);
            previewRow.Controls.Add(_zoomInButton);
            previewRow.Controls.Add(_zoomOutButton);
            previewRow.Controls.Add(_zoomFitButton);
            layout.Controls.Add(previewRow);

            var zoomHintLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(860, 0),
                ForeColor = Color.FromArgb(120, 130, 142),
                Font = new Font("Segoe UI", 8F, FontStyle.Italic, GraphicsUnit.Point),
                Text = "Tip: Ctrl + mouse wheel zooms in/out on the waveform; mouse wheel or middle-drag pans while zoomed in.",
                Margin = new Padding(0, 2, 0, 0),
            };
            layout.Controls.Add(zoomHintLabel);

            _trimSummaryLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(860, 0),
                ForeColor = Color.FromArgb(44, 56, 72),
                Text = "Import from YouTube or load a local file, then drag the two handles to choose the trim and preview range.",
                Margin = new Padding(0, 8, 0, 0),
            };
            layout.Controls.Add(_trimSummaryLabel);

            _previewStatusLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(860, 0),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(82, 94, 112),
                Text = "Preview stopped.",
                Margin = new Padding(0, 4, 0, 0),
            };
            layout.Controls.Add(_previewStatusLabel);

            group.Controls.Add(layout);
            return group;
        }

        private Control BuildCompressionGroup()
        {
            var group = CreateGroupBox("3. Compression");
            group.AutoSize = true;
            group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var layout = CreateSingleColumnLayout();

            layout.Controls.Add(CreateFieldLabel("Compression percentage"));
            var sliderRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 2,
                AutoSize = true,
            };
            sliderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            sliderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _compressionTrackBar = new TrackBar
            {
                Dock = DockStyle.Fill,
                Minimum = 0,
                Maximum = 80,
                TickFrequency = 5,
                Value = 25,
                Margin = new Padding(0, 0, 12, 0),
            };

            _compressionNumeric = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 80,
                Value = 25,
                Width = 70,
                TextAlign = HorizontalAlignment.Center,
                Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold, GraphicsUnit.Point),
            };

            sliderRow.Controls.Add(_compressionTrackBar, 0, 0);
            sliderRow.Controls.Add(_compressionNumeric, 1, 0);
            layout.Controls.Add(sliderRow);

            _qualityGuardCheckBox = new CheckBox
            {
                AutoSize = true,
                Checked = true,
                Text = "Protect audio quality by limiting unsafe bitrate reduction",
                Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold, GraphicsUnit.Point),
                Margin = new Padding(0, 8, 0, 4),
            };
            layout.Controls.Add(_qualityGuardCheckBox);

            _targetSummaryLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(860, 0),
                ForeColor = Color.FromArgb(44, 56, 72),
                Text = "Import or load a file to preview the target bitrate.",
            };
            layout.Controls.Add(_targetSummaryLabel);

            _warningLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(860, 0),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(156, 73, 0),
                Text = "The app keeps the same file extension as the input file.",
            };
            layout.Controls.Add(_warningLabel);

            group.Controls.Add(layout);
            return group;
        }

        private Control BuildActionGroup()
        {
            var group = CreateGroupBox("4. Run");
            group.AutoSize = true;
            group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var layout = CreateSingleColumnLayout();

            var buttonRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
            };

            _compressButton = CreateButton("Compress Audio", true);
            _cancelButton = CreateButton("Cancel", false);
            _openFolderButton = CreateButton("Open Output Folder", false);
            buttonRow.Controls.Add(_compressButton);
            buttonRow.Controls.Add(_cancelButton);
            buttonRow.Controls.Add(_openFolderButton);
            layout.Controls.Add(buttonRow);

            _progressBar = new ProgressBar
            {
                Dock = DockStyle.Top,
                Height = 22,
                Minimum = 0,
                Maximum = 100,
                Margin = new Padding(0, 8, 0, 4),
            };
            layout.Controls.Add(_progressBar);

            _progressStatusLabel = new Label
            {
                AutoSize = true,
                Text = "Ready",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(44, 56, 72),
            };
            layout.Controls.Add(_progressStatusLabel);

            group.Controls.Add(layout);
            return group;
        }

        private Control BuildLogGroup()
        {
            var group = CreateGroupBox("Activity");
            group.Height = 190;
            group.MinimumSize = new Size(0, 190);
            _logTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                ReadOnly = true,
                Font = new Font("Consolas", 9F, FontStyle.Regular, GraphicsUnit.Point),
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
            };
            group.Controls.Add(_logTextBox);
            return group;
        }

        private Panel CreateSurfacePanel()
        {
            return new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 0, 0, 12),
            };
        }

        private GroupBox CreateGroupBox(string text)
        {
            return new GroupBox
            {
                Dock = DockStyle.Fill,
                Text = text,
                Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(28, 36, 50),
                Padding = new Padding(10),
                Margin = new Padding(0, 0, 0, 12),
            };
        }

        private TableLayoutPanel CreateSingleColumnLayout()
        {
            return new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 1,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8),
            };
        }

        private Label CreateFieldLabel(string text)
        {
            return new Label
            {
                AutoSize = true,
                Text = text,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(73, 84, 100),
                Margin = new Padding(0, 0, 0, 4),
            };
        }

        private TextBox CreateReadOnlyTextBox()
        {
            return new TextBox
            {
                Dock = DockStyle.Top,
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(250, 251, 253),
            };
        }

        private Button CreateButton(string text, bool primary)
        {
            var button = new Button
            {
                AutoSize = true,
                Text = text,
                Height = 36,
                Padding = new Padding(12, 0, 12, 0),
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                Margin = new Padding(0, 0, 10, 0),
                Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold, GraphicsUnit.Point),
            };

            button.FlatAppearance.BorderSize = 0;
            button.BackColor = primary ? Color.FromArgb(28, 92, 255) : Color.FromArgb(232, 236, 244);
            button.ForeColor = primary ? Color.White : Color.FromArgb(34, 43, 56);
            return button;
        }

        private void AddValueCard(TableLayoutPanel grid, int column, int row, string title, out Label valueLabel)
        {
            var panel = new Panel
            {
                Dock = DockStyle.Top,
                BackColor = Color.FromArgb(250, 251, 253),
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(4),
                Padding = new Padding(10),
                Height = 76,
                MinimumSize = new Size(0, 76),
            };

            var titleLabel = new Label
            {
                AutoSize = true,
                Text = title,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(90, 100, 116),
                Dock = DockStyle.Top,
            };

            valueLabel = new Label
            {
                AutoSize = true,
                Text = "-",
                Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(32, 40, 52),
                Dock = DockStyle.Top,
            };

            panel.Controls.Add(valueLabel);
            panel.Controls.Add(titleLabel);
            grid.Controls.Add(panel, column, row);
        }

        private void HookEvents()
        {
            _downloadYoutubeButton.Click += async (sender, args) => await ImportYoutubeAudioAsync();
            _youtubeUrlTextBox.KeyDown += async (sender, args) =>
            {
                if (args.KeyCode == Keys.Enter)
                {
                    args.SuppressKeyPress = true;
                    await ImportYoutubeAudioAsync();
                }
            };
            _browseInputButton.Click += async (sender, args) => await BrowseForInputAsync();
            _browseOutputButton.Click += BrowseForOutputFolder;
            _trimRangeSelector.SelectionChanged += TrimRangeSelectorOnSelectionChanged;
            _trimRangeSelector.PlayheadChanged += TrimRangeSelectorOnPlayheadChanged;
            _previewButton.Click += PreviewButtonOnClick;
            _resetTrimButton.Click += (sender, args) => ResetTrimSelection();
            _zoomInButton.Click += (sender, args) => { _trimRangeSelector.ZoomIn(); UpdateZoomButtonState(); };
            _zoomOutButton.Click += (sender, args) => { _trimRangeSelector.ZoomOut(); UpdateZoomButtonState(); };
            _zoomFitButton.Click += (sender, args) => { _trimRangeSelector.ZoomToFit(); UpdateZoomButtonState(); };
            _trimRangeSelector.ZoomChanged += (sender, args) => UpdateZoomButtonState();
            _previewTimer.Tick += PreviewTimerOnTick;
            _compressionTrackBar.Scroll += CompressionTrackBarOnScroll;
            _compressionNumeric.ValueChanged += CompressionNumericOnValueChanged;
            _qualityGuardCheckBox.CheckedChanged += (sender, args) => UpdateCompressionPreview();
            _compressButton.Click += async (sender, args) => await CompressAsync();
            _cancelButton.Click += (sender, args) => CancelOperation();
            _openFolderButton.Click += OpenOutputFolder;
            _dropPanel.DragEnter += DropPanelOnDragEnter;
            _dropPanel.DragDrop += async (sender, args) => await DropPanelOnDragDropAsync(args);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _previewTimer.Stop();
            StopPreviewPlayback();
            base.OnFormClosing(e);
        }

        private async Task ImportYoutubeAudioAsync()
        {
            string youtubeUrl;
            string validationMessage;
            if (!TryGetYoutubeUrl(out youtubeUrl, out validationMessage))
            {
                MessageBox.Show(this, validationMessage, "Invalid YouTube URL", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string youtubeMessage;
            if (!_service.IsYoutubeImportReady(out youtubeMessage))
            {
                RefreshToolStatus();
                MessageBox.Show(this, youtubeMessage, "YouTube import unavailable", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _operationCts = new CancellationTokenSource();
            _lastOutputPath = null;
            StopPreviewPlayback();
            ToggleRunningState(true);
            UpdateProgress(new CompressionProgress { IsIndeterminate = true, StatusText = "Starting YouTube import" });
            AppendLog("Starting YouTube import for " + youtubeUrl);

            try
            {
                var progress = new Progress<CompressionProgress>(UpdateProgress);
                var result = await _service.ImportYoutubeAudioAsync(youtubeUrl, GetYoutubeImportFolder(), progress, _operationCts.Token);
                _lastOutputPath = result.OutputPath;
                AppendLog(result.Message);
                AppendLog("Imported file: " + result.OutputPath);

                UpdateProgress(new CompressionProgress { IsIndeterminate = true, StatusText = "Analyzing imported MP3" });
                var loaded = await LoadAudioFileAsync(result.OutputPath, false);
                if (loaded)
                {
                    UpdateProgress(new CompressionProgress { Percentage = 100, StatusText = "YouTube import complete" });
                    MessageBox.Show(this, result.Message, "YouTube import complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (OperationCanceledException)
            {
                UpdateProgress(new CompressionProgress { Percentage = 0, StatusText = "YouTube import canceled" });
                AppendLog("YouTube import canceled by the user.");
            }
            catch (Exception ex)
            {
                UpdateProgress(new CompressionProgress { Percentage = 0, StatusText = "YouTube import failed" });
                AppendLog("YouTube import failed: " + ex.Message);
                MessageBox.Show(this, ex.Message, "YouTube import failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                DisposeOperationCancellationSource();
                ToggleRunningState(false);
            }
        }

        private async Task BrowseForInputAsync()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Select local audio file";
                dialog.Filter = "Audio Files|*.mp3;*.m4a;*.aac;*.flac;*.ogg;*.opus;*.wma;*.wav;*.mp2;*.aif;*.aiff|All Files|*.*";
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    await LoadAudioFileAsync(dialog.FileName);
                }
            }
        }

        private void BrowseForOutputFolder(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Choose the folder where the compressed file will be saved.";
                dialog.SelectedPath = Directory.Exists(_outputFolderTextBox.Text)
                    ? _outputFolderTextBox.Text
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);

                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _outputFolderTextBox.Text = dialog.SelectedPath;
                    UpdateCompressionPreview();
                }
            }
        }

        private static string GetYoutubeImportFolder()
        {
            var folder = Environment.CurrentDirectory;
            if (string.IsNullOrWhiteSpace(folder))
            {
                folder = AppDomain.CurrentDomain.BaseDirectory;
            }

            return folder;
        }

        private bool TryGetYoutubeUrl(out string youtubeUrl, out string errorMessage)
        {
            youtubeUrl = _youtubeUrlTextBox.Text != null ? _youtubeUrlTextBox.Text.Trim() : string.Empty;
            errorMessage = string.Empty;

            if (string.IsNullOrWhiteSpace(youtubeUrl))
            {
                errorMessage = "Paste a YouTube URL first.";
                return false;
            }

            Uri uri;
            if (!Uri.TryCreate(youtubeUrl, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                errorMessage = "Enter a valid http or https URL.";
                return false;
            }

            var host = (uri.Host ?? string.Empty).ToLowerInvariant();
            if (host != "youtu.be" &&
                host != "youtube.com" &&
                host != "www.youtube.com" &&
                host != "m.youtube.com" &&
                host != "music.youtube.com")
            {
                errorMessage = "Enter a YouTube URL from youtube.com or youtu.be.";
                return false;
            }

            var normalizedUrl = null as string;
            if (!TryNormalizeYoutubeVideoUrl(uri, out normalizedUrl))
            {
                errorMessage = "Enter a YouTube video URL, for example https://www.youtube.com/watch?v=VIDEO_ID.";
                return false;
            }

            youtubeUrl = normalizedUrl;
            return true;
        }

        private static bool TryNormalizeYoutubeVideoUrl(Uri uri, out string normalizedUrl)
        {
            normalizedUrl = null;

            var host = (uri.Host ?? string.Empty).ToLowerInvariant();
            var videoId = string.Empty;

            if (host == "youtu.be")
            {
                videoId = GetFirstPathSegment(uri);
            }
            else
            {
                videoId = GetQueryValue(uri.Query, "v");
                if (string.IsNullOrWhiteSpace(videoId))
                {
                    videoId = GetVideoIdFromKnownYoutubePath(uri);
                }
            }

            if (!IsValidYoutubeVideoId(videoId))
            {
                return false;
            }

            normalizedUrl = "https://www.youtube.com/watch?v=" + videoId;
            return true;
        }

        private static string GetVideoIdFromKnownYoutubePath(Uri uri)
        {
            var segments = uri.AbsolutePath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length < 2)
            {
                return string.Empty;
            }

            var firstSegment = segments[0].ToLowerInvariant();
            if (firstSegment == "shorts" || firstSegment == "embed" || firstSegment == "live")
            {
                return segments[1];
            }

            return string.Empty;
        }

        private static string GetFirstPathSegment(Uri uri)
        {
            var segments = uri.AbsolutePath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            return segments.Length > 0 ? segments[0] : string.Empty;
        }

        private static string GetQueryValue(string query, string key)
        {
            if (string.IsNullOrWhiteSpace(query) || string.IsNullOrWhiteSpace(key))
            {
                return string.Empty;
            }

            var trimmedQuery = query[0] == '?' ? query.Substring(1) : query;
            var pairs = trimmedQuery.Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var pair in pairs)
            {
                var separatorIndex = pair.IndexOf('=');
                var name = separatorIndex >= 0 ? pair.Substring(0, separatorIndex) : pair;
                if (!string.Equals(Uri.UnescapeDataString(name), key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var value = separatorIndex >= 0 ? pair.Substring(separatorIndex + 1) : string.Empty;
                return Uri.UnescapeDataString(value.Replace("+", " "));
            }

            return string.Empty;
        }

        private static bool IsValidYoutubeVideoId(string videoId)
        {
            if (string.IsNullOrWhiteSpace(videoId) || videoId.Length != 11)
            {
                return false;
            }

            for (var i = 0; i < videoId.Length; i++)
            {
                var ch = videoId[i];
                if ((ch >= 'A' && ch <= 'Z') ||
                    (ch >= 'a' && ch <= 'z') ||
                    (ch >= '0' && ch <= '9') ||
                    ch == '_' ||
                    ch == '-')
                {
                    continue;
                }

                return false;
            }

            return true;
        }

        private void TrimRangeSelectorOnSelectionChanged(object sender, EventArgs e)
        {
            if (_syncingTrimControls)
            {
                return;
            }

            if (_previewState != PreviewState.Stopped)
            {
                StopPreviewPlayback();
            }

            AlignPlayheadToTrimSelection();
            UpdatePreviewStatusForStoppedState();
            UpdateTrimSummary();
            UpdateCompressionPreview();
        }

        private void TrimRangeSelectorOnPlayheadChanged(object sender, EventArgs e)
        {
            if (_syncingTrimControls || _currentInfo == null)
            {
                return;
            }

            if (_previewState == PreviewState.Playing)
            {
                SeekPreviewPlayback(_trimRangeSelector.PlayheadSeconds);
                return;
            }

            if (_previewState == PreviewState.Paused)
            {
                // Scrubbing while paused moves the point Resume will continue from.
                _previewSelectionStartSeconds = _trimRangeSelector.PlayheadSeconds;
                _previewElapsedBeforePauseSeconds = 0;
                _previewStatusLabel.Text = "Preview paused at " + AudioFileInfo.FormatTimecode(_trimRangeSelector.PlayheadSeconds) + ".";
                return;
            }

            if (_previewState == PreviewState.Stopped)
            {
                UpdatePreviewStatusForStoppedState();
            }
        }

        private void PreviewButtonOnClick(object sender, EventArgs e)
        {
            if (_previewState == PreviewState.Stopped)
            {
                PlayPreview();
            }
            else if (_previewState == PreviewState.Playing)
            {
                PausePreview();
            }
            else if (_previewState == PreviewState.Paused)
            {
                ResumePreview();
            }
        }

        private void ConfigureTrimControls()
        {
            var duration = GetAudioDuration();
            _syncingTrimControls = true;
            try
            {
                _trimRangeSelector.MaximumSeconds = duration <= 0.1d ? 1 : duration;
                _trimRangeSelector.SetSelection(0, duration <= 0.1d ? 1 : duration);
                _trimRangeSelector.PlayheadSeconds = duration > 0.1d ? 0 : -1;
            }
            finally
            {
                _syncingTrimControls = false;
            }

            UpdateTrimSummary();
            UpdatePreviewStatusForStoppedState();
            UpdatePreviewControlState();
        }

        private void ResetTrimSelection()
        {
            if (_currentInfo == null)
            {
                ConfigureTrimControls();
                return;
            }

            SetTrimValues(0, GetAudioDuration());
        }

        private void SetTrimValues(double startSeconds, double endSeconds)
        {
            _syncingTrimControls = true;
            try
            {
                _trimRangeSelector.SetSelection(startSeconds, endSeconds);
            }
            finally
            {
                _syncingTrimControls = false;
            }

            AlignPlayheadToTrimSelection();
            UpdatePreviewStatusForStoppedState();

            UpdateTrimSummary();
            UpdateCompressionPreview();
        }

        private void UpdateTrimSummary()
        {
            if (_currentInfo == null)
            {
                _trimRangeValueLabel.Text = "Start 00:00:00 | End 00:00:00";
                _trimSummaryLabel.Text = "Import from YouTube or load a local file, then drag the green handles to choose the trim and preview range.";
                return;
            }

            var startSeconds = GetTrimStartSeconds();
            var endSeconds = GetTrimEndSeconds();
            var duration = Math.Max(0, endSeconds - startSeconds);

            _trimRangeValueLabel.Text =
                "Start " + AudioFileInfo.FormatTimecode(startSeconds) +
                " | End " + AudioFileInfo.FormatTimecode(endSeconds);

            if (startSeconds <= 0.05d && Math.Abs(endSeconds - GetAudioDuration()) <= 0.05d)
            {
                _trimSummaryLabel.Text = "Full audio will be used: " + AudioFileInfo.FormatTimecode(GetAudioDuration()) + ".";
            }
            else
            {
                _trimSummaryLabel.Text =
                    "Selected range: " + AudioFileInfo.FormatTimecode(startSeconds) +
                    " to " + AudioFileInfo.FormatTimecode(endSeconds) +
                    " (" + AudioFileInfo.FormatTimecode(duration) + ").";
            }
        }

        private bool TryGetTrimSelection(out double startSeconds, out double endSeconds, out bool hasTrim, out string errorMessage)
        {
            startSeconds = 0;
            endSeconds = 0;
            hasTrim = false;
            errorMessage = string.Empty;

            if (_currentInfo == null)
            {
                return true;
            }

            startSeconds = GetTrimStartSeconds();
            endSeconds = GetTrimEndSeconds();

            if (startSeconds < 0)
            {
                startSeconds = 0;
            }

            if (endSeconds > GetAudioDuration())
            {
                endSeconds = GetAudioDuration();
            }

            if (endSeconds <= startSeconds + 0.05d)
            {
                errorMessage = "End time must be greater than start time.";
                return false;
            }

            hasTrim = startSeconds > 0.05d || endSeconds < GetAudioDuration() - 0.05d;
            return true;
        }

        private double GetTrimStartSeconds()
        {
            return _trimRangeSelector.SelectionStartSeconds;
        }

        private double GetTrimEndSeconds()
        {
            return _trimRangeSelector.SelectionEndSeconds;
        }

        private double GetAudioDuration()
        {
            return _currentInfo != null && _currentInfo.DurationSeconds > 0 ? _currentInfo.DurationSeconds : 0;
        }

        private void AlignPlayheadToTrimSelection()
        {
            if (_currentInfo == null)
            {
                _trimRangeSelector.PlayheadSeconds = -1;
                return;
            }

            _trimRangeSelector.PlayheadSeconds = GetTrimStartSeconds();
        }

        private void UpdatePreviewStatusForStoppedState()
        {
            if (_previewState != PreviewState.Stopped)
            {
                return;
            }

            if (_currentInfo == null)
            {
                _previewStatusLabel.Text = "Preview stopped.";
                return;
            }

            _previewStatusLabel.Text =
                "Preview range: " + AudioFileInfo.FormatTimecode(GetTrimStartSeconds()) +
                " to " + AudioFileInfo.FormatTimecode(GetTrimEndSeconds()) + ".";
        }

        private void UpdateZoomButtonState()
        {
            UpdatePreviewControlState();
        }

        private void UpdatePreviewControlState()
        {
            var hasFile = _currentInfo != null;
            string playbackMessage;
            var playbackReady = _service.IsPlaybackReady(out playbackMessage);

            _previewButton.Enabled = hasFile && playbackReady && _operationCts == null && !_isBusy;
            _resetTrimButton.Enabled = hasFile && _operationCts == null && !_isBusy;
            _trimRangeSelector.Enabled = hasFile && _operationCts == null && !_isBusy;

            var zoomControlsEnabled = hasFile && _operationCts == null && !_isBusy;
            _zoomInButton.Enabled = zoomControlsEnabled && _trimRangeSelector.CanZoomIn;
            _zoomOutButton.Enabled = zoomControlsEnabled && _trimRangeSelector.CanZoomOut;
            _zoomFitButton.Enabled = zoomControlsEnabled && _trimRangeSelector.CanZoomOut;

            if (!hasFile)
            {
                _previewButton.Text = "Play Preview";
            }
            else if (_previewState == PreviewState.Playing)
            {
                _previewButton.Text = "Pause Preview";
            }
            else if (_previewState == PreviewState.Paused)
            {
                _previewButton.Text = "Resume Preview";
            }
            else
            {
                _previewButton.Text = "Play Preview";
            }
        }

        private Task LoadAudioFileAsync(string inputPath)
        {
            return LoadAudioFileAsync(inputPath, true);
        }

        private async Task<bool> LoadAudioFileAsync(string inputPath, bool manageBusyState)
        {
            if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            {
                return false;
            }

            StopPreviewPlayback();
            if (manageBusyState)
            {
                ToggleRunningState(true, true);
            }

            AppendLog("Analyzing " + inputPath);

            try
            {
                _currentInfo = await _service.InspectAsync(inputPath, CancellationToken.None);
                _inputPathTextBox.Text = inputPath;

                if (string.IsNullOrWhiteSpace(_outputFolderTextBox.Text))
                {
                    _outputFolderTextBox.Text = Path.GetDirectoryName(inputPath);
                }

                FillMetadata(_currentInfo);
                try
                {
                    _trimRangeSelector.WaveformPeaks = await _service.GetWaveformPeaksAsync(_currentInfo, 520, CancellationToken.None);
                }
                catch (Exception waveformEx)
                {
                    _trimRangeSelector.WaveformPeaks = new float[0];
                    AppendLog("Waveform preview unavailable: " + waveformEx.Message);
                }

                ConfigureTrimControls();
                UpdateCompressionPreview();
                AppendLog("Loaded " + _currentInfo.DisplayName + " (" + _currentInfo.DisplayFormatSummary + ")");
                return true;
            }
            catch (Exception ex)
            {
                _currentInfo = null;
                FillMetadata(null);
                _trimRangeSelector.WaveformPeaks = new float[0];
                ConfigureTrimControls();
                UpdateCompressionPreview();
                AppendLog("Analysis failed: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Unable to read the file", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally
            {
                if (manageBusyState)
                {
                    ToggleRunningState(false);
                }
            }
        }

        private async Task CompressAsync()
        {
            if (_currentInfo == null)
            {
                MessageBox.Show(this, "Import or select an audio file first.", "No file selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            double trimStartSeconds;
            double trimEndSeconds;
            bool hasTrim;
            string trimError;
            if (!TryGetTrimSelection(out trimStartSeconds, out trimEndSeconds, out hasTrim, out trimError))
            {
                MessageBox.Show(this, trimError, "Invalid trim range", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var plan = _service.CreatePlan(_currentInfo, GetCompressionPercent(), _qualityGuardCheckBox.Checked, hasTrim);
            if (!plan.CanProceed)
            {
                UpdateCompressionPreview();
                MessageBox.Show(this, plan.WarningMessage, "Compression blocked", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var outputPath = BuildOutputPath();
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                MessageBox.Show(this, "Choose a valid output folder.", "Invalid output folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _operationCts = new CancellationTokenSource();
            _lastOutputPath = null;
            StopPreviewPlayback();
            ToggleRunningState(true);
            UpdateProgress(new CompressionProgress { Percentage = 0, StatusText = "Starting compression" });
            AppendLog("Starting compression with " + GetCompressionPercent() + "% target reduction.");
            AppendLog(plan.Summary);
            if (hasTrim)
            {
                AppendLog("Trim selection: " + AudioFileInfo.FormatTimecode(trimStartSeconds) + " to " + AudioFileInfo.FormatTimecode(trimEndSeconds));
            }

            try
            {
                var options = new CompressionOptions
                {
                    InputPath = _currentInfo.InputPath,
                    OutputPath = outputPath,
                    ReductionPercent = GetCompressionPercent(),
                    ProtectQuality = _qualityGuardCheckBox.Checked,
                    TrimStartSeconds = hasTrim ? (double?)trimStartSeconds : null,
                    TrimEndSeconds = hasTrim ? (double?)trimEndSeconds : null,
                };

                var progress = new Progress<CompressionProgress>(UpdateProgress);
                var result = await _service.CompressAsync(options, progress, _operationCts.Token);
                _lastOutputPath = result.OutputPath;
                AppendLog(result.Message);
                if (!string.IsNullOrWhiteSpace(result.WarningMessage))
                {
                    AppendLog("Note: " + result.WarningMessage);
                }

                MessageBox.Show(this, result.Message, "Compression complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (OperationCanceledException)
            {
                UpdateProgress(new CompressionProgress { Percentage = 0, StatusText = "Compression canceled" });
                AppendLog("Compression canceled by the user.");
            }
            catch (Exception ex)
            {
                UpdateProgress(new CompressionProgress { Percentage = 0, StatusText = "Compression failed" });
                AppendLog("Compression failed: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Compression failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                DisposeOperationCancellationSource();
                ToggleRunningState(false);
            }
        }

        private void CancelOperation()
        {
            if (_operationCts != null && !_operationCts.IsCancellationRequested)
            {
                AppendLog("Cancel requested.");
                _operationCts.Cancel();
            }
        }

        private void DisposeOperationCancellationSource()
        {
            if (_operationCts != null)
            {
                _operationCts.Dispose();
                _operationCts = null;
            }
        }

        private void OpenOutputFolder(object sender, EventArgs e)
        {
            var folder = !string.IsNullOrWhiteSpace(_lastOutputPath) && File.Exists(_lastOutputPath)
                ? Path.GetDirectoryName(_lastOutputPath)
                : _outputFolderTextBox.Text;

            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            {
                Process.Start("explorer.exe", folder);
            }
        }

        private void PlayPreview()
        {
            if (_currentInfo == null)
            {
                return;
            }

            string playbackMessage;
            if (!_service.IsPlaybackReady(out playbackMessage))
            {
                MessageBox.Show(this, playbackMessage, "Preview unavailable", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            double startSeconds;
            double endSeconds;
            bool hasTrim;
            string trimError;
            if (!TryGetTrimSelection(out startSeconds, out endSeconds, out hasTrim, out trimError))
            {
                MessageBox.Show(this, trimError, "Invalid trim range", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            StopPreviewPlayback();

            try
            {
                StartPreviewPlayback(startSeconds, endSeconds, true);
            }
            catch (Exception ex)
            {
                _previewState = PreviewState.Stopped;
                _previewStatusLabel.Text = "Preview failed.";
                AppendLog("Preview failed: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Preview failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UpdatePreviewControlState();
            }
        }

        private void SeekPreviewPlayback(double requestedStartSeconds)
        {
            if (_currentInfo == null || _previewState != PreviewState.Playing)
            {
                return;
            }

            double startSeconds;
            double endSeconds;
            bool hasTrim;
            string trimError;
            if (!TryGetTrimSelection(out startSeconds, out endSeconds, out hasTrim, out trimError))
            {
                StopPreviewPlayback();
                return;
            }

            var maxStartSeconds = Math.Max(startSeconds, endSeconds - 0.1d);
            var playbackStartSeconds = Math.Max(startSeconds, Math.Min(maxStartSeconds, requestedStartSeconds));

            try
            {
                StartPreviewPlayback(playbackStartSeconds, endSeconds, false);
            }
            catch (Exception ex)
            {
                _previewState = PreviewState.Stopped;
                _previewStatusLabel.Text = "Preview failed.";
                AppendLog("Preview failed: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Preview failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UpdatePreviewControlState();
            }
        }

        private void StartPreviewPlayback(double playbackStartSeconds, double playbackEndSeconds, bool appendLog)
        {
            _previewTimer.Stop();
            ReleasePreviewProcess();

            var durationSeconds = Math.Max(0.1d, playbackEndSeconds - playbackStartSeconds);
            _previewProcess = new Process
            {
                StartInfo = _service.CreatePreviewStartInfo(_currentInfo.InputPath, playbackStartSeconds, durationSeconds),
                EnableRaisingEvents = true,
            };
            _previewProcess.Exited += PreviewProcessOnExited;
            _previewProcess.Start();
            _previewState = PreviewState.Playing;
            _previewSelectionStartSeconds = playbackStartSeconds;
            _previewSelectionEndSeconds = playbackEndSeconds;
            _previewElapsedBeforePauseSeconds = 0;
            _previewStartedAtUtc = DateTime.UtcNow;
            _trimRangeSelector.PlayheadSeconds = playbackStartSeconds;
            _previewTimer.Start();

            _previewStatusLabel.Text = "Playing preview: " + AudioFileInfo.FormatTimecode(playbackStartSeconds) + " to " + AudioFileInfo.FormatTimecode(playbackEndSeconds);
            if (appendLog)
            {
                AppendLog(_previewStatusLabel.Text);
            }
        }

        private void ReleasePreviewProcess()
        {
            if (_previewProcess == null)
            {
                return;
            }

            try
            {
                _previewProcess.Exited -= PreviewProcessOnExited;
                if (!_previewProcess.HasExited)
                {
                    _previewProcess.Kill();
                }
            }
            catch
            {
            }
            finally
            {
                _previewProcess.Dispose();
                _previewProcess = null;
            }
        }

        private void PausePreview()
        {
            if (_previewProcess == null || _previewProcess.HasExited || _previewState != PreviewState.Playing)
            {
                return;
            }

            try
            {
                _previewElapsedBeforePauseSeconds += (DateTime.UtcNow - _previewStartedAtUtc).TotalSeconds;

                // ffplay pushes audio into the OS audio engine ahead of playback, so suspending the
                // process (NtSuspendProcess) does not reliably stop sound that has already been handed
                // off to the audio device. Killing the process guarantees playback stops immediately.
                _previewTimer.Stop();
                ReleasePreviewProcess();

                _previewState = PreviewState.Paused;
                _previewStatusLabel.Text = "Preview paused.";
                AppendLog("Preview paused.");
            }
            catch (Exception ex)
            {
                AppendLog("Unable to pause preview: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Pause failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UpdatePreviewControlState();
            }
        }

        private void ResumePreview()
        {
            if (_currentInfo == null || _previewState != PreviewState.Paused)
            {
                return;
            }

            var resumeStartSeconds = _previewSelectionStartSeconds + _previewElapsedBeforePauseSeconds;
            if (resumeStartSeconds >= _previewSelectionEndSeconds - 0.05d)
            {
                // Paused at (or past) the end of the range; start over from the beginning of the trim selection.
                StopPreviewPlayback();
                PlayPreview();
                return;
            }

            try
            {
                StartPreviewPlayback(resumeStartSeconds, _previewSelectionEndSeconds, true);
                _previewStatusLabel.Text = "Resumed preview at " + AudioFileInfo.FormatTimecode(resumeStartSeconds) + ".";
                AppendLog("Preview resumed at " + AudioFileInfo.FormatTimecode(resumeStartSeconds) + ".");
            }
            catch (Exception ex)
            {
                _previewState = PreviewState.Stopped;
                _previewStatusLabel.Text = "Preview failed.";
                AppendLog("Resume preview failed: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Preview failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UpdatePreviewControlState();
            }
        }

        private void StopPreviewPlayback()
        {
            _previewTimer.Stop();
            ReleasePreviewProcess();

            _previewState = PreviewState.Stopped;
            _previewElapsedBeforePauseSeconds = 0;
            _previewStartedAtUtc = DateTime.MinValue;
            if (_currentInfo != null)
            {
                _trimRangeSelector.PlayheadSeconds = GetTrimStartSeconds();
            }
            else
            {
                _trimRangeSelector.PlayheadSeconds = -1;
            }
            UpdatePreviewStatusForStoppedState();
            UpdatePreviewControlState();
        }

        private void PreviewProcessOnExited(object sender, EventArgs e)
        {
            if (!IsHandleCreated)
            {
                return;
            }

            BeginInvoke((MethodInvoker)delegate
            {
                _previewTimer.Stop();
                if (_previewProcess != null)
                {
                    try
                    {
                        _previewProcess.Dispose();
                    }
                    catch
                    {
                    }

                    _previewProcess = null;
                }

                _previewState = PreviewState.Stopped;
                _previewElapsedBeforePauseSeconds = 0;
                _previewStartedAtUtc = DateTime.MinValue;
                _trimRangeSelector.PlayheadSeconds = GetTrimStartSeconds();
                _previewStatusLabel.Text =
                    "Preview finished: " + AudioFileInfo.FormatTimecode(_previewSelectionStartSeconds) +
                    " to " + AudioFileInfo.FormatTimecode(_previewSelectionEndSeconds) + ".";
                UpdatePreviewControlState();
            });
        }

        private void PreviewTimerOnTick(object sender, EventArgs e)
        {
            if (_previewState != PreviewState.Playing)
            {
                return;
            }

            var currentSeconds = _previewSelectionStartSeconds +
                                 _previewElapsedBeforePauseSeconds +
                                 (DateTime.UtcNow - _previewStartedAtUtc).TotalSeconds;

            if (currentSeconds >= _previewSelectionEndSeconds)
            {
                currentSeconds = _previewSelectionEndSeconds;
            }

            _trimRangeSelector.PlayheadSeconds = currentSeconds;
            _previewStatusLabel.Text = "Playing " + AudioFileInfo.FormatTimecode(currentSeconds) + " of " + AudioFileInfo.FormatTimecode(_previewSelectionEndSeconds);
        }

        private void CompressionTrackBarOnScroll(object sender, EventArgs e)
        {
            if (_compressionNumeric.Value != _compressionTrackBar.Value)
            {
                _compressionNumeric.Value = _compressionTrackBar.Value;
            }

            UpdateCompressionPreview();
        }

        private void CompressionNumericOnValueChanged(object sender, EventArgs e)
        {
            if (_compressionTrackBar.Value != Decimal.ToInt32(_compressionNumeric.Value))
            {
                _compressionTrackBar.Value = Decimal.ToInt32(_compressionNumeric.Value);
            }

            UpdateCompressionPreview();
        }

        private void DropPanelOnDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = DragDropEffects.Copy;
            }
        }

        private async Task DropPanelOnDragDropAsync(DragEventArgs e)
        {
            if (e.Data == null)
            {
                return;
            }

            var data = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (data != null && data.Length > 0)
            {
                await LoadAudioFileAsync(data[0]);
            }
        }

        private void RefreshToolStatus()
        {
            string compressionMessage;
            var compressionReady = _service.IsReady(out compressionMessage);
            string playbackMessage;
            var playbackReady = _service.IsPlaybackReady(out playbackMessage);
            string youtubeMessage;
            var youtubeReady = _service.IsYoutubeImportReady(out youtubeMessage);
            var allToolsReady = compressionReady && playbackReady && youtubeReady;

            _toolStatusLabel.Text = compressionMessage + " " + playbackMessage + " " + youtubeMessage;
            _toolStatusLabel.ForeColor = allToolsReady ? Color.FromArgb(16, 108, 56) : Color.FromArgb(176, 84, 0);
            _youtubeUrlTextBox.AccessibleDescription = youtubeMessage;
            _downloadYoutubeButton.Enabled = !_isBusy && youtubeReady;
        }

        private void FillMetadata(AudioFileInfo info)
        {
            _formatValueLabel.Text = info != null ? info.FormatDisplay : "-";
            _codecValueLabel.Text = info != null ? info.CodecDisplay : "-";
            _durationValueLabel.Text = info != null ? info.DurationDisplay : "-";
            _bitrateValueLabel.Text = info != null ? info.BitrateDisplay : "-";
            _sampleRateValueLabel.Text = info != null ? info.SampleRateDisplay : "-";
            _channelsValueLabel.Text = info != null ? info.ChannelDisplay : "-";
            _fileSizeValueLabel.Text = info != null ? info.FileSizeDisplay : "-";
        }

        private void UpdateCompressionPreview()
        {
            if (_currentInfo == null)
            {
                _currentPlan = null;
                _targetSummaryLabel.Text = "Import or load a file to preview the target bitrate.";
                _warningLabel.Text = "The app preserves the same file extension as the input file.";
                _warningLabel.ForeColor = Color.FromArgb(82, 94, 112);
                _outputPreviewLabel.Text = "Import or select an audio file to preview the output name.";
                _compressButton.Enabled = false;
                UpdateTrimSummary();
                UpdatePreviewControlState();
                return;
            }

            double trimStartSeconds;
            double trimEndSeconds;
            bool hasTrim;
            string trimError;
            var trimIsValid = TryGetTrimSelection(out trimStartSeconds, out trimEndSeconds, out hasTrim, out trimError);
            _currentPlan = _service.CreatePlan(_currentInfo, GetCompressionPercent(), _qualityGuardCheckBox.Checked, hasTrim);
            var trimOnlyExport = hasTrim && GetCompressionPercent() <= 0;

            _targetSummaryLabel.Text = hasTrim && trimIsValid
                ? _currentPlan.Summary + " Selected duration: " + AudioFileInfo.FormatTimecode(trimEndSeconds - trimStartSeconds) + "."
                : _currentPlan.Summary;

            if (!trimIsValid)
            {
                _warningLabel.Text = trimError;
                _warningLabel.ForeColor = Color.FromArgb(168, 0, 0);
            }
            else if (string.IsNullOrWhiteSpace(_currentPlan.WarningMessage))
            {
                if (trimOnlyExport)
                {
                    _warningLabel.Text = "Trim-only export is enabled. The selected range will be saved without re-encoding.";
                    _warningLabel.ForeColor = Color.FromArgb(16, 108, 56);
                }
                else
                {
                    _warningLabel.Text = _qualityGuardCheckBox.Checked
                        ? "Quality guard is active. Unsafe bitrate targets will be clamped or blocked."
                        : "Quality guard is disabled. The chosen percentage will be applied as aggressively as the file type allows.";
                    _warningLabel.ForeColor = _qualityGuardCheckBox.Checked ? Color.FromArgb(16, 108, 56) : Color.FromArgb(156, 73, 0);
                }
            }
            else
            {
                _warningLabel.Text = trimOnlyExport
                    ? "Trim-only export is enabled. The selected range will be saved without re-encoding."
                    : _currentPlan.WarningMessage;
                _warningLabel.ForeColor = _currentPlan.CanProceed ? Color.FromArgb(156, 73, 0) : Color.FromArgb(168, 0, 0);
            }

            _outputPreviewLabel.Text = BuildOutputPath(true) ?? "Choose an output folder to preview the saved file.";
            string toolMessage;
            _compressButton.Enabled = trimIsValid && _currentPlan.CanProceed && _service.IsReady(out toolMessage);
            UpdateTrimSummary();
            UpdatePreviewControlState();
        }

        private int GetCompressionPercent()
        {
            return Decimal.ToInt32(_compressionNumeric.Value);
        }

        private string BuildOutputPath(bool previewOnly = false)
        {
            if (_currentInfo == null)
            {
                return null;
            }

            var outputFolder = string.IsNullOrWhiteSpace(_outputFolderTextBox.Text)
                ? Path.GetDirectoryName(_currentInfo.InputPath)
                : _outputFolderTextBox.Text;

            if (string.IsNullOrWhiteSpace(outputFolder))
            {
                return null;
            }

            var baseName = Path.GetFileNameWithoutExtension(_currentInfo.InputPath);
            var extension = Path.GetExtension(_currentInfo.InputPath);
            var candidate = Path.Combine(outputFolder, baseName + "-compressed" + extension);

            if (previewOnly)
            {
                return candidate;
            }

            var index = 2;
            while (File.Exists(candidate))
            {
                candidate = Path.Combine(outputFolder, baseName + "-compressed-" + index + extension);
                index++;
            }

            return candidate;
        }

        private void ToggleRunningState(bool running, bool analysisOnly = false)
        {
            _isBusy = running;
            string youtubeMessage;
            var youtubeReady = _service.IsYoutubeImportReady(out youtubeMessage);
            _youtubeUrlTextBox.AccessibleDescription = youtubeMessage;
            _youtubeUrlTextBox.Enabled = !running;
            _downloadYoutubeButton.Enabled = !running && youtubeReady;
            _browseInputButton.Enabled = !running;
            _browseOutputButton.Enabled = !running;
            _compressionTrackBar.Enabled = !running;
            _compressionNumeric.Enabled = !running;
            _qualityGuardCheckBox.Enabled = !running;
            _cancelButton.Enabled = running && !analysisOnly;
            _openFolderButton.Enabled = !running && (!string.IsNullOrWhiteSpace(_lastOutputPath) || Directory.Exists(_outputFolderTextBox.Text));
            string toolMessage;
            _compressButton.Enabled = !running && _currentPlan != null && _currentPlan.CanProceed && _service.IsReady(out toolMessage);
            UseWaitCursor = running;

            if (analysisOnly && running)
            {
                _progressBar.Style = ProgressBarStyle.Marquee;
                _progressStatusLabel.Text = "Analyzing";
            }
            else if (!running)
            {
                _progressBar.Style = ProgressBarStyle.Continuous;
            }

            UpdatePreviewControlState();
        }

        private void UpdateProgress(CompressionProgress progress)
        {
            if (progress == null)
            {
                return;
            }

            if (progress.IsIndeterminate)
            {
                _progressBar.Style = ProgressBarStyle.Marquee;
            }
            else
            {
                if (_progressBar.Style != ProgressBarStyle.Continuous)
                {
                    _progressBar.Style = ProgressBarStyle.Continuous;
                }

                var value = progress.Percentage;
                if (value < 0)
                {
                    value = 0;
                }
                else if (value > 100)
                {
                    value = 100;
                }

                _progressBar.Value = value;
            }

            _progressStatusLabel.Text = progress.StatusText ?? "Working";
            if (!string.IsNullOrWhiteSpace(progress.LogLine))
            {
                AppendLog(progress.LogLine);
            }
        }

        private void AppendLog(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            _logTextBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message.Trim() + Environment.NewLine);
        }
    }
}
