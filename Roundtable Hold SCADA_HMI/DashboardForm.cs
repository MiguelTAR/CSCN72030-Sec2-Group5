using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;
using System.Globalization;
using System;
using System.Drawing;
using System.Windows.Forms;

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

        // Main application content area.
        private Panel _contentPanel = null!;

        // Area where each page's content appears.
        private Panel _pageBodyPanel = null!;

        // Current page heading.
        private Label _pageTitleLabel = null!;

        // Description shown below the page heading.
        private Label _pageDescriptionLabel = null!;

        // Displays the overall system state.
        private Label _overallStatusLabel = null!;

        // Remembers the currently selected navigation button.
        private Button? _selectedNavigationButton;


        // =========================================================
        // MESSAGE BUS
        // =========================================================

        private readonly IMessageBus _messageBus;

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
    IMessageBus messageBus)
        {
            InitializeComponent();

            _messageBus = messageBus;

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
            _sidebarPanel = new Panel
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
                BackColor = _sidebarColor,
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
                    _sidebarColor;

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
            _contentPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = _backgroundColor,
                Padding = new Padding(28)
            };

            _pageTitleLabel = new Label
            {
                AutoSize = true,
                Text = "Roundtable Hold Overview",
                ForeColor = _primaryTextColor,
                Font = new Font(
                    "Segoe UI",
                    22F,
                    FontStyle.Bold
                ),
                Location = new Point(28, 22)
            };
            // Description shown below the page heading.
            _pageDescriptionLabel = new Label
            {
                AutoSize = true,
                Text =
                    "Monitor the current condition of every room.",
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 11F),
                Location = new Point(32, 68)
            };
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

            _contentPanel.Controls.Add(_pageTitleLabel);
            _contentPanel.Controls.Add(_pageDescriptionLabel);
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

            // The main overview uses two rows:
            // Row 1 = map and room cards
            // Row 2 = recent events and active alarms
            TableLayoutPanel overviewLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = _backgroundColor,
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
                const int nodeHeight = 82;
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

            node.Controls.Add(nameLabel);
            node.Controls.Add(deviceLabel);
            node.Controls.Add(statusIndicator);
            node.Controls.Add(statusLabel);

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
                statusIndicator);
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
                $"{node.Node.AccessibleName}, current status: {telemetry.Status}. Activate to open its detail page.";
            node.StatusLabel.Text = telemetry.Status.ToString().ToUpperInvariant();
            node.StatusLabel.ForeColor = statusColor;
            node.StatusIndicator.BackColor = statusColor;
            node.Node.Invalidate();
            node.StatusIndicator.Invalidate();
            UpdateMapHubStatus();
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

            _subscriptions.Add(
                telemetrySubscription
            );
        }

        private void HandleTelemetryUpdated(
      TelemetryUpdatedMessage message)
        {
            if (InvokeRequired)
            {
                BeginInvoke(
                    () => HandleTelemetryUpdated(
                        message
                    )
                );

                return;
            }

            _latestTelemetry[message.Telemetry.DeviceId] = message.Telemetry;
            RecordTelemetrySamples(message.Telemetry);
            UpdateOverallSystemStatus();
            UpdateRoomMapNode(message.Telemetry);
            UpdateRoomCard(message.Telemetry);
            if (_activeRoomPageId == message.Telemetry.DeviceId &&
                _roomPages.TryGetValue(message.Telemetry.DeviceId, out RoomPageControls? page))
            {
                UpdateRoomPage(page, message.Telemetry);
            }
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
            _roomPages.Clear();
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
                new Dictionary<string, TelemetryTrendChart>(StringComparer.OrdinalIgnoreCase));
            _roomPages[deviceId] = page;
            content.Resize += (_, _) => LayoutRoomPage(page);
            LayoutRoomPage(page);

            if (_latestTelemetry.TryGetValue(deviceId, out DeviceTelemetry? telemetry))
            {
                UpdateRoomPage(page, telemetry);
            }
        }

        private void UpdateRoomPage(RoomPageControls page, DeviceTelemetry telemetry)
        {
            Color statusColor = GetStatusColor(telemetry.Status);
            page.StatusLabel.Text = $"●  {telemetry.Status.ToString().ToUpperInvariant()}";
            page.StatusLabel.ForeColor = statusColor;
            page.StatusAccent.BackColor = statusColor;
            page.TimestampLabel.Text =
                $"LAST UPDATE  /  {telemetry.Timestamp.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture)}";

            IReadOnlyList<TelemetryMetric> metrics = GetDisplayMetrics(telemetry);
            UpdateTrendCharts(page, metrics, telemetry.DeviceId);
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
            LayoutRoomPage(page);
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

        private void ShowPhaseFourPlaceholder(
            string title,
            string description,
            string phaseNote,
            params (string Title, string Description)[] plannedFeatures)
        {
            _activeRoomPageId = null;
            ChangePageHeading(title, description);
            ClearPageBody();

            TableLayoutPanel placeholderLayout = new()
            {
                Dock = DockStyle.Fill,
                BackColor = _backgroundColor,
                Padding = new Padding(18),
                ColumnCount = 1,
                RowCount = 3
            };
            placeholderLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 188F));
            placeholderLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));
            placeholderLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Panel hero = new()
            {
                Dock = DockStyle.Top,
                Height = 188,
                BackColor = Color.FromArgb(18, 39, 49),
                Padding = new Padding(28)
            };
            Label phase = new()
            {
                AutoSize = true,
                Text = "PHASE 4  /  PLANNED",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = _goldColor,
                Location = new Point(28, 24)
            };
            Label heroTitle = new()
            {
                AutoSize = true,
                Text = title,
                Font = new Font("Georgia", 23F, FontStyle.Bold),
                ForeColor = _primaryTextColor,
                Location = new Point(28, 54)
            };
            Label heroDescription = new()
            {
                AutoSize = false,
                Text = phaseNote,
                Font = new Font("Segoe UI", 10F),
                ForeColor = _secondaryTextColor,
                Location = new Point(30, 101),
                Width = 700,
                Height = 54
            };
            hero.Controls.Add(phase);
            hero.Controls.Add(heroTitle);
            hero.Controls.Add(heroDescription);

            Label sectionTitle = new()
            {
                Text = "PLANNED CAPABILITIES",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = _goldColor,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 0, 0),
                Dock = DockStyle.Fill
            };
            FlowLayoutPanel features = new()
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                WrapContents = true,
                BackColor = Color.Transparent
            };

            foreach ((string featureTitle, string featureDescription) in plannedFeatures)
            {
                Panel feature = new()
                {
                    Width = 285,
                    Height = 112,
                    Margin = new Padding(6),
                    BackColor = Color.FromArgb(15, 33, 42),
                    BorderStyle = BorderStyle.FixedSingle
                };
                Label featureHeading = new()
                {
                    AutoSize = false,
                    Text = featureTitle,
                    Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                    ForeColor = _primaryTextColor,
                    Location = new Point(16, 15),
                    Width = 250,
                    Height = 24
                };
                Label featureBody = new()
                {
                    AutoSize = false,
                    Text = featureDescription,
                    Font = new Font("Segoe UI", 9F),
                    ForeColor = _secondaryTextColor,
                    Location = new Point(16, 45),
                    Width = 250,
                    Height = 54
                };
                feature.Controls.Add(featureHeading);
                feature.Controls.Add(featureBody);
                features.Controls.Add(feature);
            }

            placeholderLayout.Controls.Add(hero, 0, 0);
            placeholderLayout.Controls.Add(sectionTitle, 0, 1);
            placeholderLayout.Controls.Add(features, 0, 2);
            _pageBodyPanel.Controls.Add(placeholderLayout);
        }

        // Updates the heading above the page body.
        private void ChangePageHeading(
            string title,
            string description)
        {
            _pageTitleLabel.Text = title;
            _pageDescriptionLabel.Text = description;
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
                    "Weapon Production",
                    "Temperature: --\nFuel: --\nProduction: --",
                    deviceId: ForgeDeviceId
                ),
                0,
                0
            );

            roomCards.Controls.Add(
                CreateRoomStatusCard(
                    "Fia's Chamber",
                    "Recovery and Rest",
                    "Occupancy: --\nTemperature: --\nRecovery: --",
                    deviceId: ChamberDeviceId
                ),
                0,
                1
            );

            roomCards.Controls.Add(
                CreateRoomStatusCard(
                    "Gideon's Library",
                    "Intelligence and Archives",
                    "Storage: --\nIntegrity: --\nCorrupted: --",
                    deviceId: LibraryDeviceId
                ),
                0,
                2
            );

            roomCards.Controls.Add(
                CreateRoomStatusCard(
                    "Grand Hall",
                    "Security and Access",
                    "Occupancy: --\nThreat Level: --\nDoors: --",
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

            Label headings = new Label
            {
                Text = "Time              Source                   Type                    Message",
                ForeColor = _secondaryTextColor,
                Font = new Font(
                    "Segoe UI",
                    9F,
                    FontStyle.Bold
                ),
                AutoSize = true,
                Location = new Point(18, 52)
            };

            Label emptyMessage = new Label
            {
                AutoSize = true,
                Text = "No events have been recorded.",
                ForeColor = Color.Gray,
                Font = new Font(
                    "Segoe UI",
                    11F,
                    FontStyle.Italic
                )
            };

            outerPanel.Controls.Add(title);
            outerPanel.Controls.Add(headings);
            outerPanel.Controls.Add(emptyMessage);

            outerPanel.Resize += (_, _) =>
            {
                emptyMessage.Left =
                    (outerPanel.ClientSize.Width -
                     emptyMessage.Width) / 2;

                emptyMessage.Top =
                    (outerPanel.ClientSize.Height -
                     emptyMessage.Height) / 2;
            };

            return outerPanel;
        }

        // ========================================================
        // ALARMS PANEL
        // ========================================================

        private Panel CreateActiveAlarmsPanel()
        {
            Panel outerPanel = CreateDashboardSection();

            Label title = CreateSectionTitle("Active Alarms");

            Label emptyMessage = new Label
            {
                AutoSize = true,
                Text = "No active alarms.",
                ForeColor = Color.Gray,
                Font = new Font(
                    "Segoe UI",
                    11F,
                    FontStyle.Italic
                )
            };

            Button reportButton = new Button
            {
                Text = "Generate System Report",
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
            outerPanel.Controls.Add(emptyMessage);
            outerPanel.Controls.Add(reportButton);

            outerPanel.Resize += (_, _) =>
            {
                emptyMessage.Left =
                    (outerPanel.ClientSize.Width -
                     emptyMessage.Width) / 2;

                emptyMessage.Top =
                    (outerPanel.ClientSize.Height -
                     emptyMessage.Height) / 2;

                reportButton.Left = 18;

                reportButton.Top =
                    outerPanel.ClientSize.Height -
                    reportButton.Height -
                    14;
            };

            return outerPanel;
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
                        "Weapon production, temperature and fuel.",
                        "No Forge telemetry has arrived from the shared message bus yet.");
                    break;
                case ChamberDeviceId:
                    ShowRoomPage(
                        "Fia's Chamber",
                        ChamberDeviceId,
                        "Recovery, occupancy and environmental conditions.",
                        "Waiting for live Chamber telemetry from the shared message bus.");
                    break;
                case LibraryDeviceId:
                    ShowRoomPage(
                        "Gideon's Library",
                        LibraryDeviceId,
                        "Archive capacity, integrity and research activity.",
                        "No Library telemetry has arrived from the shared message bus yet.");
                    break;
                case GrandHallDeviceId:
                    ShowRoomPage(
                        "Grand Hall",
                        GrandHallDeviceId,
                        "Security, access, occupancy and emergency status.",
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

            ShowPhaseFourPlaceholder(
                "Event History",
                "Review telemetry, alarms and control actions.",
                "This space is reserved for durable event and alarm review. Nothing is being recorded or persisted in this phase.",
                ("Persistent event timeline", "Browse events and alarms after Phase 4 storage is implemented."),
                ("Search and filters", "Narrow future records by device, severity and time range."),
                ("Exportable reports", "Prepare a shareable history from persisted system activity.")
            );
        }

        private void SettingsButton_Click(
            object? sender,
            EventArgs e)
        {
            SelectNavigationButton((Button)sender!);

            ShowPhaseFourPlaceholder(
                "System",
                "Application configuration and operational preferences.",
                "System configuration is planned for Phase 4. No settings are currently being saved or changed here.",
                ("Device configuration", "Manage room identity, thresholds and connection details."),
                ("Operator preferences", "Configure dashboard appearance and display options."),
                ("Diagnostics", "Review application health and integration status.")
            );
        }


        // =========================================================
        // APPLICATION CLOSING
        // =========================================================

        private void DashboardForm_FormClosing(
            object? sender,
            FormClosingEventArgs e)
        {
            foreach (IDisposable subscription in _subscriptions)
            {
                subscription.Dispose();
            }

            _subscriptions.Clear();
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
            Dictionary<string, TelemetryTrendChart> TrendCharts);

        private sealed record RoomMapNodeControls(
            string DeviceId,
            Panel Node,
            Label StatusLabel,
            Panel StatusIndicator);

        private sealed record TelemetryTrendSample(
            DateTime Timestamp,
            decimal Value);

        private sealed class TelemetryTrendChart : Panel
        {
            private static readonly Color ChartLineColor =
                Color.FromArgb(78, 201, 190);

            private string _metricName;
            private string _unit;
            private TelemetryTrendSample[] _samples = Array.Empty<TelemetryTrendSample>();

            public TelemetryTrendChart(string metricName, string unit)
            {
                _metricName = metricName;
                _unit = unit;
                BackColor = Color.FromArgb(18, 39, 49);
                AccessibleRole = AccessibleRole.Chart;
                AccessibleName = $"{metricName} trend chart";
                AccessibleDescription = $"Recent {metricName} telemetry values plotted over time.";
                DoubleBuffered = true;
                ResizeRedraw = true;
            }

            public void UpdateSeries(
                string metricName,
                string unit,
                IReadOnlyList<TelemetryTrendSample> samples)
            {
                _metricName = metricName;
                _unit = unit;
                _samples = samples.ToArray();
                AccessibleName = $"{metricName} trend chart";
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                e.Graphics.SmoothingMode =
                    System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.Clear(BackColor);

                using Font titleFont = new("Segoe UI", 9F, FontStyle.Bold);
                using Font axisFont = new("Segoe UI", 7F);
                using Font valueFont = new("Segoe UI", 8F, FontStyle.Bold);
                using SolidBrush titleBrush = new(Color.FromArgb(202, 166, 101));
                using SolidBrush textBrush = new(Color.FromArgb(165, 180, 191));
                using SolidBrush lineBrush = new(ChartLineColor);
                using Pen gridPen = new(Color.FromArgb(47, 69, 78));
                using Pen linePen = new(ChartLineColor, 2F);

                e.Graphics.DrawString(
                    _metricName.ToUpperInvariant(),
                    titleFont,
                    titleBrush,
                    12,
                    10);

                if (_samples.Length > 0)
                {
                    string currentValue = $"{FormatValue(_samples[^1].Value)} {_unit}".Trim();
                    SizeF valueSize = e.Graphics.MeasureString(currentValue, valueFont);
                    e.Graphics.DrawString(
                        currentValue,
                        valueFont,
                        lineBrush,
                        Math.Max(12, ClientSize.Width - valueSize.Width - 12),
                        11);
                }

                Rectangle plot = new(
                    58,
                    42,
                    Math.Max(1, ClientSize.Width - 72),
                    Math.Max(1, ClientSize.Height - 78));
                decimal minimum = _samples.Length == 0 ? 0m : _samples.Min(sample => sample.Value);
                decimal maximum = _samples.Length == 0 ? 1m : _samples.Max(sample => sample.Value);
                if (minimum == maximum)
                {
                    decimal padding = Math.Max(1m, Math.Abs(minimum) * 0.05m);
                    minimum -= padding;
                    maximum += padding;
                }

                for (int step = 0; step <= 4; step++)
                {
                    float y = plot.Bottom - plot.Height * step / 4F;
                    e.Graphics.DrawLine(gridPen, plot.Left, y, plot.Right, y);
                    decimal axisValue = minimum + (maximum - minimum) * step / 4m;
                    string axisLabel = FormatValue(axisValue);
                    SizeF labelSize = e.Graphics.MeasureString(axisLabel, axisFont);
                    e.Graphics.DrawString(
                        axisLabel,
                        axisFont,
                        textBrush,
                        Math.Max(0, plot.Left - labelSize.Width - 6),
                        y - labelSize.Height / 2);
                }

                if (_samples.Length > 0)
                {
                    PointF[] points = new PointF[_samples.Length];
                    decimal range = maximum - minimum;
                    for (int index = 0; index < _samples.Length; index++)
                    {
                        float x = _samples.Length == 1
                            ? plot.Left + plot.Width / 2F
                            : plot.Left + plot.Width * index / (_samples.Length - 1F);
                        float y = plot.Bottom -
                            (float)((_samples[index].Value - minimum) / range) * plot.Height;
                        points[index] = new PointF(x, y);
                    }

                    if (points.Length > 1)
                    {
                        e.Graphics.DrawLines(linePen, points);
                    }

                    foreach (PointF point in points)
                    {
                        e.Graphics.FillEllipse(
                            lineBrush,
                            point.X - 2.5F,
                            point.Y - 2.5F,
                            5F,
                            5F);
                    }

                    string firstTime = _samples[0].Timestamp.ToLocalTime().ToString(
                        "HH:mm:ss",
                        CultureInfo.CurrentCulture);
                    string lastTime = _samples[^1].Timestamp.ToLocalTime().ToString(
                        "HH:mm:ss",
                        CultureInfo.CurrentCulture);
                    e.Graphics.DrawString(firstTime, axisFont, textBrush, plot.Left, plot.Bottom + 5);
                    SizeF lastTimeSize = e.Graphics.MeasureString(lastTime, axisFont);
                    e.Graphics.DrawString(
                        lastTime,
                        axisFont,
                        textBrush,
                        Math.Max(plot.Left, plot.Right - lastTimeSize.Width),
                        plot.Bottom + 5);
                }

                ControlPaint.DrawBorder(
                    e.Graphics,
                    ClientRectangle,
                    Color.FromArgb(61, 81, 89),
                    ButtonBorderStyle.Solid);
            }

            private static string FormatValue(decimal value) =>
                value.ToString("0.##", CultureInfo.CurrentCulture);
        }
    }
}

