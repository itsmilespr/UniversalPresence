using System.Drawing;
using UniversalPresence.Configuration;
using UniversalPresence.Localization;

namespace UniversalPresence.Tray;

/// <summary>
/// Asistente de primera ejecución: idioma, arranque con Windows y un resumen de qué hace la
/// aplicación. Todo cabe en una ventana y se puede volver a cambiar en Configuración.
/// </summary>
public sealed class FirstRunForm : Form
{
    private readonly AppOptions _options;
    private readonly bool _discordRunning;
    private UiStrings _strings;

    private ThemePalette.Palette _palette;
    private Icon? _applicationIcon;

    private readonly Panel _header = new() { Dock = DockStyle.Top, Height = 76 };
    private readonly Label _title = new();
    private readonly Label _headerSub = new();
    private readonly Label _intro = new();
    private readonly Label _languageLabel = new();
    private readonly Label _optionsLabel = new();
    private readonly Label _coversLabel = new();
    private readonly Label _privacyLabel = new();
    private readonly Label _discordLabel = new();
    private readonly CheckBox _openSettings = new();
    private readonly Panel _card = new();
    private readonly Panel _footer = new();

    private readonly ComboBox _language = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Width = 240,
        AccessibleName = "Language",
    };

    private readonly CheckBox _autostart = new() { AutoSize = true };
    private readonly CheckBox _toasts = new() { AutoSize = true };
    private readonly CheckBox _history = new() { AutoSize = true };
    private readonly CheckBox _overlay = new() { AutoSize = true };
    private readonly Button _startButton = new() { AutoSize = true };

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

    public FirstRunForm(AppOptions options, bool discordRunning)
    {
        _options = options;
        _discordRunning = discordRunning;
        _strings = UiStrings.For(options.Language);
        _palette = ThemePalette.For(options.DarkMode);

        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.75f, FontStyle.Regular, GraphicsUnit.Point);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(560, 640);
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        DoubleBuffered = true;
        BackColor = _palette.PageBg;
        ForeColor = _palette.TextColor;
        _applicationIcon = TrayIcons.GetApplicationIcon();
        Icon = _applicationIcon;

        foreach (var (code, name) in LanguageCatalog())
        {
            _language.Items.Add(new LanguageItem(code, name));
        }

        SelectLanguage(string.IsNullOrWhiteSpace(options.Language) ? "en" : options.Language);

        _language.SelectedIndexChanged += (_, _) =>
        {
            if (_language.SelectedItem is LanguageItem item)
            {
                _strings = UiStrings.For(item.Code);
                RefreshTexts();
            }
        };

        _autostart.Checked = options.StartWithWindows;
        _autostart.AccessibleName = "Start with Windows";
        _toasts.Checked = options.ShowTrackChangeToast;
        _toasts.AccessibleName = "Track change notifications";
        _history.Checked = options.ListeningHistory;
        _history.AccessibleName = "Listening history";
        _overlay.Checked = options.ShowOverlay;
        _overlay.AccessibleName = "Floating overlay";

        _openSettings.Checked = false;
        _openSettings.AutoSize = true;

        _startButton.DialogResult = DialogResult.OK;
        _startButton.MinimumSize = new Size(148, 38);
        _startButton.Font = new Font("Segoe UI Semibold", 10f, FontStyle.Regular, GraphicsUnit.Point);
        ThemePalette.StyleButton(_startButton, _palette, primary: true);

        _header.BackColor = _palette.Accent;
        _header.Paint += (_, e) => ThemePalette.PaintHeader(e.Graphics, _header.ClientRectangle, _palette.Accent);

        _title.Font = new Font("Segoe UI Semibold", 14.5f, FontStyle.Regular, GraphicsUnit.Point);
        _title.ForeColor = Color.White;
        _title.BackColor = Color.Transparent;
        _title.AutoSize = true;
        _title.Location = new Point(24, 15);

        _headerSub.Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        _headerSub.ForeColor = Color.FromArgb(226, 230, 255);
        _headerSub.BackColor = Color.Transparent;
        _headerSub.AutoSize = true;
        _headerSub.Location = new Point(26, 44);
        _header.Controls.Add(_title);
        _header.Controls.Add(_headerSub);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(20, 16, 20, 14),
            BackColor = _palette.PageBg,
        };

        _card.Dock = DockStyle.Top;
        _card.AutoSize = true;
        _card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _card.Padding = new Padding(20, 18, 20, 18);
        _card.BackColor = _palette.PageBg;
        _card.Paint += (_, e) => ThemePalette.PaintCard(e.Graphics, _card.ClientSize, _palette.CardBg, _palette.BorderColor);

        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = _palette.CardBg,
        };

        foreach (var label in new[] { _intro, _coversLabel, _privacyLabel })
        {
            label.AutoSize = true;
            label.MaximumSize = new Size(470, 0);
            label.Margin = new Padding(0, 0, 0, 10);
            label.BackColor = Color.Transparent;
        }

        _intro.ForeColor = _palette.TextColor;
        _coversLabel.ForeColor = _palette.TextColor;
        _privacyLabel.ForeColor = _palette.MutedColor;

        _languageLabel.AutoSize = true;
        _languageLabel.ForeColor = _palette.TextColor;
        _languageLabel.BackColor = Color.Transparent;
        _languageLabel.Margin = new Padding(0, 4, 0, 4);

        _language.BackColor = _palette.FieldBg;
        _language.ForeColor = _palette.TextColor;
        _language.Margin = new Padding(0, 0, 0, 12);

        _optionsLabel.Font = new Font("Segoe UI Semibold", 10f, FontStyle.Regular, GraphicsUnit.Point);
        _optionsLabel.ForeColor = _palette.TextColor;
        _optionsLabel.BackColor = Color.Transparent;
        _optionsLabel.AutoSize = true;
        _optionsLabel.Margin = new Padding(0, 4, 0, 6);

        foreach (var check in new[] { _autostart, _toasts, _history, _overlay, _openSettings })
        {
            check.ForeColor = _palette.TextColor;
            check.BackColor = Color.Transparent;
            check.Margin = new Padding(0, 2, 0, 4);
        }

        _discordLabel.AutoSize = true;
        _discordLabel.MaximumSize = new Size(470, 0);
        _discordLabel.BackColor = Color.Transparent;
        _discordLabel.Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        _discordLabel.Margin = new Padding(0, 6, 0, 12);

        stack.Controls.Add(_intro);
        stack.Controls.Add(_languageLabel);
        stack.Controls.Add(_language);
        stack.Controls.Add(_optionsLabel);
        stack.Controls.Add(_autostart);
        stack.Controls.Add(_toasts);
        stack.Controls.Add(_history);
        stack.Controls.Add(_overlay);
        stack.Controls.Add(_discordLabel);
        stack.Controls.Add(_coversLabel);
        stack.Controls.Add(_privacyLabel);
        stack.Controls.Add(_openSettings);

        _card.Controls.Add(stack);
        body.Controls.Add(_card);

        _footer.Dock = DockStyle.Bottom;
        _footer.Height = 62;
        _footer.Padding = new Padding(22, 12, 22, 12);
        _footer.BackColor = _palette.PageBg;
        _footer.Paint += (_, e) => ThemePalette.PaintDivider(e.Graphics, _footer.ClientSize.Width, _palette.BorderColor);

        _startButton.Dock = DockStyle.Right;
        _footer.Controls.Add(_startButton);

        Controls.Add(body);
        Controls.Add(_footer);
        Controls.Add(_header);

        AcceptButton = _startButton;

        RefreshTexts();
    }

    /// <summary>El usuario pidió abrir la configuración al terminar el asistente.</summary>
    public bool OpenSettingsRequested => _openSettings.Checked;

    private void RefreshTexts()
    {
        Text = _strings["WizardTitle"];
        _title.Text = _strings["WizardTitle"];
        _headerSub.Text = $"Universal Presence · v{typeof(FirstRunForm).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"}";
        _intro.Text = _strings["WizardIntro"];
        _languageLabel.Text = _strings["WizardLanguage"] + ":";
        _optionsLabel.Text = _strings["WizardOptions"] + ":";
        _autostart.Text = UiText.For(CurrentLanguage()).StartWithWindows;
        _toasts.Text = ToastText(CurrentLanguage());
        _history.Text = HistoryText(CurrentLanguage());
        _overlay.Text = OverlayText(CurrentLanguage());
        _coversLabel.Text = _strings["WizardCovers"];
        _privacyLabel.Text = _strings["WizardPrivacy"];
        _openSettings.Text = _strings["WizardOpenSettings"];
        _startButton.Text = _strings["WizardStart"];

        if (_options.DiscordClientId.Length == 0)
        {
            _discordLabel.Text = _strings["WizardDiscordDisabled"];
            _discordLabel.ForeColor = _palette.WarningColor;
        }
        else if (_discordRunning)
        {
            _discordLabel.Text = _strings["WizardDiscordOk"];
            _discordLabel.ForeColor = _palette.SuccessColor;
        }
        else
        {
            _discordLabel.Text = _strings["WizardDiscordMissing"];
            _discordLabel.ForeColor = _palette.WarningColor;
        }
    }

    private string CurrentLanguage() =>
        _language.SelectedItem is LanguageItem item ? item.Code : "en";

    // Tres textos que ya existen en UiText (18 idiomas) se reaprovechan en el asistente.
    private static string ToastText(string language) => language switch
    {
        "es" => "Mostrar un aviso al cambiar de canción",
        "pt" => "Mostrar aviso ao mudar de faixa",
        "fr" => "Afficher une notification au changement de piste",
        "de" => "Bei Titelwechsel benachrichtigen",
        "it" => "Mostra un avviso al cambio brano",
        "nl" => "Melding tonen bij een nieuw nummer",
        "pl" => "Pokazuj powiadomienie przy zmianie utworu",
        "ru" => "Показывать уведомление при смене трека",
        "uk" => "Показувати сповіщення про зміну треку",
        "tr" => "Şarkı değişince bildirim göster",
        "ja" => "曲が変わったら通知を表示",
        "ko" => "곡이 바뀌면 알림 표시",
        "id" => "Tampilkan notifikasi saat lagu berganti",
        "sv" => "Visa avis när låten byts",
        "cs" => "Zobrazit oznámení při změně skladby",
        _ when language.StartsWith("zh", StringComparison.Ordinal) => "换歌时显示提示",
        _ => "Show a notification when the track changes",
    };

    private static string HistoryText(string language) => language switch
    {
        "es" => "Guardar historial de escucha",
        "pt" => "Guardar histórico de audição",
        "fr" => "Conserver l'historique d'écoute",
        "de" => "Hörverlauf speichern",
        "it" => "Salva la cronologia di ascolto",
        "nl" => "Luistergeschiedenis bewaren",
        "pl" => "Zapisuj historię słuchania",
        "ru" => "Сохранять историю прослушивания",
        "uk" => "Зберігати історію прослуховування",
        "tr" => "Dinleme geçmişini kaydet",
        "ja" => "再生履歴を保存",
        "ko" => "청취 기록 저장",
        "id" => "Simpan riwayat mendengarkan",
        "sv" => "Spara lyssningshistorik",
        "cs" => "Ukládat historii poslechu",
        _ when language.StartsWith("zh", StringComparison.Ordinal) => "保存收听记录",
        _ => "Keep a listening history",
    };

    private static string OverlayText(string language) => language switch
    {
        "es" => "Mostrar la ventana flotante «now playing»",
        "pt" => "Mostrar a janela flutuante «now playing»",
        "fr" => "Afficher la fenêtre flottante « lecture en cours »",
        "de" => "Schwebendes „Now playing“-Fenster anzeigen",
        "it" => "Mostra la finestra flottante «now playing»",
        "nl" => "Zwevend „now playing“-venster tonen",
        "pl" => "Pokaż pływające okno „teraz grane”",
        "ru" => "Показывать плавающее окно «сейчас играет»",
        "uk" => "Показувати плаваюче вікно «зараз грає»",
        "tr" => "Yüzen «şimdi çalıyor» penceresini göster",
        "ja" => "フローティング「再生中」ウィンドウを表示",
        "ko" => "플로팅 «재생 중» 창 표시",
        "id" => "Tampilkan jendela melayang «now playing»",
        "sv" => "Visa flytande «spelas nu»-fönster",
        "cs" => "Zobrazit plovoucí okno „právě hraje“",
        _ when language.StartsWith("zh", StringComparison.Ordinal) => "显示悬浮「正在播放」窗口",
        _ => "Show a floating “now playing” window",
    };

    private void SelectLanguage(string code)
    {
        var wanted = code.Trim().ToLowerInvariant();
        for (var i = 0; i < _language.Items.Count; i++)
        {
            if (_language.Items[i] is LanguageItem item
                && string.Equals(item.Code, wanted, StringComparison.OrdinalIgnoreCase))
            {
                _language.SelectedIndex = i;
                return;
            }
        }

        _language.SelectedIndex = 0;
    }

    public void Apply()
    {
        _options.Language = CurrentLanguage();
        _options.StartWithWindows = _autostart.Checked;
        _options.ShowTrackChangeToast = _toasts.Checked;
        _options.ListeningHistory = _history.Checked;
        _options.ShowOverlay = _overlay.Checked;
        _options.FirstRunCompleted = true;
        _options.Normalize();

        try { _options.Save(); } catch { }

        WindowsAutostart.Apply(_options.StartWithWindows);
    }

    private static IEnumerable<(string Code, string Name)> LanguageCatalog()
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

    private sealed class LanguageItem
    {
        public LanguageItem(string code, string name)
        {
            Code = code;
            Name = name;
        }

        public string Code { get; }

        public string Name { get; }

        public override string ToString() => Name;
    }
}
