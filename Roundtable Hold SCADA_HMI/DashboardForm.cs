using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;
using Roundtable_Hold_SCADA_HMI.Source.Persistence;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace Roundtable_Hold_SCADA_HMI
{
    public partial class DashboardForm : Form
    {
        private const string ForgeDeviceId = "FORGE-001";
        private const string ChamberDeviceId = "CHAMBER-001";
        private const string LibraryDeviceId = "LIBRARY-001";
        private const string GrandHallDeviceId = "HALL-001";
        private const int MaximumTrendSampleCount = 60;
        private const int TrendChartWidth = 390;
        private const int TrendChartHeight = 220;
        private const int RoomReadingsRefreshIntervalMilliseconds = 35_000;
        private static readonly string[] RoomDeviceIds =
        [
            ForgeDeviceId,
            ChamberDeviceId,
            LibraryDeviceId,
            GrandHallDeviceId
        ];

        // =========================================================
        // DASHBOARD COLOURS
        // =========================================================

        // Background behind the main dashboard content.
        private readonly Color _backgroundColor =
            Color.FromArgb(8, 18, 24);

        // Background of the top header.
        private readonly Color _headerColor =
            Color.FromArgb(12, 27, 36);

        // Background of the left navigation menu.
        private readonly Color _sidebarColor =
            Color.FromArgb(9, 22, 29);

        // Background used for dashboard cards and content panels.
        private readonly Color _panelColor =
            Color.FromArgb(15, 33, 42);

        // Colour of the selected navigation button.
        private readonly Color _selectedButtonColor =
            Color.FromArgb(66, 62, 49);

        // Colour shown when the mouse moves over a button.
        private readonly Color _hoverColor =
            Color.FromArgb(32, 50, 60);

        // Gold accent inspired by the Roundtable Hold theme.
        private readonly Color _goldColor =
            Color.FromArgb(202, 166, 101);

        // Main text colour.
        private readonly Color _primaryTextColor =
            Color.FromArgb(235, 239, 242);

        // Less-important text colour.
        private readonly Color _secondaryTextColor =
            Color.FromArgb(165, 180, 191);


        // =========================================================
        // MAIN CONTROLS
        // =========================================================

        // Top section containing the title and overall status.
        private Panel _headerPanel = null!;

        // Left-side navigation area.
        private Panel _sidebarPanel = null!;

        private Image? _sidebarArtwork;
        private Image? _overviewArtwork;

        // Main application content area.
        private ArtworkPanel _contentPanel = null!;

        // Area where each page's content appears.
        private Panel _pageBodyPanel = null!;

        // Current page heading.
        private Label _pageTitleLabel = null!;

        // Description shown below the page heading.
        private Label _pageDescriptionLabel = null!;

        private OverviewTitlePanel _overviewTitlePanel = null!;

        // Displays the overall system state.
        private Label _overallStatusLabel = null!;

        // Remembers the currently selected navigation button.
        private Button? _selectedNavigationButton;


        // =========================================================
        // MESSAGE BUS
        // =========================================================

        private readonly IMessageBus _messageBus;
        private readonly SQLiteEventRepository _eventRepository;
        private readonly Stopwatch _applicationUptime = Stopwatch.StartNew();
        private readonly ConcurrentQueue<DateTime> _recentMessageTimes = new();
        private readonly ConcurrentQueue<DateTime> _recentTelemetryTimes = new();
        private readonly ConcurrentQueue<DateTime> _recentAlarmTimes = new();
        private readonly ConcurrentDictionary<string, string> _commandFeedback =
            new(StringComparer.Ordinal);
        private long _messagesProcessed;
        private long _telemetryMessagesReceived;
        private long _alarmMessagesReceived;
        private long _commandMessagesReceived;
        private System.Windows.Forms.Timer? _diagnosticsTimer;
        private System.Windows.Forms.Timer? _overviewActivityTimer;
        private System.Windows.Forms.Timer? _roomReadingsRefreshTimer;
        private DateTime _lastDiagnosticsChartSample = DateTime.MinValue;
        private DateTime _lastDiagnosticsDatabaseRefresh = DateTime.MinValue;
        private bool _diagnosticsDatabaseRefreshInProgress;
        private bool _overviewRefreshInProgress;
        private ListView? _overviewRecentEventsList;
        private ListView? _overviewActiveAlarmsList;
        private Button? _acknowledgeAlarmButton;
        private Button? _eventHistoryNavigationButton;
        private EventHistoryPageControls? _eventHistoryPage;
        private DiagnosticsPageControls? _diagnosticsPage;

        // Active subscriptions.
        private readonly List<IDisposable> _subscriptions =
            new();


        private readonly Dictionary<string, (Label StatusLabel, Label TelemetryLabel, Panel Indicator)> _roomCards =
            new(StringComparer.Ordinal);

        private readonly Dictionary<string, DeviceTelemetry> _latestTelemetry =
            new(StringComparer.Ordinal);

        private readonly Dictionary<string, Dictionary<string, List<TelemetryTrendSample>>> _telemetryHistory =
            new(StringComparer.Ordinal);

        private readonly Dictionary<string, RoomPageControls> _roomPages =
            new(StringComparer.Ordinal);

        private readonly Dictionary<string, RoomMapNodeControls> _roomMapNodes =
            new(StringComparer.Ordinal);

        private readonly Dictionary<string, Button> _roomNavigationButtons =
            new(StringComparer.Ordinal);

        private Label? _mapHubStatusLabel;

        private string? _activeRoomPageId;

        // =========================================================
        // FORM CONSTRUCTOR
        // =========================================================

        public DashboardForm(
            IMessageBus messageBus,
            SQLiteEventRepository eventRepository)
        {
            InitializeComponent();

            _messageBus = messageBus ??
                throw new ArgumentNullException(nameof(messageBus));
            _eventRepository = eventRepository ??
                throw new ArgumentNullException(nameof(eventRepository));

            ConfigureWindow();

            BuildDashboardLayout();

            SubscribeToMessages();

            ShowOverviewPage();
        }

        // =========================================================
        // WINDOW CONFIGURATION
        // =========================================================

        private void ConfigureWindow()
        {
            // Text shown in the Windows title bar.
            Text = "Roundtable Hold SCADA/HMI";

            // Start in the centre of the screen.
            StartPosition = FormStartPosition.CenterScreen;

            // Starting window size.
            Size = new Size(1400, 850);

            // Prevent the window from becoming too small.
            MinimumSize = new Size(1100, 700);

            // Open maximized.
            WindowState = FormWindowState.Maximized;

            // Set the main background and font.
            BackColor = _backgroundColor;
            Font = new Font("Segoe UI", 10F);

            // Run cleanup code before closing.
            FormClosing += DashboardForm_FormClosing;
        }

        // =========================================================
        // BUILD THE MAIN LAYOUT
        // =========================================================

        private void BuildDashboardLayout()
        {
            // Removes anything added to the blank form.
            Controls.Clear();

            BuildHeader();
            BuildSidebar();
            BuildContentArea();

            /*
             * Control order matters:
             *
             * Content fills the remaining space.
             * Sidebar stays on the left.
             * Header stays at the top.
             */
            Controls.Add(_contentPanel);
            Controls.Add(_sidebarPanel);
            Controls.Add(_headerPanel);
        }

        // =========================================================
        // HEADER
        // =========================================================

        private void BuildHeader()
        {
            _headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 110,
                BackColor = _headerColor,
                Padding = new Padding(30, 15, 30, 15)
            };

            // Main application title.
            Label applicationTitle = new Label
            {
                AutoSize = true,
                Text = "ROUNDTABLE HOLD",
                ForeColor = _goldColor,
                Font = new Font(
                    "Georgia",
                    25F,
                    FontStyle.Bold
                ),
                Location = new Point(30, 15)
            };

            // Subtitle beneath the title.
            Label applicationSubtitle = new Label
            {
                AutoSize = true,
                Text = "SCADA / HMI OPERATIONS CENTRE",
                ForeColor = _secondaryTextColor,
                Font = new Font(
                    "Segoe UI",
                    10F,
                    FontStyle.Bold
                ),
                Location = new Point(34, 64)
            };

            // Heading above the overall status.
            Label overallStatusTitle = new Label
            {
                AutoSize = true,
                Text = "OVERALL SYSTEM STATUS",
                ForeColor = _secondaryTextColor,
                Font = new Font(
                    "Segoe UI",
                    9F,
                    FontStyle.Bold
                )
            };

            // Changes to the aggregate state as room telemetry arrives.
            _overallStatusLabel = new Label
            {
                AutoSize = true,
                Text = "●  CONNECTING",
                ForeColor = Color.SlateGray,
                Font = new Font(
                    "Segoe UI",
                    16F,
                    FontStyle.Bold
                )
            };

            // Puts the status title and value into one vertical group.
            FlowLayoutPanel statusArea = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.Transparent
            };

            statusArea.Controls.Add(overallStatusTitle);
            statusArea.Controls.Add(_overallStatusLabel);

            _headerPanel.Controls.Add(applicationTitle);
            _headerPanel.Controls.Add(applicationSubtitle);
            _headerPanel.Controls.Add(statusArea);

            // Keeps the status area aligned to the right.
            void PositionStatusArea()
            {
                statusArea.Left =
                    _headerPanel.ClientSize.Width -
                    statusArea.Width -
                    40;

                statusArea.Top = 22;
            }

            _headerPanel.Resize += (_, _) =>
            {
                PositionStatusArea();
            };

            PositionStatusArea();
        }

        // =========================================================
        // SIDEBAR
        // =========================================================

        private void BuildSidebar()
        {
            string artworkPath = Path.Combine(
                AppContext.BaseDirectory,
                "Assets",
                "ErdtreeSidebar.png");
            _sidebarArtwork = LoadArtwork(artworkPath);

            _sidebarPanel = new ArtworkPanel(
                _sidebarArtwork,
                Color.FromArgb(185, 8, 18, 24),
                0.7F)
            {
                Dock = DockStyle.Left,
                Width = 230,
                BackColor = _sidebarColor,
                Padding = new Padding(15, 24, 15, 15)
            };

            // Holds all navigation buttons vertically.
            FlowLayoutPanel navigationPanel =
                new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    FlowDirection = FlowDirection.TopDown,
                    WrapContents = false,
                    AutoScroll = true,
                    BackColor = Color.Transparent
                };

            Button overviewButton =
                CreateNavigationButton(
                    "⌂   Overview",
                    OverviewButton_Click
                );

            Button forgeButton =
                CreateNavigationButton(
                    "⚒   Forge",
                    ForgeButton_Click
                );

            Button chamberButton =
                CreateNavigationButton(
                    "✦   Fia's Chamber",
                    ChamberButton_Click
                );

            Button libraryButton =
                CreateNavigationButton(
                    "▤   Gideon's Library",
                    LibraryButton_Click
                );

            Button grandHallButton =
                CreateNavigationButton(
                    "◆   Grand Hall",
                    GrandHallButton_Click
                );

            Button eventHistoryButton =
                CreateNavigationButton(
                    "☷   Event History",
                    EventHistoryButton_Click
                );
            _eventHistoryNavigationButton = eventHistoryButton;

            Button systemButton =
                CreateNavigationButton(
                    "⚙   System",
                    SettingsButton_Click
                );

            _roomNavigationButtons[ForgeDeviceId] = forgeButton;
            _roomNavigationButtons[ChamberDeviceId] = chamberButton;
            _roomNavigationButtons[LibraryDeviceId] = libraryButton;
            _roomNavigationButtons[GrandHallDeviceId] = grandHallButton;

            navigationPanel.Controls.Add(overviewButton);
            navigationPanel.Controls.Add(forgeButton);
            navigationPanel.Controls.Add(chamberButton);
            navigationPanel.Controls.Add(libraryButton);
            navigationPanel.Controls.Add(grandHallButton);
            navigationPanel.Controls.Add(eventHistoryButton);
            navigationPanel.Controls.Add(systemButton);

            _sidebarPanel.Controls.Add(navigationPanel);

            // Highlight Overview when the application opens.
            SelectNavigationButton(overviewButton);
        }

        private static Image LoadArtwork(string imagePath)
        {
            using Image source = Image.FromFile(imagePath);
            return new Bitmap(source);
        }


        // Creates one consistently styled navigation button.
        private Button CreateNavigationButton(
            string text,
            EventHandler clickAction)
        {
            Button button = new Button
            {
                Text = text,
                Width = 195,
                Height = 52,
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(14, 0, 0, 0),
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.Hand,
                ForeColor = _primaryTextColor,
                BackColor = Color.Transparent,
                Font = new Font(
                    "Segoe UI",
                    10.5F
                )
            };

            // Remove the default Windows button outline.
            button.FlatAppearance.BorderSize = 0;

            // Change colour when the pointer is over the button.
            button.FlatAppearance.MouseOverBackColor =
                _hoverColor;

            // Connect the button to its event method.
            button.Click += clickAction;

            return button;
        }


        // Highlights the selected navigation button.
        private void SelectNavigationButton(
            Button selectedButton)
        {
            // Restore the previous button to its normal style.
            if (_selectedNavigationButton != null)
            {
                _selectedNavigationButton.BackColor =
                    Color.Transparent;

                _selectedNavigationButton.ForeColor =
                    _primaryTextColor;
            }

            // Highlight the newly selected button.
            selectedButton.BackColor =
                _selectedButtonColor;

            selectedButton.ForeColor =
                _goldColor;

            _selectedNavigationButton = selectedButton;
        }

        // =========================================================
        // CONTENT AREA
        // =========================================================

        // Creates the main content area where each page's content appears.
        private void BuildContentArea()
        {
            string artworkPath = Path.Combine(
                AppContext.BaseDirectory,
                "Assets",
                "EldenRingOverviewBackground.png");
            _overviewArtwork = LoadArtwork(artworkPath);

            _contentPanel = new ArtworkPanel(
                null,
                Color.FromArgb(155, 8, 18, 24),
                0.5F)
            {
                Dock = DockStyle.Fill,
                BackColor = _backgroundColor,
                Padding = new Padding(28)
            };

            _pageTitleLabel = new Label
            {
                AutoSize = true,
                Text = "Roundtable Hold Overview",
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Font = new Font(
                    "Segoe UI",
                    22F,
                    FontStyle.Bold
                ),
                Location = new Point(10, 10)
            };
            // Description shown below the page heading.
            _pageDescriptionLabel = new Label
            {
                AutoSize = true,
                Text =
                    "Monitor the current condition of every room.",
                ForeColor = Color.FromArgb(200, 220, 232),
                BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 11F),
                Location = new Point(14, 56)
            };
            _overviewTitlePanel = new OverviewTitlePanel(_goldColor)
            {
                Location = new Point(18, 12)
            };
            _overviewTitlePanel.Controls.Add(_pageTitleLabel);
            _overviewTitlePanel.Controls.Add(_pageDescriptionLabel);
            // Area where each page's content appears.
            _pageBodyPanel = new Panel
            {
                Location = new Point(28, 110),
                BackColor = _panelColor,
                BorderStyle = BorderStyle.FixedSingle,
                Anchor =
                    AnchorStyles.Top |
                    AnchorStyles.Bottom |
                    AnchorStyles.Left |
                    AnchorStyles.Right
            };

            // Resize the page body when the main window changes size.
            void ResizePageBody()
            {
                _pageBodyPanel.Width =
                    _contentPanel.ClientSize.Width - 56;

                _pageBodyPanel.Height =
                    _contentPanel.ClientSize.Height - 138;
            }

            _contentPanel.Resize += (_, _) =>
            {
                ResizePageBody();
            };

            ResizePageBody();

            _contentPanel.Controls.Add(_overviewTitlePanel);
            _contentPanel.Controls.Add(_pageBodyPanel);
        }


        // =========================================================
        // OVERVIEW PAGE
        // =========================================================

        private void ShowOverviewPage()
        {
            // Update the page heading.
            ChangePageHeading(
                "Roundtable Hold Overview",
                "Select a room to view its details and controls."
            );

            // Remove the previous page content.
            ClearPageBody();
            _contentPanel.SetArtwork(_overviewArtwork);
            _pageBodyPanel.BackColor = Color.Transparent;

            // The main overview uses two rows:
            // Row 1 = map and room cards
            // Row 2 = recent events and active alarms
            TableLayoutPanel overviewLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                Padding = new Padding(12),

                ColumnCount = 2,
                RowCount = 2
            };

            // Large left section and smaller right section.
            overviewLayout.ColumnStyles.Add(
                new ColumnStyle(SizeType.Percent, 65F)
            );

            overviewLayout.ColumnStyles.Add(
                new ColumnStyle(SizeType.Percent, 35F)
            );

            // Main overview receives most of the vertical space.
            overviewLayout.RowStyles.Add(
                new RowStyle(SizeType.Percent, 68F)
            );

            // Events and alarms use the lower portion.
            overviewLayout.RowStyles.Add(
                new RowStyle(SizeType.Percent, 32F)
            );

            // Create each overview section.
            Panel mapPanel = CreateRoundtableOverviewPanel();
            Panel roomStatusPanel = CreateRoomStatusPanel();
            Panel recentEventsPanel = CreateRecentEventsPanel();
            Panel activeAlarmsPanel = CreateActiveAlarmsPanel();

            overviewLayout.Controls.Add(mapPanel, 0, 0);
            overviewLayout.Controls.Add(roomStatusPanel, 1, 0);
            overviewLayout.Controls.Add(recentEventsPanel, 0, 1);
            overviewLayout.Controls.Add(activeAlarmsPanel, 1, 1);

            _pageBodyPanel.Controls.Add(overviewLayout);
            _ = RefreshOverviewActivityAsync();
            _overviewActivityTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            _overviewActivityTimer.Tick += async (_, _) => await RefreshOverviewActivityAsync();
            _overviewActivityTimer.Start();
        }

        // ========================================================
        // CENTRALIZED PANEL CREATION
        // =========================================================
        private Panel CreateRoundtableOverviewPanel()
        {
            Panel outerPanel = CreateDashboardSection();

            Label sectionTitle = CreateSectionTitle(
                "Roundtable Hold Operations Map"
            );

            Label sectionDescription = new Label
            {
                AutoSize = true,
                Text = "Live system topology  ·  Select a room to open its detail page.",
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 9.5F),
                Location = new Point(18, 45)
            };

            _roomMapNodes.Clear();

            Panel mapCanvas = new Panel
            {
                BackColor = Color.FromArgb(10, 25, 33),
                BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(18, 78),
                Anchor =
                    AnchorStyles.Top |
                    AnchorStyles.Bottom |
                    AnchorStyles.Left |
                    AnchorStyles.Right
            };

            RoomMapNodeControls forgeNode = CreateRoomMapNode(
                "Forge System",
                ForgeDeviceId,
                () => OpenRoomPage(ForgeDeviceId));
            RoomMapNodeControls libraryNode = CreateRoomMapNode(
                "Gideon's Library",
                LibraryDeviceId,
                () => OpenRoomPage(LibraryDeviceId));
            RoomMapNodeControls chamberNode = CreateRoomMapNode(
                "Fia's Chamber",
                ChamberDeviceId,
                () => OpenRoomPage(ChamberDeviceId));
            RoomMapNodeControls grandHallNode = CreateRoomMapNode(
                "Grand Hall",
                GrandHallDeviceId,
                () => OpenRoomPage(GrandHallDeviceId));

            Panel operationsHub = new()
            {
                BackColor = Color.FromArgb(19, 39, 48),
                BorderStyle = BorderStyle.FixedSingle
            };

            Label hubTitle = new()
            {
                AutoSize = false,
                Text = "ROUNDTABLE HOLD",
                ForeColor = _goldColor,
                Font = new Font("Georgia", 13F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(8, 15),
                Height = 27,
                Dock = DockStyle.Top
            };

            Label hubSubtitle = new()
            {
                AutoSize = false,
                Text = "OPERATIONS CENTRE",
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Height = 22,
                Dock = DockStyle.Top
            };

            _mapHubStatusLabel = new Label
            {
                AutoSize = false,
                Text = "●  CONNECTING",
                ForeColor = Color.SlateGray,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Height = 22,
                Dock = DockStyle.Top
            };

            operationsHub.Controls.Add(_mapHubStatusLabel);
            operationsHub.Controls.Add(hubSubtitle);
            operationsHub.Controls.Add(hubTitle);

            mapCanvas.Controls.Add(forgeNode.Node);
            mapCanvas.Controls.Add(libraryNode.Node);
            mapCanvas.Controls.Add(chamberNode.Node);
            mapCanvas.Controls.Add(grandHallNode.Node);
            mapCanvas.Controls.Add(operationsHub);

            Point[] connectorStarts = new Point[4];
            Point[] connectorEnds = new Point[4];
            mapCanvas.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode =
                    System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using Pen connector = new(
                    Color.FromArgb(115, _goldColor),
                    1.5F)
                {
                    DashStyle = System.Drawing.Drawing2D.DashStyle.Dash
                };

                for (int index = 0; index < connectorStarts.Length; index++)
                {
                    e.Graphics.DrawLine(
                        connector,
                        connectorStarts[index],
                        connectorEnds[index]);
                    using SolidBrush endpoint = new(Color.FromArgb(180, _goldColor));
                    e.Graphics.FillEllipse(
                        endpoint,
                        connectorStarts[index].X - 3,
                        connectorStarts[index].Y - 3,
                        6,
                        6);
                }
            };

            void PositionMapContent()
            {
                mapCanvas.Width = outerPanel.ClientSize.Width - 36;
                mapCanvas.Height = outerPanel.ClientSize.Height - 96;

                int canvasWidth = mapCanvas.ClientSize.Width;
                int canvasHeight = mapCanvas.ClientSize.Height;
                if (canvasWidth <= 0 || canvasHeight <= 0)
                {
                    return;
                }

                const int horizontalMargin = 18;
                const int horizontalGap = 18;
                const int nodeHeight = 102;
                const int hubHeight = 96;
                int nodeWidth = Math.Min(
                    218,
                    Math.Max(120, (canvasWidth - 240) / 2));
                int hubWidth = Math.Min(
                    240,
                    Math.Max(
                        136,
                        canvasWidth - 2 * (horizontalMargin + nodeWidth + horizontalGap)));
                int centerX = canvasWidth / 2;
                int centerY = canvasHeight / 2;
                int hubLeft = centerX - hubWidth / 2;
                int hubTop = centerY - hubHeight / 2;
                int topNodeY = 18;
                int bottomNodeY = canvasHeight - nodeHeight - 18;
                int sideNodeY = centerY - nodeHeight / 2;
                int leftNodeX = horizontalMargin;
                int rightNodeX = canvasWidth - horizontalMargin - nodeWidth;

                forgeNode.Node.Bounds = new Rectangle(
                    centerX - nodeWidth / 2,
                    topNodeY,
                    nodeWidth,
                    nodeHeight);
                libraryNode.Node.Bounds = new Rectangle(
                    leftNodeX,
                    sideNodeY,
                    nodeWidth,
                    nodeHeight);
                chamberNode.Node.Bounds = new Rectangle(
                    rightNodeX,
                    sideNodeY,
                    nodeWidth,
                    nodeHeight);
                grandHallNode.Node.Bounds = new Rectangle(
                    centerX - nodeWidth / 2,
                    bottomNodeY,
                    nodeWidth,
                    nodeHeight);
                operationsHub.Bounds = new Rectangle(
                    hubLeft,
                    hubTop,
                    hubWidth,
                    hubHeight);

                connectorStarts[0] = new Point(centerX, topNodeY + nodeHeight);
                connectorEnds[0] = new Point(centerX, hubTop);
                connectorStarts[1] = new Point(leftNodeX + nodeWidth, centerY);
                connectorEnds[1] = new Point(hubLeft, centerY);
                connectorStarts[2] = new Point(rightNodeX, centerY);
                connectorEnds[2] = new Point(hubLeft + hubWidth, centerY);
                connectorStarts[3] = new Point(centerX, bottomNodeY);
                connectorEnds[3] = new Point(centerX, hubTop + hubHeight);
                mapCanvas.Invalidate();
            }

            outerPanel.Resize += (_, _) => PositionMapContent();
            outerPanel.Controls.Add(sectionTitle);
            outerPanel.Controls.Add(sectionDescription);
            outerPanel.Controls.Add(mapCanvas);

            PositionMapContent();
            foreach (RoomMapNodeControls node in _roomMapNodes.Values)
            {
                if (_latestTelemetry.TryGetValue(node.DeviceId, out DeviceTelemetry? telemetry))
                {
                    UpdateRoomMapNode(telemetry);
                }
            }

            UpdateMapHubStatus();

            return outerPanel;
        }

        private RoomMapNodeControls CreateRoomMapNode(
            string roomName,
            string deviceId,
            Action openRoomPage)
        {
            Panel node = new()
            {
                BackColor = Color.FromArgb(18, 39, 49),
                Cursor = Cursors.Hand,
                TabStop = true,
                AccessibleRole = AccessibleRole.PushButton,
                AccessibleName = roomName,
                AccessibleDescription = $"Open the {roomName} detail page."
            };
            Label nameLabel = new()
            {
                AutoSize = false,
                Text = roomName,
                ForeColor = _primaryTextColor,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Location = new Point(17, 11),
                Height = 22,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            Label deviceLabel = new()
            {
                AutoSize = false,
                Text = deviceId,
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                Location = new Point(18, 34),
                Height = 17,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            Panel statusIndicator = new()
            {
                BackColor = GetStatusColor(DeviceStatus.Offline),
                Location = new Point(18, 59),
                Size = new Size(11, 11)
            };
            statusIndicator.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode =
                    System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using SolidBrush indicatorBrush = new(statusIndicator.BackColor);
                e.Graphics.FillEllipse(
                    indicatorBrush,
                    1,
                    1,
                    statusIndicator.Width - 2,
                    statusIndicator.Height - 2);
            };
            Label statusLabel = new()
            {
                AutoSize = false,
                Text = "OFFLINE",
                ForeColor = GetStatusColor(DeviceStatus.Offline),
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Location = new Point(36, 55),
                Height = 20,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            Label summaryLabel = new()
            {
                AutoSize = false,
                Text = "Waiting for telemetry",
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 7.5F),
                Location = new Point(18, 77),
                Height = 18,
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            node.Controls.Add(nameLabel);
            node.Controls.Add(deviceLabel);
            node.Controls.Add(statusIndicator);
            node.Controls.Add(statusLabel);
            node.Controls.Add(summaryLabel);

            void ActivateNode()
            {
                openRoomPage();
            }

            void SetHovered(bool isHovered)
            {
                node.BackColor = isHovered
                    ? Color.FromArgb(27, 51, 61)
                    : Color.FromArgb(18, 39, 49);
            }

            node.Click += (_, _) => ActivateNode();
            node.KeyDown += (_, e) =>
            {
                if (e.KeyCode is Keys.Enter or Keys.Space)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    ActivateNode();
                }
            };
            node.Paint += (_, e) =>
            {
                DeviceStatus status = node.Tag is DeviceStatus currentStatus
                    ? currentStatus
                    : DeviceStatus.Offline;
                ControlPaint.DrawBorder(
                    e.Graphics,
                    node.ClientRectangle,
                    GetStatusColor(status),
                    ButtonBorderStyle.Solid);
            };

            foreach (Control child in node.Controls)
            {
                child.Cursor = Cursors.Hand;
                child.Click += (_, _) => ActivateNode();
                child.MouseEnter += (_, _) => SetHovered(true);
                child.MouseLeave += (_, _) => SetHovered(false);
            }

            node.MouseEnter += (_, _) => SetHovered(true);
            node.MouseLeave += (_, _) => SetHovered(false);

            var controls = new RoomMapNodeControls(
                deviceId,
                node,
                statusLabel,
                statusIndicator,
                summaryLabel);
            _roomMapNodes[deviceId] = controls;
            return controls;
        }

        private void UpdateRoomMapNode(DeviceTelemetry telemetry)
        {
            if (!_roomMapNodes.TryGetValue(
                    telemetry.DeviceId,
                    out RoomMapNodeControls? node))
            {
                return;
            }

            Color statusColor = GetStatusColor(telemetry.Status);
            node.Node.Tag = telemetry.Status;
            node.Node.AccessibleDescription =
                $"{node.Node.AccessibleName}, current status: {telemetry.Status}. " +
                $"{BuildRoomMapSummary(telemetry)} Activate to open its detail page.";
            node.StatusLabel.Text = telemetry.Status.ToString().ToUpperInvariant();
            node.StatusLabel.ForeColor = statusColor;
            node.StatusIndicator.BackColor = statusColor;
            node.SummaryLabel.Text = BuildRoomMapSummary(telemetry);
            node.Node.Invalidate();
            node.StatusIndicator.Invalidate();
            UpdateMapHubStatus();
        }

        private static string BuildRoomMapSummary(DeviceTelemetry telemetry)
        {
            IReadOnlyList<TelemetryMetric> metrics = telemetry.Metrics;
            string Value(string name)
            {
                TelemetryMetric? metric = metrics.FirstOrDefault(
                    candidate => candidate.Name.Equals(
                        name,
                        StringComparison.OrdinalIgnoreCase));
                return metric is null
                    ? string.Empty
                    : $"{metric.Value}{(string.IsNullOrWhiteSpace(metric.Unit) ? string.Empty : $" {metric.Unit}")}";
            }

            List<string> values = new();
            Add("Door");
            Add("Lighting");
            switch (telemetry.DeviceId)
            {
                case ForgeDeviceId:
                    Add("Smoke level");
                    Add("Iron weight");
                    Add("Inventory status");
                    break;
                case ChamberDeviceId:
                    Add("Conveyor");
                    Add("Delivery count");
                    Add("Pending deliveries");
                    break;
                case LibraryDeviceId:
                    Add("Smoke level");
                    Add("Smoke status");
                    break;
                case GrandHallDeviceId:
                    Add("Smoke level");
                    Add("Threat level");
                    break;
            }

            return values.Count == 0
                ? telemetry.Summary
                : string.Join("  |  ", values);

            void Add(string name)
            {
                string value = Value(name);
                if (!string.IsNullOrEmpty(value))
                {
                    values.Add($"{name}: {value}");
                }
            }
        }

        private void UpdateMapHubStatus()
        {
            if (_mapHubStatusLabel is null)
            {
                return;
            }

            string statusText = _overallStatusLabel.Text
                .Replace("●", string.Empty, StringComparison.Ordinal)
                .Trim();
            _mapHubStatusLabel.Text = $"●  {statusText}";
            _mapHubStatusLabel.ForeColor = _overallStatusLabel.ForeColor;
        }

        // =========================================================
        // MESSAGE BUS SUBSCRIPTION
        // =========================================================
        private void SubscribeToMessages()
        {
            IDisposable telemetrySubscription =
                _messageBus.Subscribe<TelemetryUpdatedMessage>(
                    HandleTelemetryUpdated
                );

            _subscriptions.Add(telemetrySubscription);
            _subscriptions.Add(
                _messageBus.Subscribe<AlarmRaisedMessage>(HandleAlarmRaised));
            _subscriptions.Add(
                _messageBus.Subscribe<AlarmClearedMessage>(HandleAlarmCleared));
            _subscriptions.Add(
                _messageBus.Subscribe<AlarmAcknowledgedMessage>(HandleAlarmAcknowledged));
            _subscriptions.Add(
                _messageBus.Subscribe<DeviceCommandMessage>(HandleDeviceCommand));
            _subscriptions.Add(
                _messageBus.Subscribe<CommandResultMessage>(HandleCommandResult));
        }

        private void HandleTelemetryUpdated(
            TelemetryUpdatedMessage message)
        {
            Interlocked.Increment(ref _messagesProcessed);
            Interlocked.Increment(ref _telemetryMessagesReceived);
            AddRecentTimestamp(_recentMessageTimes);
            AddRecentTimestamp(_recentTelemetryTimes);
            _eventRepository.QueueTelemetry(message.Telemetry);

            if (InvokeRequired)
            {
                BeginInvoke(
                    () => UpdateTelemetryUi(
                        message
                    )
                );

                return;
            }

            UpdateTelemetryUi(message);
        }

        private void UpdateTelemetryUi(TelemetryUpdatedMessage message)
        {
            _latestTelemetry[message.Telemetry.DeviceId] = message.Telemetry;
            RecordTelemetrySamples(message.Telemetry);
            UpdateOverallSystemStatus();
            UpdateRoomMapNode(message.Telemetry);
            UpdateRoomCard(message.Telemetry);
            if (_activeRoomPageId == message.Telemetry.DeviceId &&
                _roomPages.TryGetValue(message.Telemetry.DeviceId, out RoomPageControls? page))
            {
                UpdateRoomPage(page, message.Telemetry, refreshReadings: false);
            }
        }

        private void HandleAlarmRaised(AlarmRaisedMessage message)
        {
            Interlocked.Increment(ref _messagesProcessed);
            Interlocked.Increment(ref _alarmMessagesReceived);
            AddRecentTimestamp(_recentMessageTimes);
            AddRecentTimestamp(_recentAlarmTimes);
            _eventRepository.QueueAlarm(message);
            RequestOverviewActivityRefresh();
        }

        private void HandleAlarmCleared(AlarmClearedMessage message)
        {
            Interlocked.Increment(ref _messagesProcessed);
            Interlocked.Increment(ref _alarmMessagesReceived);
            AddRecentTimestamp(_recentMessageTimes);
            AddRecentTimestamp(_recentAlarmTimes);
            _eventRepository.QueueAlarmCleared(message);
            RequestOverviewActivityRefresh();
        }

        private void HandleAlarmAcknowledged(AlarmAcknowledgedMessage message)
        {
            Interlocked.Increment(ref _messagesProcessed);
            Interlocked.Increment(ref _alarmMessagesReceived);
            AddRecentTimestamp(_recentMessageTimes);
            AddRecentTimestamp(_recentAlarmTimes);
            _eventRepository.QueueAlarmAcknowledged(message);
            RequestOverviewActivityRefresh();
        }

        private void HandleDeviceCommand(DeviceCommandMessage message)
        {
            Interlocked.Increment(ref _messagesProcessed);
            Interlocked.Increment(ref _commandMessagesReceived);
            AddRecentTimestamp(_recentMessageTimes);
            _eventRepository.QueueCommand(message);
        }

        private void HandleCommandResult(CommandResultMessage message)
        {
            Interlocked.Increment(ref _messagesProcessed);
            Interlocked.Increment(ref _commandMessagesReceived);
            AddRecentTimestamp(_recentMessageTimes);
            _eventRepository.QueueCommandResult(message);

            if (InvokeRequired)
            {
                BeginInvoke(() => UpdateCommandFeedback(message));
                return;
            }

            UpdateCommandFeedback(message);
        }

        private void UpdateCommandFeedback(CommandResultMessage message)
        {
            string feedback = message.ResultMessage;
            _commandFeedback[message.DeviceId] = feedback;
            if (_activeRoomPageId == message.DeviceId &&
                _roomPages.TryGetValue(message.DeviceId, out RoomPageControls? page) &&
                page.Operations is not null &&
                !page.Operations.Feedback.IsDisposed)
            {
                page.Operations.Feedback.Text = feedback;
                page.Operations.Feedback.ForeColor = message.Success
                    ? Color.MediumSeaGreen
                    : Color.IndianRed;
            }
        }

        private static void AddRecentTimestamp(ConcurrentQueue<DateTime> timestamps)
        {
            DateTime now = DateTime.UtcNow;
            timestamps.Enqueue(now);
            DateTime cutoff = now.AddMinutes(-1);
            while (timestamps.TryPeek(out DateTime oldest) && oldest < cutoff)
            {
                timestamps.TryDequeue(out _);
            }
        }

        private static int CountRecentTimestamps(ConcurrentQueue<DateTime> timestamps)
        {
            DateTime cutoff = DateTime.UtcNow.AddMinutes(-1);
            while (timestamps.TryPeek(out DateTime oldest) && oldest < cutoff)
            {
                timestamps.TryDequeue(out _);
            }

            return timestamps.Count;
        }

        private void UpdateOverallSystemStatus()
        {
            DeviceTelemetry[] roomTelemetry = RoomDeviceIds
                .Where(deviceId => _latestTelemetry.ContainsKey(deviceId))
                .Select(deviceId => _latestTelemetry[deviceId])
                .ToArray();

            string status;
            Color color;

            if (roomTelemetry.Any(telemetry => telemetry.Status == DeviceStatus.Critical))
            {
                status = "CRITICAL";
                color = Color.IndianRed;
            }
            else if (roomTelemetry.Any(telemetry => telemetry.Status == DeviceStatus.Warning))
            {
                status = "WARNING";
                color = Color.Goldenrod;
            }
            else if (roomTelemetry.Any(telemetry => telemetry.Status == DeviceStatus.Offline))
            {
                status = "DEGRADED";
                color = Color.DarkOrange;
            }
            else if (roomTelemetry.Length < RoomDeviceIds.Length)
            {
                status = "CONNECTING";
                color = Color.SlateGray;
            }
            else
            {
                status = "ONLINE";
                color = Color.MediumSeaGreen;
            }

            _overallStatusLabel.Text = $"●  {status}";
            _overallStatusLabel.ForeColor = color;
            UpdateMapHubStatus();
        }

        private void UpdateRoomCard(DeviceTelemetry telemetry)
        {
            if (!_roomCards.TryGetValue(telemetry.DeviceId, out var card))
            {
                return;
            }

            card.StatusLabel.Text = $"●  {telemetry.Status}";
            card.TelemetryLabel.Text = telemetry.Summary;
            card.Indicator.BackColor = telemetry.Status switch
            {
                DeviceStatus.Normal => Color.LimeGreen,
                DeviceStatus.Warning => Color.Gold,
                DeviceStatus.Critical => Color.Red,
                _ => Color.Gray
            };
        }

        private void ClearPageBody()
        {
            _contentPanel.SetArtwork(null);
            _pageBodyPanel.BackColor = _panelColor;
            _roomReadingsRefreshTimer?.Stop();
            _roomReadingsRefreshTimer?.Dispose();
            _roomReadingsRefreshTimer = null;
            _roomPages.Clear();
            _eventHistoryPage = null;
            _diagnosticsPage = null;
            _overviewRecentEventsList = null;
            _overviewActiveAlarmsList = null;
            _acknowledgeAlarmButton = null;
            _overviewActivityTimer?.Stop();
            _overviewActivityTimer?.Dispose();
            _overviewActivityTimer = null;
            _overviewRefreshInProgress = false;
            _diagnosticsTimer?.Stop();
            _diagnosticsTimer?.Dispose();
            _diagnosticsTimer = null;
            while (_pageBodyPanel.Controls.Count > 0)
            {
                Control oldPage = _pageBodyPanel.Controls[0];
                _pageBodyPanel.Controls.RemoveAt(0);
                oldPage.Dispose();
            }
        }

        private void ShowRoomPage(
            string title,
            string deviceId,
            string description,
            string waitingMessage)
        {
            _activeRoomPageId = deviceId;
            ChangePageHeading(title, description);
            ClearPageBody();

            TableLayoutPanel layout = new()
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = _backgroundColor,
                Padding = new Padding(12)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 94F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Panel header = new()
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(18, 39, 49),
                Padding = new Padding(18)
            };
            Panel statusAccent = new()
            {
                Dock = DockStyle.Left,
                Width = 5,
                BackColor = Color.Gray
            };
            Label statusLabel = new()
            {
                AutoSize = true,
                Text = "●  OFFLINE",
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.Gray,
                Location = new Point(20, 15)
            };
            Label deviceLabel = new()
            {
                AutoSize = true,
                Text = $"DEVICE  /  {deviceId}",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = _goldColor,
                Location = new Point(20, 49)
            };
            Label timestampLabel = new()
            {
                AutoSize = true,
                Text = "Awaiting live telemetry",
                Font = new Font("Segoe UI", 9F),
                ForeColor = _secondaryTextColor,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            header.Controls.Add(statusAccent);
            header.Controls.Add(statusLabel);
            header.Controls.Add(deviceLabel);
            header.Controls.Add(timestampLabel);
            header.Resize += (_, _) =>
            {
                timestampLabel.Left = header.ClientSize.Width - timestampLabel.Width - 20;
                timestampLabel.Top = 20;
            };

            Panel content = new()
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 14, 0, 0),
                AutoScroll = true
            };
            Label trendsTitle = new()
            {
                AutoSize = false,
                Text = "LIVE TRENDS",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = _goldColor,
                Height = 22
            };
            FlowLayoutPanel trendsPanel = new()
            {
                AutoScroll = false,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                BackColor = Color.Transparent,
                Padding = new Padding(2),
                Margin = Padding.Empty
            };
            Label readingsTitle = new()
            {
                AutoSize = false,
                Text = "CURRENT READINGS",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = _goldColor,
                Height = 22
            };
            FlowLayoutPanel metricsPanel = new()
            {
                AutoScroll = false,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                BackColor = Color.Transparent,
                Padding = new Padding(2),
                Margin = Padding.Empty
            };
            RoomOperationControls? operations = CreateRoomOperationControls(deviceId);
            trendsTitle.Visible = false;
            trendsPanel.Visible = false;
            readingsTitle.Visible = false;
            metricsPanel.Visible = false;
            Label emptyState = new()
            {
                Text = waitingMessage,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 13F),
                ForeColor = _secondaryTextColor,
                BackColor = Color.FromArgb(12, 27, 36)
            };
            content.Controls.Add(trendsTitle);
            content.Controls.Add(trendsPanel);
            content.Controls.Add(readingsTitle);
            content.Controls.Add(metricsPanel);
            if (operations is not null)
            {
                content.Controls.Add(operations.Panel);
            }
            content.Controls.Add(emptyState);

            layout.Controls.Add(header, 0, 0);
            layout.Controls.Add(content, 0, 1);
            _pageBodyPanel.Controls.Add(layout);

            RoomPageControls page = new(
                content,
                statusLabel,
                statusAccent,
                timestampLabel,
                trendsTitle,
                trendsPanel,
                readingsTitle,
                metricsPanel,
                emptyState,
                operations,
                new Dictionary<string, TelemetryTrendChart>(StringComparer.OrdinalIgnoreCase));
            _roomPages[deviceId] = page;
            content.Resize += (_, _) => LayoutRoomPage(page);
            LayoutRoomPage(page);

            if (_latestTelemetry.TryGetValue(deviceId, out DeviceTelemetry? telemetry))
            {
                UpdateRoomPage(page, telemetry, refreshReadings: true);
            }

            _roomReadingsRefreshTimer = new System.Windows.Forms.Timer
            {
                Interval = RoomReadingsRefreshIntervalMilliseconds
            };
            _roomReadingsRefreshTimer.Tick += (_, _) =>
            {
                if (_activeRoomPageId == deviceId &&
                    _roomPages.TryGetValue(deviceId, out RoomPageControls? activePage) &&
                    _latestTelemetry.TryGetValue(deviceId, out DeviceTelemetry? latestTelemetry))
                {
                    UpdateRoomReadings(activePage, latestTelemetry);
                }
            };
            _roomReadingsRefreshTimer.Start();
        }

        private RoomOperationControls? CreateRoomOperationControls(string deviceId)
        {
            Panel panel = new()
            {
                Height = 144,
                BackColor = Color.FromArgb(18, 39, 49),
                BorderStyle = BorderStyle.FixedSingle
            };
            Label heading = new()
            {
                Text = "OPERATIONAL CONTROLS",
                Location = new Point(12, 7),
                Size = new Size(260, 20),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = _goldColor
            };
            FlowLayoutPanel values = new()
            {
                Location = new Point(10, 29),
                Height = 25,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Color.Transparent
            };
            FlowLayoutPanel actions = new()
            {
                Location = new Point(10, 59),
                Height = 63,
                WrapContents = true,
                AutoScroll = true,
                BackColor = Color.Transparent
            };
            Dictionary<string, (Label Label, string Caption)> valueLabels =
                new(StringComparer.OrdinalIgnoreCase);
            Button? emergencyButton = null;

            if (deviceId != ForgeDeviceId)
            {
                AddOperationValue(values, valueLabels, "Door", "Door", 120);
                AddOperationValue(values, valueLabels, "Lighting", "Lighting", 120);
                AddRoomCommandButton(actions, deviceId, "Open Door", "Open Door", 110);
                AddRoomCommandButton(actions, deviceId, "Close Door", "Close Door", 110);
                AddRoomCommandButton(actions, deviceId, "Lights On", "Lights On", 90);
                AddRoomCommandButton(actions, deviceId, "Lights Off", "Lights Off", 90);
            }

            if (deviceId == ForgeDeviceId)
            {
                AddOperationValue(values, valueLabels, "Temperature", "Current temperature", 190);
                AddOperationValue(values, valueLabels, "Target temperature", "Target temperature", 180);
                AddOperationValue(values, valueLabels, "Production", "Production", 150);
                AddOperationValue(values, valueLabels, "Iron inventory", "Iron inventory", 160);
                AddOperationValue(values, valueLabels, "Iron weight", "Iron weight", 130);
                AddOperationValue(values, valueLabels, "Inventory status", "Inventory status", 160);
                AddOperationValue(values, valueLabels, "Smoke level", "Smoke", 125);
                AddOperationValue(values, valueLabels, "Smoke status", "Smoke status", 125);

                TextBox targetInput = new()
                {
                    Width = 75,
                    Height = 29,
                    MaxLength = 4,
                    AccessibleName = "Target temperature input",
                    AccessibleDescription = "Enter a whole-number target from 0 to 1000 degrees Celsius.",
                    PlaceholderText = "0-1000",
                    BackColor = Color.FromArgb(10, 25, 33),
                    ForeColor = _primaryTextColor,
                    BorderStyle = BorderStyle.FixedSingle,
                    Margin = new Padding(3, 5, 3, 3)
                };
                actions.Controls.Add(targetInput);
                AddRoomCommandButton(actions, deviceId, "Set Target", "Set Target Temperature", 100,
                    () => targetInput.Text);
                AddRoomCommandButton(actions, deviceId, "Increase Temperature", "Increase Temperature", 160);
                AddRoomCommandButton(actions, deviceId, "Decrease Temperature", "Decrease Temperature", 160);
                AddRoomCommandButton(actions, deviceId, "Start Production", "Start Production", 145);
                AddRoomCommandButton(actions, deviceId, "Stop Production", "Stop Production", 135);
                emergencyButton = CreateRoomCommandButton(
                    deviceId,
                    "Emergency",
                    "Emergency Stop",
                    118,
                    height: 54,
                    backColor: Color.FromArgb(150, 34, 34),
                    borderColor: Color.FromArgb(235, 70, 70));
                emergencyButton.Location = new Point(
                    Math.Max(12, panel.ClientSize.Width - emergencyButton.Width - 12),
                    53);
                emergencyButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                emergencyButton.AccessibleName = "Emergency";
                emergencyButton.AccessibleDescription =
                    "Immediately stops Forge production.";
            }
            else if (deviceId == ChamberDeviceId)
            {
                AddOperationValue(values, valueLabels, "Conveyor", "Conveyor", 130);
                AddOperationValue(values, valueLabels, "Delivery count", "Deliveries completed", 160);
                AddOperationValue(values, valueLabels, "Pending deliveries", "Pending deliveries", 160);
                AddOperationValue(values, valueLabels, "Last delivery ID", "Last delivery ID", 300);
                AddRoomCommandButton(actions, deviceId, "Receive Delivery", "Receive Delivery", 135);
                AddRoomCommandButton(actions, deviceId, "Start Conveyor", "Start Conveyor", 130);
                AddRoomCommandButton(actions, deviceId, "Stop Conveyor", "Stop Conveyor", 125);
            }
            else if (deviceId == LibraryDeviceId)
            {
                AddOperationValue(values, valueLabels, "Smoke level", "Smoke", 125);
                AddOperationValue(values, valueLabels, "Smoke status", "Smoke status", 125);
            }
            else
            {
                AddOperationValue(values, valueLabels, "Smoke level", "Smoke", 125);
                AddOperationValue(values, valueLabels, "Threat level", "Threat", 125);
                AddOperationValue(values, valueLabels, "Emergency", "Emergency", 125);
                AddRoomCommandButton(actions, deviceId, "Activate Alert", "Activate Alert", 125);
                AddRoomCommandButton(actions, deviceId, "Activate Emergency", "Activate Emergency", 150);
                AddRoomCommandButton(actions, deviceId, "Reset Controls", "Reset Controls", 125);
            }

            Label feedback = new()
            {
                AutoSize = false,
                Location = new Point(12, 124),
                Size = new Size(500, 16),
                Font = new Font("Segoe UI", 8F),
                ForeColor = _secondaryTextColor,
                AutoEllipsis = true,
                Text = _commandFeedback.TryGetValue(deviceId, out string? previousFeedback)
                    ? previousFeedback
                    : "Commands are routed through the shared message bus."
            };
            panel.Controls.Add(heading);
            panel.Controls.Add(values);
            panel.Controls.Add(actions);
            panel.Controls.Add(feedback);
            if (emergencyButton is not null)
            {
                panel.Controls.Add(emergencyButton);
            }

            panel.Resize += (_, _) =>
            {
                int reservedWidth = emergencyButton is null
                    ? 0
                    : emergencyButton.Width + 10;
                int availableWidth = Math.Max(
                    0,
                    panel.ClientSize.Width - 20 - reservedWidth);
                values.Width = availableWidth;
                actions.Width = availableWidth;
                feedback.Width = Math.Max(0, panel.ClientSize.Width - 24);
                if (emergencyButton is not null)
                {
                    emergencyButton.Location = new Point(
                        Math.Max(
                            12,
                            panel.ClientSize.Width - emergencyButton.Width - 12),
                        53);
                }
            };

            return new RoomOperationControls(panel, valueLabels, feedback);
        }

        private void AddOperationValue(
            FlowLayoutPanel parent,
            Dictionary<string, (Label Label, string Caption)> values,
            string metricName,
            string caption,
            int width)
        {
            Label label = new()
            {
                AutoSize = false,
                Width = width,
                Height = 23,
                Text = $"{caption}: --",
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = _primaryTextColor,
                AutoEllipsis = true,
                Margin = new Padding(3, 0, 3, 0)
            };
            values.Add(metricName, (label, caption));
            parent.Controls.Add(label);
        }

        private void AddRoomCommandButton(
            FlowLayoutPanel parent,
            string deviceId,
            string caption,
            string commandName,
            int width,
            Func<string>? parameter = null)
        {
            parent.Controls.Add(
                CreateRoomCommandButton(
                    deviceId,
                    caption,
                    commandName,
                    width,
                    parameter));
        }

        private Button CreateRoomCommandButton(
            string deviceId,
            string caption,
            string commandName,
            int width,
            Func<string>? parameter = null,
            int height = 30,
            Color? backColor = null,
            Color? borderColor = null)
        {
            Button button = new()
            {
                Text = caption,
                Width = width,
                Height = height,
                FlatStyle = FlatStyle.Flat,
                BackColor = backColor ?? Color.FromArgb(66, 62, 49),
                ForeColor = _primaryTextColor,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(3, 2, 3, 2)
            };
            button.FlatAppearance.BorderColor = borderColor ?? _goldColor;
            button.FlatAppearance.BorderSize = 1;
            if (backColor.HasValue)
            {
                button.FlatAppearance.MouseOverBackColor =
                    Color.FromArgb(180, 45, 45);
            }

            button.Click += (_, _) =>
            {
                _messageBus.Publish(new DeviceCommandMessage
                {
                    TargetDeviceId = deviceId,
                    CommandName = commandName,
                    Parameter = parameter?.Invoke(),
                    Timestamp = DateTime.Now
                });
            };
            return button;
        }

        private void UpdateRoomOperationValues(
            RoomOperationControls? operations,
            IReadOnlyList<TelemetryMetric> metrics)
        {
            if (operations is null)
            {
                return;
            }

            foreach (TelemetryMetric metric in metrics)
            {
                if (!operations.Values.TryGetValue(
                        metric.Name,
                        out (Label Label, string Caption) value))
                {
                    continue;
                }

                string unit = string.IsNullOrWhiteSpace(metric.Unit)
                    ? string.Empty
                    : $" {metric.Unit}";
                value.Label.Text = $"{value.Caption}: {metric.Value}{unit}";
                value.Label.ForeColor = GetStatusColor(metric.Status);
            }
        }

        private void UpdateRoomPage(
            RoomPageControls page,
            DeviceTelemetry telemetry,
            bool refreshReadings)
        {
            Color statusColor = GetStatusColor(telemetry.Status);
            page.StatusLabel.Text = $"●  {telemetry.Status.ToString().ToUpperInvariant()}";
            page.StatusLabel.ForeColor = statusColor;
            page.StatusAccent.BackColor = statusColor;
            page.TimestampLabel.Text =
                $"LAST UPDATE  /  {telemetry.Timestamp.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture)}";

            IReadOnlyList<TelemetryMetric> metrics = GetDisplayMetrics(telemetry);
            UpdateRoomOperationValues(page.Operations, metrics);
            UpdateTrendCharts(page, metrics, telemetry.DeviceId);
            if (refreshReadings || !page.HasRenderedReadings)
            {
                UpdateRoomReadings(page, telemetry, metrics);
            }

            if (page.Operations is not null &&
                _commandFeedback.TryGetValue(telemetry.DeviceId, out string? feedback))
            {
                page.Operations.Feedback.Text = feedback;
            }
            LayoutRoomPage(page);
        }

        private void UpdateRoomReadings(
            RoomPageControls page,
            DeviceTelemetry telemetry,
            IReadOnlyList<TelemetryMetric>? currentMetrics = null)
        {
            IReadOnlyList<TelemetryMetric> metrics =
                currentMetrics ?? GetDisplayMetrics(telemetry);
            Point scrollPosition = page.Content.AutoScrollPosition;
            page.MetricsPanel.SuspendLayout();
            while (page.MetricsPanel.Controls.Count > 0)
            {
                Control oldMetricCard = page.MetricsPanel.Controls[0];
                page.MetricsPanel.Controls.RemoveAt(0);
                oldMetricCard.Dispose();
            }

            foreach (TelemetryMetric metric in metrics)
            {
                page.MetricsPanel.Controls.Add(CreateTelemetryMetricCard(metric));
            }
            page.MetricsPanel.ResumeLayout(true);

            bool hasMetrics = metrics.Count > 0;
            page.MetricsPanel.Visible = hasMetrics;
            page.ReadingsTitle.Visible = hasMetrics;
            page.EmptyState.Visible = !hasMetrics;
            page.EmptyState.Text = string.IsNullOrWhiteSpace(telemetry.Summary)
                ? "Live connection established; waiting for metric details."
                : telemetry.Summary;
            page.HasRenderedReadings = true;
            LayoutRoomPage(page);
            page.Content.AutoScrollPosition = new Point(
                -scrollPosition.X,
                -scrollPosition.Y);
        }

        private void RecordTelemetrySamples(DeviceTelemetry telemetry)
        {
            if (!_telemetryHistory.TryGetValue(
                    telemetry.DeviceId,
                    out Dictionary<string, List<TelemetryTrendSample>>? metricHistory))
            {
                metricHistory = new Dictionary<string, List<TelemetryTrendSample>>(
                    StringComparer.OrdinalIgnoreCase);
                _telemetryHistory[telemetry.DeviceId] = metricHistory;
            }

            foreach (TelemetryMetric metric in GetDisplayMetrics(telemetry))
            {
                if (!TryParseMetricValue(metric.Value, out decimal value))
                {
                    continue;
                }

                if (!metricHistory.TryGetValue(metric.Name, out List<TelemetryTrendSample>? samples))
                {
                    samples = new List<TelemetryTrendSample>(MaximumTrendSampleCount);
                    metricHistory[metric.Name] = samples;
                }

                samples.Add(new TelemetryTrendSample(telemetry.Timestamp, value));
                if (samples.Count > MaximumTrendSampleCount)
                {
                    samples.RemoveAt(0);
                }
            }
        }

        private void UpdateTrendCharts(
            RoomPageControls page,
            IReadOnlyList<TelemetryMetric> metrics,
            string deviceId)
        {
            HashSet<string> activeChartNames = new(StringComparer.OrdinalIgnoreCase);
            _telemetryHistory.TryGetValue(
                deviceId,
                out Dictionary<string, List<TelemetryTrendSample>>? metricHistory);

            foreach (TelemetryMetric metric in metrics)
            {
                if (!TryParseMetricValue(metric.Value, out _) ||
                    metricHistory is null ||
                    !metricHistory.TryGetValue(metric.Name, out List<TelemetryTrendSample>? samples))
                {
                    continue;
                }

                activeChartNames.Add(metric.Name);
                if (!page.TrendCharts.TryGetValue(
                        metric.Name,
                        out TelemetryTrendChart? chart))
                {
                    chart = new TelemetryTrendChart(metric.Name, metric.Unit)
                    {
                        Width = TrendChartWidth,
                        Height = TrendChartHeight,
                        Margin = new Padding(6)
                    };
                    page.TrendCharts.Add(metric.Name, chart);
                    page.TrendsPanel.Controls.Add(chart);
                }

                chart.UpdateSeries(metric.Name, metric.Unit, samples);
            }

            foreach (string chartName in page.TrendCharts.Keys
                         .Where(name => metrics.Count > 0 && !activeChartNames.Contains(name))
                         .ToArray())
            {
                TelemetryTrendChart chart = page.TrendCharts[chartName];
                page.TrendCharts.Remove(chartName);
                page.TrendsPanel.Controls.Remove(chart);
                chart.Dispose();
            }

            page.TrendsTitle.Visible = page.TrendCharts.Count > 0;
            page.TrendsPanel.Visible = page.TrendCharts.Count > 0;
        }

        private void LayoutRoomPage(RoomPageControls page)
        {
            int availableWidth = Math.Max(0, page.Content.ClientSize.Width - 28);
            if (availableWidth == 0)
            {
                return;
            }

            page.TrendsTitle.Width = availableWidth;
            page.TrendsPanel.Width = availableWidth;
            page.ReadingsTitle.Width = availableWidth;
            page.MetricsPanel.Width = availableWidth;
            page.EmptyState.Location = new Point(12, 12);
            page.EmptyState.Size = new Size(
                availableWidth,
                Math.Max(220, page.Content.ClientSize.Height - 24));

            int contentY = 12;
            if (page.Operations is not null)
            {
                page.Operations.Panel.SetBounds(
                    12,
                    contentY,
                    availableWidth,
                    page.Operations.Panel.Height);
                contentY += page.Operations.Panel.Height + 12;
            }

            if (page.TrendCharts.Count > 0)
            {
                int chartWidth = Math.Max(220, Math.Min(TrendChartWidth, availableWidth - 8));
                int chartsPerRow = Math.Max(
                    1,
                    (availableWidth + 2) / (chartWidth + 14));
                int chartRows = (page.TrendCharts.Count + chartsPerRow - 1) / chartsPerRow;

                page.TrendsTitle.Location = new Point(12, contentY);
                contentY += page.TrendsTitle.Height + 4;
                page.TrendsPanel.Location = new Point(12, contentY);
                page.TrendsPanel.Height = chartRows * (TrendChartHeight + 12);
                foreach (TelemetryTrendChart chart in page.TrendCharts.Values)
                {
                    chart.Width = chartWidth;
                }

                contentY += page.TrendsPanel.Height + 8;
            }

            if (page.MetricsPanel.Visible)
            {
                int metricCardWidth = 266;
                int metricsPerRow = Math.Max(1, availableWidth / metricCardWidth);
                int metricRows = (page.MetricsPanel.Controls.Count + metricsPerRow - 1) /
                    metricsPerRow;

                page.ReadingsTitle.Location = new Point(12, contentY);
                contentY += page.ReadingsTitle.Height + 4;
                page.MetricsPanel.Location = new Point(12, contentY);
                page.MetricsPanel.Height = metricRows * 172;
                contentY += page.MetricsPanel.Height + 12;
            }
            else
            {
                page.EmptyState.Location = new Point(12, contentY);
                contentY += page.EmptyState.Height + 12;
            }

            page.Content.AutoScrollMinSize = new Size(0, contentY);
        }

        private static IReadOnlyList<TelemetryMetric> GetDisplayMetrics(
            DeviceTelemetry telemetry)
        {
            if (telemetry.Metrics.Count > 0)
            {
                return telemetry.Metrics;
            }

            List<TelemetryMetric> metrics = new();
            foreach (string part in telemetry.Summary.Split('|', ','))
            {
                int separator = part.IndexOf(':');
                if (separator <= 0 || separator == part.Length - 1)
                {
                    continue;
                }

                string value = part[(separator + 1)..].Trim();
                decimal? gauge = null;
                string unit = string.Empty;
                string numericText = value.TrimEnd('%', 'C', 'c');
                if (decimal.TryParse(
                        numericText,
                        NumberStyles.Number,
                        CultureInfo.InvariantCulture,
                        out decimal number))
                {
                    if (value.EndsWith('%'))
                    {
                        gauge = Math.Clamp(number, 0m, 100m);
                        unit = "%";
                    }
                    else
                    {
                        unit = value.EndsWith("C", StringComparison.OrdinalIgnoreCase)
                            ? "C"
                            : string.Empty;
                        if (unit == "C")
                        {
                            gauge = Math.Clamp(number / 10m, 0m, 100m);
                        }
                    }

                    value = unit.Length > 0
                        ? value[..^unit.Length].Trim()
                        : value;
                }

                metrics.Add(new TelemetryMetric(
                    part[..separator].Trim(),
                    value,
                    unit,
                    gauge,
                    telemetry.Status));
            }

            return metrics;
        }

        private static bool TryParseMetricValue(string value, out decimal numericValue) =>
            decimal.TryParse(
                value,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out numericValue);

        private Panel CreateTelemetryMetricCard(TelemetryMetric metric)
        {
            Color accentColor = GetStatusColor(metric.Status);
            Panel card = new()
            {
                Width = 252,
                Height = 158,
                Margin = new Padding(7),
                BackColor = Color.FromArgb(18, 39, 49),
                BorderStyle = BorderStyle.FixedSingle
            };
            Panel accent = new()
            {
                Dock = DockStyle.Left,
                Width = 4,
                BackColor = accentColor
            };
            Label name = new()
            {
                AutoSize = false,
                Text = metric.Name.ToUpperInvariant(),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = _secondaryTextColor,
                Location = new Point(17, 15),
                Width = 215,
                Height = 22,
                AutoEllipsis = true
            };
            Label value = new()
            {
                AutoSize = false,
                Text = string.IsNullOrWhiteSpace(metric.Unit)
                    ? metric.Value
                    : $"{metric.Value} {metric.Unit}",
                Font = new Font("Segoe UI", 20F, FontStyle.Bold),
                ForeColor = _primaryTextColor,
                Location = new Point(17, 44),
                Width = 220,
                Height = 40,
                AutoEllipsis = true
            };
            Label state = new()
            {
                AutoSize = true,
                Text = metric.Status.ToString().ToUpperInvariant(),
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = accentColor,
                Location = new Point(18, 91)
            };
            card.Controls.Add(accent);
            card.Controls.Add(name);
            card.Controls.Add(value);
            card.Controls.Add(state);

            if (metric.GaugePercent is decimal gauge)
            {
                Panel track = new()
                {
                    Location = new Point(18, 123),
                    Width = 212,
                    Height = 8,
                    BackColor = Color.FromArgb(38, 58, 68),
                    Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
                };
                Panel fill = new()
                {
                    Dock = DockStyle.Left,
                    Width = (int)(track.Width * Math.Clamp(gauge, 0m, 100m) / 100m),
                    BackColor = accentColor
                };
                track.Controls.Add(fill);
                card.Controls.Add(track);
                card.Resize += (_, _) =>
                {
                    track.Width = card.ClientSize.Width - 40;
                    fill.Width = (int)(track.Width * Math.Clamp(gauge, 0m, 100m) / 100m);
                };
            }

            return card;
        }

        private static Color GetStatusColor(DeviceStatus status) =>
            status switch
            {
                DeviceStatus.Normal => Color.LimeGreen,
                DeviceStatus.Warning => Color.Yellow,
                DeviceStatus.Critical => Color.Red,
                _ => Color.Gray
            };

        private void ShowEventHistoryPage()
        {
            _activeRoomPageId = null;
            ChangePageHeading(
                "Event History",
                "Search, filter, and export persisted telemetry, alarm, and command records.");
            ClearPageBody();

            TableLayoutPanel layout = new()
            {
                Dock = DockStyle.Fill,
                BackColor = _backgroundColor,
                Padding = new Padding(12),
                ColumnCount = 1,
                RowCount = 2
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 126F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Panel filters = new()
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(18, 39, 49),
                Padding = new Padding(12)
            };
            DateTimePicker fromDate = new()
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyy-MM-dd",
                ShowCheckBox = true,
                Checked = false,
                Value = DateTime.Today,
                Width = 145,
                Location = new Point(58, 12)
            };
            DateTimePicker toDate = new()
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyy-MM-dd",
                ShowCheckBox = true,
                Checked = false,
                Value = DateTime.Today,
                Width = 145,
                Location = new Point(260, 12)
            };
            ComboBox eventType = CreateHistoryCombo(
                ["All", "Telemetry", "Alarm", "Command"],
                new Point(68, 48),
                150);
            ComboBox sourceDevice = CreateHistoryCombo(
                ["All devices", ForgeDeviceId, ChamberDeviceId, LibraryDeviceId, GrandHallDeviceId],
                new Point(300, 48),
                180);
            TextBox search = new()
            {
                Width = 240,
                PlaceholderText = "Search source, status, or message",
                Location = new Point(58, 84),
                BackColor = Color.FromArgb(10, 25, 33),
                ForeColor = _primaryTextColor,
                BorderStyle = BorderStyle.FixedSingle
            };
            Button refresh = CreateActionButton("Refresh", new Point(315, 82));
            Button export = CreateActionButton("Export CSV", new Point(420, 82));
            Label status = new()
            {
                AutoSize = false,
                Text = "Loading event records...",
                ForeColor = _secondaryTextColor,
                TextAlign = ContentAlignment.MiddleLeft,
                Location = new Point(530, 82),
                Size = new Size(280, 28),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            AddHistoryFilterLabel(filters, "FROM", new Point(12, 14), 40);
            AddHistoryFilterLabel(filters, "TO", new Point(220, 14), 32);
            AddHistoryFilterLabel(filters, "EVENT", new Point(12, 50), 50);
            AddHistoryFilterLabel(filters, "SOURCE", new Point(240, 50), 60);
            AddHistoryFilterLabel(filters, "SEARCH", new Point(12, 88), 42);
            filters.Controls.Add(fromDate);
            filters.Controls.Add(toDate);
            filters.Controls.Add(eventType);
            filters.Controls.Add(sourceDevice);
            filters.Controls.Add(search);
            filters.Controls.Add(refresh);
            filters.Controls.Add(export);
            filters.Controls.Add(status);
            filters.Resize += (_, _) =>
            {
                status.Width = Math.Max(120, filters.ClientSize.Width - status.Left - 12);
            };

            DataGridView grid = CreateEventHistoryGrid();
            layout.Controls.Add(filters, 0, 0);
            layout.Controls.Add(grid, 0, 1);
            _pageBodyPanel.Controls.Add(layout);

            EventHistoryPageControls page = new(
                fromDate,
                toDate,
                eventType,
                sourceDevice,
                search,
                status,
                grid);
            _eventHistoryPage = page;

            refresh.Click += async (_, _) => await RefreshEventHistoryAsync(page);
            export.Click += async (_, _) => await ExportEventHistoryAsync(page);
            _ = RefreshEventHistoryAsync(page);
        }

        private static ComboBox CreateHistoryCombo(
            string[] items,
            Point location,
            int width)
        {
            ComboBox combo = new()
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = location,
                Width = width,
                BackColor = Color.FromArgb(10, 25, 33),
                ForeColor = Color.FromArgb(235, 239, 242),
                FlatStyle = FlatStyle.Flat
            };
            combo.Items.AddRange(items);
            combo.SelectedIndex = 0;
            return combo;
        }

        private static void AddHistoryFilterLabel(
            Control parent,
            string text,
            Point location,
            int width)
        {
            parent.Controls.Add(new Label
            {
                AutoSize = false,
                Text = text,
                Location = location,
                Size = new Size(width, 24),
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = Color.FromArgb(202, 166, 101)
            });
        }

        private Button CreateActionButton(string text, Point location)
        {
            Button button = new()
            {
                Text = text,
                Location = location,
                Size = new Size(96, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(66, 62, 49),
                ForeColor = _primaryTextColor,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderColor = _goldColor;
            button.FlatAppearance.BorderSize = 1;
            return button;
        }

        private static DataGridView CreateEventHistoryGrid()
        {
            DataGridView grid = new()
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                MultiSelect = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.FromArgb(10, 25, 33),
                BorderStyle = BorderStyle.FixedSingle,
                GridColor = Color.FromArgb(38, 58, 68),
                EnableHeadersVisualStyles = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(18, 39, 49);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(202, 166, 101);
            grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            grid.DefaultCellStyle.BackColor = Color.FromArgb(10, 25, 33);
            grid.DefaultCellStyle.ForeColor = Color.FromArgb(220, 228, 233);
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(52, 69, 76);
            grid.DefaultCellStyle.SelectionForeColor = Color.White;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(15, 33, 42);

            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Timestamp",
                HeaderText = "TIMESTAMP",
                FillWeight = 22,
                SortMode = DataGridViewColumnSortMode.Automatic,
                DefaultCellStyle = { Format = "yyyy-MM-dd HH:mm:ss" }
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Source",
                HeaderText = "SOURCE",
                FillWeight = 17
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Type",
                HeaderText = "TYPE",
                FillWeight = 12
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Status",
                HeaderText = "STATUS",
                FillWeight = 13
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Message",
                HeaderText = "MESSAGE",
                FillWeight = 48
            });
            grid.CellFormatting += (_, e) =>
            {
                if (e.RowIndex < 0 || grid.Columns[e.ColumnIndex].Name != "Type")
                {
                    return;
                }

                e.CellStyle.ForeColor = e.Value?.ToString() switch
                {
                    "Telemetry" => Color.DeepSkyBlue,
                    "Alarm" => Color.IndianRed,
                    "Command" => Color.Goldenrod,
                    _ => grid.DefaultCellStyle.ForeColor
                };
            };
            return grid;
        }

        private EventHistoryFilter BuildEventHistoryFilter(
            EventHistoryPageControls page,
            int limit = 200)
        {
            DateTime? from = page.FromDate.Checked
                ? page.FromDate.Value.Date
                : null;
            DateTime? toExclusive = page.ToDate.Checked
                ? page.ToDate.Value.Date.AddDays(1)
                : null;
            string selectedDevice = page.SourceDevice.SelectedItem?.ToString() ?? "All devices";

            return new EventHistoryFilter(
                from,
                toExclusive,
                page.EventType.SelectedItem?.ToString() ?? "All",
                selectedDevice == "All devices" ? string.Empty : selectedDevice,
                page.Search.Text.Trim(),
                limit);
        }

        private async Task RefreshEventHistoryAsync(EventHistoryPageControls page)
        {
            if (page.Grid.IsDisposed)
            {
                return;
            }

            page.Status.Text = "Querying event database...";
            page.Status.ForeColor = _secondaryTextColor;
            try
            {
                IReadOnlyList<EventHistoryRecord> records =
                    await _eventRepository.GetEventsAsync(BuildEventHistoryFilter(page));
                if (page.Grid.IsDisposed)
                {
                    return;
                }

                page.Grid.Rows.Clear();
                foreach (EventHistoryRecord record in records)
                {
                    page.Grid.Rows.Add(
                        record.Timestamp,
                        record.Source,
                        record.Type,
                        record.Status,
                        record.Message);
                }

                page.Status.Text = $"Showing {records.Count} newest matching record(s).";
            }
            catch (Exception exception) when (IsDatabaseOperationError(exception))
            {
                if (page.Status.IsDisposed)
                {
                    return;
                }

                page.Status.Text = $"Database unavailable: {exception.Message}";
                page.Status.ForeColor = Color.IndianRed;
            }
        }

        private async Task ExportEventHistoryAsync(EventHistoryPageControls page)
        {
            try
            {
                IReadOnlyList<EventHistoryRecord> records =
                    await _eventRepository.GetEventsAsync(
                        BuildEventHistoryFilter(page, 100000));
                string filePath = await EventHistoryCsvExporter.ExportAsync(
                    records,
                    EventHistoryCsvExporter.GetExportDirectory());
                if (!page.Status.IsDisposed)
                {
                    page.Status.Text =
                        $"Exported {records.Count} event record(s) to " +
                        $"Exported Files\\{Path.GetFileName(filePath)}.";
                    page.Status.ForeColor = Color.MediumSeaGreen;
                }
            }
            catch (Exception exception) when (
                IsDatabaseOperationError(exception) ||
                exception is IOException or UnauthorizedAccessException or
                    System.Security.SecurityException or ArgumentException or
                    NotSupportedException)
            {
                if (!page.Status.IsDisposed)
                {
                    page.Status.Text = $"Export failed: {exception.Message}";
                    page.Status.ForeColor = Color.IndianRed;
                }
            }
        }

        private static bool IsDatabaseOperationError(Exception exception) =>
            exception is Microsoft.Data.Sqlite.SqliteException or IOException or
                UnauthorizedAccessException or System.Security.SecurityException;

        private void ShowSystemDiagnosticsPage()
        {
            _activeRoomPageId = null;
            ChangePageHeading(
                "System Diagnostics",
                "Application, message bus, module, and SQLite health at a glance.");
            ClearPageBody();

            TableLayoutPanel layout = new()
            {
                Dock = DockStyle.Top,
                Height = 674,
                BackColor = _backgroundColor,
                Padding = new Padding(12),
                ColumnCount = 2,
                RowCount = 3
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 175F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 225F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 250F));

            Panel applicationCard = CreateDiagnosticsCard("APPLICATION STATUS");
            Label version = AddDiagnosticsValueRow(applicationCard, "Version", 42);
            Label buildDate = AddDiagnosticsValueRow(applicationCard, "Build date", 66);
            Label uptime = AddDiagnosticsValueRow(applicationCard, "System uptime", 90);
            Label currentTime = AddDiagnosticsValueRow(applicationCard, "Current time", 114);

            Panel busCard = CreateDiagnosticsCard("MESSAGE BUS MONITOR");
            Label busStatus = AddDiagnosticsValueRow(busCard, "Bus status", 42);
            Label processed = AddDiagnosticsValueRow(busCard, "Messages processed", 66);
            Label telemetry = AddDiagnosticsValueRow(busCard, "Telemetry received", 90);
            Label alarms = AddDiagnosticsValueRow(busCard, "Alarms received", 114);
            Label commands = AddDiagnosticsValueRow(busCard, "Commands received", 138);

            Panel modulesCard = CreateDiagnosticsCard("MODULE STATUS");
            TableLayoutPanel modulesGrid = new()
            {
                Location = new Point(12, 42),
                Size = new Size(400, 174),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                ColumnCount = 3,
                RowCount = 5,
                BackColor = Color.Transparent
            };
            modulesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35F));
            modulesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            modulesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
            modulesGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
            for (int row = 1; row < 5; row++)
            {
                modulesGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));
            }

            AddModuleGridLabel(modulesGrid, "ROOM", 0, 0, true);
            AddModuleGridLabel(modulesGrid, "STATUS", 1, 0, true);
            AddModuleGridLabel(modulesGrid, "LAST TELEMETRY", 2, 0, true);

            Dictionary<string, (Label Status, Label LastTelemetry)> moduleRows =
                new(StringComparer.Ordinal);
            (string DeviceId, string Name)[] modules =
            [
                (ForgeDeviceId, "Forge"),
                (ChamberDeviceId, "Fia's Chamber"),
                (LibraryDeviceId, "Library"),
                (GrandHallDeviceId, "Grand Hall")
            ];
            for (int index = 0; index < modules.Length; index++)
            {
                int row = index + 1;
                AddModuleGridLabel(modulesGrid, modules[index].Name, 0, row);
                Label moduleStatus = AddModuleGridLabel(modulesGrid, "Disconnected", 1, row);
                Label lastTelemetry = AddModuleGridLabel(modulesGrid, "No telemetry yet", 2, row);
                moduleRows[modules[index].DeviceId] = (moduleStatus, lastTelemetry);
            }
            modulesCard.Controls.Add(modulesGrid);
            modulesCard.Resize += (_, _) =>
            {
                modulesGrid.SetBounds(
                    12,
                    42,
                    Math.Max(0, modulesCard.ClientSize.Width - 24),
                    Math.Max(0, modulesCard.ClientSize.Height - 54));
            };

            Panel databaseCard = CreateDiagnosticsCard("SQLITE DATABASE");
            Label databaseStatus = AddDiagnosticsValueRow(databaseCard, "Status", 40);
            Label databasePath = AddDiagnosticsValueRow(databaseCard, "File", 62);
            Label databaseSize = AddDiagnosticsValueRow(databaseCard, "Database size", 84);
            Label databaseTotal = AddDiagnosticsValueRow(databaseCard, "Total records", 106);
            Label databaseTelemetry = AddDiagnosticsValueRow(databaseCard, "Telemetry records", 128);
            Label databaseAlarms = AddDiagnosticsValueRow(databaseCard, "Alarm records", 150);
            Label databaseCommands = AddDiagnosticsValueRow(databaseCard, "Command records", 172);
            Label databaseLastBackup = AddDiagnosticsValueRow(databaseCard, "Last backup", 194);

            Panel chartsCard = CreateDiagnosticsCard("EVENT ACTIVITY  /  PER MINUTE");
            TableLayoutPanel chartsGrid = new()
            {
                Location = new Point(10, 39),
                Size = new Size(800, 205),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            for (int column = 0; column < 3; column++)
            {
                chartsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 3F));
            }

            Dictionary<string, TelemetryTrendChart> activityCharts =
                new(StringComparer.Ordinal);
            Dictionary<string, List<TelemetryTrendSample>> activitySamples =
                new(StringComparer.Ordinal);
            AddActivityChart(
                chartsGrid,
                activityCharts,
                activitySamples,
                "Events per minute",
                "events/min",
                Color.Goldenrod,
                0);
            AddActivityChart(
                chartsGrid,
                activityCharts,
                activitySamples,
                "Telemetry volume",
                "events/min",
                Color.DeepSkyBlue,
                1);
            AddActivityChart(
                chartsGrid,
                activityCharts,
                activitySamples,
                "Alarm frequency",
                "events/min",
                Color.IndianRed,
                2);
            chartsCard.Controls.Add(chartsGrid);
            chartsCard.Resize += (_, _) =>
            {
                chartsGrid.SetBounds(
                    10,
                    39,
                    Math.Max(0, chartsCard.ClientSize.Width - 20),
                    Math.Max(0, chartsCard.ClientSize.Height - 49));
            };

            layout.Controls.Add(applicationCard, 0, 0);
            layout.Controls.Add(busCard, 1, 0);
            layout.Controls.Add(modulesCard, 0, 1);
            layout.Controls.Add(databaseCard, 1, 1);
            layout.Controls.Add(chartsCard, 0, 2);
            layout.SetColumnSpan(chartsCard, 2);
            Panel viewport = new()
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = _backgroundColor
            };
            viewport.Controls.Add(layout);
            _pageBodyPanel.Controls.Add(viewport);

            DiagnosticsPageControls page = new(
                version,
                buildDate,
                uptime,
                currentTime,
                busStatus,
                processed,
                telemetry,
                alarms,
                commands,
                moduleRows,
                databaseStatus,
                databasePath,
                databaseSize,
                databaseTotal,
                databaseTelemetry,
                databaseAlarms,
                databaseCommands,
                databaseLastBackup,
                activityCharts,
                activitySamples);
            _diagnosticsPage = page;
            _lastDiagnosticsChartSample = DateTime.MinValue;
            _lastDiagnosticsDatabaseRefresh = DateTime.MinValue;
            _diagnosticsDatabaseRefreshInProgress = false;

            _ = UpdateDiagnosticsPageAsync(page);
            _diagnosticsTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _diagnosticsTimer.Tick += async (_, _) => await UpdateDiagnosticsPageAsync(page);
            _diagnosticsTimer.Start();
        }

        private Panel CreateDiagnosticsCard(string title)
        {
            Panel card = new()
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(6),
                BackColor = Color.FromArgb(18, 39, 49),
                BorderStyle = BorderStyle.FixedSingle
            };
            Label heading = new()
            {
                AutoSize = false,
                Text = title,
                Location = new Point(12, 10),
                Size = new Size(400, 23),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = _goldColor
            };
            card.Controls.Add(heading);
            card.Resize += (_, _) =>
            {
                heading.SetBounds(
                    12,
                    10,
                    Math.Max(0, card.ClientSize.Width - 24),
                    23);
            };
            return card;
        }

        private Label AddDiagnosticsValueRow(
            Panel parent,
            string caption,
            int top)
        {
            parent.Controls.Add(new Label
            {
                AutoSize = false,
                Text = caption,
                Location = new Point(14, top),
                Size = new Size(132, 20),
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = _secondaryTextColor
            });

            Label value = new()
            {
                AutoSize = false,
                Text = "—",
                Location = new Point(150, top),
                Size = new Size(260, 20),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = _primaryTextColor,
                AutoEllipsis = true
            };
            parent.Controls.Add(value);
            parent.Resize += (_, _) =>
            {
                value.Width = Math.Max(100, parent.ClientSize.Width - value.Left - 12);
            };
            return value;
        }

        private Label AddModuleGridLabel(
            TableLayoutPanel grid,
            string text,
            int column,
            int row,
            bool isHeader = false)
        {
            Label label = new()
            {
                Dock = DockStyle.Fill,
                Text = text,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font(
                    "Segoe UI",
                    isHeader ? 7.5F : 8.5F,
                    isHeader ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = isHeader ? _goldColor : _primaryTextColor,
                AutoEllipsis = true,
                Padding = new Padding(4, 0, 4, 0)
            };
            grid.Controls.Add(label, column, row);
            return label;
        }

        private static void AddActivityChart(
            TableLayoutPanel grid,
            Dictionary<string, TelemetryTrendChart> charts,
            Dictionary<string, List<TelemetryTrendSample>> samples,
            string name,
            string unit,
            Color color,
            int column)
        {
            TelemetryTrendChart chart = new(name, unit, color)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4)
            };
            charts.Add(name, chart);
            samples.Add(name, new List<TelemetryTrendSample>(60));
            grid.Controls.Add(chart, column, 0);
        }

        private async Task UpdateDiagnosticsPageAsync(DiagnosticsPageControls page)
        {
            if (_diagnosticsPage != page || IsDisposed)
            {
                return;
            }

            Assembly assembly = Assembly.GetEntryAssembly() ?? typeof(DashboardForm).Assembly;
            string assemblyPath = assembly.Location;
            page.Version.Text = assembly.GetName().Version?.ToString() ?? "Unknown";
            page.BuildDate.Text = File.Exists(assemblyPath)
                ? File.GetLastWriteTime(assemblyPath).ToString(
                    "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.CurrentCulture)
                : "Unavailable";
            page.Uptime.Text = _applicationUptime.Elapsed.ToString(@"d\.hh\:mm\:ss");
            page.CurrentTime.Text = DateTime.Now.ToString(
                "yyyy-MM-dd HH:mm:ss",
                CultureInfo.CurrentCulture);

            page.BusStatus.Text = "ONLINE  /  RoundTableMessageBus";
            page.BusStatus.ForeColor = Color.MediumSeaGreen;
            page.MessagesProcessed.Text = Interlocked.Read(ref _messagesProcessed).ToString(
                "N0",
                CultureInfo.CurrentCulture);
            page.TelemetryMessages.Text = Interlocked.Read(ref _telemetryMessagesReceived).ToString(
                "N0",
                CultureInfo.CurrentCulture);
            page.AlarmMessages.Text = Interlocked.Read(ref _alarmMessagesReceived).ToString(
                "N0",
                CultureInfo.CurrentCulture);
            page.CommandMessages.Text = Interlocked.Read(ref _commandMessagesReceived).ToString(
                "N0",
                CultureInfo.CurrentCulture);

            DateTime now = DateTime.Now;
            foreach ((string deviceId, (Label moduleStatus, Label lastTelemetry)) in page.Modules)
            {
                if (!_latestTelemetry.TryGetValue(deviceId, out DeviceTelemetry? latest))
                {
                    moduleStatus.Text = "Disconnected";
                    moduleStatus.ForeColor = Color.Gray;
                    lastTelemetry.Text = "No telemetry yet";
                    continue;
                }

                DateTime timestamp = latest.Timestamp.ToLocalTime();
                lastTelemetry.Text = timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture);
                TimeSpan age = now - timestamp;
                if (age > TimeSpan.FromSeconds(10))
                {
                    moduleStatus.Text = "Disconnected";
                    moduleStatus.ForeColor = Color.Gray;
                }
                else if (latest.Status == DeviceStatus.Offline)
                {
                    moduleStatus.Text = "Faulted";
                    moduleStatus.ForeColor = Color.IndianRed;
                }
                else
                {
                    moduleStatus.Text = "Connected";
                    moduleStatus.ForeColor = Color.MediumSeaGreen;
                }
            }

            UpdateDiagnosticsDatabaseHealth(page);
            page.DatabasePath.Text = _eventRepository.DatabaseFilePath;

            if (now - _lastDiagnosticsChartSample >= TimeSpan.FromSeconds(5))
            {
                _lastDiagnosticsChartSample = now;
                DateTime sampleTime = DateTime.UtcNow;
                UpdateActivityChart(page, "Events per minute", CountRecentTimestamps(_recentMessageTimes), sampleTime);
                UpdateActivityChart(page, "Telemetry volume", CountRecentTimestamps(_recentTelemetryTimes), sampleTime);
                UpdateActivityChart(page, "Alarm frequency", CountRecentTimestamps(_recentAlarmTimes), sampleTime);
            }

            if (now - _lastDiagnosticsDatabaseRefresh >= TimeSpan.FromSeconds(5) &&
                !_diagnosticsDatabaseRefreshInProgress)
            {
                _lastDiagnosticsDatabaseRefresh = now;
                _diagnosticsDatabaseRefreshInProgress = true;
                try
                {
                    DatabaseStatistics statistics =
                        await _eventRepository.GetStatisticsAsync();
                    if (_diagnosticsPage != page || IsDisposed)
                    {
                        return;
                    }

                    UpdateDiagnosticsDatabaseHealth(page);
                    page.DatabasePath.Text = statistics.FilePath;
                    page.DatabaseSize.Text = FormatFileSize(statistics.FileSizeBytes);
                    page.DatabaseTotal.Text = statistics.TotalRecordCount.ToString("N0", CultureInfo.CurrentCulture);
                    page.DatabaseTelemetry.Text = statistics.TelemetryRecordCount.ToString("N0", CultureInfo.CurrentCulture);
                    page.DatabaseAlarms.Text = statistics.AlarmRecordCount.ToString("N0", CultureInfo.CurrentCulture);
                    page.DatabaseCommands.Text = statistics.CommandRecordCount.ToString("N0", CultureInfo.CurrentCulture);
                }
                catch (Exception exception) when (IsDatabaseOperationError(exception))
                {
                    if (_diagnosticsPage != page || IsDisposed)
                    {
                        return;
                    }

                    UpdateDiagnosticsDatabaseHealth(page);
                    page.DatabaseStatus.AccessibleDescription = exception.Message;
                }
                finally
                {
                    _diagnosticsDatabaseRefreshInProgress = false;
                }
            }
        }

        private void UpdateDiagnosticsDatabaseHealth(DiagnosticsPageControls page)
        {
            string? databaseError = _eventRepository.LastError;
            string? maintenanceError = _eventRepository.LastMaintenanceError;
            if (!_eventRepository.IsOnline)
            {
                page.DatabaseStatus.Text =
                    $"OFFLINE  /  retrying ({_eventRepository.PendingEventCount:N0} queued)";
                page.DatabaseStatus.ForeColor = Color.IndianRed;
            }
            else if (!string.IsNullOrWhiteSpace(maintenanceError))
            {
                page.DatabaseStatus.Text = "ONLINE  /  MAINTENANCE WARNING";
                page.DatabaseStatus.ForeColor = Color.Goldenrod;
            }
            else
            {
                page.DatabaseStatus.Text = "ONLINE";
                page.DatabaseStatus.ForeColor = Color.MediumSeaGreen;
            }

            page.DatabaseStatus.AccessibleDescription =
                maintenanceError ?? databaseError ?? string.Empty;
            page.DatabaseLastBackup.Text = _eventRepository.LastBackupUtc is DateTime lastBackup
                ? lastBackup.ToLocalTime().ToString(
                    "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.CurrentCulture)
                : "Not created";
        }

        private static void UpdateActivityChart(
            DiagnosticsPageControls page,
            string name,
            int value,
            DateTime timestamp)
        {
            List<TelemetryTrendSample> samples = page.ActivitySamples[name];
            samples.Add(new TelemetryTrendSample(timestamp, value));
            if (samples.Count > 60)
            {
                samples.RemoveAt(0);
            }

            page.ActivityCharts[name].UpdateSeries(name, "events/min", samples);
        }

        private static string FormatFileSize(long bytes)
        {
            string[] units = ["B", "KB", "MB", "GB", "TB"];
            double size = bytes;
            int unit = 0;
            while (size >= 1024 && unit < units.Length - 1)
            {
                size /= 1024;
                unit++;
            }

            return $"{size:0.##} {units[unit]}";
        }

        // Updates the heading above the page body.
        private void ChangePageHeading(
            string title,
            string description)
        {
            _pageTitleLabel.Text = title;
            _pageDescriptionLabel.Text = description;
            bool isOverview = title == "Roundtable Hold Overview";
            _pageTitleLabel.ForeColor = isOverview
                ? Color.White
                : _primaryTextColor;
            _pageDescriptionLabel.ForeColor = isOverview
                ? Color.FromArgb(200, 220, 232)
                : _secondaryTextColor;
            _overviewTitlePanel.SetGlassEnabled(isOverview);
            const int horizontalPadding = 12;
            const int verticalPadding = 12;
            int right = Math.Max(
                _pageTitleLabel.Right,
                _pageDescriptionLabel.Right);
            int bottom = _pageDescriptionLabel.Bottom;
            _overviewTitlePanel.Size = new Size(
                right + horizontalPadding,
                bottom + verticalPadding);
        }

        // ========================================================
        // ROOM STATUS PANEL
        // =======================================================
        private Panel CreateRoomStatusPanel()
        {
            _roomCards.Clear();
            Panel outerPanel = CreateDashboardSection();

            Label title = CreateSectionTitle("Room Status");

            TableLayoutPanel roomCards = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 4,
                Dock = DockStyle.Fill,
                Padding = new Padding(12, 52, 12, 12),
                BackColor = Color.Transparent
            };

            // Give each room card equal space.
            for (int index = 0; index < 4; index++)
            {
                roomCards.RowStyles.Add(
                    new RowStyle(SizeType.Percent, 25F)
                );
            }

            roomCards.Controls.Add(
                CreateRoomStatusCard(
                    "Forge System",
                    "Production, Inventory and Fire Protection",
                    "Temperature: --\nIron: --\nSmoke: --",
                    deviceId: ForgeDeviceId
                ),
                0,
                0
            );

            roomCards.Controls.Add(
                CreateRoomStatusCard(
                    "Fia's Chamber",
                    "Logistics and Inventory Transfer",
                    "Conveyor: --\nDeliveries: --\nDoor: --",
                    deviceId: ChamberDeviceId
                ),
                0,
                1
            );

            roomCards.Controls.Add(
                CreateRoomStatusCard(
                    "Gideon's Library",
                    "Archive Monitoring and Fire Protection",
                    "Capacity: --\nIntegrity: --\nSmoke: --",
                    deviceId: LibraryDeviceId
                ),
                0,
                2
            );

            roomCards.Controls.Add(
                CreateRoomStatusCard(
                    "Grand Hall",
                    "Security, Access and Lighting",
                    "Occupancy: --\nThreat Level: --\nDoor: --",
                    deviceId: GrandHallDeviceId
                ),
                0,
                3
            );

            outerPanel.Controls.Add(roomCards);
            outerPanel.Controls.Add(title);

            return outerPanel;
        }

        // ========================================================
        // ROOM STATUS CARD
        // =======================================================

        private Panel CreateRoomStatusCard(
            string roomName,
            string roomPurpose,
            string telemetryText,
            string? deviceId = null)
        {
            Panel card = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 9),
                BackColor = Color.FromArgb(18, 39, 49),
                BorderStyle = BorderStyle.FixedSingle
            };

            // Gray line represents an Offline module.
            Panel statusIndicator = new Panel
            {
                BackColor = Color.Gray,
                Width = 5,
                Dock = DockStyle.Left
            };

            Label nameLabel = new Label
            {
                AutoSize = false,
                Text = roomName,
                ForeColor = _primaryTextColor,
                Font = new Font(
                    "Segoe UI",
                    11F,
                    FontStyle.Bold
                ),
                Location = new Point(18, 9),
                Height = 23,
                AutoEllipsis = true
            };

            Label purposeLabel = new Label
            {
                AutoSize = false,
                Text = roomPurpose,
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 8.5F),
                Location = new Point(19, 32),
                Height = 18,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true
            };

            Label statusLabel = new Label
            {
                AutoSize = false,
                Text = "●  OFFLINE",
                ForeColor = Color.Gray,
                Font = new Font(
                    "Segoe UI",
                    9F,
                    FontStyle.Bold
                ),
                Width = 112,
                Height = 23,
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };

            Label telemetryLabel = new Label
            {
                AutoSize = false,
                Text = telemetryText,
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 8.5F),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
            };

            if (deviceId != null)
            {
                _roomCards[deviceId] =
                    (statusLabel, telemetryLabel, statusIndicator);
            }

            card.Controls.Add(statusIndicator);
            card.Controls.Add(nameLabel);
            card.Controls.Add(purposeLabel);
            card.Controls.Add(statusLabel);
            card.Controls.Add(telemetryLabel);

            // Keep the summary on its own full-width row beneath the room identity.
            card.Resize += (_, _) =>
            {
                int nameWidth = Math.Max(
                    70,
                    card.ClientSize.Width - statusLabel.Width - 48);
                nameLabel.SetBounds(18, 9, nameWidth, 23);
                statusLabel.SetBounds(
                    card.ClientSize.Width - statusLabel.Width - 18,
                    9,
                    statusLabel.Width,
                    23);
                purposeLabel.SetBounds(
                    19,
                    32,
                    Math.Max(0, card.ClientSize.Width - 38),
                    18);
                telemetryLabel.SetBounds(
                    19,
                    52,
                    Math.Max(0, card.ClientSize.Width - 38),
                    Math.Max(20, card.ClientSize.Height - 58));
            };

            return card;
        }


        // =========================================================
        // EVENT HISTORY PANEL
        // =========================================================
        private Panel CreateRecentEventsPanel()
        {
            Panel outerPanel = CreateDashboardSection();

            Label title = CreateSectionTitle("Recent Events");
            ListView eventsList = CreateOverviewEventList();
            _overviewRecentEventsList = eventsList;

            outerPanel.Controls.Add(title);
            outerPanel.Controls.Add(eventsList);
            outerPanel.Resize += (_, _) =>
            {
                eventsList.SetBounds(
                    12,
                    48,
                    Math.Max(0, outerPanel.ClientSize.Width - 24),
                    Math.Max(0, outerPanel.ClientSize.Height - 60));
                ResizeOverviewEventColumns(eventsList);
            };

            return outerPanel;
        }

        private ListView CreateOverviewEventList()
        {
            ListView list = new()
            {
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                HideSelection = false,
                BackColor = Color.FromArgb(10, 25, 33),
                ForeColor = _primaryTextColor,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 8F),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            list.Columns.Add("TIME", 72);
            list.Columns.Add("SOURCE", 100);
            list.Columns.Add("TYPE", 74);
            list.Columns.Add("EVENT", 320);
            list.Resize += (_, _) => ResizeOverviewEventColumns(list);
            return list;
        }

        private static void ResizeOverviewEventColumns(ListView list)
        {
            if (list.Columns.Count != 4)
            {
                return;
            }

            list.Columns[0].Width = 72;
            list.Columns[1].Width = Math.Min(110, Math.Max(80, list.ClientSize.Width / 5));
            list.Columns[2].Width = 72;
            list.Columns[3].Width = Math.Max(
                80,
                list.ClientSize.Width -
                list.Columns[0].Width -
                list.Columns[1].Width -
                list.Columns[2].Width - 8);
        }

        private async Task RefreshOverviewActivityAsync()
        {
            if (_overviewRefreshInProgress ||
                _overviewRecentEventsList is null ||
                _overviewActiveAlarmsList is null)
            {
                return;
            }

            _overviewRefreshInProgress = true;
            try
            {
                IReadOnlyList<EventHistoryRecord> recentEvents =
                    await _eventRepository.GetEventsAsync(
                        new EventHistoryFilter(null, null, "All", string.Empty, string.Empty, 6));
                IReadOnlyList<ActiveAlarmRecord> activeAlarms =
                    await _eventRepository.GetActiveAlarmsAsync();

                if (_overviewRecentEventsList is null ||
                    _overviewActiveAlarmsList is null ||
                    IsDisposed)
                {
                    return;
                }

                PopulateOverviewEventList(
                    _overviewRecentEventsList,
                    recentEvents,
                    "No persisted events yet.");
                PopulateActiveAlarmsList(_overviewActiveAlarmsList, activeAlarms);
            }
            catch (Exception exception) when (IsDatabaseOperationError(exception))
            {
                if (_overviewRecentEventsList is not null &&
                    !_overviewRecentEventsList.IsDisposed)
                {
                    PopulateOverviewEventList(
                        _overviewRecentEventsList,
                        Array.Empty<EventHistoryRecord>(),
                        $"Database warning: {exception.Message}");
                }

                if (_overviewActiveAlarmsList is not null &&
                    !_overviewActiveAlarmsList.IsDisposed)
                {
                    PopulateActiveAlarmsList(
                        _overviewActiveAlarmsList,
                        Array.Empty<ActiveAlarmRecord>(),
                        $"Database warning: {exception.Message}");
                }
            }
            finally
            {
                _overviewRefreshInProgress = false;
            }
        }

        private void RequestOverviewActivityRefresh()
            {
                if (IsDisposed || _overviewActiveAlarmsList is null)
                {
                    return;
                }

                if (InvokeRequired)
                {
                    BeginInvoke(() => _ = RefreshOverviewActivityAsync());
                    return;
                }

                _ = RefreshOverviewActivityAsync();
            }

        private void PopulateActiveAlarmsList(
            ListView list,
            IReadOnlyList<ActiveAlarmRecord> alarms,
            string? emptyMessage = null)
        {
            if (_acknowledgeAlarmButton is not null &&
                !_acknowledgeAlarmButton.IsDisposed)
            {
                _acknowledgeAlarmButton.Enabled = false;
            }

            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                if (alarms.Count == 0)
                {
                    ListViewItem emptyItem = new(emptyMessage ?? "No active alarms.");
                    emptyItem.ForeColor = emptyMessage is null
                        ? _secondaryTextColor
                        : Color.IndianRed;
                    list.Items.Add(emptyItem);
                    return;
                }

                foreach (ActiveAlarmRecord alarm in alarms)
                {
                    ListViewItem item = new(alarm.Timestamp.ToString(
                        "HH:mm:ss",
                        CultureInfo.CurrentCulture))
                    {
                        Tag = alarm,
                        ForeColor = alarm.IsAcknowledged
                            ? _secondaryTextColor
                            : Color.IndianRed
                    };
                    item.SubItems.Add(alarm.DeviceName);
                    item.SubItems.Add(alarm.Severity);
                    item.SubItems.Add(alarm.IsAcknowledged ? "ACKNOWLEDGED" : "ACTIVE");
                    item.SubItems.Add(alarm.Message);
                    list.Items.Add(item);
                }
            }
            finally
            {
                list.EndUpdate();
            }
        }

        private static void PopulateOverviewEventList(
            ListView list,
            IReadOnlyList<EventHistoryRecord> records,
            string emptyMessage)
        {
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                if (records.Count == 0)
                {
                    ListViewItem emptyItem = new(emptyMessage);
                    emptyItem.ForeColor = emptyMessage.StartsWith(
                        "Database warning",
                        StringComparison.Ordinal)
                            ? Color.IndianRed
                            : Color.Gray;
                    list.Items.Add(emptyItem);
                    return;
                }

                foreach (EventHistoryRecord record in records)
                {
                    ListViewItem item = new(
                        record.Timestamp.ToString("HH:mm:ss", CultureInfo.CurrentCulture));
                    item.SubItems.Add(record.Source);
                    item.SubItems.Add(record.Type);
                    item.SubItems.Add($"{record.Status}: {record.Message}");
                    item.SubItems[2].ForeColor = record.Type switch
                    {
                        "Telemetry" => Color.DeepSkyBlue,
                        "Alarm" => Color.IndianRed,
                        "Command" => Color.Goldenrod,
                        _ => list.ForeColor
                    };
                    list.Items.Add(item);
                }
            }
            finally
            {
                list.EndUpdate();
            }
        }

        // ========================================================
        // ALARMS PANEL
        // ========================================================

        private Panel CreateActiveAlarmsPanel()
        {
            Panel outerPanel = CreateDashboardSection();

            Label title = CreateSectionTitle("Active Alarms");
            ListView alarmsList = CreateActiveAlarmsList();
            _overviewActiveAlarmsList = alarmsList;

            Button acknowledgeButton = CreateActionButton(
                "Acknowledge selected",
                new Point(18, 0));
            acknowledgeButton.Size = new Size(170, 34);
            acknowledgeButton.Enabled = false;
            _acknowledgeAlarmButton = acknowledgeButton;

            Button reportButton = new Button
            {
                Text = "View Event History",
                Height = 40,
                Width = 190,
                Anchor =
                    AnchorStyles.Bottom |
                    AnchorStyles.Left,
                FlatStyle = FlatStyle.Flat,
                ForeColor = _primaryTextColor,
                BackColor = Color.FromArgb(25, 50, 61),
                Cursor = Cursors.Hand
            };

            reportButton.FlatAppearance.BorderColor =
                Color.FromArgb(75, 98, 108);

            reportButton.FlatAppearance.BorderSize = 1;

            outerPanel.Controls.Add(title);
            outerPanel.Controls.Add(alarmsList);
            outerPanel.Controls.Add(acknowledgeButton);
            outerPanel.Controls.Add(reportButton);
            alarmsList.SelectedIndexChanged += (_, _) =>
            {
                acknowledgeButton.Enabled =
                    alarmsList.SelectedItems.Count == 1 &&
                    alarmsList.SelectedItems[0].Tag is ActiveAlarmRecord alarm &&
                    !alarm.IsAcknowledged;
            };
            acknowledgeButton.Click += (_, _) =>
            {
                if (alarmsList.SelectedItems.Count == 1 &&
                    alarmsList.SelectedItems[0].Tag is ActiveAlarmRecord alarm &&
                    !alarm.IsAcknowledged)
                {
                    _messageBus.Publish(new AlarmAcknowledgedMessage(
                        alarm.AlarmId,
                        alarm.DeviceId,
                        DateTime.Now));
                    acknowledgeButton.Enabled = false;
                }
            };
            reportButton.Click += (_, _) =>
            {
                if (_eventHistoryNavigationButton is not null)
                {
                    EventHistoryButton_Click(_eventHistoryNavigationButton, EventArgs.Empty);
                }
            };

            outerPanel.Resize += (_, _) =>
            {
                alarmsList.SetBounds(
                    12,
                    48,
                    Math.Max(0, outerPanel.ClientSize.Width - 24),
                    Math.Max(0, outerPanel.ClientSize.Height - reportButton.Height - 76));
                ResizeActiveAlarmColumns(alarmsList);

                reportButton.Left = 18;
                acknowledgeButton.Left = 18;
                reportButton.Left = outerPanel.ClientSize.Width - reportButton.Width - 18;

                reportButton.Top =
                    outerPanel.ClientSize.Height -
                    reportButton.Height -
                    14;
                acknowledgeButton.Top = reportButton.Top + 3;
            };

            return outerPanel;
        }

        private ListView CreateActiveAlarmsList()
        {
            ListView list = new()
            {
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                HideSelection = false,
                BackColor = Color.FromArgb(10, 25, 33),
                ForeColor = _primaryTextColor,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 8F),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            list.Columns.Add("TIME", 72);
            list.Columns.Add("SOURCE", 100);
            list.Columns.Add("SEVERITY", 82);
            list.Columns.Add("STATE", 112);
            list.Columns.Add("ALARM", 320);
            list.Resize += (_, _) => ResizeActiveAlarmColumns(list);
            return list;
        }

        private static void ResizeActiveAlarmColumns(ListView list)
        {
            if (list.Columns.Count != 5)
            {
                return;
            }

            list.Columns[0].Width = 72;
            list.Columns[1].Width = Math.Min(110, Math.Max(80, list.ClientSize.Width / 6));
            list.Columns[2].Width = 82;
            list.Columns[3].Width = 112;
            list.Columns[4].Width = Math.Max(
                80,
                list.ClientSize.Width -
                list.Columns[0].Width -
                list.Columns[1].Width -
                list.Columns[2].Width -
                list.Columns[3].Width - 8);
        }

        // =========================================================
        // DASHBOARD SECTION CREATION
        // =========================================================

        private Panel CreateDashboardSection()
        {
            return new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(6),
                Padding = new Padding(12),
                BackColor = _panelColor,
                BorderStyle = BorderStyle.FixedSingle
            };
        }

        private Label CreateSectionTitle(string title)
        {
            return new Label
            {
                AutoSize = true,
                Text = title,
                ForeColor = _primaryTextColor,
                Font = new Font(
                    "Segoe UI",
                    13F,
                    FontStyle.Bold
                ),
                Location = new Point(16, 14)
            };
        }

        // =========================================================
        // NAVIGATION EVENTS
        // =========================================================

        private void OverviewButton_Click(
            object? sender,
            EventArgs e)
        {
            SelectNavigationButton((Button)sender!);
            _activeRoomPageId = null;
            ShowOverviewPage();
        }

        private void ForgeButton_Click(
            object? sender,
            EventArgs e)
        {
            OpenRoomPage(ForgeDeviceId);
        }

        private void ChamberButton_Click(
            object? sender,
            EventArgs e)
        {
            OpenRoomPage(ChamberDeviceId);
        }

        private void LibraryButton_Click(
            object? sender,
            EventArgs e)
        {
            OpenRoomPage(LibraryDeviceId);
        }

        private void GrandHallButton_Click(
            object? sender,
            EventArgs e)
        {
            OpenRoomPage(GrandHallDeviceId);
        }

        private void OpenRoomPage(string deviceId)
        {
            if (!_roomNavigationButtons.TryGetValue(deviceId, out Button? navigationButton))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(deviceId),
                    deviceId,
                    "No room navigation button is registered for this device.");
            }

            SelectNavigationButton(navigationButton);

            switch (deviceId)
            {
                case ForgeDeviceId:
                    ShowRoomPage(
                        "Forge System",
                        ForgeDeviceId,
                        "Production, inventory, door access, lighting and fire protection.",
                        "No Forge telemetry has arrived from the shared message bus yet.");
                    break;
                case ChamberDeviceId:
                    ShowRoomPage(
                        "Fia's Chamber",
                        ChamberDeviceId,
                        "Recovery, shared room controls and logistics conveyor deliveries.",
                        "Waiting for live Chamber telemetry from the shared message bus.");
                    break;
                case LibraryDeviceId:
                    ShowRoomPage(
                        "Gideon's Library",
                        LibraryDeviceId,
                        "Archive monitoring, shared room controls and fire protection.",
                        "No Library telemetry has arrived from the shared message bus yet.");
                    break;
                case GrandHallDeviceId:
                    ShowRoomPage(
                        "Grand Hall",
                        GrandHallDeviceId,
                        "Security, shared door access, lighting and emergency status.",
                        "No Grand Hall telemetry has arrived from the shared message bus yet.");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(deviceId),
                        deviceId,
                        "The registered room has no detail page.");
            }
        }

        private void EventHistoryButton_Click(
            object? sender,
            EventArgs e)
        {
            SelectNavigationButton((Button)sender!);
            ShowEventHistoryPage();
        }

        private void SettingsButton_Click(
            object? sender,
            EventArgs e)
        {
            SelectNavigationButton((Button)sender!);
            ShowSystemDiagnosticsPage();
        }


        // =========================================================
        // APPLICATION CLOSING
        // =========================================================

        private void DashboardForm_FormClosing(
            object? sender,
            FormClosingEventArgs e)
        {
            _contentPanel.SetArtwork(null);
            _roomReadingsRefreshTimer?.Stop();
            _roomReadingsRefreshTimer?.Dispose();
            _roomReadingsRefreshTimer = null;
            _sidebarArtwork?.Dispose();
            _sidebarArtwork = null;
            _overviewArtwork?.Dispose();
            _overviewArtwork = null;
            _overviewActivityTimer?.Stop();
            _overviewActivityTimer?.Dispose();
            _overviewActivityTimer = null;
            _diagnosticsTimer?.Stop();
            _diagnosticsTimer?.Dispose();
            _diagnosticsTimer = null;
            foreach (IDisposable subscription in _subscriptions)
            {
                subscription.Dispose();
            }

            _subscriptions.Clear();
        }

        private sealed class ArtworkPanel : Panel
        {
            private readonly Color _overlayColor;
            private readonly float _horizontalFocus;
            private Image? _artwork;
            private Bitmap? _renderedArtwork;

            public ArtworkPanel(
                Image? artwork,
                Color overlayColor,
                float horizontalFocus)
            {
                _artwork = artwork;
                _overlayColor = overlayColor;
                _horizontalFocus = horizontalFocus;
                DoubleBuffered = true;
                ResizeRedraw = true;
            }

            public void SetArtwork(Image? artwork)
            {
                if (ReferenceEquals(_artwork, artwork))
                {
                    return;
                }

                _artwork = artwork;
                UpdateArtworkCache();
                Invalidate(true);
            }

            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                UpdateArtworkCache();
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                base.OnPaintBackground(e);
                if (_renderedArtwork is null)
                {
                    return;
                }

                e.Graphics.DrawImageUnscaled(_renderedArtwork, Point.Empty);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _renderedArtwork?.Dispose();
                    _renderedArtwork = null;
                }

                base.Dispose(disposing);
            }

            private void UpdateArtworkCache()
            {
                _renderedArtwork?.Dispose();
                _renderedArtwork = null;
                if (_artwork is null ||
                    ClientSize.Width <= 0 ||
                    ClientSize.Height <= 0)
                {
                    return;
                }

                Bitmap renderedArtwork = new(ClientSize.Width, ClientSize.Height);
                try
                {
                    using Graphics graphics = Graphics.FromImage(renderedArtwork);
                    float scale = Math.Max(
                        (float)ClientSize.Width / _artwork.Width,
                        (float)ClientSize.Height / _artwork.Height);
                    float imageWidth = _artwork.Width * scale;
                    float imageHeight = _artwork.Height * scale;
                    float imageLeft =
                        ClientSize.Width / 2F - imageWidth * _horizontalFocus;
                    float imageTop = (ClientSize.Height - imageHeight) / 2F;

                    graphics.DrawImage(
                        _artwork,
                        imageLeft,
                        imageTop,
                        imageWidth,
                        imageHeight);
                    using SolidBrush overlay = new(_overlayColor);
                    graphics.FillRectangle(
                        overlay,
                        0,
                        0,
                        ClientSize.Width,
                        ClientSize.Height);
                }
                catch
                {
                    renderedArtwork.Dispose();
                    throw;
                }

                _renderedArtwork = renderedArtwork;
            }
        }

        private sealed class OverviewTitlePanel : Panel
        {
            private readonly Color _borderColor;
            private bool _glassEnabled;

            public OverviewTitlePanel(Color borderColor)
            {
                _borderColor = Color.FromArgb(
                    190,
                    borderColor.R,
                    borderColor.G,
                    borderColor.B);
                BackColor = Color.Transparent;
                SetStyle(
                    ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.ResizeRedraw |
                    ControlStyles.UserPaint,
                    true);
            }

            public void SetGlassEnabled(bool enabled)
            {
                if (_glassEnabled != enabled)
                {
                    _glassEnabled = enabled;
                    Invalidate(true);
                }
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                base.OnPaintBackground(e);
                if (!_glassEnabled ||
                    ClientSize.Width <= 1 ||
                    ClientSize.Height <= 1)
                {
                    return;
                }

                e.Graphics.SmoothingMode =
                    System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                RectangleF bounds = new(
                    0.75F,
                    0.75F,
                    ClientSize.Width - 1.5F,
                    ClientSize.Height - 1.5F);
                using System.Drawing.Drawing2D.GraphicsPath path =
                    CreateRoundedRectangle(bounds, 10F);
                using SolidBrush fill = new(Color.FromArgb(140, 5, 25, 35));
                using Pen border = new(_borderColor, 1.5F);
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(border, path);
            }

            private static System.Drawing.Drawing2D.GraphicsPath CreateRoundedRectangle(
                RectangleF bounds,
                float radius)
            {
                float diameter = radius * 2F;
                System.Drawing.Drawing2D.GraphicsPath path = new();
                path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180F, 90F);
                path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270F, 90F);
                path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0F, 90F);
                path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90F, 90F);
                path.CloseFigure();
                return path;
            }
        }

        private sealed record RoomPageControls(
            Panel Content,
            Label StatusLabel,
            Panel StatusAccent,
            Label TimestampLabel,
            Label TrendsTitle,
            FlowLayoutPanel TrendsPanel,
            Label ReadingsTitle,
            FlowLayoutPanel MetricsPanel,
            Label EmptyState,
            RoomOperationControls? Operations,
            Dictionary<string, TelemetryTrendChart> TrendCharts)
        {
            public bool HasRenderedReadings { get; set; }
        }

        private sealed record RoomOperationControls(
            Panel Panel,
            Dictionary<string, (Label Label, string Caption)> Values,
            Label Feedback);

        private sealed record EventHistoryPageControls(
            DateTimePicker FromDate,
            DateTimePicker ToDate,
            ComboBox EventType,
            ComboBox SourceDevice,
            TextBox Search,
            Label Status,
            DataGridView Grid);

        private sealed record DiagnosticsPageControls(
            Label Version,
            Label BuildDate,
            Label Uptime,
            Label CurrentTime,
            Label BusStatus,
            Label MessagesProcessed,
            Label TelemetryMessages,
            Label AlarmMessages,
            Label CommandMessages,
            Dictionary<string, (Label Status, Label LastTelemetry)> Modules,
            Label DatabaseStatus,
            Label DatabasePath,
            Label DatabaseSize,
            Label DatabaseTotal,
            Label DatabaseTelemetry,
            Label DatabaseAlarms,
            Label DatabaseCommands,
            Label DatabaseLastBackup,
            Dictionary<string, TelemetryTrendChart> ActivityCharts,
            Dictionary<string, List<TelemetryTrendSample>> ActivitySamples);

        private sealed record RoomMapNodeControls(
            string DeviceId,
            Panel Node,
            Label StatusLabel,
            Panel StatusIndicator,
            Label SummaryLabel);

        private sealed record TelemetryTrendSample(
            DateTime Timestamp,
            decimal Value);

        private sealed class TelemetryTrendChart : Chart
        {
            private readonly ChartArea _chartArea;
            private readonly Series _series;
            private readonly Title _title;
            private string _metricName;
            private string _unit;

            public TelemetryTrendChart(
                string metricName,
                string unit,
                Color? lineColor = null)
            {
                _metricName = metricName;
                _unit = unit;
                BackColor = Color.FromArgb(18, 39, 49);
                AccessibleRole = AccessibleRole.Chart;
                AccessibleName = $"{metricName} trend chart";
                AccessibleDescription = $"Recent {metricName} telemetry values plotted over time.";
                DoubleBuffered = true;

                _chartArea = new ChartArea("Trend")
                {
                    BackColor = BackColor
                };
                _chartArea.AxisX.LabelStyle.ForeColor = Color.FromArgb(165, 180, 191);
                _chartArea.AxisX.LabelStyle.Format = "HH:mm:ss";
                _chartArea.AxisX.LabelStyle.Font = new Font("Segoe UI", 7F);
                _chartArea.AxisX.LineColor = Color.FromArgb(61, 81, 89);
                _chartArea.AxisX.MajorGrid.Enabled = false;
                _chartArea.AxisY.LabelStyle.ForeColor = Color.FromArgb(165, 180, 191);
                _chartArea.AxisY.LabelStyle.Format = "0.##";
                _chartArea.AxisY.LabelStyle.Font = new Font("Segoe UI", 7F);
                _chartArea.AxisY.LineColor = Color.FromArgb(61, 81, 89);
                _chartArea.AxisY.IsStartedFromZero = false;
                _chartArea.AxisY.MajorGrid.LineColor = Color.FromArgb(47, 69, 78);
                _chartArea.AxisY.MajorGrid.LineDashStyle = ChartDashStyle.Dash;
                ChartAreas.Add(_chartArea);

                _series = new Series("Values")
                {
                    ChartArea = _chartArea.Name,
                    ChartType = SeriesChartType.Line,
                    Color = lineColor ?? Color.FromArgb(78, 201, 190),
                    BorderWidth = 2,
                    MarkerStyle = MarkerStyle.Circle,
                    MarkerSize = 4,
                    XValueType = ChartValueType.DateTime,
                    YValueType = ChartValueType.Double
                };
                Series.Add(_series);

                _title = new Title
                {
                    ForeColor = Color.FromArgb(202, 166, 101),
                    Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                    Alignment = ContentAlignment.TopLeft,
                    Docking = Docking.Top
                };
                Titles.Add(_title);
                UpdateTitle(null);
            }

            public void UpdateSeries(
                string metricName,
                string unit,
                IReadOnlyList<TelemetryTrendSample> samples)
            {
                _metricName = metricName;
                _unit = unit;
                _series.Points.Clear();
                foreach (TelemetryTrendSample sample in samples)
                {
                    int pointIndex = _series.Points.AddXY(
                        sample.Timestamp.ToLocalTime(),
                        (double)sample.Value);
                    _series.Points[pointIndex].ToolTip =
                        $"{sample.Timestamp.ToLocalTime():yyyy-MM-dd HH:mm:ss}: " +
                        $"{FormatValue(sample.Value)} {_unit}".TrimEnd();
                }

                AccessibleName = $"{metricName} trend chart";
                UpdateTitle(samples.Count == 0 ? null : samples[^1].Value);
                Invalidate();
            }

            private void UpdateTitle(decimal? currentValue)
            {
                string value = currentValue.HasValue
                    ? $"   {FormatValue(currentValue.Value)} {_unit}".TrimEnd()
                    : string.Empty;
                _title.Text = $"{_metricName.ToUpperInvariant()}{value}";
            }

            private static string FormatValue(decimal value) =>
                value.ToString("0.##", CultureInfo.CurrentCulture);
        }
    }
}

