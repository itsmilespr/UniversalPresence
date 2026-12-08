using System.Drawing;
using System.Drawing.Drawing2D;
using UniversalPresence.Configuration;
using UniversalPresence.Infrastructure;
using UniversalPresence.Localization;
using UniversalPresence.Media;

namespace UniversalPresence.Tray;

/// <summary>
/// Ventana de configuración que se abre desde el menú del icono de la bandeja. Edita la
/// instancia viva de <see cref="AppOptions"/>, guarda config.json y pide al motor que
/// reaplique todo (incluido el reinicio del monitor SMTC) sin cerrar la aplicación.
///
/// La estructura es fija —cabecera, navegación lateral, contenido y pie— y vive aquí; cada
/// sección solo aporta los controles de su tarjeta. Así el aspecto se cambia en un sitio y
/// no hay que repetirlo en siete pestañas.
/// </summary>
public sealed class SettingsForm : Form
{
    private AppOptions _options;
    private Action _onSaved;
    private List<string> _ignored;
    private UiText _ui;
    private UiStrings _strings;
    private FlowLayoutPanel _navPanel = null!;
    private Panel _contentHost = null!;
    private Panel _headerPanel = null!;
    private Label _headerTitle = null!;
    private Label _headerSubtitle = null!;
    private Label _hintLabel = null!;
    private Button _saveButton = null!;
    private Button _cancelButton = null!;
    private readonly List<Button> _navButtons = new();
    private readonly List<Panel> _pages = new();
    private readonly HashSet<Control> _rounded = new();
    private readonly Font _navFont = new("Segoe UI", 9.75f, FontStyle.Regular, GraphicsUnit.Point);
    private readonly Font _navFontSelected = new("Segoe UI", 9.75f, FontStyle.Bold, GraphicsUnit.Point);
    private int _pageIndex;

    // --- Blacklist tab ----------------------------------------------------------
    private ListBox _ignoredList = null!;
    private TextBox _newPlayer = null!;
    private CheckedListBox _detectedPlayers = null!;
    private CheckBox _autoDownloadUpdates = null!;
    private bool _detectedLoading;

    // --- Behavior tab -----------------------------------------------------------
    private CheckBox _appendPlayer = null!;
    private CheckBox _usePlayerNameAsActivity = null!;
    private CheckBox _hideIfNoArtwork = null!;
    private CheckBox _startWithWindows = null!;
    private CheckBox _showProgress = null!;
    private NumericUpDown _pauseRefresh = null!;
    private CheckBox _darkMode = null!;
    private ComboBox _languageBox = null!;
    private string _selectedLanguage = "";
    private ComboBox _profileBox = null!;
    private TextBox _newProfileName = null!;

    // --- Paused tab -------------------------------------------------------------
    private CheckBox _showPausedMedia = null!;
    private CheckBox _pauseResetProgress = null!;
    private CheckBox _showPausedIcon = null!;
    private Control _pauseAssetKey = null!;
    private Control _appIconAssetKey = null!;

    // --- Presence tab -----------------------------------------------------------
    private CheckBox _showOverlay = null!;
    private CheckBox _gamingMode = null!;
    private CheckBox _showTrackChangeToast = null!;
    private CheckBox _globalHotkeys = null!;
    private CheckBox _listeningHistory = null!;
    private TextBox _detailsTemplateBox = null!;
    private TextBox _stateTemplateBox = null!;
    private TextBox _largeTextTemplateBox = null!;

    // --- Artwork tab ---
    private CheckBox _artworkEnabledCheck = null!;
    private ComboBox _artworkModeBox = null!;
    private ComboBox _uploadModeBox = null!;
    private TextBox _uploadUrlBox = null!;
    private TextBox _uploadApiKeyBox = null!;
    private CheckBox _iconOnlyCheck = null!;
    private TextBox _button1LabelBox = null!;
    private TextBox _button1UrlBox = null!;
    private TextBox _button2LabelBox = null!;
    private TextBox _button2UrlBox = null!;
    private NumericUpDown _historyDaysBox = null!;
    private NumericUpDown _historyEntriesBox = null!;

    // --- Last.fm tab ------------------------------------------------------------
    private TextBox _lastFmApiKeyBox = null!;
    private TextBox _lastFmSecretBox = null!;
    private TextBox _lastFmUserBox = null!;
    private TextBox _lastFmSessionKeyBox = null!;
    private CheckBox _lastFmNowPlayingBox = null!;

    // --- Avanzado ----------------------------------------------------------------
    private CheckBox _clearWhenIdle = null!;
    private NumericUpDown _idleSecondsBox = null!;
    private CheckBox _resyncDrift = null!;
    private ComboBox _channelBox = null!;
    private CheckBox _autoRollback = null!;
    private ListBox _overridesList = null!;
    private TextBox _overridePlayerBox = null!;
    private TextBox _overrideSourceBox = null!;
    private Dictionary<string, string> _overrides = new(StringComparer.OrdinalIgnoreCase);

    // --- Portada propia por canción ----------------------------------------------
    private ListBox _trackOverridesList = null!;
    private TextBox _trackArtistBox = null!;
    private TextBox _trackTitleBox = null!;
    private TextBox _trackSourceBox = null!;
    private Dictionary<string, string> _trackOverrides = new(StringComparer.OrdinalIgnoreCase);

    // --- Textos de presencia por reproductor --------------------------------------
    private ListBox _templatesList = null!;
    private TextBox _templatePlayerBox = null!;
    private TextBox _templateDetailsBox = null!;
    private TextBox _templateStateBox = null!;
    private Dictionary<string, PresenceTemplate> _templates = new(StringComparer.OrdinalIgnoreCase);

    // --- Portadas: subida ---------------------------------------------------------
    private CheckBox _optimizeUploads = null!;
    private CheckBox _fallbackHost = null!;
    private ComboBox _browserIconBox = null!;
    private Button _testHostButton = null!;

    private bool _cancelled;
    private bool _saved;

    // Paleta de la ventana. Solo hay un Ajustes abierto a la vez, así que ApplyTheme la
    // reescribe y las tarjetas leen estos campos al pintarse (y al reconstruirse).
    private static Color Accent = Color.FromArgb(88, 101, 242);
    private static Color AccentSoft = Color.FromArgb(238, 240, 255);
    private static Color CardBg = Color.White;
    private static Color PageBg = Color.FromArgb(246, 247, 251);
    private static Color NavBg = Color.FromArgb(251, 252, 255);
    private static Color BorderColor = Color.FromArgb(226, 230, 238);
    private static Color TextColor = Color.FromArgb(28, 32, 40);
    private static Color MutedColor = Color.FromArgb(112, 120, 134);
    private static Color FieldBg = Color.White;

    public SettingsForm(AppOptions options, Action onSaved)
    {
        _options = options;
        _selectedLanguage = string.IsNullOrWhiteSpace(options.Language) ? "en" : options.Language.Trim();
        _onSaved = onSaved;
        _ignored = options.IgnoredPlayers.ToList();
        _ui = UiText.For(options.Language);
        _strings = UiStrings.For(options.Language);
        _overrides = new Dictionary<string, string>(
            options.CoverOverrides ?? new Dictionary<string, string>(),
            StringComparer.OrdinalIgnoreCase);

        _trackOverrides = new Dictionary<string, string>(
            options.TrackCoverOverrides ?? new Dictionary<string, string>(),
            StringComparer.OrdinalIgnoreCase);

        _templates = new Dictionary<string, PresenceTemplate>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in options.PlayerTemplates ?? new Dictionary<string, PresenceTemplate>())
        {
            var template = pair.Value;
            if (template is not null && !string.IsNullOrWhiteSpace(pair.Key))
            {
                _templates[pair.Key] = PresenceTemplate.Create(template.Details, template.State, template.LargeText);
            }
        }

        Text = _ui.SettingsTitle;
        Font = new Font("Segoe UI", 9.75f, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = PageBg;
        ForeColor = TextColor;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        Icon = TrayIcons.Get(TrayVisualState.Playing);
        ApplyScreenAwareSize();

        // ---- Navegación lateral ------------------------------------------------
        _navPanel = new FlowLayoutPanel
        {
            Name = "NavPanel",
            Tag = "nav",
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = NavBg,
            Margin = new Padding(0),
            Padding = new Padding(12, 16, 12, 16),
        };

        _contentHost = new Panel
        {
            Tag = "chrome",
            Dock = DockStyle.Fill,
            BackColor = PageBg,
            Margin = new Padding(0),
        };

        // ---- Cabecera ----------------------------------------------------------
        _headerPanel = new Panel
        {
            Name = "HeaderPanel",
            Dock = DockStyle.Fill,
            BackColor = Accent,
            Margin = new Padding(0),
        };
        _headerPanel.Paint += (_, eventArgs) => PaintHeader(eventArgs.Graphics);

        _headerTitle = new Label
        {
            Text = _ui.AppName,
            Font = new Font("Segoe UI Semibold", 15f, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(26, 17),
            BackColor = Color.Transparent,
            Tag = "onaccent",
        };
        _headerSubtitle = new Label
        {
            Text = HeaderSubtitleText(),
            Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = Color.FromArgb(226, 230, 255),
            AutoSize = true,
            Location = new Point(28, 49),
            BackColor = Color.Transparent,
            Tag = "onaccent",
        };
        _headerPanel.Controls.Add(_headerTitle);
        _headerPanel.Controls.Add(_headerSubtitle);

        // ---- Pie: pista y botones ----------------------------------------------
        _hintLabel = new Label
        {
            Text = _ui.Hint,
            Dock = DockStyle.Fill,
            ForeColor = MutedColor,
            Padding = new Padding(26, 0, 12, 0),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            BackColor = PageBg,
            Margin = new Padding(0),
            Tag = "muted",
        };

        _saveButton = new Button
        {
            Name = "SaveButton",
            Text = _ui.Save,
            Size = new Size(112, 36),
            MinimumSize = new Size(112, 36),
            BackColor = Accent,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Semibold", 9.75f, FontStyle.Regular, GraphicsUnit.Point),
            Margin = new Padding(8, 0, 0, 0),
            Cursor = Cursors.Hand,
        };
        _saveButton.FlatAppearance.BorderSize = 0;

        _cancelButton = new Button
        {
            Text = _ui.Cancel,
            Size = new Size(112, 36),
            MinimumSize = new Size(112, 36),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.75f, FontStyle.Regular, GraphicsUnit.Point),
            Margin = new Padding(0),
            Cursor = Cursors.Hand,
        };

        _saveButton.Click += (_, _) =>
        {
            if (!SaveSettings()) return;
            _saved = true;
            DialogResult = DialogResult.OK;
            Close();
        };

        _cancelButton.Click += (_, _) =>
        {
            _cancelled = true;
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var footerButtons = new FlowLayoutPanel
        {
            Tag = "chrome",
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            BackColor = PageBg,
            Margin = new Padding(0),
            Padding = new Padding(0, 14, 24, 14),
        };
        footerButtons.Controls.Add(_cancelButton);
        footerButtons.Controls.Add(_saveButton);

        var footer = new TableLayoutPanel
        {
            Tag = "chrome",
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = PageBg,
            Margin = new Padding(0),
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(_hintLabel, 0, 0);
        footer.Controls.Add(footerButtons, 1, 0);
        footer.Paint += (_, eventArgs) => PaintDivider(eventArgs.Graphics, footer.ClientSize.Width);

        var body = new TableLayoutPanel
        {
            Tag = "chrome",
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = PageBg,
            Margin = new Padding(0),
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 226f));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        body.Controls.Add(_navPanel, 0, 0);
        body.Controls.Add(_contentHost, 1, 0);

        var root = new TableLayoutPanel
        {
            Tag = "chrome",
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 84f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64f));
        root.Controls.Add(_headerPanel, 0, 0);
        root.Controls.Add(body, 0, 1);
        root.Controls.Add(footer, 0, 2);

        Controls.Add(root);

        AddPage(_ui.PlayersTab, BuildPlayersTab());
        AddPage(_ui.BehaviorTab, BuildBehaviorTab());
        AddPage(_ui.PausedTab, BuildPausedTab());
        AddPage(_ui.PresenceTab, BuildPresenceTab());
        AddPage(_strings["SettingsArtworkTab"], BuildArtworkTab());
        AddPage(_ui.LastFmTab, BuildLastFmTab());
        AddPage(_strings["AdvancedTab"], BuildAdvancedTab());
        ShowPage(0);

        AcceptButton = _saveButton;
        CancelButton = _cancelButton;

        RefreshIgnoredList();
        ApplyTheme();
    }

    /// <summary>
    /// La ventana se ajusta a la pantalla: nunca más alta que el área de trabajo (la barra
    /// de tareas incluida) y con un mínimo que quepa en un portátil de 1366×768. El
    /// contenido de cada sección se desplaza, así que nada queda fuera de alcance.
    /// </summary>
    private static Rectangle WorkAreaForThisWindow()
    {
        try
        {
            // La pantalla donde está el cursor, no siempre la principal: en un equipo con
            // dos monitores el tamaño mínimo debe caber en el que se va a usar.
            return Screen.FromPoint(Cursor.Position).WorkingArea;
        }
        catch
        {
            return Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        }
    }

    private void ApplyScreenAwareSize()
    {
        var area = WorkAreaForThisWindow();

        var width = Math.Min(1060, Math.Max(660, area.Width - 60));
        var height = Math.Min(870, Math.Max(500, area.Height - 60));
        ClientSize = new Size(width, height);

        MinimumSize = new Size(
            Math.Min(780, Math.Max(600, area.Width - 120)),
            Math.Min(520, Math.Max(440, area.Height - 160)));
    }

    /// <summary>
    /// Añade una sección: su entrada en la navegación lateral y una tarjeta con scroll.
    /// El desplazamiento es por página, así que una ventana baja o una pantalla pequeña
    /// nunca esconde controles.
    /// </summary>
    private void AddPage(string title, Control content)
    {
        var page = new Panel
        {
            Tag = "page",
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = PageBg,
            Padding = new Padding(26, 22, 26, 26),
            Margin = new Padding(0),
            Visible = false,
        };

        var card = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = PageBg,
            Padding = new Padding(22, 20, 22, 22),
            Margin = new Padding(0),
            Tag = "card",
        };
        card.Paint += (_, eventArgs) => PaintCard(eventArgs.Graphics, card.ClientSize);
        card.SizeChanged += (_, _) =>
        {
            // AutoScroll de WinForms no mide los hijos con Dock: sin darle el alto a mano, una
            // tarjeta más alta que la ventana se recortaba en vez de desplazarse.
            var needed = card.Height + page.Padding.Vertical;
            if (page.AutoScrollMinSize.Height != needed)
            {
                page.AutoScrollMinSize = new Size(0, needed);
            }

            card.Invalidate();
        };

        content.Dock = DockStyle.Top;
        card.Controls.Add(content);
        page.Controls.Add(card);
        _contentHost.Controls.Add(page);

        var index = _pages.Count;
        _pages.Add(page);

        var button = new Button
        {
            Text = title,
            Tag = "nav",
            Width = 198,
            Height = 38,
            FlatStyle = FlatStyle.Flat,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(14, 0, 8, 0),
            Margin = new Padding(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            Font = _navFont,
            BackColor = Color.Transparent,
            UseVisualStyleBackColor = false,
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => ShowPage(index);

        _navButtons.Add(button);
        _navPanel.Controls.Add(button);
    }

    /// <summary>Muestra una sección y marca su entrada en la navegación.</summary>
    private void ShowPage(int index)
    {
        if (index < 0 || index >= _pages.Count)
        {
            return;
        }

        var changed = _pageIndex != index;
        _pageIndex = index;

        for (var i = 0; i < _pages.Count; i++)
        {
            _pages[i].Visible = i == index;
        }

        for (var i = 0; i < _navButtons.Count; i++)
        {
            var selected = i == index;
            var button = _navButtons[i];
            button.BackColor = selected ? AccentSoft : Color.Transparent;
            button.ForeColor = selected ? Accent : MutedColor;
            button.Font = selected ? _navFontSelected : _navFont;
        }

        // Solo al cambiar de sección: ApplyTheme vuelve a llamar aquí y no debe mover
        // la posición de lectura del usuario.
        if (changed)
        {
            _pages[index].AutoScrollPosition = Point.Empty;
        }
    }

    /// <summary>Cabecera con degradado del acento y un halo suave.</summary>
    private void PaintHeader(Graphics graphics)
    {
        if (SystemInformation.HighContrast)
        {
            return;
        }

        var rectangle = new Rectangle(0, 0, _headerPanel.Width, _headerPanel.Height);
        if (rectangle.Width <= 0 || rectangle.Height <= 0)
        {
            return;
        }

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new LinearGradientBrush(rectangle, Accent, ControlPaint.Dark(Accent, 0.22f), 0f);
        graphics.FillRectangle(brush, rectangle);

        using var glow = new SolidBrush(Color.FromArgb(26, 255, 255, 255));
        graphics.FillEllipse(glow, rectangle.Width - 260, -110, 300, 240);
    }

    /// <summary>Tarjeta redondeada con borde: el fondo de la página se ve en las esquinas.</summary>
    private static void PaintCard(Graphics graphics, Size size)
    {
        if (size.Width <= 2 || size.Height <= 2)
        {
            return;
        }

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = RoundedPath(new RectangleF(0.5f, 0.5f, size.Width - 1f, size.Height - 1f), 14f);
        using var fill = new SolidBrush(CardBg);
        graphics.FillPath(fill, path);
        using var pen = new Pen(BorderColor);
        graphics.DrawPath(pen, path);
    }

    /// <summary>Línea de un píxel que separa la cabecera y el pie del contenido.</summary>
    private static void PaintDivider(Graphics graphics, int width)
    {
        if (SystemInformation.HighContrast || width <= 0)
        {
            return;
        }

        using var pen = new Pen(BorderColor);
        graphics.DrawLine(pen, 0, 0, width, 0);
    }

    /// <summary>Esquinas redondeadas sin repintar: el control conserva su región al cambiar de tamaño.</summary>
    private void Rounded(Control control, int radius)
    {
        if (radius <= 0 || !_rounded.Add(control))
        {
            return;
        }

        void Update()
        {
            if (control.Width <= 0 || control.Height <= 0)
            {
                return;
            }

            using var path = RoundedPath(new RectangleF(0, 0, control.Width, control.Height), radius);
            control.Region = new Region(path);
        }

        Update();
        control.SizeChanged += (_, _) => Update();
    }

    private static GraphicsPath RoundedPath(RectangleF rectangle, float radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2f;

        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        return path;
    }

    private static CheckBox MakeCheck(string text, bool value, string name) => new CheckBox
    {
        Text = text,
        AutoSize = true,
        Checked = value,
        Name = name,
        Margin = new Padding(0, 0, 0, 8),
        Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point),
    };

    private Control BuildPlayersTab()
    {
        _ignoredList = new ListBox
        {
            Dock = DockStyle.Top,
            Height = 260,
            IntegralHeight = false,
            SelectionMode = SelectionMode.One,
            Name = "IgnoredList",
            Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point),
            BorderStyle = BorderStyle.FixedSingle,
        };

        _newPlayer = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = _ui.NewPlayerPlaceholder,
            Name = "NewPlayerBox",
            Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point),
        };

        var addButton = new Button { Text = _ui.Add, AutoSize = true, Name = "AddButton" };
        var removeButton = new Button { Text = _ui.Remove, AutoSize = true, Name = "RemoveButton" };
        addButton.Click += (_, _) => AddTypedPlayer();
        removeButton.Click += (_, _) => RemoveSelectedPlayer();

        var addLabel = new Label
        {
            Text = _ui.AddPlayerLabel + ":",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 8, 0),
        };

        var addRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 4,
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 0),
        };
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        addRow.Controls.Add(addLabel, 0, 0);
        addRow.Controls.Add(_newPlayer, 1, 0);
        addRow.Controls.Add(addButton, 2, 0);
        addRow.Controls.Add(removeButton, 3, 0);

        var hint = new Label
        {
            Text = _strings["SettingsPlayersHint"],
            Dock = DockStyle.Top,
            AutoSize = true,
            ForeColor = Color.FromArgb(90, 90, 90),
            Margin = new Padding(0, 10, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Italic, GraphicsUnit.Point),
        };

        _newPlayer.KeyDown += (_, eventArgs) =>
        {
            if (eventArgs.KeyCode != Keys.Enter) return;
            eventArgs.SuppressKeyPress = true;
            AddTypedPlayer();
        };

        _detectedPlayers = new CheckedListBox
        {
            Dock = DockStyle.Top,
            Height = 120,
            IntegralHeight = false,
            CheckOnClick = true,
            Name = "DetectedPlayersList",
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point),
        };
        _detectedPlayers.ItemCheck += (_, eventArgs) =>
        {
            if (_detectedLoading || eventArgs.Index < 0) return;
            if (_detectedPlayers.Items[eventArgs.Index] is not DetectedPlayer player) return;
            ApplyDetectedState(player, eventArgs.NewValue == CheckState.Checked);
        };

        var detectedHint = new Label
        {
            Text = _strings["DetectedPlayersHint"],
            Dock = DockStyle.Top,
            AutoSize = true,
            ForeColor = Color.FromArgb(90, 90, 90),
            Margin = new Padding(0, 8, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Italic, GraphicsUnit.Point),
        };

        var detectedEmpty = new Label
        {
            Text = _strings["DetectedPlayersEmpty"],
            Dock = DockStyle.Top,
            AutoSize = true,
            ForeColor = Color.FromArgb(120, 120, 120),
            Margin = new Padding(0, 4, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point),
        };

        var panel = Stack();
        AddRow(panel, _ignoredList);
        AddRow(panel, addRow);
        AddRow(panel, hint);
        AddRow(panel, Header(_strings["DetectedPlayersGroup"]));
        AddRow(panel, _detectedPlayers);
        AddRow(panel, detectedHint);

        RefreshDetectedPlayers();

        if (_detectedPlayers.Items.Count == 0)
        {
            AddRow(panel, detectedEmpty);
        }

        return panel;
    }

    private Control BuildBehaviorTab()
    {
        _appendPlayer = MakeCheck(_ui.AppendPlayer, _options.AppendPlayerToState, "AppendPlayerCheck");
        _usePlayerNameAsActivity = MakeCheck(_ui.UsePlayerNameAsActivity, _options.UsePlayerNameAsActivityName, "UsePlayerNameAsActivityCheck");
        _hideIfNoArtwork = MakeCheck(_ui.HideIfNoArtwork, _options.HideIfNoArtwork, "HideIfNoArtworkCheck");
        _startWithWindows = MakeCheck(_ui.StartWithWindows, _options.StartWithWindows, "StartWithWindowsCheck");
        _showProgress = MakeCheck(_ui.ShowProgress, _options.ShowProgress, "ShowProgressCheck");
        _darkMode = MakeCheck(_strings["SettingsDarkMode"], _options.DarkMode, "DarkModeCheck");
        _darkMode.CheckedChanged += (_, _) => ApplyTheme();

        var pauseLabel = new Label
        {
            Text = _ui.PauseRefreshLabel,
            AutoSize = true,
            Margin = new Padding(0, 8, 10, 0),
        };
        _pauseRefresh = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 120,
            Value = Math.Clamp(_options.PauseRefreshSeconds, 0, 120),
            Width = 70,
            Anchor = AnchorStyles.Left,
            Name = "PauseRefreshBox",
        };
        var pauseRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        pauseRow.Controls.Add(pauseLabel);
        pauseRow.Controls.Add(_pauseRefresh);

        // Idioma de la presencia y de la interfaz.
        var langLabel = new Label
        {
            Text = _strings["SettingsLanguageLabel"],
            AutoSize = true,
            Margin = new Padding(0, 0, 10, 4),
        };
        _languageBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 260,
            Name = "LanguageBox",
            Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point),
            Margin = new Padding(0, 0, 0, 8),
        };
        foreach (var (code, name) in LanguageOptions())
        {
            _languageBox.Items.Add(new LanguageItem(code, name));
        }
        var current = string.IsNullOrWhiteSpace(_selectedLanguage) ? "en" : _selectedLanguage.Trim().ToLowerInvariant();
        for (var i = 0; i < _languageBox.Items.Count; i++)
        {
            if (_languageBox.Items[i] is LanguageItem li
                && string.Equals(li.Code, current, StringComparison.OrdinalIgnoreCase))
            {
                _languageBox.SelectedIndex = i;
                break;
            }
        }
        if (_languageBox.SelectedIndex < 0) _languageBox.SelectedIndex = 0;

        _languageBox.SelectedIndexChanged += (_, _) =>
        {
            if (_languageBox.SelectedItem is not LanguageItem li) return;
            _selectedLanguage = li.Code;
            _ui = UiText.For(li.Code);
            _strings = UiStrings.For(li.Code);
            Text = _ui.SettingsTitle;
            ApplyLanguageToChrome();
            BeginInvoke(new Action(RebuildPages));
        };

        var panel = Stack();
        var header = new Label { Text = _ui.BehaviorGroup, AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Point), Margin = new Padding(0, 0, 0, 8) };
        AddRow(panel, header);
        AddRow(panel, langLabel);
        AddRow(panel, _languageBox);
        AddRow(panel, _appendPlayer);
        AddRow(panel, _usePlayerNameAsActivity);
        AddRow(panel, _hideIfNoArtwork);
        AddRow(panel, _startWithWindows);
        AddRow(panel, _showProgress);
        _autoDownloadUpdates = MakeCheck(
            _strings["AutoDownloadUpdates"],
            _options.AutoDownloadUpdates,
            "AutoDownloadUpdatesCheck");
        AddRow(panel, _autoDownloadUpdates);
        AddRow(panel, _darkMode);
        AddRow(panel, pauseRow);

        // Perfiles de configuración.
        var profileLabel = new Label { Text = _strings["SettingsProfileLabel"], AutoSize = true, Margin = new Padding(0, 8, 10, 4) };
        _profileBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Name = "ProfileBox" };
        _newProfileName = new TextBox { Width = 140, PlaceholderText = _strings["SettingsNewProfilePlaceholder"], Name = "NewProfileBox" };
        var switchButton = new Button { Text = _strings["SettingsProfileSwitch"], AutoSize = true, Name = "SwitchProfileButton" };
        var newButton = new Button { Text = _strings["SettingsProfileNew"], AutoSize = true, Name = "NewProfileButton" };
        var deleteButton = new Button { Text = _strings["SettingsProfileDelete"], AutoSize = true, Name = "DeleteProfileButton" };

        RefreshProfileList();

        switchButton.Click += (_, _) =>
        {
            if (_profileBox.SelectedItem is not string name) return;
            if (ProfileService.Switch(_options, name))
            {
                ReloadFromOptions();
                _onSaved();
                MessageBox.Show(this, _strings.T("SettingsProfileSwitched", name), _ui.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };
        newButton.Click += (_, _) =>
        {
            var name = _newProfileName.Text.Trim();
            if (name.Length == 0) return;
            try
            {
                ProfileService.Save(_options, name);
                ProfileService.Switch(_options, name);
                _newProfileName.Clear();
                ReloadFromOptions();
                _onSaved();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, _ui.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
        deleteButton.Click += (_, _) =>
        {
            if (_profileBox.SelectedItem is not string name || name == "default") return;
            ProfileService.Delete(name);
            RefreshProfileList();
        };

        var profileRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 0) };
        profileRow.Controls.Add(profileLabel);
        profileRow.Controls.Add(_profileBox);
        profileRow.Controls.Add(_newProfileName);
        profileRow.Controls.Add(switchButton);
        profileRow.Controls.Add(newButton);
        profileRow.Controls.Add(deleteButton);
        AddRow(panel, profileRow);

        return panel;
    }

    private Control BuildPausedTab()
    {
        _showPausedMedia = MakeCheck(_ui.ShowPausedMedia, _options.ShowPausedMedia, "ShowPausedMediaCheck");
        _pauseResetProgress = MakeCheck(_ui.PauseResetProgress, _options.PauseResetProgress, "PauseResetProgressCheck");
        _showPausedIcon = MakeCheck(_ui.ShowPausedIcon, _options.ShowPausedIcon, "ShowPausedIconCheck");

        _pauseAssetKey = CreateAssetKeyBox(_ui.PauseAssetKeyLabel, _options.PauseAssetKey, "PauseAssetKeyBox");
        _appIconAssetKey = CreateAssetKeyBox(_ui.AppIconAssetKeyLabel, _options.AppIconAssetKey, "AppIconAssetKeyBox");

        var panel = Stack();
        var header = new Label { Text = _ui.PausedGroup, AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Point), Margin = new Padding(0, 0, 0, 8) };
        AddRow(panel, header);
        AddRow(panel, _showPausedMedia);
        AddRow(panel, _pauseResetProgress);
        AddRow(panel, _showPausedIcon);
        AddRow(panel, _pauseAssetKey);
        AddRow(panel, _appIconAssetKey);
        return panel;
    }

    private Control BuildPresenceTab()
    {
        _showOverlay = MakeCheck(_strings["SettingsOverlayCheck"], _options.ShowOverlay, "ShowOverlayCheck");
        _gamingMode = MakeCheck(_strings["SettingsGamingModeCheck"], _options.GamingMode, "GamingModeCheck");
        _showTrackChangeToast = MakeCheck(_strings["SettingsTrackToastCheck"], _options.ShowTrackChangeToast, "ShowTrackChangeToastCheck");
        _globalHotkeys = MakeCheck(_strings["SettingsHotkeysCheck"], _options.GlobalHotkeys, "GlobalHotkeysCheck");
        _listeningHistory = MakeCheck(_strings["SettingsHistoryCheck"], _options.ListeningHistory, "ListeningHistoryCheck");

        _detailsTemplateBox = new TextBox { Text = _options.DetailsTemplate, Dock = DockStyle.Top, Name = "DetailsTemplateBox", Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point) };
        _stateTemplateBox = new TextBox { Text = _options.StateTemplate, Dock = DockStyle.Top, Name = "StateTemplateBox", Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point) };
        _largeTextTemplateBox = new TextBox { Text = _options.LargeTextTemplate, Dock = DockStyle.Top, Name = "LargeTextTemplateBox", Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point) };

        var panel = Stack();
        var header = new Label { Text = _strings["SettingsNewFeatures"], AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Point), Margin = new Padding(0, 0, 0, 8) };
        AddRow(panel, header);
        AddRow(panel, _showOverlay);
        AddRow(panel, _gamingMode);
        AddRow(panel, _showTrackChangeToast);
        AddRow(panel, _globalHotkeys);
        AddRow(panel, _listeningHistory);

        AddRow(panel, new Label { Text = _strings["SettingsTemplateDetailsLabel"], AutoSize = true, Margin = new Padding(0, 8, 0, 2), Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point) });
        AddRow(panel, _detailsTemplateBox);
        AddRow(panel, new Label { Text = _strings["SettingsTemplateStateLabel"], AutoSize = true, Margin = new Padding(0, 6, 0, 2), Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point) });
        AddRow(panel, _stateTemplateBox);
        AddRow(panel, new Label { Text = _strings["SettingsTemplateLargeLabel"], AutoSize = true, Margin = new Padding(0, 6, 0, 2), Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point) });
        AddRow(panel, _largeTextTemplateBox);

        // --- Textos propios de un reproductor concreto --------------------------
        _templatesList = new ListBox
        {
            Dock = DockStyle.Top,
            Height = 100,
            IntegralHeight = false,
            SelectionMode = SelectionMode.One,
            Name = "PlayerTemplatesList",
            AccessibleName = _strings["PlayerTemplatesGroup"],
            BorderStyle = BorderStyle.FixedSingle,
        };
        _templatesList.DoubleClick += (_, _) => LoadSelectedTemplate();

        _templatePlayerBox = new TextBox
        {
            Width = 240,
            PlaceholderText = _strings["PlayerTemplatePlayer"],
            Name = "PlayerTemplatePlayerBox",
            AccessibleName = _strings["PlayerTemplatePlayer"],
        };
        _templateDetailsBox = new TextBox
        {
            Width = 300,
            PlaceholderText = _strings["PlayerTemplateDetails"],
            Name = "PlayerTemplateDetailsBox",
            AccessibleName = _strings["PlayerTemplateDetails"],
        };
        _templateStateBox = new TextBox
        {
            Width = 300,
            PlaceholderText = _strings["PlayerTemplateState"],
            Name = "PlayerTemplateStateBox",
            AccessibleName = _strings["PlayerTemplateState"],
        };

        var addTemplate = new Button { Text = _ui.Add, AutoSize = true, Name = "AddTemplateButton" };
        addTemplate.Click += (_, _) => AddTemplate();

        var removeTemplate = new Button { Text = _ui.Remove, AutoSize = true, Name = "RemoveTemplateButton" };
        removeTemplate.Click += (_, _) => RemoveTemplate();

        var templateRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 6, 0, 0) };
        templateRow.Controls.Add(_templatePlayerBox);
        templateRow.Controls.Add(_templateDetailsBox);

        var templateRow2 = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 0) };
        templateRow2.Controls.Add(_templateStateBox);
        templateRow2.Controls.Add(addTemplate);
        templateRow2.Controls.Add(removeTemplate);

        AddRow(panel, Header(_strings["PlayerTemplatesGroup"]));
        AddRow(panel, _templatesList);
        AddRow(panel, templateRow);
        AddRow(panel, templateRow2);
        AddRow(panel, new Label
        {
            Text = _strings["PlayerTemplatesHint"],
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            ForeColor = Color.FromArgb(90, 90, 90),
            Margin = new Padding(0, 8, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Italic, GraphicsUnit.Point),
        });

        RefreshTemplates();
        return panel;
    }

    private Control BuildArtworkTab()
    {
        _artworkEnabledCheck = MakeCheck(_strings["SettingsArtworkReadCheck"], _options.Artwork.Enabled, "ArtworkEnabledCheck");
        _iconOnlyCheck = MakeCheck(_strings["SettingsIconOnlyCheck"], _options.Artwork.IconOnly, "IconOnlyCheck");
        _optimizeUploads = MakeCheck(_strings["OptimizeUploads"], _options.Artwork.OptimizeUploads, "OptimizeUploadsCheck");
        _fallbackHost = MakeCheck(_strings["FallbackHost"], _options.Artwork.AllowFallbackUploadHost, "FallbackHostCheck");

        var modeLabel = new Label { Text = _strings["SettingsArtworkModeLabel"], AutoSize = true, Margin = new Padding(0, 8, 10, 4) };
        _artworkModeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Name = "ArtworkModeBox" };
        foreach (var m in new[] { "Auto", "ExternalUrl", "Lookup", "DiscordAsset", "None" }) _artworkModeBox.Items.Add(m);
        _artworkModeBox.SelectedItem = _options.Artwork.Mode;
        if (_artworkModeBox.SelectedIndex < 0) _artworkModeBox.SelectedIndex = 0;

        var uploadLabel = new Label { Text = _strings["SettingsUploadModeLabel"], AutoSize = true, Margin = new Padding(0, 8, 10, 4) };
        _uploadModeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Name = "UploadModeBox" };
        foreach (var m in new[] { "None", "Catbox", "Imgur", "SelfHosted" }) _uploadModeBox.Items.Add(m);
        _uploadModeBox.SelectedItem = _options.Artwork.UploadMode;
        if (_uploadModeBox.SelectedIndex < 0) _uploadModeBox.SelectedIndex = 0;

        _uploadUrlBox = new TextBox { Text = _options.Artwork.UploadUrl, Dock = DockStyle.Top, Name = "UploadUrlBox", PlaceholderText = _strings["SettingsUploadUrlPlaceholder"] };
        _uploadApiKeyBox = new TextBox { Text = _options.Artwork.UploadApiKey, Dock = DockStyle.Top, Name = "UploadApiKeyBox", PlaceholderText = _strings["SettingsUploadKeyPlaceholder"] };

        _testHostButton = new Button
        {
            Text = _strings["CoverHostTest"],
            AutoSize = true,
            Name = "TestCoverHostButton",
            Margin = new Padding(0, 8, 0, 0),
        };
        _testHostButton.Click += async (_, _) => await TestCoverHostAsync();

        // Icono pequeño que se publica cuando suena música en un navegador.
        var browserIconLabel = new Label
        {
            Text = _strings["SettingsBrowserIconLabel"],
            AutoSize = true,
            Margin = new Padding(0, 14, 10, 4),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point),
        };
        _browserIconBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 240,
            Name = "BrowserIconBox",
            AccessibleName = _strings["SettingsBrowserIconLabel"],
        };
        _browserIconBox.Items.Add(new BrowserIconItem("Website", _strings["SettingsBrowserIconWebsite"]));
        _browserIconBox.Items.Add(new BrowserIconItem("Browser", _strings["SettingsBrowserIconBrowser"]));
        _browserIconBox.Items.Add(new BrowserIconItem("Application", _strings["SettingsBrowserIconApplication"]));
        SelectBrowserIcon(_options.BrowserIconSource);

        var browserIconHint = new Label
        {
            Text = _strings["SettingsBrowserIconHint"],
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(0, 8, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Italic, GraphicsUnit.Point),
        };

        _button1LabelBox = new TextBox { Text = _options.Button1Label, Dock = DockStyle.Top, Name = "Button1LabelBox", PlaceholderText = _strings["SettingsButton1LabelPlaceholder"] };
        _button1UrlBox = new TextBox { Text = _options.Button1Url, Dock = DockStyle.Top, Name = "Button1UrlBox", PlaceholderText = _strings["SettingsButton1UrlPlaceholder"] };
        _button2LabelBox = new TextBox { Text = _options.Button2Label, Dock = DockStyle.Top, Name = "Button2LabelBox", PlaceholderText = _strings["SettingsButton2LabelPlaceholder"] };
        _button2UrlBox = new TextBox { Text = _options.Button2Url, Dock = DockStyle.Top, Name = "Button2UrlBox", PlaceholderText = _strings["SettingsButton2UrlPlaceholder"] };

        var daysLabel = new Label { Text = _strings["SettingsHistoryDaysLabel"], AutoSize = true, Margin = new Padding(0, 8, 10, 4) };
        _historyDaysBox = new NumericUpDown { Minimum = 0, Maximum = 3650, Value = Math.Clamp(_options.ListeningHistoryRetentionDays, 0, 3650), Width = 80, Name = "HistoryDaysBox" };
        var entriesLabel = new Label { Text = _strings["SettingsHistoryEntriesLabel"], AutoSize = true, Margin = new Padding(0, 8, 10, 4) };
        _historyEntriesBox = new NumericUpDown { Minimum = 0, Maximum = 100000, Value = Math.Clamp(_options.ListeningHistoryMaxEntries, 0, 100000), Width = 90, Name = "HistoryEntriesBox" };

        var panel = Stack();
        AddRow(panel, _artworkEnabledCheck);
        AddRow(panel, _iconOnlyCheck);
        AddRow(panel, modeLabel);
        AddRow(panel, _artworkModeBox);
        AddRow(panel, uploadLabel);
        AddRow(panel, _uploadModeBox);
        AddRow(panel, new Label { Text = _strings["SettingsUploadUrlLabel"], AutoSize = true, Margin = new Padding(0, 8, 0, 2) });
        AddRow(panel, _uploadUrlBox);
        AddRow(panel, new Label { Text = _strings["SettingsUploadKeyLabel"], AutoSize = true, Margin = new Padding(0, 6, 0, 2) });
        AddRow(panel, _uploadApiKeyBox);
        AddRow(panel, new Label
        {
            Text = _strings["SettingsUploadKeyKeep"],
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(0, 4, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Italic, GraphicsUnit.Point),
        });
        AddRow(panel, _testHostButton);
        AddRow(panel, _optimizeUploads);
        AddRow(panel, _fallbackHost);
        AddRow(panel, browserIconLabel);
        AddRow(panel, _browserIconBox);
        AddRow(panel, browserIconHint);
        AddRow(panel, new Label { Text = _strings["SettingsButton1Heading"], AutoSize = true, Margin = new Padding(0, 10, 0, 2), Font = new Font("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point) });
        AddRow(panel, _button1LabelBox);
        AddRow(panel, _button1UrlBox);
        AddRow(panel, new Label { Text = _strings["SettingsButton2Heading"], AutoSize = true, Margin = new Padding(0, 8, 0, 2), Font = new Font("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point) });
        AddRow(panel, _button2LabelBox);
        AddRow(panel, _button2UrlBox);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 8, 0, 0) };
        row.Controls.Add(daysLabel);
        row.Controls.Add(_historyDaysBox);
        row.Controls.Add(entriesLabel);
        row.Controls.Add(_historyEntriesBox);
        AddRow(panel, row);
        return panel;
    }

    private Control BuildLastFmTab()
    {
        _lastFmApiKeyBox = new TextBox { Text = _options.LastFmApiKey, Dock = DockStyle.Top, Name = "LastFmApiKeyBox", PlaceholderText = "API key", Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point) };
        _lastFmSecretBox = new TextBox { Text = _options.LastFmSecret, Dock = DockStyle.Top, Name = "LastFmSecretBox", PlaceholderText = "Shared secret", Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point) };
        _lastFmUserBox = new TextBox { Text = _options.LastFmUser, Dock = DockStyle.Top, Name = "LastFmUserBox", PlaceholderText = _strings["SettingsLastFmUserPlaceholder"], Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point) };
        _lastFmSessionKeyBox = new TextBox { Text = _options.LastFmSessionKey, Dock = DockStyle.Top, Name = "LastFmSessionKeyBox", PlaceholderText = "Session key", Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point) };

        var panel = Stack();
        var header = new Label { Text = _strings["SettingsLastFmHeading"], AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Point), Margin = new Padding(0, 0, 0, 8) };
        AddRow(panel, header);
        AddRow(panel, new Label { Text = _strings["SettingsLastFmApiKeyLabel"], AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
        AddRow(panel, _lastFmApiKeyBox);
        AddRow(panel, new Label { Text = _strings["SettingsLastFmSecretLabel"], AutoSize = true, Margin = new Padding(0, 6, 0, 2) });
        AddRow(panel, _lastFmSecretBox);
        AddRow(panel, new Label { Text = _strings["SettingsLastFmUserLabel"], AutoSize = true, Margin = new Padding(0, 6, 0, 2) });
        AddRow(panel, _lastFmUserBox);
        AddRow(panel, new Label { Text = _strings["SettingsLastFmSessionLabel"], AutoSize = true, Margin = new Padding(0, 6, 0, 2) });
        AddRow(panel, _lastFmSessionKeyBox);

        _lastFmNowPlayingBox = MakeCheck(_strings["LastFmNowPlaying"], _options.LastFmNowPlaying, "LastFmNowPlayingCheck");
        _lastFmNowPlayingBox.Margin = new Padding(0, 10, 0, 4);
        AddRow(panel, _lastFmNowPlayingBox);

        var connectButton = new Button
        {
            Text = _strings["LastFmConnect"],
            AutoSize = true,
            MinimumSize = new Size(180, 32),
            Name = "LastFmConnectButton",
            AccessibleName = _strings["LastFmConnect"],
            Margin = new Padding(0, 6, 0, 6),
        };
        connectButton.Click += async (_, _) => await ConnectLastFmAsync();
        AddRow(panel, connectButton);

        AddRow(panel, new Label
        {
            Text = _strings["LastFmConnectHint"],
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            ForeColor = Color.FromArgb(90, 90, 90),
            Margin = new Padding(0, 6, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Italic, GraphicsUnit.Point),
        });
        return panel;
    }

    /// <summary>
    /// Autorización de Last.fm en dos pasos: se pide un token, se abre el navegador y, cuando
    /// el usuario confirma, se cambia el token por la session key. Nada que copiar a mano.
    /// </summary>
    private async Task ConnectLastFmAsync()
    {
        var apiKey = _lastFmApiKeyBox.Text.Trim();
        var secret = _lastFmSecretBox.Text.Trim();

        if (apiKey.Length == 0 || secret.Length == 0)
        {
            MessageBox.Show(this, _strings["LastFmMissingKeys"], _ui.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _options.LastFmApiKey = apiKey;
        _options.LastFmSecret = secret;

        using var log = Log.Create(_options, console: false);
        var service = new LastFmService(_options, log);

        try
        {
            var token = await service.RequestTokenAsync(CancellationToken.None);
            if (string.IsNullOrWhiteSpace(token))
            {
                MessageBox.Show(this, _strings.T("LastFmConnectFailed", "token"), _ui.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    LastFmService.AuthUrl(apiKey, token)) { UseShellExecute = true });
            }
            catch
            {
                // Si no hay navegador, el usuario puede copiar la URL del aviso.
            }

            var proceed = MessageBox.Show(this, _strings["LastFmAuthorize"], _ui.AppName,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Information);

            if (proceed != DialogResult.OK)
            {
                return;
            }

            var session = await service.CompleteSessionAsync(token, CancellationToken.None);
            if (session is null)
            {
                MessageBox.Show(this, _strings.T("LastFmConnectFailed", "auth.getSession"), _ui.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _lastFmUserBox.Text = session.Value.User;
            _lastFmSessionKeyBox.Text = session.Value.SessionKey;
            _options.LastFmUser = session.Value.User;
            _options.LastFmSessionKey = session.Value.SessionKey;

            MessageBox.Show(this, _strings.T("LastFmConnected", session.Value.User), _ui.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, _strings.T("LastFmConnectFailed", ex.Message), _ui.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private Control BuildAdvancedTab()
    {
        _clearWhenIdle = MakeCheck(_strings["ClearWhenIdle"], _options.ClearWhenIdle, "ClearWhenIdleCheck");

        var idleLabel = new Label
        {
            Text = _strings["IdleSecondsLabel"],
            AutoSize = true,
            Margin = new Padding(0, 2, 10, 0),
        };

        _idleSecondsBox = new NumericUpDown
        {
            Minimum = 30,
            Maximum = 86_400,
            Increment = 30,
            Value = Math.Clamp(_options.IdleSeconds, 30, 86_400),
            Width = 90,
            Name = "IdleSecondsBox",
            AccessibleName = _strings["IdleSecondsLabel"],
        };

        var idleRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 2, 0, 8),
        };
        idleRow.Controls.Add(idleLabel);
        idleRow.Controls.Add(_idleSecondsBox);

        _resyncDrift = MakeCheck(_strings["ResyncDrift"], _options.ResyncProgressDrift, "ResyncDriftCheck");

        var channelLabel = new Label
        {
            Text = _strings["UpdateChannelLabel"],
            AutoSize = true,
            Margin = new Padding(0, 4, 10, 0),
        };

        _channelBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 260,
            Name = "UpdateChannelBox",
            AccessibleName = _strings["UpdateChannelLabel"],
        };
        _channelBox.Items.Add(new ChannelItem("stable", _strings["ChannelStable"]));
        _channelBox.Items.Add(new ChannelItem("beta", _strings["ChannelBeta"]));
        _channelBox.SelectedIndex = _options.UpdateChannel == "beta" ? 1 : 0;

        var channelRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 2, 0, 8),
        };
        channelRow.Controls.Add(channelLabel);
        channelRow.Controls.Add(_channelBox);

        _autoRollback = MakeCheck(_strings["AutoRollback"], _options.AutoRollback, "AutoRollbackCheck");

        // --- Portada propia por aplicación ------------------------------------
        _overridesList = new ListBox
        {
            Dock = DockStyle.Top,
            Height = 110,
            IntegralHeight = false,
            SelectionMode = SelectionMode.One,
            Name = "OverridesList",
            AccessibleName = _strings["OverridesGroup"],
            BorderStyle = BorderStyle.FixedSingle,
        };
        _overridesList.DoubleClick += (_, _) => LoadSelectedOverride();

        _overridePlayerBox = new TextBox
        {
            Width = 190,
            PlaceholderText = _strings["OverridePlayer"],
            Name = "OverridePlayerBox",
            AccessibleName = _strings["OverridePlayer"],
        };

        _overrideSourceBox = new TextBox
        {
            Width = 250,
            PlaceholderText = _strings["OverrideSource"],
            Name = "OverrideSourceBox",
            AccessibleName = _strings["OverrideSource"],
        };

        var addOverride = new Button
        {
            Text = _strings["OverrideAdd"],
            AutoSize = true,
            Name = "AddOverrideButton",
            AccessibleName = _strings["OverrideAdd"],
        };
        addOverride.Click += (_, _) => AddOverride();

        var removeOverride = new Button
        {
            Text = _strings["OverrideRemove"],
            AutoSize = true,
            Name = "RemoveOverrideButton",
            AccessibleName = _strings["OverrideRemove"],
        };
        removeOverride.Click += (_, _) => RemoveOverride();

        var overrideRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 6, 0, 0),
        };
        overrideRow.Controls.Add(_overridePlayerBox);
        overrideRow.Controls.Add(_overrideSourceBox);
        overrideRow.Controls.Add(addOverride);
        overrideRow.Controls.Add(removeOverride);

        var overrideHint = new Label
        {
            Text = _strings["OverrideHint"],
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            ForeColor = Color.FromArgb(90, 90, 90),
            Margin = new Padding(0, 8, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Italic, GraphicsUnit.Point),
        };

        // --- Portada propia por canción ----------------------------------------
        _trackOverridesList = new ListBox
        {
            Dock = DockStyle.Top,
            Height = 100,
            IntegralHeight = false,
            SelectionMode = SelectionMode.One,
            Name = "TrackOverridesList",
            AccessibleName = _strings["TrackOverridesGroup"],
            BorderStyle = BorderStyle.FixedSingle,
        };
        _trackOverridesList.DoubleClick += (_, _) => LoadSelectedTrackOverride();

        _trackArtistBox = new TextBox
        {
            Width = 150,
            PlaceholderText = _strings["TrackArtist"],
            Name = "TrackArtistBox",
            AccessibleName = _strings["TrackArtist"],
        };
        _trackTitleBox = new TextBox
        {
            Width = 170,
            PlaceholderText = _strings["TrackTitle"],
            Name = "TrackTitleBox",
            AccessibleName = _strings["TrackTitle"],
        };
        _trackSourceBox = new TextBox
        {
            Width = 240,
            PlaceholderText = _strings["OverrideSource"],
            Name = "TrackSourceBox",
            AccessibleName = _strings["OverrideSource"],
        };

        var addTrackOverride = new Button
        {
            Text = _strings["OverrideAdd"],
            AutoSize = true,
            Name = "AddTrackOverrideButton",
            AccessibleName = _strings["OverrideAdd"],
        };
        addTrackOverride.Click += (_, _) => AddTrackOverride();

        var removeTrackOverride = new Button
        {
            Text = _strings["OverrideRemove"],
            AutoSize = true,
            Name = "RemoveTrackOverrideButton",
            AccessibleName = _strings["OverrideRemove"],
        };
        removeTrackOverride.Click += (_, _) => RemoveTrackOverride();

        var trackOverrideRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 6, 0, 0),
        };
        trackOverrideRow.Controls.Add(_trackArtistBox);
        trackOverrideRow.Controls.Add(_trackTitleBox);
        trackOverrideRow.Controls.Add(_trackSourceBox);
        trackOverrideRow.Controls.Add(addTrackOverride);
        trackOverrideRow.Controls.Add(removeTrackOverride);

        // --- Herramientas -------------------------------------------------------
        var statsButton = new Button
        {
            Text = _strings["OpenStats"],
            AutoSize = true,
            Name = "OpenStatsButton",
            AccessibleName = _strings["OpenStats"],
            Margin = new Padding(0, 4, 8, 0),
        };
        statsButton.Click += (_, _) =>
        {
            using var form = new StatsForm(_options);
            form.ShowDialog(this);
        };

        var restoreButton = new Button
        {
            Text = _strings["OpenBackup"],
            AutoSize = true,
            Name = "RestoreBackupButton",
            AccessibleName = _strings["OpenBackup"],
            Margin = new Padding(0, 4, 0, 0),
        };
        restoreButton.Click += (_, _) =>
        {
            var confirm = MessageBox.Show(this, _strings["BackupConfirm"], _ui.AppName,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (confirm != DialogResult.Yes)
            {
                return;
            }

            try
            {
                var path = Path.Combine(AppOptions.LocalDataDirectory, "command.txt");
                var temp = path + ".tmp";
                Directory.CreateDirectory(AppOptions.LocalDataDirectory);
                File.WriteAllText(temp, "restore-now");
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, _strings.T("BackupFailed", ex.Message), _ui.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        var toolsRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 6, 0, 0),
        };
        var logButton = new Button
        {
            Text = _strings["LogOpen"],
            AutoSize = true,
            Name = "OpenLogButton",
            AccessibleName = _strings["LogOpen"],
            Margin = new Padding(0, 4, 8, 0),
        };
        logButton.Click += (_, _) =>
        {
            using var form = new LogViewerForm(_options, Log.ForReading());
            form.ShowDialog(this);
        };

        toolsRow.Controls.Add(statsButton);
        toolsRow.Controls.Add(logButton);
        toolsRow.Controls.Add(restoreButton);

        var panel = Stack();

        AddRow(panel, Header(_strings["IdleGroup"]));
        AddRow(panel, _clearWhenIdle);
        AddRow(panel, idleRow);
        AddRow(panel, _resyncDrift);
        AddRow(panel, channelRow);
        AddRow(panel, _autoRollback);
        AddRow(panel, Header(_strings["OverridesGroup"]));
        AddRow(panel, _overridesList);
        AddRow(panel, overrideRow);
        AddRow(panel, overrideHint);
        AddRow(panel, Header(_strings["TrackOverridesGroup"]));
        AddRow(panel, _trackOverridesList);
        AddRow(panel, trackOverrideRow);
        AddRow(panel, new Label
        {
            Text = _strings["TrackOverrideHint"],
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            ForeColor = Color.FromArgb(90, 90, 90),
            Margin = new Padding(0, 8, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Italic, GraphicsUnit.Point),
        });
        AddRow(panel, Header(_strings["DiagnosticsGroup"]));
        AddRow(panel, toolsRow);

        RefreshOverrides();
        RefreshTrackOverrides();
        return panel;
    }

    /// <summary>
    /// Contenedor de una sola columna para las filas de una tarjeta. A diferencia de un
    /// FlowLayoutPanel, calcula bien su alto y estira los campos al ancho disponible.
    /// </summary>
    private static TableLayoutPanel Stack()
    {
        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 0,
            Margin = new Padding(0),
            BackColor = CardBg,
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        return stack;
    }

    private static void AddRow(TableLayoutPanel stack, Control control)
    {
        // Los campos de texto, listas y filas compuestas ocupan todo el ancho de la tarjeta;
        // casillas, etiquetas y botones conservan su tamaño natural.
        if (control is TextBox or ListBox or FlowLayoutPanel or TableLayoutPanel)
        {
            control.Dock = DockStyle.Top;
        }

        var margin = control.Margin;
        control.Margin = new Padding(margin.Left, margin.Top, margin.Right, Math.Max(margin.Bottom, 6));

        stack.RowCount++;
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(control, 0, stack.RowCount - 1);
    }

    private static Label Header(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Point),
        Margin = new Padding(0, 8, 0, 6),
    };

    private void AddOverride()
    {
        var player = _overridePlayerBox.Text.Trim();
        var source = _overrideSourceBox.Text.Trim();

        var isUrl = Uri.TryCreate(source, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps;

        if (player.Length == 0 || source.Length == 0 || (!isUrl && !File.Exists(source)))
        {
            MessageBox.Show(this, _strings["OverrideInvalid"], _ui.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _overrides[player] = source;
        _overridePlayerBox.Clear();
        _overrideSourceBox.Clear();
        RefreshOverrides();
    }

    private void RemoveOverride()
    {
        if (_overridesList.SelectedItem is not OverrideItem item)
        {
            return;
        }

        _overrides.Remove(item.Player);
        RefreshOverrides();
    }

    private void RefreshOverrides()
    {
        if (_overridesList is null)
        {
            return;
        }

        _overridesList.BeginUpdate();
        try
        {
            _overridesList.Items.Clear();
            foreach (var pair in _overrides.OrderBy(pair => pair.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                _overridesList.Items.Add(new OverrideItem(pair.Key, pair.Value));
            }
        }
        finally
        {
            _overridesList.EndUpdate();
        }
    }

    private void LoadSelectedOverride()
    {
        if (_overridesList.SelectedItem is not OverrideItem item)
        {
            return;
        }

        _overridePlayerBox.Text = item.Player;
        _overrideSourceBox.Text = item.Source;
    }

    private void AddTrackOverride()
    {
        var title = _trackTitleBox.Text.Trim();
        var artist = _trackArtistBox.Text.Trim();
        var source = _trackSourceBox.Text.Trim();

        var isUrl = Uri.TryCreate(source, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps;

        if (title.Length == 0 || source.Length == 0 || (!isUrl && !File.Exists(source)))
        {
            MessageBox.Show(this, _strings["TrackOverrideInvalid"], _ui.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // Sin artista la portada vale para ese título con cualquier intérprete.
        var key = artist.Length == 0 ? TextMatch.TitleKey(title) : TextMatch.TrackKey(artist, title);
        _trackOverrides[key] = source;
        _trackArtistBox.Clear();
        _trackTitleBox.Clear();
        _trackSourceBox.Clear();
        RefreshTrackOverrides();
    }

    private void RemoveTrackOverride()
    {
        if (_trackOverridesList.SelectedItem is not TrackOverrideItem item)
        {
            return;
        }

        _trackOverrides.Remove(item.Key);
        RefreshTrackOverrides();
    }

    private void LoadSelectedTrackOverride()
    {
        if (_trackOverridesList.SelectedItem is not TrackOverrideItem item)
        {
            return;
        }

        // Las entradas sin artista se guardan solo con el título: hay que distinguirlas o
        // al reeditar se cargaría el título en la casilla del artista.
        var parts = item.Key.Split('\u001f');
        _trackArtistBox.Text = parts.Length > 1 ? parts[0] : "";
        _trackTitleBox.Text = parts.Length > 1 ? parts[1] : parts[0];
        _trackSourceBox.Text = item.Source;
    }

    private void RefreshTrackOverrides()
    {
        if (_trackOverridesList is null)
        {
            return;
        }

        _trackOverridesList.BeginUpdate();
        try
        {
            _trackOverridesList.Items.Clear();
            foreach (var pair in _trackOverrides.OrderBy(pair => pair.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                _trackOverridesList.Items.Add(new TrackOverrideItem(pair.Key, pair.Value));
            }
        }
        finally
        {
            _trackOverridesList.EndUpdate();
        }
    }

    private void AddTemplate()
    {
        var player = _templatePlayerBox.Text.Trim();
        var details = _templateDetailsBox.Text.Trim();
        var state = _templateStateBox.Text.Trim();

        if (player.Length == 0 || (details.Length == 0 && state.Length == 0))
        {
            MessageBox.Show(this, _strings["PlayerTemplateInvalid"], _ui.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var existing = _templates.TryGetValue(player, out var previous) ? previous : null;

        _templates[player] = PresenceTemplate.Create(details, state, existing?.LargeText ?? "");
        _templatePlayerBox.Clear();
        _templateDetailsBox.Clear();
        _templateStateBox.Clear();
        RefreshTemplates();
    }

    private void RemoveTemplate()
    {
        if (_templatesList.SelectedItem is not TemplateItem item)
        {
            return;
        }

        _templates.Remove(item.Player);
        RefreshTemplates();
    }

    private void LoadSelectedTemplate()
    {
        if (_templatesList.SelectedItem is not TemplateItem item)
        {
            return;
        }

        _templatePlayerBox.Text = item.Player;
        _templateDetailsBox.Text = item.Template.Details;
        _templateStateBox.Text = item.Template.State;
    }

    private void RefreshTemplates()
    {
        if (_templatesList is null)
        {
            return;
        }

        _templatesList.BeginUpdate();
        try
        {
            _templatesList.Items.Clear();
            foreach (var pair in _templates.OrderBy(pair => pair.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                _templatesList.Items.Add(new TemplateItem(pair.Key, pair.Value));
            }
        }
        finally
        {
            _templatesList.EndUpdate();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs eventArgs)
    {
        if (!_saved && !_cancelled && eventArgs.CloseReason == CloseReason.UserClosing)
        {
            if (!SaveSettings())
            {
                eventArgs.Cancel = true;
                return;
            }
            _saved = true;
            DialogResult = DialogResult.OK;
        }
        base.OnFormClosing(eventArgs);
    }

    private static Control CreateAssetKeyBox(string label, string value, string name)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0, 0, 0, 8),
            Name = name + "Row",
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230f));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        panel.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 5, 8, 0),
            Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point),
        }, 0, 0);
        panel.Controls.Add(new TextBox
        {
            Text = value,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 0, 2),
            Name = name,
            Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point),
        }, 1, 0);
        return panel;
    }

    private static string AssetKeyText(Control row)
    {
        foreach (Control child in row.Controls)
        {
            if (child is TextBox box) return box.Text;
        }
        return "";
    }

    private void AddTypedPlayer()
    {
        var value = _newPlayer.Text.Trim();
        if (value.Length == 0) { _newPlayer.Focus(); return; }
        if (!AddPlayer(value))
        {
            MessageBox.Show(this, string.Format(_ui.AlreadyInList, value), _ui.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _newPlayer.Clear();
        _newPlayer.Focus();
    }

    private bool AddPlayer(string value)
    {
        if (_ignored.Any(existing => string.Equals(existing, value, StringComparison.OrdinalIgnoreCase)))
            return false;
        _ignored.Add(value);
        RefreshIgnoredList(value);
        return true;
    }

    private void RemoveSelectedPlayer()
    {
        if (_ignoredList.SelectedItem is not string selected) return;
        _ignored.RemoveAll(value => string.Equals(value, selected, StringComparison.OrdinalIgnoreCase));
        RefreshIgnoredList();
    }

    private void RefreshDetectedPlayers()
    {
        if (_detectedPlayers is null) return;

        _detectedLoading = true;
        try
        {
            _detectedPlayers.Items.Clear();
            foreach (var player in DetectedPlayerRegistry.Snapshot())
            {
                _detectedPlayers.Items.Add(player, !IsDetectedIgnored(player));
            }
        }
        finally
        {
            _detectedLoading = false;
        }
    }

    private bool IsDetectedIgnored(DetectedPlayer player) =>
        _ignored.Any(entry => player.Matches(entry));

    private void ApplyDetectedState(DetectedPlayer player, bool enabled)
    {
        if (enabled)
        {
            _ignored.RemoveAll(entry => player.Matches(entry));
        }
        else if (!IsDetectedIgnored(player))
        {
            _ignored.Add(string.IsNullOrWhiteSpace(player.Aumid) ? player.Name : player.Aumid);
        }

        RefreshIgnoredList();
    }

    private void RefreshIgnoredList(string? select = null)
    {
        _ignoredList.BeginUpdate();
        try
        {
            _ignoredList.Items.Clear();
            foreach (var value in _ignored.OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase))
                _ignoredList.Items.Add(value);
        }
        finally { _ignoredList.EndUpdate(); }
        if (!string.IsNullOrEmpty(select)) _ignoredList.SelectedItem = select;
    }

    private void ApplyTheme()
    {
        // Con alto contraste del sistema mandan los colores del sistema.
        if (SystemInformation.HighContrast)
        {
            Accent = SystemColors.Highlight;
            AccentSoft = SystemColors.Control;
            PageBg = SystemColors.Window;
            NavBg = SystemColors.Control;
            CardBg = SystemColors.Window;
            BorderColor = SystemColors.ControlDark;
            TextColor = SystemColors.WindowText;
            MutedColor = SystemColors.WindowText;
            FieldBg = SystemColors.Window;
        }
        else if (_darkMode is { Checked: true })
        {
            Accent = Color.FromArgb(122, 135, 255);
            AccentSoft = Color.FromArgb(46, 51, 78);
            PageBg = Color.FromArgb(23, 25, 31);
            NavBg = Color.FromArgb(28, 30, 37);
            CardBg = Color.FromArgb(33, 36, 43);
            BorderColor = Color.FromArgb(52, 56, 68);
            TextColor = Color.FromArgb(232, 234, 240);
            MutedColor = Color.FromArgb(150, 156, 170);
            FieldBg = Color.FromArgb(40, 43, 52);
        }
        else
        {
            Accent = Color.FromArgb(88, 101, 242);
            AccentSoft = Color.FromArgb(238, 240, 255);
            PageBg = Color.FromArgb(246, 247, 251);
            NavBg = Color.FromArgb(251, 252, 255);
            CardBg = Color.White;
            BorderColor = Color.FromArgb(226, 230, 238);
            TextColor = Color.FromArgb(28, 32, 40);
            MutedColor = Color.FromArgb(112, 120, 134);
            FieldBg = Color.White;
        }

        BackColor = PageBg;
        ForeColor = TextColor;

        _headerPanel.BackColor = Accent;
        _headerPanel.Invalidate();
        _navPanel.BackColor = NavBg;
        _navPanel.Invalidate();
        _contentHost.BackColor = PageBg;

        foreach (Control control in Controls)
        {
            ApplyThemeTo(control);
        }

        // Los botones de la navegación dependen de la sección activa.
        ShowPage(_pageIndex);
    }

    private void ApplyThemeTo(Control control)
    {
        switch (control)
        {
            case Button button when (button.Tag as string) == "nav":
                break;

            case Button button:
                button.UseVisualStyleBackColor = false;
                button.FlatStyle = FlatStyle.Flat;
                button.Cursor = Cursors.Hand;

                if (button.Name == "SaveButton")
                {
                    button.BackColor = Accent;
                    button.ForeColor = Color.White;
                    button.FlatAppearance.BorderSize = 0;
                    button.FlatAppearance.MouseOverBackColor = ControlPaint.Light(Accent, 0.18f);
                }
                else
                {
                    button.BackColor = CardBg;
                    button.ForeColor = TextColor;
                    button.FlatAppearance.BorderSize = 1;
                    button.FlatAppearance.BorderColor = BorderColor;
                    button.FlatAppearance.MouseOverBackColor = AccentSoft;
                }

                Rounded(button, 8);
                break;

            case GroupBox groupBox:
                groupBox.BackColor = CardBg;
                groupBox.ForeColor = TextColor;
                break;

            case TextBox textBox:
                textBox.BackColor = FieldBg;
                textBox.ForeColor = TextColor;
                break;

            case ListBox listBox:
                listBox.BackColor = FieldBg;
                listBox.ForeColor = TextColor;
                break;

            case NumericUpDown numeric:
                numeric.BackColor = FieldBg;
                numeric.ForeColor = TextColor;
                break;

            case ComboBox combo:
                combo.BackColor = FieldBg;
                combo.ForeColor = TextColor;
                break;

            case CheckBox check:
                check.BackColor = Color.Transparent;
                check.ForeColor = TextColor;
                break;

            case Label label when (label.Tag as string) == "onaccent":
                // Vive sobre la cabecera de color: su texto es blanco, no del tema.
                break;

            case Label label when (label.Tag as string) == "muted":
                label.BackColor = Color.Transparent;
                label.ForeColor = MutedColor;
                break;

            case Label label:
                label.BackColor = Color.Transparent;
                label.ForeColor = label.Font.Italic ? MutedColor : TextColor;
                break;

            case FlowLayoutPanel flow when (flow.Tag as string) == "nav":
                flow.BackColor = NavBg;
                break;

            case FlowLayoutPanel flow when (flow.Tag as string) == "chrome":
                flow.BackColor = PageBg;
                break;

            case FlowLayoutPanel flow:
                flow.BackColor = CardBg;
                flow.ForeColor = TextColor;
                break;

            case TableLayoutPanel table when (table.Tag as string) == "chrome":
                table.BackColor = PageBg;
                break;

            case TableLayoutPanel table:
                table.BackColor = CardBg;
                table.ForeColor = TextColor;
                break;

            case Panel panel when panel.Name == "HeaderPanel":
                panel.BackColor = Accent;
                panel.ForeColor = Color.White;
                break;

            case Panel panel when (panel.Tag as string) == "chrome":
                panel.BackColor = PageBg;
                break;

            case Panel panel when (panel.Tag as string) == "page":
                panel.BackColor = PageBg;
                break;

            case Panel panel when (panel.Tag as string) == "card":
                panel.BackColor = PageBg;
                panel.Invalidate();
                break;

            case Panel panel:
                panel.BackColor = CardBg;
                panel.ForeColor = TextColor;
                break;

            default:
                control.ForeColor = TextColor;
                break;
        }

        foreach (Control child in control.Controls)
        {
            ApplyThemeTo(child);
        }
    }

    private void RefreshProfileList()
    {
        if (_profileBox is null) return;
        _profileBox.Items.Clear();
        foreach (var name in ProfileService.List())
        {
            _profileBox.Items.Add(name);
        }
        var current = string.IsNullOrWhiteSpace(_options.ActiveProfile) ? "default" : _options.ActiveProfile;
        for (var i = 0; i < _profileBox.Items.Count; i++)
        {
            if (string.Equals(_profileBox.Items[i]?.ToString(), current, StringComparison.OrdinalIgnoreCase))
            {
                _profileBox.SelectedIndex = i;
                break;
            }
        }
        if (_profileBox.SelectedIndex < 0 && _profileBox.Items.Count > 0)
        {
            _profileBox.SelectedIndex = 0;
        }
    }

    /// <summary>
    /// Reconstruye las secciones con el idioma nuevo. Los controles anteriores se liberan:
    /// sin Dispose, cada cambio de idioma dejaba una ventana entera de controles vivos.
    /// </summary>
    private void RebuildPages()
    {
        var index = _pageIndex;

        _navPanel.Controls.Clear();
        _contentHost.Controls.Clear();

        foreach (var page in _pages)
        {
            page.Dispose();
        }

        _pages.Clear();
        _navButtons.Clear();

        AddPage(_ui.PlayersTab, BuildPlayersTab());
        AddPage(_ui.BehaviorTab, BuildBehaviorTab());
        AddPage(_ui.PausedTab, BuildPausedTab());
        AddPage(_ui.PresenceTab, BuildPresenceTab());
        AddPage(_strings["SettingsArtworkTab"], BuildArtworkTab());
        AddPage(_ui.LastFmTab, BuildLastFmTab());
        AddPage(_strings["AdvancedTab"], BuildAdvancedTab());

        ShowPage(Math.Clamp(index, 0, _pages.Count - 1));
        ApplyTheme();
    }

    /// <summary>Textos de la ventana que no viven dentro de las pestañas (idioma en caliente).</summary>
    private void ApplyLanguageToChrome()
    {
        _headerTitle.Text = _ui.AppName;
        _headerSubtitle.Text = HeaderSubtitleText();
        _hintLabel.Text = _ui.Hint;
        _saveButton.Text = _ui.Save;
        _cancelButton.Text = _ui.Cancel;
    }

    private string HeaderSubtitleText() =>
        $"{_ui.Settings.TrimEnd('…').Trim()} · v{typeof(SettingsForm).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"}";

    /// <summary>
    /// Reconstruye la ventana desde las opciones cargadas (cambio de perfil). Sin esto los
    /// controles seguían mostrando el perfil anterior y, al cerrar, lo sobrescribían con
    /// valores obsoletos.
    /// </summary>
    private void ReloadFromOptions()
    {
        _selectedLanguage = string.IsNullOrWhiteSpace(_options.Language) ? "en" : _options.Language.Trim();
        _ignored = _options.IgnoredPlayers.ToList();
        _overrides = new Dictionary<string, string>(_options.CoverOverrides, StringComparer.OrdinalIgnoreCase);
        _trackOverrides = new Dictionary<string, string>(_options.TrackCoverOverrides, StringComparer.OrdinalIgnoreCase);
        _templates = new Dictionary<string, PresenceTemplate>(StringComparer.OrdinalIgnoreCase);

        foreach (var pair in _options.PlayerTemplates)
        {
            if (pair.Value is not null && !string.IsNullOrWhiteSpace(pair.Key))
            {
                _templates[pair.Key] = PresenceTemplate.Create(
                    pair.Value.Details,
                    pair.Value.State,
                    pair.Value.LargeText);
            }
        }

        _ui = UiText.For(_selectedLanguage);
        _strings = UiStrings.For(_selectedLanguage);
        Text = _ui.SettingsTitle;
        ApplyLanguageToChrome();
        RebuildPages();
    }

    private bool SaveSettings()
    {
        var pending = _newPlayer.Text.Trim();
        if (pending.Length > 0) { AddPlayer(pending); _newPlayer.Clear(); }

        _options.IgnoredPlayers = _ignored.ToList();
        _options.AppendPlayerToState = _appendPlayer.Checked;
        _options.UsePlayerNameAsActivityName = _usePlayerNameAsActivity.Checked;
        _options.HideIfNoArtwork = _hideIfNoArtwork.Checked;
        _options.StartWithWindows = _startWithWindows.Checked;
        _options.AutoDownloadUpdates = _autoDownloadUpdates.Checked;
        _options.ShowProgress = _showProgress.Checked;
        _options.DarkMode = _darkMode.Checked;
        _options.PauseRefreshSeconds = (int)_pauseRefresh.Value;
        _options.ShowPausedMedia = _showPausedMedia.Checked;
        _options.PauseResetProgress = _pauseResetProgress.Checked;
        _options.ShowPausedIcon = _showPausedIcon.Checked;
        _options.PauseAssetKey = AssetKeyText(_pauseAssetKey);
        _options.AppIconAssetKey = AssetKeyText(_appIconAssetKey);
        _options.ShowOverlay = _showOverlay.Checked;
        _options.GamingMode = _gamingMode.Checked;
        _options.ShowTrackChangeToast = _showTrackChangeToast.Checked;
        _options.GlobalHotkeys = _globalHotkeys.Checked;
        _options.ListeningHistory = _listeningHistory.Checked;
        _options.Artwork.Enabled = _artworkEnabledCheck.Checked;
        _options.Artwork.IconOnly = _iconOnlyCheck.Checked;
        _options.Artwork.Mode = _artworkModeBox.SelectedItem?.ToString() ?? _options.Artwork.Mode;
        _options.Artwork.UploadMode = _uploadModeBox.SelectedItem?.ToString() ?? _options.Artwork.UploadMode;
        _options.Artwork.UploadUrl = _uploadUrlBox.Text.Trim();
        // Un campo vacío no borra la clave guardada: antes, guardar Ajustes sin tocar el token
        // lo eliminaba y las subidas dejaban de funcionar sin avisar.
        var uploadKey = _uploadApiKeyBox.Text.Trim();
        if (uploadKey.Length > 0 || string.IsNullOrEmpty(_options.Artwork.UploadApiKey))
        {
            _options.Artwork.UploadApiKey = uploadKey;
        }

        _options.BrowserIconSource = (_browserIconBox.SelectedItem as BrowserIconItem)?.Code ?? "Website";
        _options.Button1Label = _button1LabelBox.Text.Trim();
        _options.Button1Url = _button1UrlBox.Text.Trim();
        _options.Button2Label = _button2LabelBox.Text.Trim();
        _options.Button2Url = _button2UrlBox.Text.Trim();
        _options.ListeningHistoryRetentionDays = (int)_historyDaysBox.Value;
        _options.ListeningHistoryMaxEntries = (int)_historyEntriesBox.Value;
        _options.DetailsTemplate = _detailsTemplateBox.Text.Trim();
        _options.StateTemplate = _stateTemplateBox.Text.Trim();
        _options.LargeTextTemplate = _largeTextTemplateBox.Text.Trim();
        _options.LastFmApiKey = _lastFmApiKeyBox.Text.Trim();
        _options.LastFmSecret = _lastFmSecretBox.Text.Trim();
        _options.LastFmUser = _lastFmUserBox.Text.Trim();
        _options.LastFmSessionKey = _lastFmSessionKeyBox.Text.Trim();
        _options.LastFmNowPlaying = _lastFmNowPlayingBox.Checked;
        _options.ClearWhenIdle = _clearWhenIdle.Checked;
        _options.IdleSeconds = (int)_idleSecondsBox.Value;
        _options.ResyncProgressDrift = _resyncDrift.Checked;
        _options.UpdateChannel = (_channelBox.SelectedItem as ChannelItem)?.Code ?? "stable";
        _options.AutoRollback = _autoRollback.Checked;
        _options.CoverOverrides = new Dictionary<string, string>(_overrides, StringComparer.OrdinalIgnoreCase);
        _options.TrackCoverOverrides = new Dictionary<string, string>(_trackOverrides, StringComparer.OrdinalIgnoreCase);
        _options.PlayerTemplates = _templates.ToDictionary(
            pair => pair.Key,
            pair => PresenceTemplate.Create(pair.Value.Details, pair.Value.State, pair.Value.LargeText),
            StringComparer.OrdinalIgnoreCase);
        _options.Artwork.OptimizeUploads = _optimizeUploads.Checked;
        _options.Artwork.AllowFallbackUploadHost = _fallbackHost.Checked;
        _options.Language = string.IsNullOrWhiteSpace(_selectedLanguage) ? _options.Language : _selectedLanguage;
        _options.Normalize();

        try { _options.Save(); }
        catch (Exception ex)
        {
            MessageBox.Show(this, string.Format(_ui.SaveFailed, ex.Message), _ui.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        WindowsAutostart.Apply(_options.StartWithWindows);
        _onSaved();
        return true;
    }

    private void SelectBrowserIcon(string? code)
    {
        var wanted = (code ?? "Website").Trim();

        for (var i = 0; i < _browserIconBox.Items.Count; i++)
        {
            if (_browserIconBox.Items[i] is BrowserIconItem item
                && string.Equals(item.Code, wanted, StringComparison.OrdinalIgnoreCase))
            {
                _browserIconBox.SelectedIndex = i;
                return;
            }
        }

        _browserIconBox.SelectedIndex = 0;
    }

    /// <summary>
    /// Comprueba el host propio con lo que hay escrito ahora mismo en la ventana, sin
    /// guardar: sube una imagen de prueba y la borra. Un token mal pegado o una URL sin
    /// desplegar se descubren aquí, antes de quedarse sin carátulas.
    /// </summary>
    private async Task TestCoverHostAsync()
    {
        var previousText = _testHostButton.Text;

        _testHostButton.Enabled = false;
        _testHostButton.Text = _strings["CoverHostTesting"];
        UseWaitCursor = true;

        try
        {
            var (status, detail) = await CoverHostProbe.RunAsync(
                _uploadUrlBox.Text.Trim(),
                _uploadApiKeyBox.Text.Trim(),
                CancellationToken.None);

            var message = status switch
            {
                CoverHostProbeStatus.Ok => _strings["CoverHostProbeOk"],
                CoverHostProbeStatus.Unauthorized => _strings["CoverHostProbeUnauthorized"],
                CoverHostProbeStatus.MissingHost => _strings["CoverHostProbeMissingHost"],
                CoverHostProbeStatus.UploadFailed => _strings.T("CoverHostProbeFailed", detail),
                CoverHostProbeStatus.DeleteFailed => _strings.T("CoverHostProbeDeleteFailed", detail),
                _ => _strings.T("CoverHostProbeUnreachable", detail),
            };

            MessageBox.Show(
                this,
                message,
                _ui.AppName,
                MessageBoxButtons.OK,
                status == CoverHostProbeStatus.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        finally
        {
            UseWaitCursor = false;
            _testHostButton.Text = previousText;
            _testHostButton.Enabled = true;
        }
    }

    private static IEnumerable<(string Code, string Name)> LanguageOptions()
    {
        yield return ("en", "English");
        yield return ("es", "Español");
        yield return ("pt", "Português");
        yield return ("fr", "Français");
        yield return ("de", "Deutsch");
        yield return ("it", "Italiano");
        yield return ("nl", "Nederlands");
        yield return ("pl", "Polski");
        yield return ("ru", "Русский");
        yield return ("uk", "Українська");
        yield return ("tr", "Türkçe");
        yield return ("ja", "日本語");
        yield return ("ko", "한국어");
        yield return ("id", "Bahasa Indonesia");
        yield return ("sv", "Svenska");
        yield return ("cs", "Čeština");
        yield return ("zh", "简体中文");
        yield return ("zh-TW", "繁體中文");
    }

    private sealed class BrowserIconItem
    {
        public BrowserIconItem(string code, string name) { Code = code; Name = name; }
        public string Code { get; }
        public string Name { get; }
        public override string ToString() => Name;
    }

    private sealed class LanguageItem
    {
        public string Code { get; }
        public string Name { get; }
        public LanguageItem(string code, string name) { Code = code; Name = name; }
        public override string ToString() => Name;
    }

    private sealed class ChannelItem
    {
        public ChannelItem(string code, string name) { Code = code; Name = name; }
        public string Code { get; }
        public string Name { get; }
        public override string ToString() => Name;
    }

    private sealed class OverrideItem
    {
        public OverrideItem(string player, string source) { Player = player; Source = source; }
        public string Player { get; }
        public string Source { get; }
        public override string ToString() => $"{Player}  →  {Source}";
    }

    private sealed class TrackOverrideItem
    {
        public TrackOverrideItem(string key, string source) { Key = key; Source = source; }
        public string Key { get; }
        public string Source { get; }

        public override string ToString()
        {
            var parts = Key.Split('\u001f');

            // Clave solo por título: no hay separador y parts[0] es el título.
            var artist = parts.Length > 1 ? parts[0] : "";
            var title = parts.Length > 1 ? parts[1] : parts[0];
            var label = string.IsNullOrWhiteSpace(artist) ? title : $"{title} — {artist}";
            return $"{label}  →  {Source}";
        }
    }

    private sealed class TemplateItem
    {
        public TemplateItem(string player, PresenceTemplate template) { Player = player; Template = template; }
        public string Player { get; }
        public PresenceTemplate Template { get; }
        public override string ToString() => $"{Player}  →  {Template}";
    }
}