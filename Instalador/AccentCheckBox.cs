using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PbsuLoader
{
    /// <summary>Caixa de seleção nas cores do launcher; a do Windows usa a cor de destaque do sistema.</summary>
    sealed class AccentCheckBox : CheckBox
    {
        const int BoxSize = 16, TextGap = 10;

        public AccentCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = true;
            Cursor = Cursors.Hand;
        }

        int Scaled(int pixels) => pixels * DeviceDpi / 96;

        public override Size GetPreferredSize(Size proposedSize)
        {
            var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix);
            return new Size(Scaled(BoxSize + TextGap) + text.Width, Math.Max(text.Height, Scaled(BoxSize)) + Scaled(6));
        }

        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            int size = Scaled(BoxSize);
            var box = new Rectangle(0, (Height - size) / 2, size - 1, size - 1);
            e.Graphics.Clear(BackColor);
            using (var fill = new SolidBrush(Checked ? Tema.Primario : Tema.SuperficieAlt)) e.Graphics.FillRectangle(fill, box);
            using (var border = new Pen(Checked ? Tema.Primario : Tema.TextoDesabilitado)) e.Graphics.DrawRectangle(border, box);
            if (Checked) PaintTick(e.Graphics, box);
            var area = new Rectangle(Scaled(BoxSize + TextGap), 0, Width - Scaled(BoxSize + TextGap), Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, area, Checked ? Tema.Texto : Tema.TextoSecundario, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, Tema.Texto, BackColor);
        }

        void PaintTick(Graphics graphics, Rectangle box)
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Tema.Texto, Scaled(2)))
                graphics.DrawLines(pen, new[]
                {
                    new Point(box.Left + Scaled(3), box.Top + Scaled(8)), new Point(box.Left + Scaled(6), box.Top + Scaled(11)), new Point(box.Left + Scaled(12), box.Top + Scaled(4)),
                });
        }
    }
}
