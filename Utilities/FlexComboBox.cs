using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace opentuner
{
    // ComboBox in the style of the FlexRadio drop-downs (FlexSlider.png): very dark blue box, thin light grey border, white
    // text and a white triangle. A drop-down list is drawn completely here; a ComboBox that can be edited keeps its own
    // edit field and only gets the colours.
    public class FlexComboBox : ComboBox
    {
        private static readonly Color BoxColor = Color.FromArgb(7, 18, 25);
        private static readonly Color BorderColor = Color.FromArgb(146, 151, 153);
        private static readonly Color SelectedColor = Color.FromArgb(0, 102, 181);

        private const int WM_PAINT = 0x000F;

        public FlexComboBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            BackColor = BoxColor;
            ForeColor = Color.White;
        }

        // Every drop-down box in the standard font of the program (Segoe UI Semibold), in the size it would have had.
        protected override void OnFontChanged(EventArgs e)
        {
            if (Font.Name != StandardFont)
            {
                Font = new Font(StandardFont, Font.SizeInPoints, Font.Style);
                return;
            }

            base.OnFontChanged(e);
        }

        private const string StandardFont = "Segoe UI Semibold";

        // null: every item can be chosen; else the ones it says no to are greyed out, and choosing one is not taken over
        [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<object, bool> ItemEnabled { get; set; }
        private int _chosen = -1;

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            if (ItemEnabled != null && SelectedIndex >= 0 && !ItemEnabled(Items[SelectedIndex]))
            {
                // the next one that can be chosen in the same direction (keyboard, mouse wheel), else back
                int step = SelectedIndex > _chosen ? 1 : -1;
                for (int i = SelectedIndex + step; i >= 0 && i < Items.Count; i += step)
                    if (ItemEnabled(Items[i]))
                    {
                        SelectedIndex = i;
                        return;
                    }
                SelectedIndex = _chosen;
                return;
            }

            if (ItemEnabled != null && _chosen == SelectedIndex)
                return;

            _chosen = SelectedIndex;
            base.OnSelectedIndexChanged(e);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0)
                return;

            bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            bool enabled = Enabled && (ItemEnabled == null || ItemEnabled(Items[e.Index]));
            using (var back = new SolidBrush(selected && enabled ? SelectedColor : BoxColor))
                e.Graphics.FillRectangle(back, e.Bounds);

            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, e.Bounds, enabled ? Color.White : Color.Gray,
                                  TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            if (m.Msg == WM_PAINT && DropDownStyle == ComboBoxStyle.DropDownList && IsHandleCreated)
                PaintBox();
        }

        private void PaintBox()
        {
            using (Graphics g = CreateGraphics())
            {
                var box = new Rectangle(0, 0, Width, Height);
                using (var back = new SolidBrush(BoxColor))
                    g.FillRectangle(back, box);

                using (var border = new Pen(BorderColor))
                    g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

                Color text_color = Enabled ? Color.White : Color.Gray;
                TextRenderer.DrawText(g, SelectedIndex >= 0 ? GetItemText(SelectedItem) : "", Font,
                                      new Rectangle(3, 1, Width - 22, Height - 2), text_color,
                                      TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                g.SmoothingMode = SmoothingMode.AntiAlias;
                float cx = Width - 11, cy = Height / 2f;
                using (var arrow = new SolidBrush(text_color))
                    g.FillPolygon(arrow, new[] { new PointF(cx - 4.5f, cy - 2.5f), new PointF(cx + 4.5f, cy - 2.5f), new PointF(cx, cy + 3f) });
            }
        }
    }
}