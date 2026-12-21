using System.Drawing;
using System.Windows.Forms;

namespace CoCHD
{
    sealed partial class LauncherForm
    {
        // Session-only. Mouse help never moves the keyboard or controller selection.
        bool helpEnabled;
        Row hoveredRow;
        string hoveredHint;

        void ToggleHelp()
        {
            helpEnabled = !helpEnabled;
            hoveredRow = null;
            hoveredHint = null;
            Invalidate();
        }

        void HoverHelp(Hit hit)
        {
            if (!helpEnabled) return;
            Row row = hit == null ? null : hit.HelpRow;
            string hint = hit == null ? null : hit.Tip;
            if (row == hoveredRow && hint == hoveredHint) return;
            hoveredRow = row;
            hoveredHint = hint;
            Invalidate();
        }

        protected override void OnMouseLeave(System.EventArgs e)
        {
            HoverHelp(null);
            base.OnMouseLeave(e);
        }

        void DrawHelp(Graphics g)
        {
            var button = R(917, 11, 33, 33);
            Box(g, button, helpEnabled ? 0x856638 : 0x353628, 0x14150e, helpEnabled ? Gold : Rim);
            Caption(g, "?", button, 23, helpEnabled ? 0xffe6ae : Ivory);
            Area(R(910, 6, 48, 44), ToggleHelp);
            if (!helpEnabled || question != null || capturing != null) return;

            var rows = pages[cur].Rows;
            var row = hoveredRow ?? (focus < rows.Count ? rows[focus] : null);
            var label = hoveredHint != null || row == null ? L("Hilfe","Help") : row.Label;
            var text = hoveredHint ?? (row == null ? T.Get("keys_nofile") : Explain(row));
            Box(g, R(64, 206, 372, 112), 0x192620, 0x0b100e, Rim);
            Caption(g, label, R(73, 213, 354, 24), 17, Gold);
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                                              Trimming = StringTrimming.EllipsisCharacter })
            using (var brush = new SolidBrush(Ink(Ivory)))
            using (var font = new Font("Segoe UI", 15, GraphicsUnit.Pixel))
                g.DrawString(text, font, brush, R(76, 238, 348, 54), fmt);
            string shortcut = activePadKind == PadKind.None ? "F1" :
                (GlyphKind() == PadKind.PlayStation ? "F1 / Share" : "F1 / View");
            Caption(g, shortcut + L(" · Hilfe aus"," · Hide help"), R(72, 293, 356, 20), 12, Dim);
        }

        string Explain(Row row)
        {
            switch (row.Key)
            {
                case "mo_modern": return L("Die Maus dreht die Kamera bei jeder Bildrate gleich weit.", "The same mouse movement turns the camera by the same angle at any frame rate.");
                case "mo_sens": return L("Höhere Werte drehen die Kamera schneller. Gilt für die moderne Maussteuerung.", "Higher values turn the camera faster with modern mouse controls.");
                case "mo_invert": return L("Bewege die Maus nach vorn, um nach unten zu sehen.", "Move the mouse forward to look down.");
                case "keys_title": return L("Belege Tasten und Maustasten neu oder wähle eine Vorlage.", "Rebind keys and mouse buttons or choose a preset.");
                case "keys_preset": return L("Wähle die Originalbelegung oder WASD. Bestätige, um die Belegung zu ersetzen.", "Choose the original layout or WASD. Confirm to replace the current bindings.");
                case "pad_enable": return L("Aktiviert Xbox- und PlayStation-Controller im Spiel. Der Launcher bleibt per Pad bedienbar.", "Enables Xbox and PlayStation controllers in the game. The launcher always accepts a controller.");
                case "pad_look": return L("Bestimmt, wie schnell sich die Kamera bei vollem Stickausschlag dreht.", "Sets how fast the camera turns when the stick is pushed all the way.");
                case "pad_invert": return L("Drücke den rechten Stick nach oben, um nach unten zu sehen.", "Push the right stick up to look down.");
                case "c_glyphs": return L("Wählt die Tastensymbole im Launcher. Automatisch folgt dem erkannten Controller.", "Selects launcher button symbols. Auto follows the connected controller.");
                case "gfx_grain": return L("Schalte den alten Filmlook aus, um Rauschen und Kratzer im Bild zu entfernen.", "Turn this off to remove the grain and scratches of the old film effect.");
                case "gfx_mode": return L("Vollbild stellt den Monitor beim Spielen auf 60 Hz. Randlos behält die aktuelle Frequenz.", "Fullscreen sets the monitor to 60 Hz during play. Borderless keeps its current refresh rate.");
                case "gfx_res": return L("Automatisch wählt eine passende Auflösung. Bei 4K wird das Bild zum Schutz des Inventars skaliert.", "Auto chooses a suitable resolution. At 4K the image is scaled to keep the inventory working.");
                case "gfx_aa": return L("Glättet gezackte Kanten. Höhere Werte benötigen mehr Grafikleistung.", "Smooths jagged edges. Higher values require more graphics power.");
                case "gfx_af": return L("Hält Böden und Wände auch aus flachen Blickwinkeln scharf.", "Keeps floors and walls sharp when viewed at an angle.");
                case "gfx_vsync": return L("Synchronisiert die Bildausgabe mit dem Monitor, um Bildrisse zu vermeiden.", "Synchronizes frames with the monitor to reduce tearing.");
                case "gfx_stretch": return L("Zieht Menübilder auf die volle Bildschirmbreite. Dabei können sie breiter wirken.", "Stretches menu pictures to fill the screen. This can change their proportions.");
                case "ga_lang": return L("Ändert die Sprache im Spiel. Die Sprache des Launchers wählst du unter Info.", "Changes the game language. Set the launcher language under Info.");
                case "ga_intro": return L("Überspringt die Logos beim Start. Die Zwischensequenzen bleiben erhalten.", "Skips startup logos. Story cutscenes still play.");
                case "au_subtitles": return L("Blendet gesprochene Dialoge als Text ein.", "Displays spoken dialogue as text.");
                case "ga_saves_row": return L("Öffnet den Ordner mit deinen Spielständen.", "Opens the folder containing your saved games.");
                case "au_open_row": return L("Öffnet die Windows-Einstellungen für die Tonwiedergabe.", "Opens the Windows sound settings.");
                case "i_upd_auto": return L("Sucht beim Öffnen des Launchers nach Updates. Du entscheidest über die Installation.", "Checks for updates when the launcher opens. You decide whether to install.");
                case "i_upd_row": return L("Sucht nach Updates oder bietet die gefundene Version zur Installation an.", "Checks for updates or offers to install the available version.");
                case "s_sounds": return L("Schaltet kurze Töne bei der Bedienung des Launchers ein oder aus.", "Toggles short sounds when navigating the launcher.");
                case "info_lang": return L("Wechselt die Sprache des Launchers und startet ihn neu.", "Changes the launcher language and restarts it.");
                case "info_open_row": return dir;
                case "info_readme_row": return L("Öffnet die Anleitung zum HD-Patch.", "Opens the HD patch manual.");
                case "info_uninstall_row": return L("Öffnet das Setup zum Entfernen des Patches. Spielstände bleiben erhalten.", "Opens setup to remove the patch. Saved games are kept.");
            }
            if (cur == 5) return T.Get("keys_capture_hint");
            if (cur == 6) return row.Label + " — " + row.Value();
            if (cur == 1) return L("Zeigt die Belegung für Xbox und PlayStation.", "Shows the Xbox and PlayStation layouts.");
            if (cur == 3) return L("Zeigt die aktuelle Lautsprecherkonfiguration in Windows.", "Shows the current Windows speaker configuration.");
            return L("Öffnet die Projektübersicht im Browser.", "Opens the project list in your browser.");
        }
    }
}
