using System.Drawing;
using UniversalPresence.Configuration;
using UniversalPresence.Infrastructure;
using UniversalPresence.Localization;

namespace UniversalPresence.Tray;

/// <summary>
/// Panel de estadísticas de escucha: totales, artistas/canciones más escuchados y los
/// últimos siete días, todo calculado desde history.jsonl (nada sale del equipo).
/// </summary>
public sealed class StatsForm : Form
{
    private readonly AppOptions _options;
    private readonly UiStrings _ui;
    private readonly ListeningHistoryService _history;
    private ThemePalette.Palette _palette;
    private Icon? _applicationIcon;

    private readonly ComboBox _rangeBox = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Width = 180,
        AccessibleName = "Period",
    };

    private readonly Label _playsValue = KpiValue("Plays");
    private readonly Label _hoursValue = KpiValue("Hours");
    private readonly Label _artistsValue = KpiValue("Artists");
    private readonly Label _tracksValue = KpiValue("Tracks");

    private readonly ListView _artistsList = MakeList("Top artists");
    private readonly ListView _tracksList = MakeList("Top tracks");
    private readonly ListView _daysList = MakeList("Last 7 days");

    private readonly Label _empty = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Color.FromArgb(110, 110, 110),
        Visible = false,
    };

    private readonly Label _weeklyValue = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        AutoSize = false,
        AutoEllipsis = true,
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point),
    };

    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            if (disposing)
            {
                var icon = _applicationIcon;
                _applicationIcon = null;
                try { icon?.Dispose(); } catch { }
            }
        }
    }

    public StatsForm(AppOptions options)
    {
        _options = options;
        _ui = UiStrings.For(options.Language);
        _history = new ListeningHistoryService(
            options.ListeningHistoryRetentionDays,
            options.ListeningHistoryMaxEntries);
        _palette = ThemePalette.For(options.DarkMode);

        Text = _ui["StatsTitle"];
        Font = new Font("Segoe UI", 9.75f, FontStyle.Regular, GraphicsUnit.Point);
        ClientSize = new Size(800, 600);
        MinimumSize = new Size(680, 480);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        MaximizeBox = true;
        MinimizeBox = false;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = _palette.PageBg;
        _applicationIcon = TrayIcons.GetApplicationIcon();
        Icon = _applicationIcon;

        _rangeBox.Items.Add(new RangeItem(_ui["StatsAllTime"], 0));
        _rangeBox.Items.Add(new RangeItem(_ui.T("StatsDays", 7), 7));
        _rangeBox.Items.Add(new RangeItem(_ui.T("StatsDays", 30), 30));
        _rangeBox.Items.Add(new RangeItem(_ui.T("StatsDays", 90), 90));
        _rangeBox.Items.Add(new RangeItem(_ui.T("StatsDays", 365), 365));
        _rangeBox.SelectedIndex = 1;
        _rangeBox.SelectedIndexChanged += (_, _) => RefreshStats();
        _rangeBox.AccessibleDescription = _ui["StatsRange"];

        var refreshButton = MakeButton(_ui["StatsRefresh"], "Refresh");
        refreshButton.Click += (_, _) => RefreshStats();

        var exportButton = MakeButton(_ui["StatsExport"], "Export");
        exportButton.Click += (_, _) => Export(json: false);

        var exportJsonButton = MakeButton(_ui["StatsExportJson"], "ExportJson");
        exportJsonButton.Click += (_, _) => Export(json: true);

        var closeButton = MakeButton(_ui["StatsClose"], "Close");
        closeButton.DialogResult = DialogResult.Cancel;
        closeButton.Click += (_, _) => Close();

        var topBar = new FlowLayoutPanel
        {
            Tag = "chrome",
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Padding = new Padding(18, 12, 18, 6),
            BackColor = _palette.PageBg,
        };
        topBar.Controls.Add(new Label
        {
            Text = _ui["StatsRange"],
            AutoSize = true,
            Margin = new Padding(0, 6, 8, 0),
        });
        topBar.Controls.Add(_rangeBox);
        topBar.Controls.Add(refreshButton);
        topBar.Controls.Add(exportButton);
        topBar.Controls.Add(exportJsonButton);
        topBar.Controls.Add(closeButton);

        var cards = new TableLayoutPanel
        {
            Tag = "chrome",
            Dock = DockStyle.Top,
            Height = 92,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(18, 4, 18, 10),
            BackColor = _palette.PageBg,
        };
        cards.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        for (var i = 0; i < 4; i++)
        {
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }

        cards.Controls.Add(MakeCard(_ui["StatsTotalPlays"], _playsValue), 0, 0);
        cards.Controls.Add(MakeCard(_ui["StatsTotalHours"], _hoursValue), 1, 0);
        cards.Controls.Add(MakeCard(_ui["StatsArtists"], _artistsValue), 2, 0);
        cards.Controls.Add(MakeCard(_ui["StatsTracks"], _tracksValue), 3, 0);

        _artistsList.Columns.Add("#", 40);
        _artistsList.Columns.Add(_ui["StatsArtists"], 240);
        _artistsList.Columns.Add(_ui["StatsTotalPlays"], 70);

        _tracksList.Columns.Add("#", 40);
        _tracksList.Columns.Add(_ui["StatsTracks"], 240);
        _tracksList.Columns.Add(_ui["StatsTotalPlays"], 70);

        _daysList.Columns.Add(_ui["StatsLast7Days"], 150);
        _daysList.Columns.Add(_ui["StatsTotalPlays"], 70);

        // Las columnas se ajustan al ancho real de cada tarjeta para no mostrar barra horizontal.
        foreach (var list in new[] { _artistsList, _tracksList, _daysList })
        {
            list.SizeChanged += (_, _) => FitColumns(list);
            FitColumns(list);
        }

        var lists = new TableLayoutPanel
        {
            Tag = "chrome",
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Padding = new Padding(18, 4, 18, 18),
            BackColor = _palette.PageBg,
        };
        lists.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33f));
        lists.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 67f));
        lists.RowCount = 1;
        lists.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var daysCard = MakeListCard(_ui["StatsLast7Days"], _daysList);
        var topCard = new TableLayoutPanel
        {
            Tag = "chrome",
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = _palette.PageBg,
            Margin = new Padding(10, 0, 0, 0),
        };
        topCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        topCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        topCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        topCard.Controls.Add(MakeListCard(_ui["StatsTopArtists"], _artistsList), 0, 0);
        topCard.Controls.Add(MakeListCard(_ui["StatsTopTracks"], _tracksList), 1, 0);

        lists.Controls.Add(daysCard, 0, 0);
        lists.Controls.Add(topCard, 1, 0);

        _empty.Text = _ui["StatsEmpty"];

        lists.Controls.Add(_empty, 0, 0);
        lists.SetColumnSpan(_empty, 2);
        _empty.BringToFront();

        var header = new Panel
        {
            Name = "HeaderPanel",
            Dock = DockStyle.Top,
            Height = 76,
            BackColor = _palette.Accent,
            Padding = new Padding(22, 14, 22, 12),
        };
        header.Paint += (_, e) => ThemePalette.PaintHeader(e.Graphics, header.ClientRectangle, _palette.Accent);
        header.Controls.Add(new Label
        {
            Text = _ui["StatsTitle"],
            Font = new Font("Segoe UI Semibold", 14.5f, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(22, 14),
            BackColor = Color.Transparent,
        });
        header.Controls.Add(new Label
        {
            Text = _ui["StatsSubtitle"],
            Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = Color.FromArgb(226, 230, 255),
            AutoSize = true,
            Location = new Point(24, 43),
            BackColor = Color.Transparent,
        });

        var weeklyPanel = new Panel
        {
            Name = "WeeklyPanel",
            Tag = "card",
            Dock = DockStyle.Top,
            Height = 42,
            Padding = new Padding(16, 8, 16, 8),
            BackColor = _palette.PageBg,
        };
        weeklyPanel.Paint += (_, e) => ThemePalette.PaintCard(e.Graphics, weeklyPanel.ClientSize, _palette.CardBg, _palette.BorderColor, 10f);
        weeklyPanel.SizeChanged += (_, _) => weeklyPanel.Invalidate();
        weeklyPanel.Controls.Add(_weeklyValue);

        var weeklyHost = new Panel
        {
            Tag = "chrome",
            Dock = DockStyle.Top,
            Height = 48,
            Padding = new Padding(18, 0, 18, 6),
            BackColor = _palette.PageBg,
        };
        weeklyHost.Controls.Add(weeklyPanel);

        Controls.Add(lists);
        Controls.Add(weeklyHost);
        Controls.Add(cards);
        Controls.Add(topBar);
        Controls.Add(header);

        AcceptButton = null;
        CancelButton = closeButton;

        ApplyTheme();
        RefreshStats();
    }

    private static Label KpiValue(string name) => new()
    {
        Text = "0",
        AutoSize = true,
        Font = new Font("Segoe UI", 18f, FontStyle.Bold, GraphicsUnit.Point),
        Margin = new Padding(0, 0, 0, 2),
        AccessibleName = name,
    };

    private static void FitColumns(ListView list)
    {
        var width = list.ClientSize.Width;
        if (width <= 0 || list.Columns.Count == 0)
        {
            return;
        }

        const int numberWidth = 34;
        const int countWidth = 58;
        const int slack = 4;

        if (list.Columns.Count >= 3)
        {
            list.Columns[0].Width = numberWidth;
            list.Columns[2].Width = countWidth;
            list.Columns[1].Width = Math.Max(90, width - numberWidth - countWidth - slack);
        }
        else
        {
            var last = list.Columns.Count - 1;
            list.Columns[last].Width = countWidth;
            list.Columns[0].Width = Math.Max(90, width - countWidth - slack);
        }
    }

    private static ListView MakeList(string name) => new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        HideSelection = false,
        BorderStyle = BorderStyle.None,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
        AccessibleName = name,
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point),
    };

    private static Button MakeButton(string text, string name) => new()
    {
        Text = text,
        AutoSize = true,
        MinimumSize = new Size(96, 30),
        Name = name,
        AccessibleName = text,
        FlatStyle = FlatStyle.Flat,
        Margin = new Padding(8, 2, 0, 4),
    };

    private Panel MakeCard(string caption, Label value)
    {
        var card = new Panel
        {
            Tag = "card",
            Dock = DockStyle.Fill,
            BackColor = _palette.PageBg,
            Margin = new Padding(0, 0, 8, 0),
            Padding = new Padding(14, 10, 14, 10),
        };
        card.Paint += (_, e) => ThemePalette.PaintCard(e.Graphics, card.ClientSize, _palette.CardBg, _palette.BorderColor, 12f);
        card.SizeChanged += (_, _) => card.Invalidate();

        var captionLabel = new Label
        {
            Text = caption,
            Dock = DockStyle.Top,
            AutoSize = true,
            Height = 18,
            ForeColor = _palette.MutedColor,
            BackColor = Color.Transparent,
            Tag = "muted",
        };

        value.Dock = DockStyle.Fill;
        value.BackColor = Color.Transparent;

        card.Controls.Add(value);
        card.Controls.Add(captionLabel);
        return card;
    }

    private Panel MakeListCard(string title, ListView list)
    {
        var card = new Panel
        {
            Tag = "card",
            Dock = DockStyle.Fill,
            BackColor = _palette.PageBg,
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(0, 0, 8, 0),
        };
        card.Paint += (_, e) => ThemePalette.PaintCard(e.Graphics, card.ClientSize, _palette.CardBg, _palette.BorderColor, 12f);
        card.SizeChanged += (_, _) => card.Invalidate();

        var heading = new Label
        {
            Text = title,
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 24,
            Font = new Font("Segoe UI Semibold", 10f, FontStyle.Regular, GraphicsUnit.Point),
            BackColor = Color.Transparent,
            Padding = new Padding(0, 0, 0, 4),
        };

        card.Controls.Add(list);
        card.Controls.Add(heading);
        return card;
    }

    private int SelectedDays =>
        _rangeBox.SelectedItem is RangeItem item ? item.Days : 7;

    private void RefreshStats()
    {
        var stats = _history.Compute(SelectedDays);

        _playsValue.Text = stats.Plays.ToString("N0");
        _hoursValue.Text = stats.Hours >= 10 ? stats.Hours.ToString("N0") : stats.Hours.ToString("0.0");
        _artistsValue.Text = stats.Artists.ToString("N0");
        _tracksValue.Text = stats.Tracks.ToString("N0");

        Fill(_artistsList, stats.TopArtists.Select(item => (item.Name, item.Count)));
        Fill(_tracksList, stats.TopTracks.Select(item => (item.Name, item.Count)));
        Fill(_daysList, stats.PerDay
            .OrderByDescending(day => day.Day)
            .Select(day => (day.Day.ToString("ddd d MMM"), day.Count)));

        _empty.Visible = stats.Plays == 0;

        var weekly = _history.ComputeWeekly();

        if (weekly.Plays == 0)
        {
            _weeklyValue.Text = _ui["StatsWeekEmpty"];
            return;
        }

        var line = _ui.T(
            "StatsWeekLine",
            weekly.Plays,
            weekly.Hours >= 10 ? weekly.Hours.ToString("N0") : weekly.Hours.ToString("0.0"),
            weekly.ActiveDays,
            string.IsNullOrWhiteSpace(weekly.TopTrack) ? weekly.TopArtist : weekly.TopTrack);

        // Comparar con la semana anterior solo tiene sentido si había algo con lo que comparar.
        if (weekly.PreviousPlays > 0)
        {
            var change = weekly.ChangePercent;
            line += " · " + _ui.T("StatsWeekChange", $"{change:+0;-0;0} %");
        }

        _weeklyValue.Text = line;
    }

    private static void Fill(ListView list, IEnumerable<(string Name, int Count)> rows)
    {
        // La lista de días no tiene columna «#»: el nombre va en la primera columna.
        var numbered = list.Columns.Count >= 3;

        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            var index = 1;
            foreach (var (name, count) in rows)
            {
                var item = new ListViewItem(numbered ? index.ToString() : name);
                if (numbered)
                {
                    item.SubItems.Add(name);
                }

                item.SubItems.Add(count.ToString("N0"));
                list.Items.Add(item);
                index++;
            }
        }
        finally
        {
            list.EndUpdate();
        }
    }

    private void Export(bool json)
    {
        using var dialog = new SaveFileDialog
        {
            Title = json ? _ui["StatsExportJson"] : _ui["StatsExport"],
            Filter = json ? "JSON (*.json)|*.json" : "CSV (*.csv)|*.csv",
            FileName = $"universal-presence-history-{DateTime.Now:yyyyMMdd}" + (json ? ".json" : ".csv"),
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            if (json)
            {
                _history.ExportJson(dialog.FileName);
            }
            else
            {
                _history.ExportCsv(dialog.FileName);
            }
            MessageBox.Show(
                this,
                _ui.T("StatsExportDone", dialog.FileName),
                _ui["StatsTitle"],
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                _ui.T("StatsExportFailed", ex.Message),
                _ui["StatsTitle"],
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void ApplyTheme()
    {
        _palette = ThemePalette.For(_options.DarkMode);

        BackColor = _palette.PageBg;
        ForeColor = _palette.TextColor;

        foreach (Control control in Controls)
        {
            ThemeControl(control, _palette);
        }
    }

    private static void ThemeControl(Control control, ThemePalette.Palette palette)
    {
        switch (control)
        {
            case Panel p when p.Name == "HeaderPanel":
                p.BackColor = palette.Accent;
                p.ForeColor = Color.White;
                foreach (Control child in p.Controls)
                {
                    if (child is Label lbl) lbl.ForeColor = Color.White;
                }
                return;
            case Panel p when (p.Tag as string) == "card":
                p.BackColor = palette.PageBg;
                p.ForeColor = palette.TextColor;
                p.Invalidate();
                break;
            case Panel or TableLayoutPanel or FlowLayoutPanel:
                control.BackColor = palette.PageBg;
                control.ForeColor = palette.TextColor;
                break;
            case ListView list:
                list.BackColor = palette.CardBg;
                list.ForeColor = palette.TextColor;
                break;
            case ComboBox or TextBox or NumericUpDown:
                control.BackColor = palette.FieldBg;
                control.ForeColor = palette.TextColor;
                break;
            case Button button:
                ThemePalette.StyleButton(button, palette);
                break;
            case Label label:
                label.BackColor = Color.Transparent;
                label.ForeColor = Equals(label.Tag, "muted")
                    ? palette.MutedColor
                    : palette.TextColor;
                break;
            default:
                control.BackColor = palette.PageBg;
                control.ForeColor = palette.TextColor;
                break;
        }

        foreach (Control child in control.Controls)
        {
            ThemeControl(child, palette);
        }
    }

    private sealed class RangeItem
    {
        public RangeItem(string text, int days)
        {
            Text = text;
            Days = days;
        }

        public string Text { get; }

        public int Days { get; }

        public override string ToString() => Text;
    }
}
