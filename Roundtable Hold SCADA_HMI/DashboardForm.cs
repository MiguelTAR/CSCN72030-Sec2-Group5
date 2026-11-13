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
        // FORM CONSTRUCTOR
        // =========================================================

        public DashboardForm()
        {
            // Loads the generated Windows Forms setup.
            InitializeComponent();

            // Configures the main application window.
            ConfigureWindow();

            // Creates the header, sidebar, and content area.
            BuildDashboardLayout();

            // Opens the overview page first.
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

