using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PbsuLoader
{
    /// <summary>
    /// Cópia do que uma atualização vai trocar, em UserData/pbsu-loader/anterior. Se ela falhar ou o processo morrer no
    /// meio, o jogo volta ao que era; se terminar, a cópia fica para o jogador poder voltar de versão.
    /// </summary>
    sealed class UpdateBackup
    {
        const string BackupFolder = "UserData/pbsu-loader/anterior", RefusedFile = "UserData/pbsu-loader/recusadas.json";
        const string RegistryFile = "UserData/pbsu-loader/instalado.json";
        const string MelonFolder = "MelonLoader", MelonProxy = "version.dll";
        internal const string MelonId = "MelonLoader";

        readonly string _game, _root;
        readonly Dictionary<string, object> _manifest;

        UpdateBackup(string game, Dictionary<string, object> manifest)
        {
            _game = game;
            _root = RootOf(game);
            _manifest = manifest;
        }

        static string RootOf(string game) => Path.Combine(game, BackupFolder.Replace('/', '\\'));
        string ManifestPath => Path.Combine(_root, "copia.json");
        string FilesFolder => Path.Combine(_root, "arquivos");
        string SavedMelon => Path.Combine(_root, MelonFolder);

        /// <param name="files">Caminhos relativos à pasta do jogo que a atualização vai gravar ou apagar.</param>
        /// <param name="incoming">SHA-256 da versão que entra, por mod.</param>
        /// <param name="isUpdate">Falso na primeira instalação, que não tem versão anterior para onde voltar.</param>
        public static UpdateBackup Create(string game, IEnumerable<string> files, IDictionary<string, string> incoming, bool isUpdate, bool replacesMelon)
        {
            DeleteFolder(RootOf(game));
            var created = new List<object>();
            var all = files.Concat(new[] { RegistryFile }).Concat(replacesMelon ? new[] { MelonProxy } : new string[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (string file in all)
                if (!TryCopy(game, file, Path.Combine(RootOf(game), "arquivos"))) created.Add(file);
            var backup = new UpdateBackup(game, new Dictionary<string, object>
            {
                ["formato"] = 1,
                ["concluida"] = false,
                ["criados"] = created,
                ["atualizacao"] = isUpdate,
                ["arquivos"] = all.Cast<object>().ToList(),
                ["entraram"] = incoming.ToDictionary(p => p.Key, p => (object)p.Value),
            });
            // Só com a lista gravada a cópia passa a valer; antes disso nada no jogo mudou.
            backup.SaveManifest();
            if (replacesMelon) Directory.Move(Path.Combine(game, MelonFolder), backup.SavedMelon);
            return backup;
        }

        static bool TryCopy(string fromRoot, string relative, string toRoot)
        {
            if (!Instalacao.TentarAbsoluto(fromRoot, relative, out var source) || !Instalacao.TentarAbsoluto(toRoot, relative, out var target))
                throw new InvalidDataException("caminho fora da pasta do jogo: " + relative);
            if (!File.Exists(source)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(source, target, true);
            return true;
        }

        void SaveManifest()
        {
            SafeFile.WriteJson(ManifestPath, _manifest);
        }

        public void Complete()
        {
            _manifest["concluida"] = true;
            _manifest["conteudo"] = ContentHash();
            SaveManifest();
        }

        /// <summary>Um hash só para tudo que a atualização gravou: muda se o jogador trocar ou apagar um desses arquivos.</summary>
        string ContentHash()
        {
            var hashes = Json.Lista(_manifest, "arquivos").OfType<string>().OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Select(f => Instalacao.TentarAbsoluto(_game, f, out var path) && File.Exists(path) ? Rede.Sha256(path) : "-");
            using (var all = new MemoryStream(Encoding.ASCII.GetBytes(string.Join("\n", hashes)))) return Rede.Sha256(all);
        }

        static UpdateBackup Open(string game)
        {
            var manifest = SafeFile.ReadJson(new UpdateBackup(game, null).ManifestPath);
            return manifest == null ? null : new UpdateBackup(game, manifest);
        }

        bool IsComplete => Json.Bool(_manifest, "concluida");
        Dictionary<string, object> Incoming => Json.Obj(_manifest, "entraram") ?? new Dictionary<string, object>();

        /// <summary>Desfaz a atualização que não chegou ao fim. Sem nenhuma pendente, não faz nada.</summary>
        public static void UndoInterrupted(string game, Action<string> log)
        {
            var backup = Open(game);
            if (backup == null || backup.IsComplete) return;
            log("A última troca de versão parou no meio. Voltando à versão anterior.");
            backup.Restore();
        }

        /// <summary>
        /// Há uma versão anterior para voltar? Não, se os mods mudaram depois da atualização: a cópia já não corresponde
        /// ao que está no jogo.
        /// </summary>
        public static bool CanRollBack(string game)
        {
            var backup = Open(game);
            return backup != null && backup.IsComplete && Json.Bool(backup._manifest, "atualizacao")
                && Json.Texto(backup._manifest, "conteudo") == backup.ContentHash();
        }

        /// <summary>Volta à versão anterior e recusa a que saiu, para a próxima abertura não a instalar de novo.</summary>
        public static void RollBack(string game, Action<string> log)
        {
            if (!CanRollBack(game)) throw new InvalidOperationException("não há versão anterior para voltar");
            var backup = Open(game);
            var refused = Refused(game);
            foreach (var mod in backup.Incoming) refused[mod.Key] = mod.Value;
            // Nesta ordem, uma volta interrompida termina na próxima abertura em vez de a atualização entrar de novo.
            SafeFile.WriteJson(RefusedPath(game), refused);
            backup._manifest["concluida"] = false;
            backup.SaveManifest();
            backup.Restore();
            log("Versão anterior de volta: " + string.Join(", ", backup.Incoming.Keys) + ".");
        }

        /// <summary>Id do mod e SHA-256 da versão que o jogador recusou ao voltar.</summary>
        public static Dictionary<string, object> Refused(string game)
            => SafeFile.ReadJson(RefusedPath(game)) ?? new Dictionary<string, object>();

        static string RefusedPath(string game) => Path.Combine(game, RefusedFile.Replace('/', '\\'));

        public static void ForgetRefused(string game) => Instalacao.ApagarSeExistir(RefusedPath(game));

        /// <summary>Pode repetir: cada passo dá no mesmo se já tiver sido feito.</summary>
        public void Restore()
        {
            if (Directory.Exists(SavedMelon))
            {
                DeleteFolder(Path.Combine(_game, MelonFolder));
                Directory.Move(SavedMelon, Path.Combine(_game, MelonFolder));
            }
            // A lista fica dentro da pasta do jogo, onde qualquer zip escreve: só vale caminho que não sai dela.
            foreach (string file in Json.Lista(_manifest, "criados").OfType<string>())
                if (Instalacao.TentarAbsoluto(_game, file, out var path)) Instalacao.ApagarSeExistir(path);
            if (Directory.Exists(FilesFolder))
                foreach (string saved in Directory.GetFiles(FilesFolder, "*", SearchOption.AllDirectories))
                    TryCopy(FilesFolder, saved.Substring(FilesFolder.Length + 1), _game);
            Instalacao.ApagarSeExistir(ManifestPath);
            DeleteFolder(_root);
        }

        static void DeleteFolder(string folder)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
