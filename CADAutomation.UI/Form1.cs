using System.Diagnostics;
using System.Drawing;
using System.IO;
using Microsoft.Win32;
using System.Windows.Forms;
using CADAutomation.Models;
using CADAutomation.Services;
using CADAutomation.UI.Services;
using CADAutomation.Validation;

namespace CADAutomation.UI;

public partial class Form1 : Form
{
    private static readonly Color CanvasColor = Color.FromArgb(15, 23, 36);
    private static readonly Color SidebarColor = Color.FromArgb(11, 18, 30);
    private static readonly Color CardColor = Color.FromArgb(25, 38, 56);
    private static readonly Color RaisedColor = Color.FromArgb(31, 47, 68);
    private static readonly Color AccentColor = Color.FromArgb(72, 157, 232);
    private static readonly Color PrimaryTextColor = Color.FromArgb(238, 243, 249);
    private static readonly Color MutedTextColor = Color.FromArgb(151, 167, 187);

    private readonly Dictionary<string, Button> _navigationButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NumericUpDown> _parameterInputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBox> _outputPathFields = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _generatedFilePaths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _openFileButtons = new(StringComparer.Ordinal);
    private readonly BracketGenerationService _generationService = new();
    private readonly NaturalLanguageBracketService _naturalLanguageService = new();
    private readonly ToolTip _outputPathToolTip = new();
    private ListView? _designHistoryList;
    private Label? _designHistoryStatus;
    private Label _pageTitle = null!;
    private Label _pageDescription = null!;
    private Panel _pageBody = null!;
    private Button _naturalLanguageModeButton = null!;
    private Button _manualInputModeButton = null!;
    private Button _generateButton = null!;
    private Button _resetButton = null!;
    private Button _openOutputFolderButton = null!;
    private Button _view3DModelButton = null!;
    private Button _change3DViewerButton = null!;
    private Panel _naturalLanguageInputPanel = null!;
    private Panel _manualInputPanel = null!;
    private TextBox _naturalLanguageDescription = null!;
    private Label _naturalLanguageStatus = null!;
    private Label _naturalLanguageSource = null!;
    private TextBox _parameterPreview = null!;
    private TextBox _dfmResult = null!;
    private Label _generationStatus = null!;
    private TextBox _generationResults = null!;
    private string? _lastOutputDirectory;
    private bool _isNaturalLanguageMode = true;

    public Form1()
    {
        InitializeComponent();

        Text = "CAD Automation Studio";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1360, 860);
        MinimumSize = new Size(960, 640);
        BackColor = CanvasColor;
        ForeColor = PrimaryTextColor;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular);

        BuildApplicationLayout();
        ShowPage("Dashboard");
    }

    private void BuildApplicationLayout()
    {
        var shell = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = CanvasColor,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(shell);

        shell.Controls.Add(BuildSidebar(), 0, 0);
        shell.Controls.Add(BuildWorkspace(), 1, 0);
    }

    private Control BuildSidebar()
    {
        var sidebar = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = SidebarColor,
            Padding = new Padding(18, 22, 18, 16)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        sidebar.Controls.Add(layout);

        layout.Controls.Add(BuildBrand(), 0, 0);

        var navigation = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = false,
            BackColor = SidebarColor,
            Padding = new Padding(0, 10, 0, 0),
            Margin = Padding.Empty
        };
        navigation.Controls.Add(new Label
        {
            Text = "WORKSPACE",
            AutoSize = false,
            Height = 28,
            Width = 220,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            Margin = new Padding(6, 0, 0, 8)
        });
        navigation.Controls.Add(CreateNavigationButton("Dashboard"));
        navigation.Controls.Add(CreateNavigationButton("New Bracket"));
        navigation.Controls.Add(CreateNavigationButton("Design History"));
        layout.Controls.Add(navigation, 0, 1);
        layout.Controls.Add(CreateNavigationButton("Settings"), 0, 2);

        return sidebar;
    }

    private Control BuildBrand()
    {
        var brand = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        brand.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
        brand.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var mark = new Label
        {
            Text = "CA",
            Dock = DockStyle.Fill,
            BackColor = AccentColor,
            ForeColor = Color.White,
            Font = new Font("Segoe UI Semibold", 12F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(0, 4, 10, 18)
        };
        brand.Controls.Add(mark, 0, 0);

        var brandText = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = new Padding(0, 2, 0, 14)
        };
        brandText.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
        brandText.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        brandText.Controls.Add(new Label
        {
            Text = "CAD Automation",
            Dock = DockStyle.Fill,
            ForeColor = PrimaryTextColor,
            Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold),
            TextAlign = ContentAlignment.BottomLeft,
            AutoEllipsis = true
        }, 0, 0);
        brandText.Controls.Add(new Label
        {
            Text = "ENGINEERING STUDIO",
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 7F, FontStyle.Bold),
            TextAlign = ContentAlignment.TopLeft
        }, 0, 1);
        brand.Controls.Add(brandText, 1, 0);
        return brand;
    }

    private Button CreateNavigationButton(string page)
    {
        var button = new Button
        {
            Text = page,
            Width = 230,
            Height = 44,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = SidebarColor,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 0, 6),
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = RaisedColor;
        button.Click += (_, _) => ShowPage(page);
        _navigationButtons.Add(page, button);
        return button;
    }

    private Control BuildWorkspace()
    {
        var workspace = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = CanvasColor,
            Padding = new Padding(34, 28, 34, 30)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        workspace.Controls.Add(layout);
        layout.Controls.Add(BuildPageHeader(), 0, 0);

        _pageBody = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = CanvasColor,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.Controls.Add(_pageBody, 0, 1);
        return workspace;
    }

    private Control BuildPageHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var heading = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _pageTitle = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = PrimaryTextColor,
            Font = new Font("Segoe UI Semibold", 20F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            Padding = new Padding(0, 0, 0, 2)
        };
        _pageDescription = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            TextAlign = ContentAlignment.TopLeft,
            AutoEllipsis = false
        };
        heading.Controls.Add(_pageTitle, 0, 0);
        heading.Controls.Add(_pageDescription, 0, 1);
        header.Controls.Add(heading, 0, 0);

        var environmentTag = new Label
        {
            Text = "ENGINEERING WORKSPACE",
            AutoSize = true,
            ForeColor = Color.FromArgb(177, 201, 225),
            BackColor = CardColor,
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Padding = new Padding(12, 8, 12, 8),
            Anchor = AnchorStyles.Right | AnchorStyles.Top,
            Margin = new Padding(14, 12, 0, 0)
        };
        header.Controls.Add(environmentTag, 1, 0);
        return header;
    }

    private void ShowPage(string page)
    {
        _pageTitle.Text = page;
        _pageDescription.Text = page switch
        {
            "Dashboard" => "Bracket design and engineering outputs.",
            "New Bracket" => "Enter dimensions, validate DFM, and generate CAD.",
            _ => $"The {page.ToLowerInvariant()} workspace."
        };

        foreach ((string name, Button button) in _navigationButtons)
        {
            bool selected = string.Equals(name, page, StringComparison.Ordinal);
            button.BackColor = selected ? RaisedColor : SidebarColor;
            button.ForeColor = selected ? PrimaryTextColor : MutedTextColor;
            button.Font = new Font("Segoe UI", 9.5F, selected ? FontStyle.Bold : FontStyle.Regular);
        }

        _pageBody.Controls.Clear();
        if (page == "Dashboard")
        {
            _pageBody.Controls.Add(BuildDashboard());
        }
        else if (page == "New Bracket")
        {
            _pageBody.Controls.Add(BuildNewBracketPage());
        }
        else if (page == "Design History")
        {
            _pageBody.Controls.Add(BuildDesignHistoryPage());
        }
        else
        {
            _pageBody.Controls.Add(BuildPlaceholder(page));
        }
    }

    private Control BuildDesignHistoryPage()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));

        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = CanvasColor,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        var refreshButton = CreateActionButton("Refresh History", RaisedColor, PrimaryTextColor, 150);
        refreshButton.Click += (_, _) => LoadDesignHistory();
        header.Controls.Add(refreshButton);
        layout.Controls.Add(header, 0, 0);

        _designHistoryList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            MultiSelect = false,
            HideSelection = false,
            BackColor = CardColor,
            ForeColor = PrimaryTextColor,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 8.5F),
            Margin = new Padding(0, 0, 0, 8)
        };
        _designHistoryList.Columns.Add("Design", 220);
        _designHistoryList.Columns.Add("Date", 145);
        _designHistoryList.Columns.Add("Input mode", 115);
        _designHistoryList.Columns.Add("Dimensions", 385);
        _designHistoryList.Columns.Add("Volume", 125);
        _designHistoryList.Columns.Add("Mass", 100);
        layout.Controls.Add(_designHistoryList, 0, 1);

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        _designHistoryStatus = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        footer.Controls.Add(_designHistoryStatus, 0, 0);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = CanvasColor,
            Margin = Padding.Empty,
            Padding = new Padding(0, 4, 0, 0)
        };
        var viewStlButton = CreateActionButton("View Historical STL", RaisedColor, PrimaryTextColor, 175);
        var viewDxfButton = CreateActionButton("View Historical DXF", RaisedColor, PrimaryTextColor, 185);
        viewStlButton.Enabled = false;
        viewDxfButton.Enabled = false;
        viewStlButton.Click += (_, _) => OpenHistoricalArtifact("STL");
        viewDxfButton.Click += (_, _) => OpenHistoricalArtifact("DXF");
        _designHistoryList.SelectedIndexChanged += (_, _) =>
        {
            bool hasSelection = _designHistoryList.SelectedItems.Count > 0;
            viewStlButton.Enabled = hasSelection;
            viewDxfButton.Enabled = hasSelection;
        };
        actions.Controls.Add(viewStlButton);
        actions.Controls.Add(viewDxfButton);
        footer.Controls.Add(actions, 0, 1);
        layout.Controls.Add(footer, 0, 2);

        LoadDesignHistory();
        return layout;
    }

    private void LoadDesignHistory()
    {
        if (_designHistoryList is null || _designHistoryStatus is null)
            return;

        _designHistoryList.Items.Clear();
        try
        {
            DesignHistoryLoadResult result = new DesignHistoryStore(GetResultsRoot()).LoadHistory();
            foreach (DesignHistoryEntry entry in result.Entries)
            {
                BracketParameters parameters = entry.Metadata.Parameters;
                string dimensions =
                    $"L1 {parameters.Leg1LengthMm:0.##}, L2 {parameters.Leg2LengthMm:0.##}, " +
                    $"W {parameters.WidthMm:0.##}, T {parameters.ThicknessMm:0.##}, " +
                    $"R {parameters.BendRadiusMm:0.##}, D {parameters.HoleDiameterMm:0.##}, " +
                    $"N {parameters.HolesPerLeg} (mm)";
                var item = new ListViewItem(entry.Metadata.DesignName)
                {
                    Tag = entry
                };
                item.SubItems.Add(entry.Metadata.CreatedAtUtc.ToLocalTime().ToString("g"));
                item.SubItems.Add(entry.Metadata.InputMode);
                item.SubItems.Add(dimensions);
                item.SubItems.Add($"{entry.Metadata.VolumeMm3:N2} mm^3");
                item.SubItems.Add($"{entry.Metadata.MassGrams:N2} g");
                _designHistoryList.Items.Add(item);
            }

            if (result.Errors.Count > 0)
            {
                _designHistoryStatus.ForeColor = Color.FromArgb(255, 190, 120);
                _designHistoryStatus.Text =
                    $"Loaded {result.Entries.Count} design(s); {result.Errors.Count} record(s) could not be loaded. " +
                    result.Errors[0];
            }
            else
            {
                _designHistoryStatus.ForeColor = MutedTextColor;
                _designHistoryStatus.Text = result.Entries.Count == 0
                    ? "No saved designs yet. Successful generations will appear here."
                    : $"Loaded {result.Entries.Count} saved design(s).";
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException or
            ArgumentException or System.Security.SecurityException)
        {
            _designHistoryStatus.ForeColor = Color.FromArgb(255, 143, 143);
            _designHistoryStatus.Text = $"Could not load Design History: {exception.Message}";
        }
    }

    private void OpenHistoricalArtifact(string fileType)
    {
        if (_designHistoryList?.SelectedItems.Count != 1 ||
            _designHistoryList.SelectedItems[0].Tag is not DesignHistoryEntry entry)
            return;

        string filePath = fileType switch
        {
            "STL" => entry.StlPath,
            "DXF" => entry.DxfPath,
            _ => throw new ArgumentOutOfRangeException(nameof(fileType))
        };
        if (!File.Exists(filePath))
        {
            SetActivePageStatus($"The historical {fileType} file is no longer available.", Color.FromArgb(255, 143, 143));
            return;
        }

        OpenCadFileWithViewer(fileType, filePath);
    }

    private Control BuildDashboard()
    {
        var dashboard = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 1,
            RowCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        dashboard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        dashboard.RowStyles.Add(new RowStyle(SizeType.Absolute, 300));
        dashboard.RowStyles.Add(new RowStyle(SizeType.Absolute, 146));
        dashboard.Controls.Add(BuildWelcomeCard(), 0, 0);
        dashboard.Controls.Add(BuildOverviewCards(), 0, 1);
        return dashboard;
    }

    private Control BuildWelcomeCard()
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = CardColor,
            Padding = new Padding(30),
            Margin = new Padding(0, 0, 0, 20)
        };

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        content.Controls.Add(new Label
        {
            Text = "Welcome to CAD Automation Studio",
            Dock = DockStyle.Fill,
            ForeColor = PrimaryTextColor,
            Font = new Font("Segoe UI Semibold", 19F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        }, 0, 0);
        content.Controls.Add(new Label
        {
            Text = "Create and organize L-bracket designs in a dedicated engineering workspace. " +
                   "Validate dimensions and generate engineering outputs through the existing CAD engine.",
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        }, 0, 1);

        var startButton = new Button
        {
            Text = "New Bracket",
            Size = new Size(210, 46),
            BackColor = AccentColor,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Anchor = AnchorStyles.Left | AnchorStyles.Bottom,
            UseVisualStyleBackColor = false,
            Margin = Padding.Empty
        };
        startButton.FlatAppearance.BorderSize = 0;
        startButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(91, 174, 245);
        startButton.Click += (_, _) => ShowPage("New Bracket");
        content.Controls.Add(startButton, 0, 2);
        card.Controls.Add(content);
        return card;
    }

    private Control BuildOverviewCards()
    {
        var cards = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        for (int i = 0; i < 3; i++)
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 3F));

        cards.Controls.Add(CreateOverviewCard("DESIGN", "L-bracket workspace"), 0, 0);
        cards.Controls.Add(CreateOverviewCard("UNITS", "Millimetres"), 1, 0);
        cards.Controls.Add(CreateOverviewCard("WORKFLOW", "CAD engine connected"), 2, 0);
        return cards;
    }

    private static Control CreateOverviewCard(string category, string value)
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = CardColor,
            Padding = new Padding(18, 14, 12, 12),
            Margin = new Padding(0, 0, 12, 0)
        };
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.Controls.Add(new Label
        {
            Text = category,
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        content.Controls.Add(new Label
        {
            Text = value,
            Dock = DockStyle.Fill,
            ForeColor = PrimaryTextColor,
            Font = new Font("Segoe UI Semibold", 11F, FontStyle.Bold),
            TextAlign = ContentAlignment.TopLeft,
            AutoEllipsis = true
        }, 0, 1);
        card.Controls.Add(content);
        return card;
    }

    private Control BuildNewBracketPage()
    {
        _parameterInputs.Clear();
        _outputPathFields.Clear();
        _generatedFilePaths.Clear();
        _openFileButtons.Clear();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(BuildParameterCard(), 0, 0);
        layout.Controls.Add(BuildGenerationCard(), 1, 0);
        return layout;
    }

    private Control BuildParameterCard()
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = CardColor,
            Padding = new Padding(22),
            Margin = new Padding(0, 0, 14, 12)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        card.Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            Text = "Bracket parameters",
            Dock = DockStyle.Fill,
            ForeColor = PrimaryTextColor,
            Font = new Font("Segoe UI Semibold", 13F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            Padding = new Padding(0, 0, 0, 2)
        }, 0, 0);

        var modeSelector = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = CardColor,
            Margin = new Padding(0, 0, 0, 8),
            Padding = Padding.Empty
        };
        _naturalLanguageModeButton = CreateModeButton("Natural Language", 218);
        _manualInputModeButton = CreateModeButton("Manual Input", 180);
        _naturalLanguageModeButton.Click += (_, _) => SetInputMode(useNaturalLanguage: true);
        _manualInputModeButton.Click += (_, _) => SetInputMode(useNaturalLanguage: false);
        modeSelector.Controls.Add(_naturalLanguageModeButton);
        modeSelector.Controls.Add(_manualInputModeButton);
        layout.Controls.Add(modeSelector, 0, 1);

        var contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = CardColor,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        _manualInputPanel = BuildManualInputPanel();
        _naturalLanguageInputPanel = BuildNaturalLanguageInputPanel();
        contentHost.Controls.Add(_manualInputPanel);
        contentHost.Controls.Add(_naturalLanguageInputPanel);
        layout.Controls.Add(contentHost, 0, 2);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0),
            Margin = Padding.Empty,
            BackColor = CardColor
        };
        _generateButton = CreateActionButton("Generate Bracket", AccentColor, Color.White, 220);
        _generateButton.Click += GenerateButton_Click;
        _resetButton = CreateActionButton("Reset to Defaults", RaisedColor, PrimaryTextColor, 210);
        _resetButton.Click += (_, _) => ResetBracketForm();
        actions.Controls.Add(_generateButton);
        actions.Controls.Add(_resetButton);
        layout.Controls.Add(actions, 0, 3);
        SetInputMode(useNaturalLanguage: true);
        return card;
    }

    private Panel BuildManualInputPanel()
    {
        var fields = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 7,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        AddParameterField(fields, 0, "Vertical Leg Length (L1)", "L1", 200);
        AddParameterField(fields, 1, "Horizontal Leg Length (L2)", "L2", 120);
        AddParameterField(fields, 2, "Width (W)", "Width", 60);
        AddParameterField(fields, 3, "Thickness (T)", "Thickness", 5);
        AddParameterField(fields, 4, "Inner Bend Radius (R)", "BendRadius", 4, allowZero: true);
        AddParameterField(fields, 5, "Hole Diameter (D)", "HoleDiameter", 10);
        AddParameterField(fields, 6, "Holes Per Leg (N)", "HolesPerLeg", 3, integer: true);
        return fields;
    }

    private Panel BuildNaturalLanguageInputPanel()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 174));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        layout.Controls.Add(new Label
        {
            Text = "Describe the bracket you need",
            Dock = DockStyle.Fill,
            ForeColor = PrimaryTextColor,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);

        _naturalLanguageDescription = new TextBox
        {
            Multiline = true,
            AcceptsReturn = true,
            ScrollBars = ScrollBars.Vertical,
            PlaceholderText =
                "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, " +
                "thickness 5 mm, bend radius 4 mm, hole diameter 10 mm and 3 holes per leg.",
            Dock = DockStyle.Fill,
            BackColor = RaisedColor,
            ForeColor = PrimaryTextColor,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 8.5F),
            Margin = new Padding(0, 2, 0, 6)
        };
        _naturalLanguageDescription.TextChanged += NaturalLanguageDescription_TextChanged;
        layout.Controls.Add(_naturalLanguageDescription, 0, 1);

        _naturalLanguageStatus = new Label
        {
            Text = "Describe the bracket, then generate CAD.",
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.5F),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        layout.Controls.Add(_naturalLanguageStatus, 0, 2);

        _naturalLanguageSource = new Label
        {
            Text = "Parameter source: Not extracted",
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        layout.Controls.Add(_naturalLanguageSource, 0, 3);

        layout.Controls.Add(new Label
        {
            Text = "Parameter preview",
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 4);

        _parameterPreview = CreateReadOnlyTextArea("Extracted values will appear here when generation starts.");
        _parameterPreview.WordWrap = true;
        layout.Controls.Add(_parameterPreview, 0, 5);
        return layout;
    }

    private static Button CreateModeButton(string text, int width)
    {
        var button = new Button
        {
            Text = text,
            Width = width,
            Height = 44,
            FlatStyle = FlatStyle.Flat,
            BackColor = RaisedColor,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            Margin = new Padding(0, 0, 8, 0)
        };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private void SetInputMode(bool useNaturalLanguage)
    {
        _naturalLanguageInputPanel.Visible = useNaturalLanguage;
        _manualInputPanel.Visible = !useNaturalLanguage;
        _isNaturalLanguageMode = useNaturalLanguage;
        _naturalLanguageModeButton.BackColor = useNaturalLanguage ? AccentColor : RaisedColor;
        _naturalLanguageModeButton.ForeColor = useNaturalLanguage ? Color.White : MutedTextColor;
        _manualInputModeButton.BackColor = useNaturalLanguage ? RaisedColor : AccentColor;
        _manualInputModeButton.ForeColor = useNaturalLanguage ? MutedTextColor : Color.White;
    }

    private void AddParameterField(
        TableLayoutPanel fields,
        int row,
        string label,
        string key,
        decimal defaultValue,
        bool allowZero = false,
        bool integer = false)
    {
        fields.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / 7F));
        fields.Controls.Add(new Label
        {
            Text = label,
            Dock = DockStyle.Fill,
            ForeColor = PrimaryTextColor,
            Font = new Font("Segoe UI", 9F),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            Margin = new Padding(0, 2, 8, 2)
        }, 0, row);

        var input = new NumericUpDown
        {
            Dock = DockStyle.Fill,
            DecimalPlaces = integer ? 0 : 2,
            Increment = integer ? 1 : 0.5M,
            Minimum = allowZero ? 0 : 0.01M,
            Maximum = 100000,
            ThousandsSeparator = true,
            TextAlign = HorizontalAlignment.Right,
            Value = defaultValue,
            BackColor = RaisedColor,
            ForeColor = PrimaryTextColor,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 9F),
            Margin = new Padding(0, 5, 0, 5)
        };
        _parameterInputs.Add(key, input);
        fields.Controls.Add(input, 1, row);
    }

    private Control BuildGenerationCard()
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = CardColor,
            Padding = new Padding(18),
            Margin = new Padding(0, 0, 0, 12)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 148));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        card.Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            Text = "Generation summary",
            Dock = DockStyle.Fill,
            ForeColor = PrimaryTextColor,
            Font = new Font("Segoe UI Semibold", 13F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);

        _dfmResult = CreateReadOnlyTextArea("Not run yet.");
        _dfmResult.ScrollBars = ScrollBars.None;
        layout.Controls.Add(CreateResultSection("DFM validation", _dfmResult), 0, 1);

        _generationStatus = new Label
        {
            Text = "Ready to generate.",
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 9F),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        layout.Controls.Add(CreateResultSection("Generation status", _generationStatus), 0, 2);

        _generationResults = CreateReadOnlyTextArea("Volume: -\r\nMass: -\r\nTotal holes: -");
        _generationResults.ScrollBars = ScrollBars.None;
        layout.Controls.Add(CreateResultSection("Results", _generationResults), 0, 3);

        var outputPaths = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        outputPaths.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
        outputPaths.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        outputPaths.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 136));
        AddOutputPathField(outputPaths, 0, "STL");
        AddOutputPathField(outputPaths, 1, "BREP");
        AddOutputPathField(outputPaths, 2, "DXF");
        layout.Controls.Add(CreateResultSection("Output files", outputPaths), 0, 4);

        _openOutputFolderButton = CreateActionButton("Open Output Folder", RaisedColor, PrimaryTextColor, 175);
        _openOutputFolderButton.Enabled = false;
        _openOutputFolderButton.Click += OpenOutputFolderButton_Click;
        _view3DModelButton = CreateActionButton("View 3D Model", RaisedColor, PrimaryTextColor, 145);
        _view3DModelButton.Enabled = false;
        _view3DModelButton.Margin = new Padding(0, 0, 8, 0);
        _view3DModelButton.Click += View3DModelButton_Click;
        _change3DViewerButton = CreateActionButton("Change 3D Viewer", RaisedColor, PrimaryTextColor, 115);
        _change3DViewerButton.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
        _change3DViewerButton.Margin = Padding.Empty;
        _change3DViewerButton.Click += Change3DViewerButton_Click;
        var openFolderPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = CardColor,
            Padding = new Padding(0, 8, 0, 0),
            Margin = Padding.Empty
        };
        openFolderPanel.Controls.Add(_openOutputFolderButton);
        openFolderPanel.Controls.Add(_view3DModelButton);
        openFolderPanel.Controls.Add(_change3DViewerButton);
        layout.Controls.Add(openFolderPanel, 0, 5);
        return card;
    }

    private void AddOutputPathField(TableLayoutPanel paths, int row, string label)
    {
        paths.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        paths.Controls.Add(new Label
        {
            Text = label,
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 2, 6, 2)
        }, 0, row);

        var path = new TextBox
        {
            ReadOnly = true,
            Dock = DockStyle.Fill,
            BackColor = RaisedColor,
            ForeColor = PrimaryTextColor,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 8F),
            Margin = new Padding(0, 2, 0, 2)
        };
        _outputPathFields.Add(label, path);
        paths.Controls.Add(path, 1, row);

        bool isDxf = label.Equals("DXF", StringComparison.Ordinal);
        var openButton = CreateActionButton(
            isDxf ? "View 2D Drawing" : "Open",
            RaisedColor,
            PrimaryTextColor,
            isDxf ? 128 : 86);
        openButton.Height = 34;
        openButton.Enabled = false;
        openButton.Margin = new Padding(4, 2, 0, 2);
        openButton.Click += (_, _) => OpenGeneratedFile(label);
        _openFileButtons.Add(label, openButton);
        paths.Controls.Add(openButton, 2, row);
    }

    private static Control CreateResultSection(string title, Control content)
    {
        var section = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 0, 0, 8),
            Padding = Padding.Empty
        };
        section.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        section.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        section.Controls.Add(new Label
        {
            Text = title,
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        section.Controls.Add(content, 0, 1);
        return section;
    }

    private static TextBox CreateReadOnlyTextArea(string text)
    {
        return new TextBox
        {
            Text = text,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BackColor = RaisedColor,
            ForeColor = PrimaryTextColor,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 8.5F),
            Margin = Padding.Empty
        };
    }

    private static Button CreateActionButton(string text, Color backColor, Color foreColor, int width)
    {
        var button = new Button
        {
            Text = text,
            Width = width,
            Height = 38,
            BackColor = backColor,
            ForeColor = foreColor,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            Margin = new Padding(0, 0, 10, 0)
        };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private async void GenerateButton_Click(object? sender, EventArgs e)
    {
        if (_isNaturalLanguageMode)
            await GenerateNaturalLanguageBracketAsync();
        else
            await GenerateBracketAsync(ReadBracketParameters(), isNaturalLanguage: false);
    }

    private async Task GenerateNaturalLanguageBracketAsync()
    {
        string originalPrompt = _naturalLanguageDescription.Text;
        string description = originalPrompt.Trim();
        _dfmResult.Text = "Not run yet.";
        _dfmResult.ForeColor = PrimaryTextColor;
        _generationStatus.Text = "Preparing natural-language extraction...";
        _generationStatus.ForeColor = MutedTextColor;
        _generationResults.Text = "Volume: -\r\nMass: -\r\nTotal holes: -";
        ClearOutputFiles();
        _lastOutputDirectory = null;
        _openOutputFolderButton.Enabled = false;

        if (description.Length == 0)
        {
            _naturalLanguageStatus.Text = "Enter a bracket description before generating.";
            _naturalLanguageStatus.ForeColor = Color.FromArgb(255, 143, 143);
            _parameterPreview.Text = "No parameter values were extracted.";
            _generationStatus.Text = "Enter a bracket description before generation.";
            _generationStatus.ForeColor = Color.FromArgb(255, 143, 143);
            return;
        }

        _naturalLanguageSource.Text = "Parameter source: Gemini AI";
        _naturalLanguageSource.ForeColor = MutedTextColor;
        _naturalLanguageStatus.Text = "Checking Gemini AI (attempt 1/2)...";
        _naturalLanguageStatus.ForeColor = MutedTextColor;
        _parameterPreview.Text = "Gemini AI extraction is in progress; local NLP will be used if needed.";
        _generationStatus.Text = "Checking Gemini AI (attempt 1/2)...";
        _generationStatus.ForeColor = MutedTextColor;
        SetGenerationInProgress(true);

        try
        {
            var extractionProgress = new Progress<string>(status =>
            {
                _naturalLanguageStatus.Text = status;
                _naturalLanguageStatus.ForeColor = MutedTextColor;
                _generationStatus.Text = status;
                _generationStatus.ForeColor = MutedTextColor;
                if (status == "Using local NLP...")
                    _naturalLanguageSource.Text = "Parameter source: Local rule-based NLP fallback";
            });
            NaturalLanguageExtractionResult result =
                await _naturalLanguageService.ExtractAsync(description, extractionProgress);

            _naturalLanguageSource.Text = string.IsNullOrWhiteSpace(result.SourceDisplayName)
                ? "Parameter source: Not resolved"
                : $"Parameter source: {result.SourceDisplayName}";

            if (!result.IsSuccess || result.NeedsClarification)
            {
                _naturalLanguageStatus.Text =
                    result.Failure == NaturalLanguageExtractionFailure.UnsupportedHoleDistribution &&
                    result.InvalidValues.Count > 0
                        ? result.InvalidValues[0]
                        : result.GeminiFallbackReason is null
                            ? "Clarification is required before a bracket can be generated."
                            : "Gemini was unavailable or incomplete; local NLP needs clarification.";
                _naturalLanguageStatus.ForeColor = Color.FromArgb(255, 143, 143);
                _naturalLanguageSource.ForeColor = MutedTextColor;
                _parameterPreview.Text = string.IsNullOrWhiteSpace(FormatExtractionIssues(result))
                    ? $"Could not extract complete parameters. {result.GeminiFallbackReason}"
                    : FormatExtractionIssues(result);
                _generationStatus.Text = "Parameter extraction needs clarification; no files were generated.";
                _generationStatus.ForeColor = Color.FromArgb(255, 143, 143);
                return;
            }

            _naturalLanguageStatus.Text = result.GeminiFallbackReason is null
                ? "Parameters extracted; validating the design before generation."
                : "Local NLP fallback completed; validating the design before generation.";
            _naturalLanguageStatus.ForeColor = Color.FromArgb(123, 214, 166);
            _naturalLanguageSource.ForeColor = Color.FromArgb(177, 201, 225);
            _parameterPreview.Text = FormatParameterPreview(result.Parameters!);
            await GenerateBracketAsync(
                result.Parameters!,
                isNaturalLanguage: true,
                originalNaturalLanguagePrompt: originalPrompt);
        }
        catch (Exception exception)
        {
            _naturalLanguageStatus.Text = $"Parameter extraction failed: {exception.Message}";
            _naturalLanguageStatus.ForeColor = Color.FromArgb(255, 143, 143);
            _naturalLanguageSource.Text = "Parameter source: Not available";
            _naturalLanguageSource.ForeColor = MutedTextColor;
            _parameterPreview.Text = "No parameter values were extracted.";
            _generationStatus.Text = $"Parameter extraction failed: {exception.Message}";
            _generationStatus.ForeColor = Color.FromArgb(255, 143, 143);
        }
        finally
        {
            SetGenerationInProgress(false);
        }
    }

    private async Task GenerateBracketAsync(
        BracketParameters bracket,
        bool isNaturalLanguage,
        string? originalNaturalLanguagePrompt = null)
    {
        string resultsRoot;
        try
        {
            resultsRoot = GetResultsRoot();
        }
        catch (Exception exception)
        {
            _generationStatus.Text = $"Could not prepare persistent results location: {exception.Message}";
            _generationStatus.ForeColor = Color.FromArgb(255, 143, 143);
            return;
        }

        SetGenerationInProgress(true);
        _lastOutputDirectory = null;
        _openOutputFolderButton.Enabled = false;
        _dfmResult.Text = "Validation is in progress...";
        _dfmResult.ForeColor = MutedTextColor;
        _generationStatus.Text = "Generating and saving this design...";
        _generationStatus.ForeColor = MutedTextColor;
        _generationResults.Text = "Volume: -\r\nMass: -\r\nTotal holes: -";
        ClearOutputFiles();
        if (isNaturalLanguage)
            _naturalLanguageStatus.Text = "Validating the extracted parameters and generating CAD files...";

        try
        {
            BracketGenerationOutput output = await Task.Run(
                () => _generationService.Generate(
                    bracket,
                    resultsRoot,
                    isNaturalLanguage ? DesignInputModes.NaturalLanguage : DesignInputModes.Manual,
                    isNaturalLanguage ? originalNaturalLanguagePrompt : null));

            _dfmResult.Text = "Passed.";
            _dfmResult.ForeColor = Color.FromArgb(123, 214, 166);
            _generationStatus.Text = "Generated successfully; design and history metadata saved.";
            _generationStatus.ForeColor = Color.FromArgb(123, 214, 166);
            _generationResults.Text =
                $"Volume: {output.Generation.VolumeMm3:N2} mm^3\r\n" +
                $"Mass: {output.Generation.MassGrams:N2} g\r\n" +
                $"Total holes: {output.Generation.HoleCount}";
            SetOutputFile("STL", output.Generation.StlPath);
            SetOutputFile("BREP", output.BrepPath);
            SetOutputFile("DXF", output.DxfPath);
            _lastOutputDirectory = output.OutputDirectory;
            _openOutputFolderButton.Enabled = true;
            if (isNaturalLanguage)
                _naturalLanguageStatus.Text = "Generation completed from the extracted parameters.";
        }
        catch (DesignRuleException exception)
        {
            _dfmResult.Text = string.Join(
                Environment.NewLine,
                exception.Violations.Select(violation => $"- {violation}"));
            _dfmResult.ForeColor = Color.FromArgb(255, 143, 143);
            _generationStatus.Text = "Generation stopped because the design failed DFM validation.";
            _generationStatus.ForeColor = Color.FromArgb(255, 143, 143);
            if (isNaturalLanguage)
            {
                _naturalLanguageStatus.Text = "DFM validation rejected the extracted design.";
                _naturalLanguageStatus.ForeColor = Color.FromArgb(255, 143, 143);
            }
        }
        catch (Exception exception)
        {
            _dfmResult.Text = "Passed before generation started.";
            _dfmResult.ForeColor = Color.FromArgb(123, 214, 166);
            _generationStatus.Text = $"Generation failed: {exception.Message}";
            _generationStatus.ForeColor = Color.FromArgb(255, 143, 143);
            if (isNaturalLanguage)
            {
                _naturalLanguageStatus.Text = $"Generation failed: {exception.Message}";
                _naturalLanguageStatus.ForeColor = Color.FromArgb(255, 143, 143);
            }
        }
        finally
        {
            SetGenerationInProgress(false);
        }
    }

    private void NaturalLanguageDescription_TextChanged(object? sender, EventArgs e)
    {
        _naturalLanguageSource.Text = "Parameter source: Not extracted";
        _naturalLanguageSource.ForeColor = MutedTextColor;
        _naturalLanguageStatus.Text = "Description changed. Generate to extract and validate the new parameters.";
        _naturalLanguageStatus.ForeColor = MutedTextColor;
        _parameterPreview.Text = "Extracted values will appear here when generation starts.";
    }

    private static string FormatParameterPreview(BracketParameters bracket)
    {
        return
            $"Vertical leg (L1): {bracket.Leg1LengthMm:0.##} mm\r\n" +
            $"Horizontal leg (L2): {bracket.Leg2LengthMm:0.##} mm\r\n" +
            $"Width (W): {bracket.WidthMm:0.##} mm\r\n" +
            $"Thickness (T): {bracket.ThicknessMm:0.##} mm\r\n" +
            $"Inner bend radius (R): {bracket.BendRadiusMm:0.##} mm\r\n" +
            $"Hole diameter (D): {bracket.HoleDiameterMm:0.##} mm\r\n" +
            $"Holes per leg (N): {bracket.HolesPerLeg}";
    }

    private static string FormatExtractionIssues(NaturalLanguageExtractionResult result)
    {
        var issues = new List<string>();
        if (result.MissingParameters.Count > 0)
        {
            issues.Add("Missing parameters:");
            issues.AddRange(result.MissingParameters.Select(name => $"  - {GetFriendlyParameterName(name)}"));
        }
        if (result.Conflicts.Count > 0)
        {
            issues.Add("Conflicting values:");
            issues.AddRange(result.Conflicts);
        }
        if (result.InvalidValues.Count > 0)
        {
            issues.Add("Invalid values:");
            issues.AddRange(result.InvalidValues.Select(error => $"  - {error}"));
        }
        if (result.GeminiFallbackReason is not null)
        {
            issues.Add($"Gemini status: {result.GeminiFallbackReason}");
        }
        return string.Join(Environment.NewLine, issues);
    }

    private static string GetFriendlyParameterName(string name) => name switch
    {
        nameof(BracketParameters.Leg1LengthMm) => "Vertical leg length (L1)",
        nameof(BracketParameters.Leg2LengthMm) => "Horizontal leg length (L2)",
        nameof(BracketParameters.WidthMm) => "Width (W)",
        nameof(BracketParameters.ThicknessMm) => "Thickness (T)",
        nameof(BracketParameters.BendRadiusMm) => "Inner bend radius (R)",
        nameof(BracketParameters.HoleDiameterMm) => "Hole diameter (D)",
        nameof(BracketParameters.HolesPerLeg) => "Holes per leg (N)",
        _ => name
    };

    private BracketParameters ReadBracketParameters()
    {
        return new BracketParameters
        {
            Leg1LengthMm = (double)_parameterInputs["L1"].Value,
            Leg2LengthMm = (double)_parameterInputs["L2"].Value,
            WidthMm = (double)_parameterInputs["Width"].Value,
            ThicknessMm = (double)_parameterInputs["Thickness"].Value,
            BendRadiusMm = (double)_parameterInputs["BendRadius"].Value,
            HoleDiameterMm = (double)_parameterInputs["HoleDiameter"].Value,
            HolesPerLeg = (int)_parameterInputs["HolesPerLeg"].Value
        };
    }

    private static string GetResultsRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CADAutomation.csproj")))
            {
                DirectoryInfo? projectParent = directory.Parent;
                if (projectParent is null)
                    break;
                return Path.Combine(projectParent.FullName, "CADAutomation_Results");
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            "Could not locate the CADAutomation project folder to determine the persistent results location.");
    }

    private void SetGenerationInProgress(bool isGenerating)
    {
        _generateButton.Enabled = !isGenerating;
        _resetButton.Enabled = !isGenerating;
        _openOutputFolderButton.Enabled = !isGenerating && _lastOutputDirectory is not null;
        _view3DModelButton.Enabled = !isGenerating && _generatedFilePaths.ContainsKey("STL");
        _change3DViewerButton.Enabled = !isGenerating;
        _naturalLanguageModeButton.Enabled = !isGenerating;
        _manualInputModeButton.Enabled = !isGenerating;
        _naturalLanguageDescription.Enabled = !isGenerating;
        foreach (KeyValuePair<string, Button> entry in _openFileButtons)
            entry.Value.Enabled = !isGenerating && _generatedFilePaths.ContainsKey(entry.Key);
        foreach (NumericUpDown input in _parameterInputs.Values)
            input.Enabled = !isGenerating;
        foreach (Button button in _navigationButtons.Values)
            button.Enabled = !isGenerating;
    }

    private void ResetBracketForm()
    {
        _parameterInputs["L1"].Value = 200;
        _parameterInputs["L2"].Value = 120;
        _parameterInputs["Width"].Value = 60;
        _parameterInputs["Thickness"].Value = 5;
        _parameterInputs["BendRadius"].Value = 4;
        _parameterInputs["HoleDiameter"].Value = 10;
        _parameterInputs["HolesPerLeg"].Value = 3;
        _dfmResult.Text = "Not run yet.";
        _dfmResult.ForeColor = PrimaryTextColor;
        _generationStatus.Text = "Ready to generate.";
        _generationStatus.ForeColor = MutedTextColor;
        _generationResults.Text = "Volume: -\r\nMass: -\r\nTotal holes: -";
        ClearOutputFiles();
        _lastOutputDirectory = null;
        _openOutputFolderButton.Enabled = false;
    }

    private void OpenOutputFolderButton_Click(object? sender, EventArgs e)
    {
        if (_lastOutputDirectory is null || !Directory.Exists(_lastOutputDirectory))
        {
            _generationStatus.Text = "The generated output folder is no longer available.";
            _generationStatus.ForeColor = Color.FromArgb(255, 143, 143);
            _openOutputFolderButton.Enabled = false;
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _lastOutputDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            _generationStatus.Text = $"Could not open the output folder: {exception.Message}";
            _generationStatus.ForeColor = Color.FromArgb(255, 143, 143);
        }
    }

    private void SetOutputFile(string fileType, string fullPath)
    {
        _generatedFilePaths[fileType] = fullPath;
        _outputPathFields[fileType].Text = ShortenPath(fullPath, 40);
        _outputPathFields[fileType].Tag = fullPath;
        _outputPathToolTip.SetToolTip(_outputPathFields[fileType], fullPath);
        _outputPathToolTip.SetToolTip(_openFileButtons[fileType], fullPath);
        _openFileButtons[fileType].Enabled = true;
    }

    private void ClearOutputFiles()
    {
        _generatedFilePaths.Clear();
        _view3DModelButton.Enabled = false;
        foreach (KeyValuePair<string, TextBox> entry in _outputPathFields)
        {
            entry.Value.Clear();
            entry.Value.Tag = null;
            _outputPathToolTip.SetToolTip(entry.Value, string.Empty);
        }

        foreach (KeyValuePair<string, Button> entry in _openFileButtons)
        {
            entry.Value.Enabled = false;
            _outputPathToolTip.SetToolTip(entry.Value, string.Empty);
        }
    }

    private static string ShortenPath(string path, int maxLength)
    {
        if (path.Length <= maxLength)
            return path;

        string fileName = Path.GetFileName(path);
        int suffixLength = Math.Min(fileName.Length + 1, maxLength - 1);
        return "..." + path.Substring(path.Length - suffixLength);
    }

    private void OpenGeneratedFile(string fileType)
    {
        if (!_generatedFilePaths.TryGetValue(fileType, out string? fullPath) ||
            !File.Exists(fullPath))
        {
            _generationStatus.Text = fileType == "STL"
                ? "The generated STL file is no longer available."
                : $"{fileType} output file is not available.";
            _generationStatus.ForeColor = Color.FromArgb(255, 143, 143);
            return;
        }

        if (fileType is "STL" or "DXF")
        {
            OpenCadFileWithViewer(fileType, fullPath);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = fullPath,
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            _generationStatus.Text = $"Could not open the {fileType} file: {exception.Message}";
            _generationStatus.ForeColor = Color.FromArgb(255, 143, 143);
        }
    }

    private void View3DModelButton_Click(object? sender, EventArgs e)
    {
        OpenGeneratedFile("STL");
    }

    private void OpenCadFileWithViewer(string fileType, string filePath)
    {
        string? viewerPath = ReadSavedStlViewerPath(out bool savedViewerWasInvalid);
        bool replacementWasRequested = false;
        if (savedViewerWasInvalid)
        {
            replacementWasRequested = true;
            DialogResult replaceResult = MessageBox.Show(
                this,
                "The saved viewer path is no longer valid. It has been cleared. Would you like to select another viewer?",
                "Saved viewer unavailable",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (replaceResult == DialogResult.Yes)
                viewerPath = SelectAndSaveStlViewer();
        }

        viewerPath ??= FindFreeCadExecutable();
        if (viewerPath is null)
        {
            if (!replacementWasRequested)
            {
                DialogResult locateResult = MessageBox.Show(
                    this,
                    $"FreeCAD was not found. Would you like to locate an application that can open {fileType} files?",
                    "CAD viewer not found",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (locateResult == DialogResult.Yes)
                    viewerPath = SelectAndSaveStlViewer();
            }
        }

        if (!IsAvailableExecutable(viewerPath))
        {
            ShowCadViewerUnavailableMessage(fileType);
            return;
        }

        string executablePath = viewerPath!;
        string? startupScriptPath = null;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                WorkingDirectory = Path.GetDirectoryName(executablePath)!,
                UseShellExecute = false
            };

            if (Path.GetFileName(executablePath).Equals("FreeCAD.exe", StringComparison.OrdinalIgnoreCase))
                ConfigureFreeCadProcessEnvironment(startInfo, executablePath);

            if (fileType == "DXF" &&
                Path.GetFileName(executablePath).Equals("FreeCAD.exe", StringComparison.OrdinalIgnoreCase))
            {
                startupScriptPath = CreateFreeCadDxfMacro(filePath);
                startInfo.ArgumentList.Add(startupScriptPath);
            }
            else if (fileType == "DXF" && IsAutoCadExecutable(executablePath))
            {
                startupScriptPath = CreateAutoCadDxfScript(filePath);
                startInfo.ArgumentList.Add("/b");
                startInfo.ArgumentList.Add(startupScriptPath);
            }
            else
            {
                startInfo.ArgumentList.Add(filePath);
            }

            using Process? process = Process.Start(startInfo);
            if (process is null)
                throw new InvalidOperationException("Windows did not start the selected application.");
        }
        catch (Exception exception)
        {
            string launchError = exception.Message;
            if (startupScriptPath is not null)
            {
                try
                {
                    File.Delete(startupScriptPath);
                }
                catch (Exception cleanupException) when (
                    cleanupException is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    launchError += $" The temporary startup file could not be removed: {cleanupException.Message}";
                }
            }

            SetActivePageStatus(
                $"Could not launch the application for {fileType}. The {fileType} is still saved and can be opened after installing a compatible viewer. {launchError}",
                Color.FromArgb(255, 143, 143));
        }
    }

    private static void ConfigureFreeCadProcessEnvironment(
        ProcessStartInfo startInfo,
        string executablePath)
    {
        startInfo.Environment.Remove("QT_PLUGIN_PATH");
        startInfo.Environment.Remove("QT_QPA_PLATFORM_PLUGIN_PATH");

        string? platformPluginDirectory = FindFreeCadPlatformPluginDirectory(executablePath);
        if (platformPluginDirectory is not null)
            startInfo.Environment["QT_QPA_PLATFORM_PLUGIN_PATH"] = platformPluginDirectory;

        string freeCadBinDirectory = Path.GetFullPath(Path.GetDirectoryName(executablePath)!);
        string[] inheritedPathEntries = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => path.Trim().Trim('"'))
            .Where(path => !IsWithinDirectory(path, AppContext.BaseDirectory))
            .Where(path => !PathsEqual(path, freeCadBinDirectory))
            .ToArray();

        startInfo.Environment["PATH"] = string.Join(
            Path.PathSeparator,
            new[] { freeCadBinDirectory }.Concat(inheritedPathEntries));
    }

    private static string? FindFreeCadPlatformPluginDirectory(string executablePath)
    {
        string executableDirectory = Path.GetFullPath(Path.GetDirectoryName(executablePath)!);
        string? parentDirectory = Directory.GetParent(executableDirectory)?.FullName;
        string[] installationDirectories = new[] { executableDirectory, parentDirectory }
            .Where(directory => directory is not null)
            .Select(directory => directory!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        string[] qtVersions = { "qt6", "qt5", "qt4", "qt" };
        IEnumerable<string> candidates = installationDirectories
            .SelectMany(directory =>
                qtVersions.Select(version =>
                    Path.Combine(directory, "lib", version, "plugins", "platforms"))
                .Append(Path.Combine(directory, "lib", "plugins", "platforms")))
            .Concat(new[]
            {
                Path.Combine(executableDirectory, "plugins", "platforms"),
                Path.Combine(executableDirectory, "platforms")
            });

        return candidates.FirstOrDefault(directory =>
            File.Exists(Path.Combine(directory, "qwindows.dll")));
    }

    private static bool IsWithinDirectory(string path, string directory)
    {
        try
        {
            string normalizedPath = Path.GetFullPath(path).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            string normalizedDirectory = Path.GetFullPath(directory).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);

            return PathsEqual(normalizedPath, normalizedDirectory) ||
                   normalizedPath.StartsWith(
                       normalizedDirectory + Path.DirectorySeparatorChar,
                       StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool PathsEqual(string firstPath, string secondPath)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(firstPath).TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar),
                Path.GetFullPath(secondPath).TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool IsAutoCadExecutable(string path)
    {
        string executableName = Path.GetFileName(path);
        return executableName.Equals("acad.exe", StringComparison.OrdinalIgnoreCase) ||
               executableName.Equals("acadlt.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static string CreateFreeCadDxfMacro(string dxfPath)
    {
        string macroPath = Path.Combine(
            Path.GetTempPath(),
            $"CADAutomation_{Guid.NewGuid():N}.FCMacro");
        string macro = string.Join(
            Environment.NewLine,
            "import os",
            $"macro_path = '{EscapePythonString(macroPath)}'",
            "try:",
            "    import FreeCAD as App",
            "    import FreeCADGui as Gui",
            "    import importDXF",
            "    doc = App.newDocument('CADAutomationDrawing')",
            $"    importDXF.insert('{EscapePythonString(dxfPath)}', doc.Name)",
            "    Gui.activeDocument().activeView().fitAll()",
            "finally:",
            "    try:",
            "        os.remove(macro_path)",
            "    except OSError:",
            "        pass");
        File.WriteAllText(macroPath, macro);
        return macroPath;
    }

    private static string CreateAutoCadDxfScript(string dxfPath)
    {
        string scriptPath = Path.Combine(
            Path.GetTempPath(),
            $"CADAutomation_{Guid.NewGuid():N}.scr");
        string script = string.Join(
            Environment.NewLine,
            "_.OPEN",
            $"\"{dxfPath}\"",
            "_.ZOOM",
            "_E",
            $"(vl-file-delete \"{EscapeAutoLispString(scriptPath)}\")");
        File.WriteAllText(scriptPath, script);
        return scriptPath;
    }

    private static string EscapePythonString(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal);

    private static string EscapeAutoLispString(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private void Change3DViewerButton_Click(object? sender, EventArgs e)
    {
        DialogResult choice = MessageBox.Show(
            this,
            "Choose Yes to select a different STL viewer, No to clear the saved viewer, or Cancel to keep the current setting.",
            "Change 3D Viewer",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);

        if (choice == DialogResult.Yes)
        {
            SelectAndSaveStlViewer();
        }
        else if (choice == DialogResult.No)
        {
            ClearSavedStlViewerPath();
        }
    }

    private string? SelectAndSaveStlViewer()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Select an STL viewer executable",
            Filter = "Executable files (*.exe)|*.exe",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return null;

        string viewerPath = dialog.FileName;
        if (!IsAvailableExecutable(viewerPath))
        {
            SetActivePageStatus("Select an existing .exe file for the STL viewer.", Color.FromArgb(255, 143, 143));
            return null;
        }

        try
        {
            SaveStlViewerPath(viewerPath);
            SetActivePageStatus("Saved STL viewer preference.", MutedTextColor);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            SetActivePageStatus(
                $"Could not save the STL viewer preference: {exception.Message}",
                Color.FromArgb(255, 143, 143));
        }

        return viewerPath;
    }

    private void ClearSavedStlViewerPath()
    {
        try
        {
            File.Delete(Path.Combine(Application.UserAppDataPath, "StlViewerPath.txt"));
            SetActivePageStatus(
                "Saved viewer cleared. FreeCAD will be detected automatically if installed.",
                MutedTextColor);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            SetActivePageStatus(
                $"Could not clear the saved STL viewer: {exception.Message}",
                Color.FromArgb(255, 143, 143));
        }
    }

    private void ShowCadViewerUnavailableMessage(string fileType)
    {
        string message = fileType == "STL"
            ? "The STL was generated successfully. Install an STL viewer to open it later."
            : "The DXF was generated successfully. Install a CAD application that supports DXF to open it later.";
        SetActivePageStatus(message, MutedTextColor);
        MessageBox.Show(this, message, "Viewer unavailable", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void SetActivePageStatus(string message, Color color)
    {
        if (string.Equals(_pageTitle.Text, "Design History", StringComparison.Ordinal) &&
            _designHistoryStatus is not null &&
            !_designHistoryStatus.IsDisposed)
        {
            _designHistoryStatus.Text = message;
            _designHistoryStatus.ForeColor = color;
            return;
        }

        if (_generationStatus is not null && !_generationStatus.IsDisposed)
        {
            _generationStatus.Text = message;
            _generationStatus.ForeColor = color;
        }
        else if (_pageDescription is not null && !_pageDescription.IsDisposed)
        {
            _pageDescription.Text = message;
            _pageDescription.ForeColor = color;
        }
    }

    private static bool IsAvailableExecutable(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase) &&
        File.Exists(path);

    private static string? ReadSavedStlViewerPath(out bool wasInvalid)
    {
        wasInvalid = false;
        string settingsPath = Path.Combine(Application.UserAppDataPath, "StlViewerPath.txt");
        try
        {
            if (!File.Exists(settingsPath))
                return null;

            string viewerPath = File.ReadAllText(settingsPath).Trim();
            if (IsAvailableExecutable(viewerPath))
                return viewerPath;

            wasInvalid = true;
            File.Delete(settingsPath);
            return null;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            wasInvalid = true;
            return null;
        }
    }

    private static void SaveStlViewerPath(string viewerPath)
    {
        Directory.CreateDirectory(Application.UserAppDataPath);
        File.WriteAllText(
            Path.Combine(Application.UserAppDataPath, "StlViewerPath.txt"),
            viewerPath);
    }

    private static string? FindFreeCadExecutable()
    {
        string[] installRoots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs")
        };

        foreach (string root in installRoots.Where(Directory.Exists))
        {
            IEnumerable<string> installDirectories;
            try
            {
                installDirectories = Directory.EnumerateDirectories(
                    root,
                    "FreeCAD*",
                    SearchOption.TopDirectoryOnly).ToArray();
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string installDirectory in installDirectories)
            {
                string[] candidates =
                {
                    Path.Combine(installDirectory, "bin", "FreeCAD.exe"),
                    Path.Combine(installDirectory, "FreeCAD.exe")
                };
                string? executable = candidates.FirstOrDefault(File.Exists);
                if (executable is not null)
                    return executable;
            }
        }

        foreach (RegistryHive hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using RegistryKey? appPathKey = baseKey.OpenSubKey(
                        @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\FreeCAD.exe");
                    if (appPathKey?.GetValue(null) is string registeredPath)
                    {
                        registeredPath = registeredPath.Trim().Trim('"');
                        if (string.Equals(
                                Path.GetFileName(registeredPath),
                                "FreeCAD.exe",
                                StringComparison.OrdinalIgnoreCase) &&
                            File.Exists(registeredPath))
                        {
                            return registeredPath;
                        }
                    }
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    continue;
                }
            }
        }

        return null;
    }

    private Control BuildPlaceholder(string page)
    {
        var placeholder = new Panel
        {
            Dock = DockStyle.Top,
            Height = 190,
            BackColor = CardColor,
            Padding = new Padding(28),
            Margin = Padding.Empty
        };
        placeholder.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleLeft,
            Text = page switch
            {
                "Design History" => "Design history will appear here when the desktop workflow is connected.",
                _ => "Application preferences will be available here in a later task."
            }
        });
        return placeholder;
    }
}
