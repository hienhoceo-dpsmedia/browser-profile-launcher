using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OpenProfileLauncher
{
    internal sealed class MainForm : Form
    {
        private const int EM_SETCUEBANNER = 0x1501;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private readonly string[] _browsers;
        private readonly string _protectedFile;
        private readonly AppSettings _settings;
        private readonly float _dpiScale;

        private readonly Label _titleLabel;
        private readonly Label _countLabel;
        private readonly Button _langBtn;
        private readonly Panel _searchBorder;
        private readonly TextBox _searchBox;
        private readonly Button _clearBtn;
        private readonly FlowLayoutPanel _filterBar;
        private readonly SmoothListView _listView;
        private readonly ColumnHeader _colBrowser;
        private readonly ColumnHeader _colFolder;
        private readonly ColumnHeader _colName;
        private readonly ColumnHeader _colEmail;
        private readonly ColumnHeader _colGuard;
        private readonly Label _detailTitle;
        private readonly Label _detailSub;
        private readonly Button _openBtn;
        private readonly Button _copyBtn;
        private readonly Button _reloadBtn;
        private readonly Button _newChromeBtn;
        private readonly Button _newBrowserPickerBtn;
        private readonly CheckBox _closeAfterOpen;
        private readonly Label _statusBar;

        private readonly ContextMenuStrip _createMenu;
        private readonly ToolStripMenuItem _miCreateHeader;
        private readonly Dictionary<string, ToolStripMenuItem> _createBrowserItems = new Dictionary<string, ToolStripMenuItem>(StringComparer.OrdinalIgnoreCase);

        private readonly ContextMenuStrip _rowMenu;
        private readonly ToolStripMenuItem _miOpen;
        private readonly ToolStripMenuItem _miOpenKeep;
        private readonly ToolStripMenuItem _miPin;
        private readonly ToolStripMenuItem _miCopyEmail;
        private readonly ToolStripMenuItem _miCopyAllEmails;
        private readonly ToolStripMenuItem _miCopyCmd;
        private readonly ToolStripMenuItem _miOpenFolder;

        private readonly Dictionary<string, Button> _filterButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Timer _filterDebounce;

        private readonly bool _benchMode;
        private readonly Stopwatch _appTimer;

        private readonly Font _rowFont;
        private readonly Font _rowBoldFont;
        private readonly Font _headerFont;
        private readonly Font _badgeFont;

        private List<ProfileRecord> _allProfiles = new List<ProfileRecord>();
        private List<ProfileRecord> _filteredProfiles = new List<ProfileRecord>();
        private string _browserFilter = "all";
        private double _scanSeconds;
        private bool _isLoading;
        private bool _searchFocused;
        private readonly Dictionary<string, int> _nextProfileReserved = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private int _sortColumn = -1;
        private bool _sortAscending = true;

        public MainForm(string[] browsers, string protectedFile, string initialQuery, bool benchMode, Stopwatch appTimer)
        {
            _browsers = browsers;
            _protectedFile = protectedFile;
            _benchMode = benchMode;
            _appTimer = appTimer ?? Stopwatch.StartNew();
            _settings = AppSettings.Load();

            _dpiScale = 1.0f;
            using (Graphics g = CreateGraphics())
            {
                if (g.DpiX > 96f) _dpiScale = g.DpiX / 96f;
            }

            _rowFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            _rowBoldFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            _headerFont = new Font("Segoe UI", 9f, FontStyle.Bold);
            _badgeFont = new Font("Segoe UI", 8f, FontStyle.Bold);

            StartPosition = FormStartPosition.Manual;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            BackColor = Color.FromArgb(244, 246, 249);
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(_settings.WindowWidth, _settings.WindowHeight);
            MinimumSize = new Size(860, 500);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }

            Rectangle screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            int clampedW = Math.Min(Width, screen.Width - 40);
            int clampedH = Math.Min(Height, screen.Height - 40);
            Size = new Size(Math.Max(MinimumSize.Width, clampedW), Math.Max(MinimumSize.Height, clampedH));
            Location = new Point(
                screen.Left + Math.Max(0, (screen.Width - Width) / 2),
                screen.Top + Math.Max(0, (screen.Height - Height) / 3)
            );

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 12, 16, 10),
                ColumnCount = 1,
                RowCount = 6,
                BackColor = Color.FromArgb(244, 246, 249),
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // header
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // search bar
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // filter chips
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));  // listview
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // detail card
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // action buttons + status

            // Row 0: Header
            var headerPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(0),
            };
            headerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            headerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            headerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            headerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _titleLabel = new Label
            {
                UseMnemonic = false,
                Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 23, 42),
                AutoSize = true,
                Anchor = AnchorStyles.Left,
            };
            _countLabel = new Label
            {
                UseMnemonic = false,
                Font = new Font("Segoe UI", 9f),
                ForeColor = Color.FromArgb(100, 116, 139),
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0, 4, 10, 0),
            };
            _langBtn = new Button
            {
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                BackColor = Color.White,
                ForeColor = Color.FromArgb(51, 65, 85),
                FlatStyle = FlatStyle.Flat,
                AutoSize = true,
                Padding = new Padding(6, 2, 6, 2),
                Margin = new Padding(0),
                Anchor = AnchorStyles.Right,
                Cursor = Cursors.Hand,
                TabStop = false,
            };
            _langBtn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            ApplyHover(_langBtn, Color.White, Color.FromArgb(241, 245, 249));

            headerPanel.Controls.Add(_titleLabel, 0, 0);
            headerPanel.Controls.Add(_countLabel, 1, 0);
            headerPanel.Controls.Add(_langBtn, 2, 0);
            root.Controls.Add(headerPanel, 0, 0);

            // Row 1: Search bar with vector magnifier + dynamic focus ring
            _searchBorder = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Padding = new Padding(8, 6, 4, 6),
                Margin = new Padding(0, 0, 0, 8),
                Height = (int)(40 * _dpiScale),
            };
            _searchBorder.Paint += (s, e) =>
            {
                Color borderColor = _searchFocused ? Color.FromArgb(37, 99, 235) : Color.FromArgb(203, 213, 225);
                using (var pen = new Pen(borderColor, _searchFocused ? 2f : 1f))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, _searchBorder.Width - 1, _searchBorder.Height - 1);
                }
            };
            _searchBorder.Resize += (s, e) => _searchBorder.Invalidate();

            var searchIcon = new Panel
            {
                Dock = DockStyle.Left,
                Width = (int)(24 * _dpiScale),
                BackColor = Color.White,
                Margin = new Padding(0),
            };
            searchIcon.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int cy = searchIcon.Height / 2;
                int r = (int)(5.5f * _dpiScale);
                int cx = (int)(9 * _dpiScale);
                Color iconColor = _searchFocused ? Color.FromArgb(37, 99, 235) : Color.FromArgb(148, 163, 184);
                using (var pen = new Pen(iconColor, 1.8f * _dpiScale))
                {
                    e.Graphics.DrawEllipse(pen, cx - r, cy - r - 1, r * 2, r * 2);
                    e.Graphics.DrawLine(pen, cx + r - 1, cy + r - 2, cx + r + (int)(4.5f * _dpiScale), cy + r + (int)(3.5f * _dpiScale));
                }
            };

            _searchBox = new TextBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 11f),
                ForeColor = Color.FromArgb(15, 23, 42),
                BackColor = Color.White,
                Text = initialQuery ?? "",
            };
            _searchBox.Enter += (s, e) =>
            {
                _searchFocused = true;
                _searchBorder.Invalidate();
                searchIcon.Invalidate();
            };
            _searchBox.Leave += (s, e) =>
            {
                _searchFocused = false;
                _searchBorder.Invalidate();
                searchIcon.Invalidate();
            };
            _searchBox.HandleCreated += (s, e) => UpdateCueBanner();

            _clearBtn = new Button
            {
                Text = "✕",
                Dock = DockStyle.Right,
                Width = (int)(28 * _dpiScale),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(100, 116, 139),
                Cursor = Cursors.Hand,
                TabStop = false,
                Visible = !string.IsNullOrEmpty(_searchBox.Text),
            };
            _clearBtn.FlatAppearance.BorderSize = 0;
            ApplyHover(_clearBtn, Color.White, Color.FromArgb(241, 245, 249));
            _clearBtn.Click += (s, e) => ClearQuery();

            _searchBorder.Controls.Add(_searchBox);
            _searchBorder.Controls.Add(_clearBtn);
            _searchBorder.Controls.Add(searchIcon);
            root.Controls.Add(_searchBorder, 0, 1);

            // Row 2: Filter chips
            _filterBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Margin = new Padding(0, 0, 0, 8),
            };
            root.Controls.Add(_filterBar, 0, 2);

            // Row 3: Owner-drawn spacious ListView
            var listFrame = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(1),
                BackColor = Color.FromArgb(203, 213, 225),
                Margin = new Padding(0, 0, 0, 8),
            };
            var rowHeightImages = new ImageList
            {
                ImageSize = new Size(1, (int)(30 * _dpiScale)),
            };
            _listView = new SmoothListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false,
                GridLines = false,
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(15, 23, 42),
                Font = _rowFont,
                OwnerDraw = true,
                SmallImageList = rowHeightImages,
            };
            _colBrowser = new ColumnHeader { Width = (int)(102 * _dpiScale) };
            _colFolder = new ColumnHeader { Width = (int)(124 * _dpiScale) };
            _colName = new ColumnHeader { Width = (int)(200 * _dpiScale) };
            _colEmail = new ColumnHeader { Width = (int)(440 * _dpiScale) };
            _colGuard = new ColumnHeader { Width = (int)(76 * _dpiScale), TextAlign = HorizontalAlignment.Center };
            _listView.Columns.AddRange(new[] { _colBrowser, _colFolder, _colName, _colEmail, _colGuard });
            listFrame.Controls.Add(_listView);
            root.Controls.Add(listFrame, 0, 3);

            // Context menu on profile rows
            _rowMenu = new ContextMenuStrip { Font = new Font("Segoe UI", 9f) };
            _miOpen = new ToolStripMenuItem();
            _miOpenKeep = new ToolStripMenuItem();
            _miPin = new ToolStripMenuItem();
            _miCopyEmail = new ToolStripMenuItem();
            _miCopyAllEmails = new ToolStripMenuItem();
            _miCopyCmd = new ToolStripMenuItem();
            _miOpenFolder = new ToolStripMenuItem();
            _rowMenu.Items.AddRange(new ToolStripItem[]
            {
                _miOpen,
                _miOpenKeep,
                _miPin,
                new ToolStripSeparator(),
                _miCopyEmail,
                _miCopyAllEmails,
                _miCopyCmd,
                new ToolStripSeparator(),
                _miOpenFolder,
            });
            _listView.ContextMenuStrip = _rowMenu;

            // Row 4: Detail card
            var detailCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Padding = new Padding(12, 8, 12, 8),
                Margin = new Padding(0, 0, 0, 8),
                AutoSize = true,
            };
            detailCard.Paint += (s, e) =>
            {
                using (var pen = new Pen(Color.FromArgb(203, 213, 225)))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, detailCard.Width - 1, detailCard.Height - 1);
                }
            };
            detailCard.Resize += (s, e) => detailCard.Invalidate();

            var detailStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0),
            };
            detailStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _detailTitle = new Label
            {
                UseMnemonic = false,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 23, 42),
                AutoSize = true,
                Dock = DockStyle.Fill,
            };
            _detailSub = new Label
            {
                UseMnemonic = false,
                Font = new Font("Segoe UI", 9f),
                ForeColor = Color.FromArgb(71, 85, 105),
                AutoSize = true,
                MaximumSize = new Size(1000, 0),
                Padding = new Padding(0, 3, 0, 0),
                Dock = DockStyle.Fill,
            };
            detailStack.Controls.Add(_detailTitle, 0, 0);
            detailStack.Controls.Add(_detailSub, 0, 1);
            detailCard.Controls.Add(detailStack);
            root.Controls.Add(detailCard, 0, 4);

            // Row 5: Action buttons + status bar
            var footer = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0),
                Padding = new Padding(0),
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var actionRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 6,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0),
            };
            actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actionRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _openBtn = new Button
            {
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                AutoSize = true,
                MinimumSize = new Size(0, (int)(32 * _dpiScale)),
                Padding = new Padding(10, 4, 10, 4),
                Margin = new Padding(0, 0, 6, 0),
                Anchor = AnchorStyles.Left,
                Cursor = Cursors.Hand,
                Enabled = false,
            };
            _openBtn.FlatAppearance.BorderSize = 0;
            ApplyHover(_openBtn, Color.FromArgb(37, 99, 235), Color.FromArgb(29, 78, 216));

            _copyBtn = new Button
            {
                Font = new Font("Segoe UI", 9f),
                BackColor = Color.White,
                ForeColor = Color.FromArgb(30, 41, 59),
                FlatStyle = FlatStyle.Flat,
                AutoSize = true,
                MinimumSize = new Size(0, (int)(32 * _dpiScale)),
                Padding = new Padding(9, 4, 9, 4),
                Margin = new Padding(0, 0, 6, 0),
                Anchor = AnchorStyles.Left,
                Cursor = Cursors.Hand,
                Enabled = false,
            };
            _copyBtn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            ApplyHover(_copyBtn, Color.White, Color.FromArgb(241, 245, 249));

            _reloadBtn = new Button
            {
                Font = new Font("Segoe UI", 9f),
                BackColor = Color.White,
                ForeColor = Color.FromArgb(30, 41, 59),
                FlatStyle = FlatStyle.Flat,
                AutoSize = true,
                MinimumSize = new Size(0, (int)(32 * _dpiScale)),
                Padding = new Padding(9, 4, 9, 4),
                Margin = new Padding(0, 0, 6, 0),
                Anchor = AnchorStyles.Left,
                Cursor = Cursors.Hand,
            };
            _reloadBtn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            ApplyHover(_reloadBtn, Color.White, Color.FromArgb(241, 245, 249));

            _newChromeBtn = new Button
            {
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                BackColor = Color.FromArgb(236, 253, 245),
                ForeColor = Color.FromArgb(6, 95, 70),
                FlatStyle = FlatStyle.Flat,
                AutoSize = true,
                MinimumSize = new Size(0, (int)(32 * _dpiScale)),
                Padding = new Padding(10, 4, 10, 4),
                Margin = new Padding(0),
                Anchor = AnchorStyles.Left,
                Cursor = Cursors.Hand,
            };
            _newChromeBtn.FlatAppearance.BorderColor = Color.FromArgb(16, 185, 129);
            ApplyHover(_newChromeBtn, Color.FromArgb(236, 253, 245), Color.FromArgb(209, 250, 229));

            _newBrowserPickerBtn = new Button
            {
                Text = "▾",
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                BackColor = Color.FromArgb(236, 253, 245),
                ForeColor = Color.FromArgb(6, 95, 70),
                FlatStyle = FlatStyle.Flat,
                AutoSize = true,
                MinimumSize = new Size((int)(26 * _dpiScale), (int)(32 * _dpiScale)),
                Padding = new Padding(4, 4, 4, 4),
                Margin = new Padding(0),
                Anchor = AnchorStyles.Left,
                Cursor = Cursors.Hand,
                TabStop = false,
            };
            _newBrowserPickerBtn.FlatAppearance.BorderColor = Color.FromArgb(16, 185, 129);
            ApplyHover(_newBrowserPickerBtn, Color.FromArgb(236, 253, 245), Color.FromArgb(209, 250, 229));

            var createSplit = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0),
                Anchor = AnchorStyles.Left,
            };
            createSplit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            createSplit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            createSplit.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            createSplit.Controls.Add(_newChromeBtn, 0, 0);
            createSplit.Controls.Add(_newBrowserPickerBtn, 1, 0);

            _createMenu = new ContextMenuStrip { Font = new Font("Segoe UI", 9f) };
            _miCreateHeader = new ToolStripMenuItem { Enabled = false };
            _createMenu.Items.Add(_miCreateHeader);
            _createMenu.Items.Add(new ToolStripSeparator());

            var createChoices = new[]
            {
                new KeyValuePair<string, string>("edge", "Microsoft Edge"),
                new KeyValuePair<string, string>("chrome", "Google Chrome"),
                new KeyValuePair<string, string>("brave", "Brave Browser"),
                new KeyValuePair<string, string>("vivaldi", "Vivaldi"),
            };
            for (int i = 0; i < createChoices.Length; i++)
            {
                string key = createChoices[i].Key;
                string label = createChoices[i].Value;
                var item = new ToolStripMenuItem(label) { CheckOnClick = false };
                item.Click += (s, e) => SetQuickCreateBrowser(key);
                _createBrowserItems[key] = item;
                _createMenu.Items.Add(item);
            }
            _createMenu.Opening += (s, e) =>
            {
                foreach (KeyValuePair<string, ToolStripMenuItem> pair in _createBrowserItems)
                {
                    pair.Value.Checked = string.Equals(pair.Key, _settings.QuickCreateBrowser, StringComparison.OrdinalIgnoreCase);
                }
            };
            _newChromeBtn.ContextMenuStrip = _createMenu;
            _newBrowserPickerBtn.Click += (s, e) => _createMenu.Show(_newBrowserPickerBtn, new Point(0, _newBrowserPickerBtn.Height));

            _closeAfterOpen = new CheckBox
            {
                Font = new Font("Segoe UI", 9f),
                ForeColor = Color.FromArgb(51, 65, 85),
                AutoSize = true,
                Checked = _settings.CloseAfterOpen,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(10, 0, 0, 0),
            };

            actionRow.Controls.Add(_openBtn, 0, 0);
            actionRow.Controls.Add(_copyBtn, 1, 0);
            actionRow.Controls.Add(_reloadBtn, 2, 0);
            actionRow.Controls.Add(createSplit, 3, 0);
            actionRow.Controls.Add(_closeAfterOpen, 5, 0);

            _statusBar = new Label
            {
                UseMnemonic = false,
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Color.FromArgb(100, 116, 139),
                AutoSize = true,
                Padding = new Padding(0, 5, 0, 0),
                Dock = DockStyle.Fill,
            };

            footer.Controls.Add(actionRow, 0, 0);
            footer.Controls.Add(_statusBar, 0, 1);
            root.Controls.Add(footer, 0, 5);
            Controls.Add(root);

            _filterDebounce = new Timer { Interval = 25 };
            _filterDebounce.Tick += (s, e) =>
            {
                _filterDebounce.Stop();
                ApplyFilter();
            };

            ApplyLanguage();
            WireEvents(detailCard);
        }

        private string T(string vi, string en)
        {
            return UiText.T(_settings.Language, vi, en);
        }

        private static void ApplyHover(Button btn, Color normalBg, Color hoverBg)
        {
            btn.MouseEnter += (s, e) => { if (btn.Enabled) btn.BackColor = hoverBg; };
            btn.MouseLeave += (s, e) => { btn.BackColor = normalBg; };
        }

        private static Color GetBrowserColor(string browser)
        {
            if (string.Equals(browser, "chrome", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(37, 99, 235);
            if (string.Equals(browser, "edge", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(13, 148, 136);
            if (string.Equals(browser, "brave", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(234, 88, 12);
            if (string.Equals(browser, "vivaldi", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(220, 38, 38);
            if (string.Equals(browser, "arc", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(79, 70, 229);
            if (string.Equals(browser, "firefox", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(217, 119, 6);
            return Color.FromArgb(100, 116, 139);
        }

        private void UpdateCueBanner()
        {
            if (!_searchBox.IsHandleCreated) return;
            string hint = T(
                "Tìm theo email (chính/phụ), tên hiển thị, thư mục hoặc trình duyệt...",
                "Search by email (primary/secondary), display name, folder, or browser..."
            );
            try
            {
                SendMessage(_searchBox.Handle, EM_SETCUEBANNER, (IntPtr)1, hint);
            }
            catch
            {
            }
        }

        private string GetTargetCreateBrowser()
        {
            return string.IsNullOrEmpty(_settings.QuickCreateBrowser) ? "chrome" : _settings.QuickCreateBrowser;
        }

        private string GetBrowserShortDisplay(string browserKey)
        {
            if (string.Equals(browserKey, "edge", StringComparison.OrdinalIgnoreCase)) return "Edge";
            if (string.Equals(browserKey, "brave", StringComparison.OrdinalIgnoreCase)) return "Brave";
            if (string.Equals(browserKey, "vivaldi", StringComparison.OrdinalIgnoreCase)) return "Vivaldi";
            return "Chrome";
        }

        private void SetQuickCreateBrowser(string browserKey)
        {
            _settings.QuickCreateBrowser = browserKey;
            if (!_benchMode) _settings.Save();
            UpdateCreateButtonText();
            string shortName = GetBrowserShortDisplay(browserKey);
            _statusBar.Text = string.Format(
                T("Đã chọn mặc định cho nút + và Ctrl+Click Taskbar: {0}.", "Default set for + button & Ctrl+Click Taskbar: {0}."),
                shortName
            );
            _searchBox.Focus();
        }

        private void UpdateCreateButtonText()
        {
            string shortName = GetBrowserShortDisplay(GetTargetCreateBrowser());
            _newChromeBtn.Text = string.Format(T("+ Tạo {0} mới (Ctrl+N)", "+ New {0} (Ctrl+N)"), shortName);
        }

        private void ApplyLanguage()
        {
            Text = T("Mở Nhanh Profile Trình Duyệt", "Browser Profile Launcher");
            _titleLabel.Text = T("Tìm & Mở Profile Trình Duyệt", "Browser Profile Launcher");
            _langBtn.Text = UiText.IsEn(_settings.Language) ? "VI" : "EN";

            _colBrowser.Text = T("Trình duyệt", "Browser");
            _colFolder.Text = T("Thư mục", "Folder");
            _colName.Text = T("Tên hiển thị", "Display Name");
            _colEmail.Text = T("Email (chính & mail phụ đã đăng nhập)", "Emails (primary & secondary)");
            _colGuard.Text = T("Bảo vệ", "Guard");

            _openBtn.Text = T("Mở Profile (Enter)", "Open Profile (Enter)");
            _copyBtn.Text = T("Copy Email", "Copy Email");
            _reloadBtn.Text = T("Tải lại (F5)", "Reload (F5)");
            _miCreateHeader.Text = T("Trình duyệt tạo nhanh (nút + & Ctrl+Click Taskbar):", "Quick-create browser (+ button & Ctrl+Click Taskbar):");
            UpdateCreateButtonText();
            _closeAfterOpen.Text = T("Tự đóng sau khi mở", "Close after open");
            _statusBar.Text = T(
                "Enter: Mở ngay  •  Shift+Enter: Mở & giữ  •  Ctrl+P: Ghim ★  •  Ctrl+N: Tạo nhanh (bấm ▾ để đổi trình duyệt)  •  Ctrl+Click Taskbar: Tạo nhanh",
                "Enter: Open  •  Shift+Enter: Open & keep  •  Ctrl+P: Pin ★  •  Ctrl+N: Quick create (click ▾ to choose)  •  Ctrl+Click Taskbar: Quick create"
            );

            _miOpen.Text = T("Mở Profile (Enter)", "Open Profile (Enter)");
            _miOpenKeep.Text = T("Mở & Giữ cửa sổ (Shift+Enter)", "Open & Keep Window (Shift+Enter)");
            _miCopyEmail.Text = T("Copy Email chính (Ctrl+C)", "Copy Primary Email (Ctrl+C)");
            _miCopyAllEmails.Text = T("Copy Tất cả Email", "Copy All Emails");
            _miCopyCmd.Text = T("Copy Lệnh mở trình duyệt", "Copy Launch Command");
            _miOpenFolder.Text = T("Mở thư mục profile trong Explorer", "Open Profile Folder in Explorer");

            UpdateCueBanner();
            if (_allProfiles.Count > 0)
            {
                RebuildFilterChips();
                ApplyFilter();
            }
            else
            {
                _countLabel.Text = T("Đang tải danh sách profile...", "Loading profiles...");
                _detailTitle.Text = T("Đang quét danh sách profile...", "Scanning browser profiles...");
                _detailSub.Text = T("Bạn có thể gõ sẵn từ khóa tìm kiếm ngay lập tức.", "You can start typing your search query immediately.");
            }
            _listView.Invalidate();
        }

        private void WireEvents(Panel detailCard)
        {
            Shown += (s, e) =>
            {
                if (_benchMode)
                {
                    Console.WriteLine("GUI shown: {0:0} ms", _appTimer.Elapsed.TotalMilliseconds);
                }
                _searchBox.Focus();
                ReloadProfilesAsync();
            };

            FormClosing += (s, e) =>
            {
                if (!_benchMode)
                {
                    if (WindowState == FormWindowState.Normal)
                    {
                        _settings.WindowWidth = Width;
                        _settings.WindowHeight = Height;
                    }
                    _settings.CloseAfterOpen = _closeAfterOpen.Checked;
                    _settings.Save();
                }
            };

            SizeChanged += (s, e) =>
            {
                AdjustColumns();
                _detailSub.MaximumSize = new Size(Math.Max(300, detailCard.ClientSize.Width - 24), 0);
            };

            _langBtn.Click += (s, e) =>
            {
                _settings.Language = UiText.IsEn(_settings.Language) ? "vi" : "en";
                if (!_benchMode) _settings.Save();
                ApplyLanguage();
                _searchBox.Focus();
            };

            _closeAfterOpen.CheckedChanged += (s, e) =>
            {
                _settings.CloseAfterOpen = _closeAfterOpen.Checked;
                if (!_benchMode) _settings.Save();
            };

            _searchBox.TextChanged += (s, e) =>
            {
                _clearBtn.Visible = !string.IsNullOrEmpty(_searchBox.Text);
                _filterDebounce.Stop();
                _filterDebounce.Start();
            };

            _searchBox.KeyDown += OnSearchKeyDown;
            _listView.SelectedIndexChanged += (s, e) => UpdateDetailPanel();
            _listView.DoubleClick += (s, e) => OpenSelected(false);
            _listView.ColumnClick += OnColumnClick;
            _listView.DrawColumnHeader += OnDrawColumnHeader;
            _listView.DrawItem += (s, e) => { };
            _listView.DrawSubItem += OnDrawSubItem;
            _listView.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    OpenSelected(e.Shift);
                }
            };

            _rowMenu.Opening += (s, e) =>
            {
                ProfileRecord rec = GetSelectedRecord();
                if (rec == null)
                {
                    e.Cancel = true;
                    return;
                }
                bool isPinned = _settings.Pinned.Contains(rec.UniqueKey);
                _miPin.Text = isPinned
                    ? T("Bỏ ghim khỏi đầu danh sách (Ctrl+P)", "Unpin from Top (Ctrl+P)")
                    : T("Ghim lên đầu danh sách ★ (Ctrl+P)", "Pin to Top ★ (Ctrl+P)");
                _miCopyEmail.Enabled = rec.Emails.Count > 0;
                _miCopyAllEmails.Enabled = rec.Emails.Count > 1;
                _miOpenFolder.Enabled = !string.IsNullOrEmpty(rec.ProfileDir) && Directory.Exists(rec.ProfileDir);
            };

            _miOpen.Click += (s, e) => OpenSelected(false);
            _miOpenKeep.Click += (s, e) => OpenSelected(true);
            _miPin.Click += (s, e) => TogglePinSelected();
            _miCopyEmail.Click += (s, e) => CopySelectedEmail(false);
            _miCopyAllEmails.Click += (s, e) => CopySelectedEmail(true);
            _miCopyCmd.Click += (s, e) => CopySelectedCommand();
            _miOpenFolder.Click += (s, e) => OpenSelectedFolder();

            _openBtn.Click += (s, e) => OpenSelected((ModifierKeys & Keys.Shift) == Keys.Shift);
            _copyBtn.Click += (s, e) => CopySelectedEmail(false);
            _reloadBtn.Click += (s, e) => ReloadProfilesAsync();
            _newChromeBtn.Click += (s, e) => CreateNewBrowserProfile(GetTargetCreateBrowser(), (ModifierKeys & Keys.Shift) == Keys.Shift);

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.F5)
                {
                    e.SuppressKeyPress = true;
                    ReloadProfilesAsync();
                }
                else if (e.Control && e.KeyCode == Keys.N)
                {
                    e.SuppressKeyPress = true;
                    CreateNewBrowserProfile(GetTargetCreateBrowser(), e.Shift);
                }
                else if (e.Control && e.KeyCode == Keys.P)
                {
                    e.SuppressKeyPress = true;
                    TogglePinSelected();
                }
                else if (e.Control && (e.KeyCode == Keys.F || e.KeyCode == Keys.L))
                {
                    e.SuppressKeyPress = true;
                    _searchBox.Focus();
                    _searchBox.SelectAll();
                }
                else if (e.Control && e.KeyCode == Keys.C)
                {
                    if (ActiveControl == _searchBox && _searchBox.SelectionLength > 0) return;
                    e.SuppressKeyPress = true;
                    CopySelectedEmail(false);
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    if (!string.IsNullOrWhiteSpace(_searchBox.Text)) ClearQuery();
                    else Close();
                }
            };
        }

        private void OnDrawColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (var bg = new SolidBrush(Color.FromArgb(241, 245, 249)))
            {
                e.Graphics.FillRectangle(bg, e.Bounds);
            }
            using (var border = new Pen(Color.FromArgb(226, 232, 240)))
            {
                e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                e.Graphics.DrawLine(border, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 5);
            }

            string caption = e.Header.Text;
            if (_sortColumn == e.ColumnIndex)
            {
                caption += _sortAscending ? " ▲" : " ▼";
            }

            Rectangle textRect = new Rectangle(e.Bounds.Left + 8, e.Bounds.Top, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height);
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (e.Header.TextAlign == HorizontalAlignment.Center) flags |= TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(e.Graphics, caption, _headerFont, textRect, Color.FromArgb(51, 65, 85), flags);
        }

        private void OnDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            ProfileRecord rec = e.Item.Tag as ProfileRecord;
            bool selected = e.Item.Selected;
            bool alt = (e.ItemIndex % 2 == 1);

            Color bgColor = selected
                ? Color.FromArgb(239, 246, 255)
                : (alt ? Color.FromArgb(248, 250, 252) : Color.White);

            using (var bg = new SolidBrush(bgColor))
            {
                e.Graphics.FillRectangle(bg, e.Bounds);
            }

            using (var hairline = new Pen(Color.FromArgb(241, 245, 249)))
            {
                e.Graphics.DrawLine(hairline, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            }

            if (selected && e.ColumnIndex == 0)
            {
                using (var bar = new SolidBrush(Color.FromArgb(37, 99, 235)))
                {
                    e.Graphics.FillRectangle(bar, e.Bounds.Left, e.Bounds.Top, Math.Max(3, (int)(3 * _dpiScale)), e.Bounds.Height);
                }
            }

            if (rec == null) return;

            TextFormatFlags baseFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

            if (e.ColumnIndex == 0)
            {
                int dotSize = (int)(8 * _dpiScale);
                int dotX = e.Bounds.Left + (int)(10 * _dpiScale);
                int dotY = e.Bounds.Top + (e.Bounds.Height - dotSize) / 2;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var dotBrush = new SolidBrush(GetBrowserColor(rec.Browser)))
                {
                    e.Graphics.FillEllipse(dotBrush, dotX, dotY, dotSize, dotSize);
                }
                int textX = dotX + dotSize + (int)(7 * _dpiScale);
                Rectangle textRect = new Rectangle(textX, e.Bounds.Top, Math.Max(0, e.Bounds.Right - textX - 4), e.Bounds.Height);
                Color fg = selected ? Color.FromArgb(30, 58, 138) : Color.FromArgb(51, 65, 85);
                TextRenderer.DrawText(e.Graphics, rec.BrowserShort, _rowFont, textRect, fg, baseFlags);
                return;
            }

            if (e.ColumnIndex == 1)
            {
                bool pinned = _settings.Pinned.Contains(rec.UniqueKey);
                int left = e.Bounds.Left + 8;
                if (pinned)
                {
                    int starW = (int)(16 * _dpiScale);
                    Rectangle starRect = new Rectangle(left, e.Bounds.Top, starW, e.Bounds.Height);
                    TextRenderer.DrawText(e.Graphics, "★", _rowBoldFont, starRect, Color.FromArgb(217, 119, 6), baseFlags);
                    left += starW;
                }
                Rectangle textRect = new Rectangle(left, e.Bounds.Top, Math.Max(0, e.Bounds.Right - left - 6), e.Bounds.Height);
                Color fg = selected ? Color.FromArgb(30, 58, 138) : Color.FromArgb(30, 41, 59);
                TextRenderer.DrawText(e.Graphics, rec.Folder, pinned ? _rowBoldFont : _rowFont, textRect, fg, baseFlags);
                return;
            }

            if (e.ColumnIndex == 2)
            {
                Rectangle textRect = new Rectangle(e.Bounds.Left + 8, e.Bounds.Top, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height);
                Color fg = selected
                    ? Color.FromArgb(30, 58, 138)
                    : (rec.Protected ? Color.FromArgb(15, 81, 50) : Color.FromArgb(15, 23, 42));
                TextRenderer.DrawText(e.Graphics, rec.Name, selected ? _rowBoldFont : _rowFont, textRect, fg, baseFlags);
                return;
            }

            if (e.ColumnIndex == 3)
            {
                Rectangle textRect = new Rectangle(e.Bounds.Left + 8, e.Bounds.Top, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height);
                Color fg = selected ? Color.FromArgb(30, 64, 175) : Color.FromArgb(71, 85, 105);
                TextRenderer.DrawText(e.Graphics, rec.EmailsDisplay, _rowFont, textRect, fg, baseFlags);
                return;
            }

            if (e.ColumnIndex == 4 && rec.Protected)
            {
                string label = T("GIỮ", "LOCK");
                Size sz = TextRenderer.MeasureText(label, _badgeFont);
                int pillW = Math.Min(e.Bounds.Width - 10, sz.Width + (int)(10 * _dpiScale));
                int pillH = Math.Min(e.Bounds.Height - 6, sz.Height + (int)(4 * _dpiScale));
                int px = e.Bounds.Left + (e.Bounds.Width - pillW) / 2;
                int py = e.Bounds.Top + (e.Bounds.Height - pillH) / 2;
                Rectangle pillRect = new Rectangle(px, py, pillW, pillH);
                using (var pillBg = new SolidBrush(Color.FromArgb(220, 252, 231)))
                {
                    e.Graphics.FillRectangle(pillBg, pillRect);
                }
                using (var pillBorder = new Pen(Color.FromArgb(134, 239, 172)))
                {
                    e.Graphics.DrawRectangle(pillBorder, pillRect);
                }
                TextRenderer.DrawText(
                    e.Graphics,
                    label,
                    _badgeFont,
                    pillRect,
                    Color.FromArgb(22, 101, 52),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                );
            }
        }

        private void OnColumnClick(object sender, ColumnClickEventArgs e)
        {
            if (_sortColumn == e.Column)
            {
                _sortAscending = !_sortAscending;
            }
            else
            {
                _sortColumn = e.Column;
                _sortAscending = true;
            }
            ApplyFilter();
            _listView.Invalidate();
        }

        private void AdjustColumns()
        {
            int fixedCols = _colBrowser.Width + _colFolder.Width + _colName.Width + _colGuard.Width;
            int avail = _listView.ClientSize.Width - fixedCols - 4;
            if (avail > 180) _colEmail.Width = avail;
        }

        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down)
            {
                e.SuppressKeyPress = true;
                MoveSelection(1);
            }
            else if (e.KeyCode == Keys.Up)
            {
                e.SuppressKeyPress = true;
                MoveSelection(-1);
            }
            else if (e.KeyCode == Keys.PageDown)
            {
                e.SuppressKeyPress = true;
                MoveSelection(10);
            }
            else if (e.KeyCode == Keys.PageUp)
            {
                e.SuppressKeyPress = true;
                MoveSelection(-10);
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                OpenSelected(e.Shift);
            }
        }

        private void ClearQuery()
        {
            _searchBox.Text = "";
            _searchBox.Focus();
        }

        private void ReloadProfilesAsync()
        {
            if (_isLoading) return;
            _isLoading = true;
            _reloadBtn.Enabled = false;
            _countLabel.Text = T("Đang tải...", "Loading...");

            Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                List<ProfileRecord> loaded = ProfileRepository.CollectAllProfiles(_browsers, _protectedFile);
                sw.Stop();

                if (IsDisposed) return;
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed) return;
                    _allProfiles = loaded;
                    _scanSeconds = sw.Elapsed.TotalSeconds;
                    RebuildFilterChips();
                    ApplyFilter();
                    AdjustColumns();
                    _isLoading = false;
                    _reloadBtn.Enabled = true;
                    if (_benchMode)
                    {
                        Console.WriteLine(
                            "GUI ready ({0} profiles): {1:0} ms | open={2} copy={3} reload={4} newChrome={5} check={6} client={7}x{8}",
                            _allProfiles.Count,
                            _appTimer.Elapsed.TotalMilliseconds,
                            _openBtn.Bounds,
                            _copyBtn.Bounds,
                            _reloadBtn.Bounds,
                            _newChromeBtn.Bounds,
                            _closeAfterOpen.Bounds,
                            ClientSize.Width,
                            ClientSize.Height
                        );
                        Close();
                    }
                }));
            });
        }

        private void RebuildFilterChips()
        {
            _filterBar.SuspendLayout();
            _filterBar.Controls.Clear();
            _filterButtons.Clear();

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int pinnedCount = 0;
            for (int i = 0; i < _allProfiles.Count; i++)
            {
                ProfileRecord rec = _allProfiles[i];
                int prev;
                counts.TryGetValue(rec.Browser, out prev);
                counts[rec.Browser] = prev + 1;
                if (_settings.Pinned.Contains(rec.UniqueKey)) pinnedCount++;
            }

            if (_browserFilter == "pinned" && pinnedCount == 0)
            {
                _browserFilter = "all";
            }

            var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            labels["chrome"] = "Chrome";
            labels["edge"] = "Edge";
            labels["brave"] = "Brave";
            labels["vivaldi"] = "Vivaldi";
            labels["arc"] = "Arc";
            labels["firefox"] = "Firefox";

            AddChip("all", string.Format(T("Tất cả ({0})", "All ({0})"), _allProfiles.Count));
            if (pinnedCount > 0)
            {
                AddChip("pinned", string.Format(T("★ Đã ghim ({0})", "★ Pinned ({0})"), pinnedCount));
            }
            foreach (string key in ProfileRepository.AllBrowserKeys)
            {
                int c;
                if (counts.TryGetValue(key, out c) && c > 0)
                {
                    AddChip(key, string.Format("{0} ({1})", labels[key], c));
                }
            }
            _filterBar.ResumeLayout();
        }

        private void AddChip(string key, string caption)
        {
            bool active = string.Equals(_browserFilter, key, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                Text = caption,
                AutoSize = true,
                FlatStyle = FlatStyle.Flat,
                Padding = new Padding(7, 3, 7, 3),
                Margin = new Padding(0, 0, 6, 2),
                Cursor = Cursors.Hand,
                TabStop = false,
            };
            StyleChip(btn, active);
            btn.Click += (s, e) => SetBrowserFilter(key);
            _filterButtons[key] = btn;
            _filterBar.Controls.Add(btn);
        }

        private static void StyleChip(Button btn, bool active)
        {
            if (active)
            {
                btn.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
                btn.BackColor = Color.FromArgb(219, 234, 254);
                btn.ForeColor = Color.FromArgb(30, 58, 138);
                btn.FlatAppearance.BorderColor = Color.FromArgb(59, 130, 246);
            }
            else
            {
                btn.Font = new Font("Segoe UI", 9f);
                btn.BackColor = Color.White;
                btn.ForeColor = Color.FromArgb(51, 65, 85);
                btn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            }
        }

        private void SetBrowserFilter(string key)
        {
            _browserFilter = key;
            foreach (KeyValuePair<string, Button> pair in _filterButtons)
            {
                StyleChip(pair.Value, string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase));
            }
            UpdateCreateButtonText();
            ApplyFilter();
            _searchBox.Focus();
        }

        private void ApplyFilter()
        {
            _filterDebounce.Stop();
            List<ProfileRecord> source = _allProfiles;
            string effectiveBrowserFilter = _browserFilter;
            if (string.Equals(_browserFilter, "pinned", StringComparison.OrdinalIgnoreCase))
            {
                source = new List<ProfileRecord>();
                for (int i = 0; i < _allProfiles.Count; i++)
                {
                    if (_settings.Pinned.Contains(_allProfiles[i].UniqueKey)) source.Add(_allProfiles[i]);
                }
                effectiveBrowserFilter = "all";
            }

            _filteredProfiles = ProfileRepository.FilterProfiles(source, _searchBox.Text, effectiveBrowserFilter);

            // Always float pinned profiles to the top, and apply explicit column sort if selected
            _filteredProfiles.Sort((a, b) =>
            {
                bool pinA = _settings.Pinned.Contains(a.UniqueKey);
                bool pinB = _settings.Pinned.Contains(b.UniqueKey);
                if (pinA != pinB) return pinA ? -1 : 1;

                if (_sortColumn >= 0)
                {
                    int cmp = 0;
                    if (_sortColumn == 0) cmp = StringComparer.OrdinalIgnoreCase.Compare(a.BrowserShort, b.BrowserShort);
                    else if (_sortColumn == 1) cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Folder, b.Folder);
                    else if (_sortColumn == 2) cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
                    else if (_sortColumn == 3) cmp = StringComparer.OrdinalIgnoreCase.Compare(a.PrimaryEmail, b.PrimaryEmail);
                    else if (_sortColumn == 4) cmp = b.Protected.CompareTo(a.Protected);
                    if (cmp != 0) return _sortAscending ? cmp : -cmp;
                }
                return 0;
            });

            _listView.BeginUpdate();
            _listView.Items.Clear();

            for (int i = 0; i < _filteredProfiles.Count; i++)
            {
                ProfileRecord rec = _filteredProfiles[i];
                var item = new ListViewItem(rec.BrowserShort);
                item.SubItems.Add(rec.Folder);
                item.SubItems.Add(rec.Name);
                item.SubItems.Add(rec.EmailsDisplay);
                item.SubItems.Add(rec.Protected ? T("GIỮ", "LOCK") : "");
                item.Tag = rec;
                _listView.Items.Add(item);
            }

            if (_listView.Items.Count > 0)
            {
                _listView.Items[0].Selected = true;
                _listView.Items[0].Focused = true;
                _listView.EnsureVisible(0);
            }
            _listView.EndUpdate();

            _countLabel.Text = string.Format(
                T("Hiển thị {0} / {1} profile ({2:0.00}s)", "Showing {0} / {1} profiles ({2:0.00}s)"),
                _filteredProfiles.Count,
                _allProfiles.Count,
                _scanSeconds
            );
            UpdateDetailPanel();
        }

        private void MoveSelection(int delta)
        {
            int count = _listView.Items.Count;
            if (count == 0) return;
            int cur = _listView.SelectedIndices.Count > 0 ? _listView.SelectedIndices[0] : 0;
            int next = Math.Max(0, Math.Min(count - 1, cur + delta));
            _listView.Items[next].Selected = true;
            _listView.Items[next].Focused = true;
            _listView.EnsureVisible(next);
            UpdateDetailPanel();
        }

        private ProfileRecord GetSelectedRecord()
        {
            if (_listView.SelectedItems.Count == 0) return null;
            return _listView.SelectedItems[0].Tag as ProfileRecord;
        }

        private void UpdateDetailPanel()
        {
            ProfileRecord rec = GetSelectedRecord();
            if (rec == null)
            {
                _detailTitle.Text = _isLoading
                    ? T("Đang tải danh sách profile...", "Loading browser profiles...")
                    : T("Không có profile nào khớp với từ khóa hiện tại", "No profiles match your search query");
                _detailSub.Text = _isLoading
                    ? T("Bạn có thể gõ từ khóa ngay khi đang tải.", "You can start typing right away.")
                    : T("Hãy thử rút gọn từ khóa hoặc chuyển bộ lọc sang 'Tất cả'.", "Try shortening your query or switching the filter to 'All'.");
                _openBtn.Enabled = false;
                _copyBtn.Enabled = false;
                return;
            }

            bool pinned = _settings.Pinned.Contains(rec.UniqueKey);
            string pinBadge = pinned ? T("  •  ★ Đã ghim", "  •  ★ Pinned") : "";
            string guard = rec.Protected
                ? string.Format(T("  •  [BẢO VỆ: {0}]", "  •  [PROTECTED: {0}]"), rec.ProtectedReason)
                : "";
            _detailTitle.Text = string.Format("{0}  |  {1}  |  {2}{3}{4}", rec.BrowserLabel, rec.Folder, rec.Name, pinBadge, guard);

            string emails;
            if (rec.Emails.Count == 0)
            {
                emails = T("(Chưa phát hiện email đăng nhập trong profile này)", "(No signed-in email detected in this profile)");
            }
            else if (rec.Emails.Count <= 4)
            {
                emails = string.Join(", ", rec.Emails);
            }
            else
            {
                var firstFour = new List<string>();
                for (int i = 0; i < 4; i++) firstFour.Add(rec.Emails[i]);
                emails = string.Format(
                    T("{0}  (+{1} email khác — chuột phải để Copy tất cả)", "{0}  (+{1} more — right-click to copy all)"),
                    string.Join(", ", firstFour),
                    rec.Emails.Count - 4
                );
            }

            string preview;
            try
            {
                preview = ProfileRepository.BuildLaunchSpec(rec).Preview;
            }
            catch (Exception ex)
            {
                preview = T("(Không dựng được lệnh mở: ", "(Cannot build launch command: ") + ex.Message + ")";
            }

            _detailSub.Text = string.Format(
                T("Email: {0}\nLệnh mở: {1}", "Email: {0}\nCommand: {1}"),
                emails,
                preview
            );
            _openBtn.Enabled = true;
            _copyBtn.Enabled = rec.Emails.Count > 0;
        }

        private void TogglePinSelected()
        {
            ProfileRecord rec = GetSelectedRecord();
            if (rec == null) return;
            string key = rec.UniqueKey;
            bool nowPinned;
            if (_settings.Pinned.Contains(key))
            {
                _settings.Pinned.Remove(key);
                nowPinned = false;
            }
            else
            {
                _settings.Pinned.Add(key);
                nowPinned = true;
            }
            if (!_benchMode) _settings.Save();
            RebuildFilterChips();
            ApplyFilter();

            // Keep selection on the toggled record
            for (int i = 0; i < _listView.Items.Count; i++)
            {
                ProfileRecord itemRec = _listView.Items[i].Tag as ProfileRecord;
                if (itemRec != null && string.Equals(itemRec.UniqueKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    _listView.Items[i].Selected = true;
                    _listView.Items[i].Focused = true;
                    _listView.EnsureVisible(i);
                    break;
                }
            }
            _statusBar.Text = nowPinned
                ? string.Format(T("Đã ghim ★ {0} ({1}) lên đầu danh sách.", "Pinned ★ {0} ({1}) to top."), rec.Name, rec.Folder)
                : string.Format(T("Đã bỏ ghim {0} ({1}).", "Unpinned {0} ({1})."), rec.Name, rec.Folder);
        }

        private void CopySelectedEmail(bool allEmails)
        {
            ProfileRecord rec = GetSelectedRecord();
            if (rec == null || rec.Emails.Count == 0)
            {
                _statusBar.Text = T("Profile đang chọn chưa có email để copy.", "Selected profile has no email to copy.");
                return;
            }
            string text = allEmails ? string.Join(", ", rec.Emails) : rec.PrimaryEmail;
            Clipboard.SetText(text);
            _statusBar.Text = (allEmails ? T("Đã copy tất cả email: ", "Copied all emails: ") : T("Đã copy email: ", "Copied email: ")) + text;
        }

        private void CopySelectedCommand()
        {
            ProfileRecord rec = GetSelectedRecord();
            if (rec == null) return;
            try
            {
                string preview = ProfileRepository.BuildLaunchSpec(rec).Preview;
                Clipboard.SetText(preview);
                _statusBar.Text = T("Đã copy lệnh mở: ", "Copied command: ") + preview;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, T("Lỗi", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenSelectedFolder()
        {
            ProfileRecord rec = GetSelectedRecord();
            if (rec == null || string.IsNullOrEmpty(rec.ProfileDir) || !Directory.Exists(rec.ProfileDir)) return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + rec.ProfileDir + "\"",
                    UseShellExecute = false,
                });
                _statusBar.Text = T("Đã mở thư mục: ", "Opened folder: ") + rec.ProfileDir;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, T("Không mở được thư mục", "Cannot open folder"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenSelected(bool forceKeep)
        {
            ProfileRecord rec = GetSelectedRecord();
            if (rec == null) return;
            try
            {
                LaunchSpec spec = ProfileRepository.LaunchProfile(rec, false);
                if (_closeAfterOpen.Checked && !forceKeep)
                {
                    Close();
                }
                else
                {
                    _statusBar.Text = string.Format(
                        T("Đã mở {0} ({1} - {2}).", "Opened {0} ({1} - {2})."),
                        spec.BrowserLabel,
                        rec.Folder,
                        rec.Name
                    );
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, T("Không thể mở profile", "Cannot open profile"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CreateNewBrowserProfile(string browserKey, bool forceKeep)
        {
            try
            {
                int minReserved;
                _nextProfileReserved.TryGetValue(browserKey, out minReserved);
                string folder;
                LaunchSpec spec = ProfileRepository.CreateNewChromiumProfile(browserKey, false, minReserved, out folder);
                Match m = Regex.Match(folder, @"^Profile (\d+)$");
                if (m.Success)
                {
                    int num;
                    if (int.TryParse(m.Groups[1].Value, out num))
                    {
                        _nextProfileReserved[browserKey] = num + 1;
                    }
                }

                if (_closeAfterOpen.Checked && !forceKeep)
                {
                    Close();
                }
                else
                {
                    _statusBar.Text = string.Format(
                        T("Đã tạo & mở {0} mới ({1}). Đang cập nhật danh sách...", "Created & opened new {0} ({1}). Refreshing list..."),
                        spec.BrowserLabel,
                        folder
                    );
                    var refreshTimer = new Timer { Interval = 1400 };
                    refreshTimer.Tick += (s, e) =>
                    {
                        refreshTimer.Stop();
                        refreshTimer.Dispose();
                        if (!IsDisposed) ReloadProfilesAsync();
                    };
                    refreshTimer.Start();
                }
            }
            catch (Exception ex)
            {
                string shortName = GetBrowserShortDisplay(browserKey);
                MessageBox.Show(
                    this,
                    ex.Message,
                    string.Format(T("Không thể tạo profile {0} mới", "Cannot create new {0} profile"), shortName),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_rowFont != null) _rowFont.Dispose();
                if (_rowBoldFont != null) _rowBoldFont.Dispose();
                if (_headerFont != null) _headerFont.Dispose();
                if (_badgeFont != null) _badgeFont.Dispose();
                if (_filterDebounce != null) _filterDebounce.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
