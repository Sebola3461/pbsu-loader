using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PbsuLoader
{
    /// <summary>
    /// Paleta e helpers visuais do launcher (tema escuro moderno, sem dependências externas).
    /// </summary>
    static class Tema
    {
        public static readonly Color Fundo = Color.FromArgb(22, 24, 29);
        public static readonly Color Superficie = Color.FromArgb(30, 33, 40);
        public static readonly Color SuperficieAlt = Color.FromArgb(26, 29, 36);
        public static readonly Color Campo = Color.FromArgb(20, 22, 27);
        public static readonly Color Borda = Color.FromArgb(46, 50, 62);
        public static readonly Color Selecao = Color.FromArgb(39, 55, 84);

        public static readonly Color Texto = Color.FromArgb(240, 242, 245);
        public static readonly Color TextoSecundario = Color.FromArgb(154, 162, 177);
        public static readonly Color TextoDesabilitado = Color.FromArgb(95, 102, 116);

        public static readonly Color Primario = Color.FromArgb(37, 99, 235);
        public static readonly Color PrimarioHover = Color.FromArgb(59, 130, 246);
        public static readonly Color Sucesso = Color.FromArgb(22, 163, 74);
        public static readonly Color SucessoHover = Color.FromArgb(34, 197, 94);
        public static readonly Color SucessoTexto = Color.FromArgb(74, 222, 128);
        public static readonly Color AvisoTexto = Color.FromArgb(251, 191, 36);
        public static readonly Color ErroTexto = Color.FromArgb(248, 113, 113);
        public static readonly Color InfoTexto = Color.FromArgb(96, 165, 250);

        public static readonly Color BannerInfoFundo = Color.FromArgb(23, 37, 84);
        public static readonly Color BannerInfoBorda = Color.FromArgb(59, 130, 246);
        public static readonly Color BannerAvisoFundo = Color.FromArgb(45, 34, 16);
        public static readonly Color BannerAvisoBorda = Color.FromArgb(217, 119, 6);
        public static readonly Color BannerErroFundo = Color.FromArgb(47, 22, 26);
        public static readonly Color BannerErroBorda = Color.FromArgb(220, 38, 38);

        public static readonly Color BotaoSecundario = Color.FromArgb(42, 46, 57);
        public static readonly Color BotaoSecundarioHover = Color.FromArgb(55, 60, 74);
        public static readonly Color BotaoPerigoFundo = Color.FromArgb(47, 24, 28);
        public static readonly Color BotaoPerigoHover = Color.FromArgb(127, 29, 29);

        public static readonly Font FonteTitulo = new Font("Segoe UI", 12.5f, FontStyle.Bold);
        public static readonly Font FonteSubtitulo = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        public static readonly Font FonteCorpo = new Font("Segoe UI", 9f, FontStyle.Regular);
        public static readonly Font FontePequena = new Font("Segoe UI", 8.25f, FontStyle.Regular);
        public static readonly Font FonteMono = new Font("Consolas", 8.5f, FontStyle.Regular);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        /// <summary>Pede barra de título escura no Windows 10 2004+ e Windows 11 (ignorado em versões anteriores).</summary>
        public static void AplicarBarraEscura(Form form)
        {
            if (form == null || !form.IsHandleCreated) return;
            try
            {
                int escuro = 1;
                if (DwmSetWindowAttribute(form.Handle, 20, ref escuro, sizeof(int)) != 0)
                    DwmSetWindowAttribute(form.Handle, 19, ref escuro, sizeof(int));
            }
            catch { }
        }

        public static Button CriarBotao(string texto, Color fundo, Color hover, Color? textoCor = null, bool negrito = false)
        {
            var b = new Button
            {
                Text = texto,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlatStyle = FlatStyle.Flat,
                BackColor = fundo,
                ForeColor = textoCor ?? Texto,
                Font = negrito ? new Font("Segoe UI", 9f, FontStyle.Bold) : FonteCorpo,
                Padding = new Padding(10, 4, 10, 4),
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false,
            };
            b.FlatAppearance.BorderColor = fundo == BotaoSecundario ? Borda : fundo;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.MouseOverBackColor = hover;
            b.FlatAppearance.MouseDownBackColor = fundo;
            return b;
        }

        public static void PintarBorda(object sender, PaintEventArgs e, Color cor, bool topo = false, bool baseBorda = false, bool completa = false)
        {
            var c = (Control)sender;
            using (var p = new Pen(cor))
            {
                if (completa) e.Graphics.DrawRectangle(p, 0, 0, c.Width - 1, c.Height - 1);
                if (topo) e.Graphics.DrawLine(p, 0, 0, c.Width, 0);
                if (baseBorda) e.Graphics.DrawLine(p, 0, c.Height - 1, c.Width, c.Height - 1);
            }
        }
    }
}
