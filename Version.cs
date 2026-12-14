using System.Reflection;

namespace WALLPAPERmanager;

/// <summary>
/// Versionsnummer und Änderungsliste.
/// Die Nummer kommt aus der Projektdatei (z. B. 1.0.1) und wird als 1.0.001 angezeigt:
/// Bei jeder Änderung zählt die letzte Stelle hoch. Die Änderungsliste steht in
/// CHANGELOG.md und ist in die Exe eingebaut.
/// </summary>
internal static class AppVersion
{
    /// <summary>Versionsnummer zur Anzeige, z. B. "1.0.001".</summary>
    public static string Display
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return $"{v.Major}.{v.Minor}.{v.Build:000}";
        }
    }

    /// <summary>Inhalt von CHANGELOG.md.</summary>
    public static string Changelog
    {
        get
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CHANGELOG.md");
            if (s == null) return "";
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
    }

    public sealed record Release(string Version, string Date, List<string> Intro, List<string> Items);

    /// <summary>Liest die Änderungsliste: Überschriften "## &lt;Version&gt; · &lt;Datum&gt;",
    /// darunter Text und Aufzählungspunkte "- ...".</summary>
    public static List<Release> Releases()
    {
        var list = new List<Release>();
        foreach (var raw in Changelog.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("## "))
            {
                var h = line[3..];
                int i = h.IndexOf('·');
                list.Add(i < 0
                    ? new Release(h.Trim(), "", new(), new())
                    : new Release(h[..i].Trim(), h[(i + 1)..].Trim(), new(), new()));
            }
            else if (list.Count > 0)
            {
                if (line.StartsWith("- ")) list[^1].Items.Add(line[2..].Trim());
                else if (line.Trim().Length > 0) list[^1].Intro.Add(line.Trim());
            }
        }
        return list;
    }
}

/// <summary>Fenster "Über WALLPAPERmanager" mit Version und Änderungsliste.</summary>
internal sealed class AboutForm : Form
{
    public AboutForm()
    {
        Text = "Über WALLPAPERmanager";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(680, 560);
        MinimumSize = new Size(420, 300);
        ShowInTaskbar = true;
        Font = new Font("Segoe UI", 9.75f);

        var title = new Label
        {
            Text = $"WALLPAPERmanager {AppVersion.Display}",
            Font = new Font("Segoe UI Semibold", 14f),
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(10, 8, 0, 0),
        };
        var subtitle = new Label
        {
            Text = "Videos als Desktop-Hintergrund – Änderungen:",
            Dock = DockStyle.Top,
            Height = 26,
            Padding = new Padding(12, 2, 0, 0),
        };

        var sb = new System.Text.StringBuilder();
        foreach (var r in AppVersion.Releases())
        {
            sb.AppendLine($"{r.Version}  ·  {r.Date}");
            foreach (var t in r.Intro) sb.AppendLine("  " + t);
            foreach (var t in r.Items) sb.AppendLine("  • " + t);
            sb.AppendLine();
        }
        var text = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = SystemColors.Window,
            Text = sb.ToString().Replace("\n", Environment.NewLine).Replace("\r\r", "\r"),
        };
        var textPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 6, 6), BackColor = SystemColors.Window };
        textPanel.Controls.Add(text);

        // Das Fenster läuft nicht modal (Show statt ShowDialog) – DialogResult allein schließt es dann nicht
        var ok = new Button { Text = "Schließen", Width = 100, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
        ok.Click += (_, _) => Close();
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 46 };
        ok.Location = new Point(bottom.Width - ok.Width - 12, 10);
        bottom.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = ok;

        Controls.Add(textPanel);
        Controls.Add(bottom);
        Controls.Add(subtitle);
        Controls.Add(title);
        Shown += (_, _) => { text.SelectionLength = 0; ok.Focus(); };
    }
}
