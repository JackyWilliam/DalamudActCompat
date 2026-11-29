using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace DalamudActCompat.ActRuntime;

/// <summary>
/// DACT's own window for a page's alert(), confirm() and prompt(). The browser's built-in
/// dialogs are drawn by the browser rather than the page: overlay clicks are forwarded into the
/// page only, so they never reached such a dialog, and once it lost keyboard focus nothing could
/// give the focus back (feedback a50f567d, importing settings into Skyline). This is an ordinary
/// window, so it can be clicked, typed and pasted into like any other.
/// </summary>
internal sealed class OverlayScriptDialog : Form
{
    // A page decides this text. Past a few screens of it the window would outgrow the display.
    internal const int MaximumMessageLength = 2000;

    private const int WsExTopMost = 0x00000008;
    private const int ContentWidth = 400;

    private readonly TextBox? input;
    private readonly bool activate;
    private readonly Rectangle anchor;

    internal OverlayScriptDialog(
        string title,
        string message,
        string? promptText,
        bool cancellable,
        Rectangle anchor,
        bool activate)
    {
        this.activate = activate;
        this.anchor = anchor;
        var (acceptLabel, cancelLabel) = ButtonLabels(CultureInfo.CurrentUICulture);

        Text = title;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont ?? Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16, 14, 16, 14);

        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Dock = DockStyle.Fill,
        };

        // A long message scrolls inside this panel instead of pushing the buttons off screen.
        var messagePanel = new Panel
        {
            AutoScroll = true,
            AutoSize = true,
            MaximumSize = new Size(ContentWidth + SystemInformation.VerticalScrollBarWidth, 220),
            Margin = new Padding(0, 0, 0, 10),
        };
        messagePanel.Controls.Add(new Label
        {
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            MinimumSize = new Size(ContentWidth, 0),
            Text = TrimMessage(message),
            // An ampersand in a page's text is text, not a keyboard mnemonic.
            UseMnemonic = false,
        });
        layout.Controls.Add(messagePanel);

        if (promptText is not null)
        {
            input = new TextBox
            {
                // Exported settings run to thousands of characters; the default limit of
                // 32767 would silently cut a pasted string short.
                MaxLength = 0,
                Text = promptText,
                Width = ContentWidth,
                Margin = new Padding(0, 0, 0, 12),
            };
            layout.Controls.Add(input);
        }

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Right,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = Padding.Empty,
            WrapContents = false,
        };
        var accept = new Button { AutoSize = true, MinimumSize = new Size(84, 28), Text = acceptLabel };
        accept.Click += (_, _) => Confirm();
        buttons.Controls.Add(accept);
        AcceptButton = accept;
        if (cancellable)
        {
            var cancel = new Button { AutoSize = true, MinimumSize = new Size(84, 28), Text = cancelLabel };
            cancel.Click += (_, _) => Close();
            buttons.Controls.Add(cancel);
            CancelButton = cancel;
        }
        else
        {
            // An alert has nothing to cancel, but Esc should still put it away.
            CancelButton = accept;
        }
        layout.Controls.Add(buttons);
        Controls.Add(layout);
    }

    /// <summary>True once the player chose the confirming button; closing any other way is a cancel.</summary>
    internal bool Accepted { get; private set; }

    // Taken when the player confirms: closing the window destroys the text box, and a destroyed
    // text box reads back empty.
    internal string InputText { get; private set; } = string.Empty;

    // A page can raise an alert at any moment, in the middle of a pull as well. Unless the player
    // was just working with the overlay, the window waits on top without taking the keyboard
    // away from the game.
    protected override bool ShowWithoutActivation => !activate;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            // TopMost = true would activate the window on show and defeat ShowWithoutActivation.
            parameters.ExStyle |= WsExTopMost;
            return parameters;
        }
    }

    internal void Confirm()
    {
        InputText = input?.Text ?? string.Empty;
        Accepted = true;
        Close();
    }

    internal static string TrimMessage(string? message)
    {
        var text = message ?? string.Empty;
        return text.Length <= MaximumMessageLength ? text : text[..MaximumMessageLength] + "…";
    }

    // This layer has no access to DACT's interface language, so the labels follow Windows.
    internal static (string Accept, string Cancel) ButtonLabels(CultureInfo culture)
        => culture.TwoLetterISOLanguageName switch
        {
            "zh" => culture.Name is "zh-TW" or "zh-HK" or "zh-MO" ||
                    culture.Name.Contains("Hant", StringComparison.OrdinalIgnoreCase)
                ? ("確定", "取消")
                : ("确定", "取消"),
            "ja" => ("OK", "キャンセル"),
            "de" => ("OK", "Abbrechen"),
            "fr" => ("OK", "Annuler"),
            _ => ("OK", "Cancel"),
        };

    protected override void OnLoad(EventArgs args)
    {
        base.OnLoad(args);
        // Centred on the display the overlay is on, where the player is looking.
        var area = Screen.FromRectangle(anchor).WorkingArea;
        Location = new Point(
            area.Left + Math.Max(0, (area.Width - Width) / 2),
            area.Top + Math.Max(0, (area.Height - Height) / 2));
    }

    protected override void OnShown(EventArgs args)
    {
        base.OnShown(args);
        if (input is null)
        {
            return;
        }

        if (activate)
        {
            input.Focus();
        }
        // Pages use prompt() to hand out text as well ("Ctrl+C to copy"), so it starts selected.
        input.SelectAll();
    }
}
