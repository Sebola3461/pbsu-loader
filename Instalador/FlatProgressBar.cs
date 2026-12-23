using System;
using System.Drawing;
using System.Windows.Forms;

namespace PbsuLoader
{
    /// <summary>Barra de progresso nas cores do tema; sem valor, um trecho corre de um lado ao outro.</summary>
    sealed class FlatProgressBar : Control
    {
        const double SegmentWidth = 0.25, SegmentStep = 0.02;

        readonly Timer _animation = new Timer { Interval = 30 };
        double? _value;
        double _segmentStart = -SegmentWidth;

        public FlatProgressBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Tema.Campo;
            ForeColor = Tema.PrimarioHover;
            AccessibleRole = AccessibleRole.ProgressBar;
            TabStop = false;
            _animation.Tick += (s, e) =>
            {
                _segmentStart = _segmentStart >= 1 ? -SegmentWidth : _segmentStart + SegmentStep;
                Invalidate();
            };
        }

        /// <summary>De 0 a 1, ou null para andamento sem medida.</summary>
        public double? Value
        {
            get => _value;
            set
            {
                _value = value;
                AccessibleDescription = value == null ? "" : value.Value.ToString("P0");
                UpdateAnimation();
                Invalidate();
            }
        }

        internal RectangleF FilledArea => _value != null
            ? new RectangleF(0, 0, (float)(Width * _value.Value), Height)
            : new RectangleF((float)(Width * _segmentStart), 0, (float)(Width * SegmentWidth), Height);

        void UpdateAnimation() => _animation.Enabled = Visible && _value == null && SystemInformation.IsMenuAnimationEnabled;

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            UpdateAnimation();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var brush = new SolidBrush(ForeColor)) e.Graphics.FillRectangle(brush, FilledArea);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _animation.Dispose();
            base.Dispose(disposing);
        }
    }
}
