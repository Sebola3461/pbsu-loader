using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace PbsuLoader
{
    static class Programa
    {
        public static readonly string Versao = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        public static string Executavel => Process.GetCurrentProcess().MainModule.FileName;

        [STAThread]
        static void Main(string[] args)
        {
            args = Protocolo.OnlyLink(args);
            AutoAtualizacao.LimparVersaoAntiga(args);
            if (Array.IndexOf(args, "--silencioso") >= 0)
            {
                Environment.Exit(Silencioso.Rodar(args));
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // O site oferece "Instalar pelo loader" (pbsloader://mod/<id>): o protocolo aponta para este .exe.
            Protocolo.Registrar();
            var idDoSite = args.Select(Protocolo.IdDoArgumento).FirstOrDefault(i => i != null);
            // Uma janela só: abrir de novo (inclusive pelo link do site) encaminha o id e sai — duas instâncias
            // brigariam pelo limite de consultas do GitHub e pelos arquivos do jogo.
            LauncherContext launcher = null;
            if (!InstanciaUnica.Entrar(idDoSite ?? LauncherContext.PlayMessage(args), mensagem => launcher?.Receive(mensagem))) return;
            launcher = new LauncherContext(args);
            Application.Run(launcher);
        }
    }

    /// <summary>
    /// Troca o próprio .exe: o Windows deixa renomear um executável aberto, então o atual vira .old, o novo toma o
    /// nome dele e é aberto; o novo apaga o .old ao iniciar.
    /// </summary>
    static class AutoAtualizacao
    {
        internal const string UpdatedArgument = "--atualizado";

        // Guardado ao abrir: depois da troca, o arquivo deste processo já se chama .old.
        static readonly string Atual = Programa.Executavel;

        public static void LimparVersaoAntiga(string[] args)
        {
            if (Array.IndexOf(args, UpdatedArgument) < 0) return;
            string velho = Atual + ".old";
            for (int i = 0; i < 20 && File.Exists(velho); i++)
            {
                try { File.Delete(velho); }
                catch { Thread.Sleep(250); } // o processo antigo ainda está fechando
            }
        }

        public static string Baixar(Lancamento novo) => Rede.Baixar(novo.Url, novo.Sha256);

        /// <summary>O release mais novo do launcher, ou null.</summary>
        public static Lancamento FindPublished(Catalogo catalog, bool includePreReleases)
            => catalog.Instalador == null ? null : Rede.UltimoLancamento(catalog.Instalador, includePreReleases);

        /// <summary>Versão do launcher em <paramref name="file"/>, ou null quando não há um lá.</summary>
        public static Version VersionOf(string file)
            => File.Exists(file) ? Versoes.Ler(FileVersionInfo.GetVersionInfo(file).FileVersion) : null;

        /// <summary>O launcher publicado que é mais novo que <paramref name="current"/>, ou null.</summary>
        public static Lancamento FindNewer(Catalogo catalog, bool includePreReleases, string current)
        {
            var latest = FindPublished(catalog, includePreReleases);
            var version = Versoes.Ler(latest?.Versao);
            return version != null && version > Versoes.Ler(current) ? latest : null;
        }

        public static void Trocar(string tmp, string pastaDoJogo)
        {
            Replace(Atual, tmp);
            Restart(new[] { pastaDoJogo });
            Application.Exit();
        }

        public static void Restart(IEnumerable<string> args)
            => Process.Start(new ProcessStartInfo(Atual, CommandLine(new[] { UpdatedArgument }.Concat(args))) { UseShellExecute = false })?.Dispose();

        // Sem a barra final: "C:\Jogo\" escaparia a aspa de fechamento na linha de comando.
        internal static string CommandLine(IEnumerable<string> args)
            => string.Join(" ", args.Where(a => a.Length > 0).Select(a => "\"" + a.TrimEnd('\\') + "\""));

        /// <summary>Põe o launcher baixado em <paramref name="target"/>. Se falhar, o que já estava lá continua inteiro.</summary>
        internal static void Install(string tmp, string target)
        {
            string partial = target + ".novo";
            try
            {
                File.Copy(tmp, partial, true);
                if (File.Exists(target)) File.Replace(partial, target, null);
                else File.Move(partial, target);
            }
            finally
            {
                File.Delete(partial);
                File.Delete(tmp);
            }
        }

        internal static void Replace(string atual, string tmp)
        {
            string velho = atual + ".old", novo = atual + ".novo";
            // O download pode estar em outro disco. Copiado antes para a mesma pasta, a troca são só dois nomes.
            File.Copy(tmp, novo, true);
            File.Delete(tmp);
            if (File.Exists(velho)) File.Delete(velho);
            File.Move(atual, velho);
            try { File.Move(novo, atual); }
            catch
            {
                File.Move(velho, atual);
                throw;
            }
        }
    }
}
