using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace opentuner
{
    // The dark grey (48,48,48) of the form frame: title bar (Windows 11), menu bar and its drop-downs.
    public static class DarkTheme
    {
        public static readonly Color Frame = Color.FromArgb(48, 48, 48);
        public static readonly Color Surface = Color.FromArgb(128, 128, 128);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;

        private static int Bgr(Color c)
        {
            return c.R | (c.G << 8) | (c.B << 16);
        }

        public static void Apply(Form form, MenuStrip menu)
        {
            menu.Renderer = new ToolStripProfessionalRenderer(new DarkColorTable());
            ForeColorAll(menu.Items);
            menu.Font = new Font("Segoe UI Semibold", 10f);   // like the Tuner groups

            ApplyTitleBar(form);
        }

        public static readonly Color Input = Color.FromArgb(63, 70, 76);        // the colour of the text of the chat

        // A dialog in the dark look of the main window: dark grey background, white text, dark input fields, dark title bar.
        // Labels, group boxes, radio buttons and panels take the colours of the form; the buttons, check boxes and combo boxes
        // are the Flex controls and draw themselves.
        public static void ApplyDialog(Form form)
        {
            form.BackColor = Frame;
            form.ForeColor = Color.White;
            ApplyTitleBar(form);
            StyleChildren(form);
        }

        private static void StyleChildren(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                StyleControl(c);
                StyleChildren(c);
            }
        }

        private static void StyleControl(Control c)
        {
            if (c is TabPage page)
            {
                page.UseVisualStyleBackColor = false;
                page.BackColor = Frame;
                page.ForeColor = Color.White;
            }
            else if (c is SplitContainer split)
            {
                split.BackColor = Frame;
            }
            else if (c is TextBoxBase || c is NumericUpDown || c is ListBox || c is ListView || c is TreeView)
            {
                c.BackColor = Input;
                c.ForeColor = Color.White;

                if (c is TextBoxBase text_box)
                {
                    text_box.BorderStyle = BorderStyle.FixedSingle;
                    if (text_box is TextBox single_line && !single_line.Multiline)
                        new DisabledTextPainter(single_line);
                }
                else if (c is ListBox list_box)
                    list_box.BorderStyle = BorderStyle.FixedSingle;
                else if (c is ListView list_view)
                    list_view.BorderStyle = BorderStyle.FixedSingle;
            }
            else if (c is LinkLabel link)
            {
                link.LinkColor = Color.FromArgb(86, 156, 255);
                link.VisitedLinkColor = Color.FromArgb(86, 156, 255);
                link.ActiveLinkColor = Color.White;
            }
            else if (c is Label label)
            {
                label.Paint += PaintDisabledLabel;
                label.EnabledChanged += (s, e) => label.Invalidate();
            }
            else if (c is ToolStrip strip)
            {
                strip.BackColor = Frame;
                strip.ForeColor = Color.White;
                if (strip is MenuStrip || strip is StatusStrip || strip is ToolStrip)
                    strip.Renderer = new ToolStripProfessionalRenderer(new DarkColorTable());
                ForeColorAll(strip.Items);
            }
        }

        // Windows draws the text of a disabled label almost black on the dark background (#547): drawn again in the grey of
        // the disabled check boxes, the text colour half way to the background.
        private static void PaintDisabledLabel(object sender, PaintEventArgs e)
        {
            var label = (Label)sender;
            if (label.Enabled)
                return;

            Color back = label.BackColor.A != 0 ? label.BackColor : Frame;
            Color fore = label.ForeColor;
            Color text = Color.FromArgb((fore.R + back.R) / 2, (fore.G + back.G) / 2, (fore.B + back.B) / 2);

            var flags = TextFormatFlags.HidePrefix;
            if (!label.AutoSize || label.MaximumSize.Width > 0)
                flags |= TextFormatFlags.WordBreak;
            string align = label.TextAlign.ToString();
            flags |= align.StartsWith("Middle") ? TextFormatFlags.VerticalCenter : align.StartsWith("Bottom") ? TextFormatFlags.Bottom : TextFormatFlags.Top;
            flags |= align.EndsWith("Center") ? TextFormatFlags.HorizontalCenter : align.EndsWith("Right") ? TextFormatFlags.Right : TextFormatFlags.Left;

            e.Graphics.Clear(back);
            TextRenderer.DrawText(e.Graphics, label.Text, label.Font, label.ClientRectangle, text, flags);
        }

        // A disabled text box draws its text in a dark grey that cannot be read on the dark field, and it takes no other
        // colour: the text is drawn again over it, in the grey of the other disabled controls (#547).
        private sealed class DisabledTextPainter : NativeWindow
        {
            private const int WM_PAINT = 0x000F;
            private readonly TextBox _box;

            public DisabledTextPainter(TextBox box)
            {
                _box = box;
                box.HandleCreated += (s, e) => AssignHandle(box.Handle);
                box.HandleDestroyed += (s, e) => ReleaseHandle();
                if (box.IsHandleCreated)
                    AssignHandle(box.Handle);
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg != WM_PAINT || _box.Enabled)
                    return;

                using (Graphics g = Graphics.FromHwnd(_box.Handle))
                using (var back = new SolidBrush(_box.BackColor))
                {
                    var field = _box.ClientRectangle;
                    g.FillRectangle(back, field);
                    Color text = Color.FromArgb((_box.ForeColor.R + _box.BackColor.R) / 2, (_box.ForeColor.G + _box.BackColor.G) / 2, (_box.ForeColor.B + _box.BackColor.B) / 2);
                    string shown = _box.PasswordChar == '\0' ? _box.Text : new string(_box.PasswordChar, _box.Text.Length);
                    TextRenderer.DrawText(g, shown, _box.Font, field, text, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
                }
            }
        }

        // A menu that is opened from code, in the same dark look.
        public static void ApplyMenu(ContextMenuStrip menu)
        {
            StyleControl(menu);
        }

        // Title bar in the dark grey of the frame; the attributes need a window handle, older Windows versions ignore them.
        public static void ApplyTitleBar(Form form)
        {
            EventHandler set_attributes = (s, e) =>
            {
                int dark = 1, caption = Bgr(Frame), text = Bgr(Color.White);
                DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                DwmSetWindowAttribute(form.Handle, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
                DwmSetWindowAttribute(form.Handle, DWMWA_TEXT_COLOR, ref text, sizeof(int));
            };

            form.HandleCreated += set_attributes;
            if (form.IsHandleCreated)
                set_attributes(form, EventArgs.Empty);
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        // Dark scroll bars (Windows 10 1809 and newer; the older ones keep the normal ones).
        public static void DarkScrollBars(Control control)
        {
            EventHandler set_theme = (s, e) => SetWindowTheme(control.Handle, "DarkMode_Explorer", null);

            control.HandleCreated += set_theme;
            if (control.IsHandleCreated)
                set_theme(control, EventArgs.Empty);
        }

        // Text of the labels, check boxes and group boxes below `root` in white (for a dark background); text boxes and
        // lists keep their own colours.
        public static void WhiteLabels(Control root)
        {
            foreach (Control c in root.Controls)
            {
                if (c is Label || c is CheckBox || c is GroupBox)
                    c.ForeColor = Color.White;

                WhiteLabels(c);
            }
        }

        private static void ForeColorAll(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                item.ForeColor = Color.White;
                if (item is ToolStripMenuItem menu_item)
                    ForeColorAll(menu_item.DropDownItems);
            }
        }

        private class DarkColorTable : ProfessionalColorTable
        {
            public DarkColorTable() { UseSystemColors = false; }

            public override Color MenuStripGradientBegin { get { return Frame; } }
            public override Color MenuStripGradientEnd { get { return Frame; } }
            public override Color ToolStripDropDownBackground { get { return Frame; } }
            public override Color ImageMarginGradientBegin { get { return Frame; } }
            public override Color ImageMarginGradientMiddle { get { return Frame; } }
            public override Color ImageMarginGradientEnd { get { return Frame; } }
            public override Color MenuBorder { get { return Surface; } }
            public override Color MenuItemBorder { get { return Surface; } }
            public override Color MenuItemSelected { get { return Surface; } }
            public override Color MenuItemSelectedGradientBegin { get { return Surface; } }
            public override Color MenuItemSelectedGradientEnd { get { return Surface; } }
            public override Color MenuItemPressedGradientBegin { get { return Frame; } }
            public override Color MenuItemPressedGradientMiddle { get { return Frame; } }
            public override Color MenuItemPressedGradientEnd { get { return Frame; } }
            public override Color SeparatorDark { get { return Surface; } }
            public override Color SeparatorLight { get { return Frame; } }
        }
    }
}