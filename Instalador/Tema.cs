using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PbsuLoader
{
    /// <summary>
    /// Paleta, fontes e helpers visuais do launcher, com os mesmos valores do Theme da PBSLoaderCommonInterface.
    /// </summary>
    static class Tema
    {
        public static readonly Color Fundo = ColorTranslator.FromHtml("#101116");
        public static readonly Color Superficie = ColorTranslator.FromHtml("#16171C");
        public static readonly Color SuperficieAlt = ColorTranslator.FromHtml("#1B1C22");
        public static readonly Color Campo = ColorTranslator.FromHtml("#0E0F13");
        public static readonly Color Borda = ColorTranslator.FromHtml("#2B2D34");
        public static readonly Color BordaForte = ColorTranslator.FromHtml("#464951");
        public static readonly Color FundoPagina = ColorTranslator.FromHtml("#0B0C10");
        public static readonly Color Rodape = ColorTranslator.FromHtml("#08090C");
        public static readonly Color Selecao = ColorTranslator.FromHtml("#3A1420");

        public static readonly Color Texto = ColorTranslator.FromHtml("#FFFFFF");
        public static readonly Color TextoSecundario = ColorTranslator.FromHtml("#B9BBC1");
        public static readonly Color TextoDesabilitado = ColorTranslator.FromHtml("#8B8E96");

        public static readonly Color Primario = ColorTranslator.FromHtml("#D6002F");
        public static readonly Color PrimarioHover = ColorTranslator.FromHtml("#E3083A");
        public static readonly Color PrimarioPressionado = ColorTranslator.FromHtml("#A80026");
        public static readonly Color AcentoTexto = ColorTranslator.FromHtml("#FF4565");
        public static readonly Color Sucesso = Color.FromArgb(22, 163, 74);
        public static readonly Color SucessoHover = Color.FromArgb(34, 197, 94);
        public static readonly Color SucessoTexto = Color.FromArgb(74, 222, 128);
        public static readonly Color AvisoTexto = ColorTranslator.FromHtml("#FFB81C");
        public static readonly Color ErroTexto = ColorTranslator.FromHtml("#FF8080");
        public static readonly Color InfoTexto = ColorTranslator.FromHtml("#FF4565");

        public static readonly Color BannerInfoFundo = ColorTranslator.FromHtml("#1F2127");
        public static readonly Color BannerInfoBorda = ColorTranslator.FromHtml("#D6002F");
        public static readonly Color BannerAvisoFundo = Color.FromArgb(45, 34, 16);
        public static readonly Color BannerAvisoBorda = Color.FromArgb(217, 119, 6);
        public static readonly Color BannerErroFundo = Color.FromArgb(47, 22, 26);
        public static readonly Color BannerErroBorda = Color.FromArgb(220, 38, 38);

        public static readonly Color BotaoSecundario = ColorTranslator.FromHtml("#1F2127");
        public static readonly Color BotaoSecundarioHover = ColorTranslator.FromHtml("#2B2D34");
        public static readonly Color BotaoPerigoFundo = Color.FromArgb(47, 24, 28);
        public static readonly Color BotaoPerigoHover = Color.FromArgb(127, 29, 29);

        static readonly string[] FamiliasDeTitulo = { "Bahnschrift SemiBold Condensed", "Bahnschrift Condensed", "Bahnschrift", "Segoe UI" };
        static readonly string[] FamiliasDeTexto = { "Bahnschrift", "Segoe UI" };

        public static readonly Font FonteTitulo = CriarFonte(FamiliasDeTitulo, 14f, FontStyle.Bold | FontStyle.Italic);
        public static readonly Font FonteTituloGrande = CriarFonte(FamiliasDeTitulo, 22f, FontStyle.Bold | FontStyle.Italic);
        public static readonly Font FonteRotulo = CriarFonte(FamiliasDeTitulo, 10f, FontStyle.Bold | FontStyle.Italic);
        public static readonly Font FonteBotaoGrande = CriarFonte(FamiliasDeTitulo, 13f, FontStyle.Bold | FontStyle.Italic);
        public static readonly Font FonteCorrida = CriarFonte(FamiliasDeTexto, 10.5f, FontStyle.Regular);
        public static readonly Font FonteSubtitulo = CriarFonte(FamiliasDeTexto, 9.5f, FontStyle.Bold);
        public static readonly Font FonteCorpo = CriarFonte(FamiliasDeTexto, 9f, FontStyle.Regular);
        public static readonly Font FontePequena = CriarFonte(FamiliasDeTexto, 8.25f, FontStyle.Regular);
        public static readonly Font FonteMono = new Font("Consolas", 8.5f, FontStyle.Regular);

        // A Bahnschrift vem com o Windows 10 1709 em diante. Pedir uma família ausente não dá erro: vem uma substituta.
        internal static Font CriarFonte(string[] familias, float tamanho, FontStyle estilo)
        {
            Font fonte = null;
            foreach (string familia in familias)
            {
                fonte?.Dispose();
                fonte = new Font(familia, tamanho, estilo);
                if (string.Equals(fonte.Name, familia, StringComparison.OrdinalIgnoreCase)) break;
            }
            return fonte;
        }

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
                Font = negrito ? FonteSubtitulo : FonteCorpo,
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
