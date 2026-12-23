using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PbsuLoader
{
    /// <summary>
    /// Botão no estilo da Interface do jogo: bloco reto, texto em maiúsculas e, na ação principal, vermelho com seta.
    /// </summary>
    sealed class AccentButton : Button
    {
        const int HorizontalPadding = 18, ArrowWidth = 16, ArrowGap = 22;

        bool _isAccent;
        bool _hovered, _pressed;

        public AccentButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        /// <summary>Ação principal da tela; falso para comandos secundários.</summary>
        public bool IsAccent
        {
            get => _isAccent;
            set { _isAccent = value; PerformLayout(); Invalidate(); }
        }

        int Scaled(int pixels) => pixels * DeviceDpi / 96;
        string ShownText => Text.ToUpperInvariant();

        public override Size GetPreferredSize(Size proposedSize)
        {
            var text = TextRenderer.MeasureText(ShownText, Font);
            int arrow = _isAccent ? Scaled(ArrowGap + ArrowWidth) : 0;
            return new Size(text.Width + 2 * Scaled(HorizontalPadding) + arrow, Math.Max(MinimumSize.Height, text.Height + Scaled(14)));
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Parent?.PerformLayout(); }
        protected override void OnMouseEnter(EventArgs e) { _hovered = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = _pressed = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; base.OnMouseDown(e); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; base.OnMouseUp(e); Invalidate(); }

        Color FillColor
        {
            get
            {
                if (!_isAccent || !Enabled) return _hovered && Enabled ? Tema.BotaoSecundarioHover : Tema.BotaoSecundario;
                return _pressed ? Tema.PrimarioPressionado : _hovered ? Tema.PrimarioHover : Tema.Primario;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var textColor = !Enabled ? Tema.TextoSecundario : Tema.Texto;
            e.Graphics.Clear(FillColor);
            if (!_isAccent || !Enabled) Tema.PintarBorda(this, e, Tema.BordaForte, completa: true);
            var area = new Rectangle(Scaled(HorizontalPadding), 0, Width - 2 * Scaled(HorizontalPadding), Height);
            var horizontal = _isAccent ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(e.Graphics, ShownText, Font, area, textColor, horizontal | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (_isAccent) PaintArrow(e.Graphics, area.Right, textColor);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -3, -3), textColor, FillColor);
        }

        void PaintArrow(Graphics graphics, int right, Color color)
        {
            int middle = Height / 2, head = Scaled(5);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, Scaled(2)))
            {
                graphics.DrawLine(pen, right - Scaled(ArrowWidth), middle, right, middle);
                graphics.DrawLines(pen, new[] { new Point(right - head, middle - head), new Point(right, middle), new Point(right - head, middle + head) });
            }
        }
    }
}
