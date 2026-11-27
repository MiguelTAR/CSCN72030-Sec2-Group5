using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Roundtable_Hold_SCADA_HMI
{
    public partial class DashboardForm : Form
    {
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


        // =========================================================
        // FORGE CARD REFERENCES
        // =========================================================

        // These allow the dashboard to update the Forge card later.

        private Label? _forgeStatusLabel;

        private Label? _forgeTelemetryLabel;

        private Panel? _forgeStatusIndicator;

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

            // Starts gray because no real room modules are connected.
            _overallStatusLabel = new Label
            {
                AutoSize = true,
                Text = "●  OFFLINE",
                ForeColor = Color.Gray,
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

            Button settingsButton =
                CreateNavigationButton(
                    "⚙   System Settings",
                    SettingsButton_Click
                );

            navigationPanel.Controls.Add(overviewButton);
            navigationPanel.Controls.Add(forgeButton);
            navigationPanel.Controls.Add(chamberButton);
            navigationPanel.Controls.Add(libraryButton);
            navigationPanel.Controls.Add(grandHallButton);
            navigationPanel.Controls.Add(eventHistoryButton);
            navigationPanel.Controls.Add(settingsButton);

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
            _pageBodyPanel.Controls.Clear();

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
                "Roundtable Hold Overview"
            );

            Label sectionDescription = new Label
            {
                AutoSize = true,
                Text = "All connected rooms return information to this central hub.",
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 9.5F),
                Location = new Point(18, 45)
            };

            // This is a placeholder for the future visual map.
            Panel mapPlaceholder = new Panel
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

            Label mapTitle = new Label
            {
                AutoSize = true,
                Text = "ROUNDTABLE HOLD",
                ForeColor = _goldColor,
                Font = new Font(
                    "Georgia",
                    19F,
                    FontStyle.Bold
                ),
                TextAlign = ContentAlignment.MiddleCenter
            };

            Label mapDescription = new Label
            {
                AutoSize = true,
                Text =
                    "Central Operations Hub\n\n" +
                    "Forge  •  Fia's Chamber\n" +
                    "Gideon's Library  •  Grand Hall",
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 12F),
                TextAlign = ContentAlignment.MiddleCenter
            };

            mapPlaceholder.Controls.Add(mapTitle);
            mapPlaceholder.Controls.Add(mapDescription);

            // Resize and centre the placeholder text.
            void PositionMapContent()
            {
                mapPlaceholder.Width =
                    outerPanel.ClientSize.Width - 36;

                mapPlaceholder.Height =
                    outerPanel.ClientSize.Height - 96;

                mapTitle.Left =
                    (mapPlaceholder.ClientSize.Width -
                     mapTitle.Width) / 2;

                mapTitle.Top =
                    (mapPlaceholder.ClientSize.Height -
                     mapTitle.Height -
                     mapDescription.Height - 25) / 2;

                mapDescription.Left =
                    (mapPlaceholder.ClientSize.Width -
                     mapDescription.Width) / 2;

                mapDescription.Top =
                    mapTitle.Bottom + 20;
            }

            outerPanel.Resize += (_, _) =>
            {
                PositionMapContent();
            };

            outerPanel.Controls.Add(sectionTitle);
            outerPanel.Controls.Add(sectionDescription);
            outerPanel.Controls.Add(mapPlaceholder);

            PositionMapContent();

            return outerPanel;
        }

        // =========================================================
        // TEMPORARY MODULE PAGE
        // =========================================================

        private void ShowTemporaryPage(
            string title,
            string description,
            string message)
        {
            ChangePageHeading(title, description);


            _pageBodyPanel.Controls.Clear();

            Label temporaryMessage = new Label
            {
                AutoSize = true,
                Text = message,
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 14F),
                TextAlign =
                    ContentAlignment.MiddleCenter
            };

            _pageBodyPanel.Controls.Add(temporaryMessage);

            void CentreMessage()
            {
                temporaryMessage.Left =
                    (_pageBodyPanel.ClientSize.Width -
                     temporaryMessage.Width) / 2;

                temporaryMessage.Top =
                    (_pageBodyPanel.ClientSize.Height -
                     temporaryMessage.Height) / 2;
            }

            _pageBodyPanel.Resize += (_, _) =>
            {
                CentreMessage();
            };

            CentreMessage();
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

            if (message.Telemetry.DeviceId ==
                "FORGE-001")
            {              
                UpdateForgeCard(
                    message.Telemetry
                );
            }
        }

        private void UpdateForgeCard(
    DeviceTelemetry telemetry)
        {
            if (_forgeStatusLabel != null)
            {
                _forgeStatusLabel.Text =
                    $"● {telemetry.Status}";
            }

            if (_forgeTelemetryLabel != null)
            {
                _forgeTelemetryLabel.Text =
                    telemetry.Summary;
            }

            if (_forgeStatusIndicator != null)
            {
                switch (telemetry.Status)
                {
                    case DeviceStatus.Normal:

                        _forgeStatusIndicator.BackColor =
                            Color.LimeGreen;

                        break;

                    case DeviceStatus.Warning:

                        _forgeStatusIndicator.BackColor =
                            Color.Gold;

                        break;

                    case DeviceStatus.Critical:

                        _forgeStatusIndicator.BackColor =
                            Color.Red;

                        break;

                    default:

                        _forgeStatusIndicator.BackColor =
                            Color.Gray;

                        break;
                }
            }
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
                    true
                ),
                0,
                0
            );

            roomCards.Controls.Add(
                CreateRoomStatusCard(
                    "Fia's Chamber",
                    "Recovery and Rest",
                    "Occupancy: --\nTemperature: --\nRecovery: --"
                ),
                0,
                1
            );

            roomCards.Controls.Add(
                CreateRoomStatusCard(
                    "Gideon's Library",
                    "Intelligence and Archives",
                    "Storage: --\nIntegrity: --\nCorrupted: --"
                ),
                0,
                2
            );

            roomCards.Controls.Add(
                CreateRoomStatusCard(
                    "Grand Hall",
                    "Security and Access",
                    "Occupancy: --\nThreat Level: --\nDoors: --"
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
      bool isForgeCard = false)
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

            // ADDED
            if (isForgeCard)
            {
                _forgeStatusIndicator =
                    statusIndicator;
            }


            Label nameLabel = new Label
            {
                AutoSize = true,
                Text = roomName,
                ForeColor = _primaryTextColor,
                Font = new Font(
                    "Segoe UI",
                    11F,
                    FontStyle.Bold
                ),
                Location = new Point(18, 12)
            };

            Label purposeLabel = new Label
            {
                AutoSize = true,
                Text = roomPurpose,
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 8.5F),
                Location = new Point(19, 38)
            };

            Label statusLabel = new Label
            {
                AutoSize = true,
                Text = "●  OFFLINE",
                ForeColor = Color.Gray,
                Font = new Font(
                    "Segoe UI",
                    9F,
                    FontStyle.Bold
                ),
                Location = new Point(18, 61)
            };

            if (isForgeCard)
            {
                _forgeStatusLabel =
                    statusLabel;
            }


            Label telemetryLabel = new Label
            {
                AutoSize = true,
                Text = telemetryText,
                ForeColor = _secondaryTextColor,
                Font = new Font("Segoe UI", 8.5F),
                TextAlign = ContentAlignment.MiddleLeft,
                Anchor =
                    AnchorStyles.Top |
                    AnchorStyles.Right
            };

            if (isForgeCard)
            {
                _forgeTelemetryLabel =
                    telemetryLabel;
            }

            card.Controls.Add(statusIndicator);
            card.Controls.Add(nameLabel);
            card.Controls.Add(purposeLabel);
            card.Controls.Add(statusLabel);
            card.Controls.Add(telemetryLabel);

            // Keep telemetry aligned to the right side.
            card.Resize += (_, _) =>
            {
                telemetryLabel.Left =
                    card.ClientSize.Width -
                    telemetryLabel.Width -
                    18;

                telemetryLabel.Top =
                    (card.ClientSize.Height -
                     telemetryLabel.Height) / 2;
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
            ShowOverviewPage();
        }

        private void ForgeButton_Click(
            object? sender,
            EventArgs e)
        {
            SelectNavigationButton((Button)sender!);

            ShowTemporaryPage(
                "Forge System",
                "Weapon production, temperature and fuel.",
                "The Forge monitoring and control page " +
                "will be developed here."
            );
        }

        private void ChamberButton_Click(
            object? sender,
            EventArgs e)
        {
            SelectNavigationButton((Button)sender!);

            ShowTemporaryPage(
                "Fia's Chamber",
                "Recovery, occupancy and environmental conditions.",
                "The Fia's Chamber monitoring and control page " +
                "will be developed here."
            );
        }

        private void LibraryButton_Click(
            object? sender,
            EventArgs e)
        {
            SelectNavigationButton((Button)sender!);

            ShowTemporaryPage(
                "Gideon's Library",
                "Archive capacity, integrity and research activity.",
                "The Library monitoring and control page " +
                "will be developed here."
            );
        }

        private void GrandHallButton_Click(
            object? sender,
            EventArgs e)
        {
            SelectNavigationButton((Button)sender!);

            ShowTemporaryPage(
                "Grand Hall",
                "Security, access, occupancy and emergency status.",
                "The Grand Hall monitoring and control page " +
                "will be developed here."
            );
        }

        private void EventHistoryButton_Click(
            object? sender,
            EventArgs e)
        {
            SelectNavigationButton((Button)sender!);

            ShowTemporaryPage(
                "Event History",
                "Review telemetry, alarms and control actions.",
                "SQLite event history will be displayed here."
            );
        }

        private void SettingsButton_Click(
            object? sender,
            EventArgs e)
        {
            SelectNavigationButton((Button)sender!);

            ShowTemporaryPage(
                "System Settings",
                "Configure dashboard and monitoring preferences.",
                "Application settings will be displayed here."
            );
        }


        // =========================================================
        // APPLICATION CLOSING
        // =========================================================

        private void DashboardForm_FormClosing(
            object? sender,
            FormClosingEventArgs e)
        {
            /*
             * Later this will:
             *
             * 1. Stop the telemetry refresh timer.
             * 2. Stop every room module.
             * 3. Close database resources.
             * 4. Save dashboard settings.
             */
        }
    }
}

