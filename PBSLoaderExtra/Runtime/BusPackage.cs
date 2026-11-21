using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Extra.Format;
using MelonLoader;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Interface;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Extra.Runtime
{
    /// <summary>
    /// O ônibus Extra do jogador (caminho A, D12). No pedido do GLB, troca para o GLB sem imagens do cache; depois do
    /// spawn, põe as texturas comprimidas nos materiais do Piglet, sem mexer em nó. Qualquer falha deixa o jogo abrir o
    /// GLB completo: o pacote nunca derruba o ônibus (DESENHO 4.4).
    /// </summary>
    internal static class BusPackage
    {
        sealed class LoadedTexture
        {
            internal BuiltTexture Info;
            internal Task<DdsData> Read;
            internal Texture2D Texture;
            internal Texture2D Previous;      // recarga: vale se a nova falhar
            internal string Path;
            internal DateTime Stamp;
        }

        sealed class State
        {
            internal PackageFile Package;
            internal BuildManifest Manifest;
            internal string GeneratedDir;
            internal string IniGlb;
            internal string CachedGlb;        // o que o jogo abriu de fato
            internal GameObject PigletRoot;
            internal float ModelAt = -1, SpawnedAt = -1, GoneAt = -1;
            internal bool Spawned, Applied;
            internal readonly List<LoadedTexture> Textures = new();
            internal readonly List<Texture2D> Retired = new(); // saem depois do próximo Apply
            internal int Aniso = 8;
            internal DateTime TomlStamp, ManifestStamp, MaterialsStamp;
            internal TomlDocument MaterialsToml;
            internal RigDefinition Rig;
            internal Dictionary<string, Transform> Nodes;   // nós do GLB na carga, antes de o jogo mexer
            internal DateTime RigStamp;
            internal float NextPoll;
            internal readonly PacoteExtra Public = new();
            // A Utils limpa os Avisos quando o veículo troca; o que aparece na carga é repetido depois do spawn.
            internal readonly List<(Gravidade, string, string)> LoadProblems = new();
        }

        static State _s;
        internal static PacoteExtra Public => _s?.Public;
        internal static string CacheRoot => Path.Combine(ExtraMod.UserData, "cache");
        const string NoticeId = "pacote";

        internal static void Install()
        {
            Ganchos.ModeloGlbPedido += OnModelRequested;
            Ganchos.ModeloGlbCarregou += OnModelLoaded;
            Sdk.VeiculoTrocou += OnVehicleChanged;
        }

        static void OnModelRequested(PedidoDeModeloGlb p)
        {
            if (ExtraMod.DevMode.Value) ExtraMod.Log.Msg($"[glb] pedido {p.Original}");
            var dir = FindPackage(p.Original);
            if (dir == null) return;
            // Dirigindo o ônibus deste estado, outro pedido do mesmo tipo (um mod mostrando o modelo por Midia) não pode
            // apagar as texturas dele. Carregando, o pedido é do ônibus que vem aí e sempre vale.
            if (_s != null && _s.Spawned && Sdk.Fase == Fase.Dirigindo && IsPackageVehicle(_s))
            {
                if (ExtraMod.DevMode.Value) ExtraMod.Log.Msg($"[glb] ignorado (ônibus Extra em uso): {p.Original}");
                return;
            }
            Release();
            var s = new State { GeneratedDir = Path.Combine(dir, BuildManifest.OutputFolder), IniGlb = Path.GetFullPath(p.Original) };
            _s = s;
            s.Package = PackageFile.Load(dir);
            s.TomlStamp = Stamp(Path.Combine(dir, PackageFile.FileName));
            s.MaterialsToml = MaterialFile.Load(dir);
            s.MaterialsStamp = Stamp(Path.Combine(dir, MaterialSchema.FileName));
            s.Rig = RigFile.Load(dir);
            s.RigStamp = Stamp(Path.Combine(dir, RigSchema.FileName));
            Publish(s);
            ReadRuntimeSettings(s, s.Package);
            if (!Compatible(s)) return;

            var manifestPath = Path.Combine(s.GeneratedDir, BuildManifest.FileName);
            try
            {
                s.Manifest = BuildManifest.Read(manifestPath);
                s.ManifestStamp = Stamp(manifestPath);
            }
            catch (Exception e)
            {
                Problem(s, Gravidade.Aviso, "pacote sem extra build: texturas sem compressão", e.Message);
                return;
            }
            var gameSha = Hash.Sha256File(s.IniGlb);
            if (gameSha != s.Manifest.GameGlbSha256)
            {
                Problem(s, Gravidade.Aviso, "o GLB do jogo não bate com o build.json", "Rode extra build de novo. O ônibus abre com as texturas do GLB, sem compressão.");
                return;
            }
            var cached = PrepareCache(s);
            if (cached == null) return;

            // Tudo validado antes de trocar o caminho (hash e cabeçalho): depois da troca o jogo já abriu o GLB sem
            // imagens, e uma textura ruim deixaria o material em branco. Na tela de carga o custo não aparece.
            var loaded = new List<LoadedTexture>();
            foreach (var t in s.Manifest.Textures)
            {
                var path = Generated(s, t.File);
                try
                {
                    if (path == null) throw new InvalidDataException("aponta para fora da pasta do pacote");
                    var data = ReadChecked(path, t.Sha256);
                    loaded.Add(new LoadedTexture { Info = t, Path = path, Stamp = Stamp(path), Read = Task.FromResult(data) });
                }
                catch (Exception e)
                {
                    Problem(s, Gravidade.Aviso, $"textura {t.File}: {e.Message}", "Rode extra build de novo. O ônibus abre com as texturas do GLB, sem compressão.");
                    return;
                }
            }
            s.Textures.AddRange(loaded);
            p.Caminho = cached;
            s.CachedGlb = cached;
            s.Public.UsandoCache = true;
            ExtraMod.Log.Msg($"{s.Package.Id}: GLB sem imagens do cache, {s.Textures.Count} textura(s) comprimida(s) carregando");
        }

        /// <summary>Pasta do pacote: o GLB precisa estar em &lt;pacote&gt;/gerado/ ao lado de um pacote.toml.</summary>
        static string FindPackage(string glb)
        {
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(glb));
                if (dir == null || !string.Equals(Path.GetFileName(dir), BuildManifest.OutputFolder, StringComparison.OrdinalIgnoreCase)) return null;
                var pkg = Path.GetDirectoryName(dir);
                return pkg != null && File.Exists(Path.Combine(pkg, PackageFile.FileName)) ? pkg : null;
            }
            catch (Exception) { return null; }
        }

        static bool Compatible(State s)
        {
            var p = s.Package;
            if (!Sdk.Atende(Pacotes.Versao, p.ExtraMin))
            {
                Problem(s, Gravidade.Falha, $"{p.Name} precisa do PBSLoaderExtra {p.ExtraMin}", $"Instalado: {Pacotes.Versao}. O ônibus abre sem o Extra.");
                return false;
            }
            if (!Sdk.Atende(Sdk.Versao, p.SdkMin))
            {
                Problem(s, Gravidade.Falha, $"{p.Name} precisa da PBSLoaderCommonUtils {p.SdkMin}", $"Instalada: {Sdk.Versao}. O ônibus abre sem o Extra.");
                return false;
            }
            return true;
        }

        /// <summary>Arquivo de gerado/ pelo nome do build.json, ou null se ele sair da pasta do pacote (DESENHO 12).</summary>
        static string Generated(State s, string relative) =>
            string.IsNullOrEmpty(relative) ? null : s.Package.Resolve(BuildManifest.OutputFolder + "/" + relative);

        static bool IsPackageVehicle(State s)
        {
            if (!Veiculo.Existe) return false;
            try { return string.Equals(Path.GetFullPath(Veiculo.Pasta).TrimEnd('\\', '/'), Path.GetFullPath(s.Package.Folder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// UserData/PBSLoaderExtra/cache/&lt;sha256&gt;/modelo.glb (DESENHO 12): a chave junta o GLB sem imagens e a
        /// versão do Extra, então um build novo ou um Extra novo nunca reaproveitam um cache velho.
        /// </summary>
        static string PrepareCache(State s)
        {
            try
            {
                var src = Generated(s, s.Manifest.StrippedGlb ?? "sem_imagens.glb");
                if (src == null)
                {
                    Problem(s, Gravidade.Falha, "build.json aponta para fora da pasta do pacote", "O ônibus abre sem o Extra.");
                    return null;
                }
                var bytes = File.ReadAllBytes(src);
                if (Hash.Sha256(bytes) != s.Manifest.StrippedGlbSha256)
                {
                    Problem(s, Gravidade.Aviso, "sem_imagens.glb não bate com o build.json", "Rode extra build de novo.");
                    return null;
                }
                var key = Hash.Sha256(System.Text.Encoding.UTF8.GetBytes(s.Manifest.StrippedGlbSha256 + "|" + Pacotes.Versao));
                var dir = Path.Combine(CacheRoot, key);
                var dst = Path.Combine(dir, "modelo.glb");
                if (!File.Exists(dst) || new FileInfo(dst).Length != bytes.Length)
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(dst + ".tmp", bytes);
                    File.Move(dst + ".tmp", dst, true);
                }
                Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow);
                PruneCache(dir);
                return dst;
            }
            catch (Exception e)
            {
                Problem(s, Gravidade.Aviso, "cache do Extra indisponível", e.Message);
                return null;
            }
        }

        // Cada extra build gera uma chave nova; sem poda, o modo desenvolvedor enche o disco. Ficam as usadas por último.
        const int CacheKeep = 8;

        static void PruneCache(string current)
        {
            try
            {
                var old = new DirectoryInfo(CacheRoot).GetDirectories()
                    .Where(d => !string.Equals(d.FullName.TrimEnd('\\'), current.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(d => d.LastWriteTimeUtc).Skip(CacheKeep - 1);
                foreach (var d in old) d.Delete(true);
            }
            catch (Exception e) { ExtraMod.Log.Warning("poda do cache: " + e.Message); }
        }

        static DdsData ReadChecked(string path, string sha)
        {
            var b = File.ReadAllBytes(path);
            if (!string.IsNullOrEmpty(sha) && Hash.Sha256(b) != sha) throw new InvalidDataException("hash diferente do build.json (arquivo mudou depois do build)");
            return DdsData.Parse(b);
        }

        static Task<DdsData> ReadAsync(string path, string sha) => Task.Run(() => ReadChecked(path, sha));

        static void OnModelLoaded(GameObject model, string path)
        {
            if (ExtraMod.DevMode.Value) ExtraMod.Log.Msg($"[glb] carregado {path} ({model.name})");
            var s = _s;
            // Sem build válido o jogo abre o GLB original (sem textura comprimida); o rig e os materiais valem do mesmo jeito.
            var expected = s?.CachedGlb ?? s?.IniGlb;
            if (expected == null || !string.Equals(Path.GetFullPath(path), expected, StringComparison.OrdinalIgnoreCase)) return;
            s.PigletRoot = model;
            s.ModelAt = Time.realtimeSinceStartup;
            s.Nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) if (!s.Nodes.ContainsKey(t.name)) s.Nodes[t.name] = t;
            // GLB grande (sem o cache do build) termina de carregar depois do spawn: aplica de novo com o modelo inteiro.
            if (s.Applied) s.Applied = false;
        }

        static void OnVehicleChanged()
        {
            var s = _s;
            if (s == null) return;
            // O SDK relê o veículo (nova geração) passando um instante por "sem veículo"; o jogo não pede o GLB de novo,
            // então o estado só sai se o ônibus continuar ausente (GoneGraceS), e volta inteiro se for o mesmo pacote.
            if (!Veiculo.Existe) { if (s.Spawned && s.GoneAt < 0) s.GoneAt = Time.realtimeSinceStartup; return; }
            if (s.Spawned)
            {
                if (s.GoneAt < 0) return;
                s.GoneAt = -1;
                if (IsPackageVehicle(s)) { s.Applied = false; s.SpawnedAt = Time.realtimeSinceStartup; }
                else Release();
                return;
            }
            // O estado é do ônibus que pediu o GLB; se outro veículo nasceu (o pedido não virou ônibus), ele é largado.
            if (!IsPackageVehicle(s))
            {
                ExtraMod.Log.Msg($"{s.Package.Id}: o veículo que nasceu ({Veiculo.Pasta}) não é o do pacote; estado liberado");
                Release();
                return;
            }
            s.Spawned = true;
            s.SpawnedAt = Time.realtimeSinceStartup;
        }

        internal static void Frame()
        {
            var s = _s;
            if (s == null) return;
            if (s.GoneAt >= 0)
            {
                if (Time.realtimeSinceStartup - s.GoneAt >= GoneGraceS) Release();
                return;
            }
            if (s.Spawned && !s.Applied && ReadyToApply(s)) Apply(s);
            if (ExtraMod.DevMode.Value && s.Spawned && Time.realtimeSinceStartup >= s.NextPoll)
            {
                s.NextPoll = Time.realtimeSinceStartup + 1f;
                Poll(s);
            }
        }

        // O SDK vê o veículo antes de o Piglet terminar (E0c), e o jogo ainda ajusta os materiais logo depois do import
        // (AjeitaShadersMateriais/AjeitaSkin): espera o modelo e uma folga. Sem o aviso do modelo, desiste de esperar
        // depois de ModelTimeoutS e procura na raiz do veículo.
        const float SettleS = 0.5f, ModelTimeoutS = 30f, GoneGraceS = 3f;

        static bool ReadyToApply(State s)
        {
            if (!s.Textures.All(t => t.Read.IsCompleted)) return false;
            float now = Time.realtimeSinceStartup;
            if (s.CachedGlb == null) return now - s.SpawnedAt >= SettleS; // sem cache não há o que esperar, só os avisos
            if (s.ModelAt >= 0) return now - Math.Max(s.ModelAt, s.SpawnedAt) >= SettleS;
            return now - s.SpawnedAt >= ModelTimeoutS;
        }

        static void Apply(State s)
        {
            s.Applied = true;
            // O rig guarda a emissão e a pose de repouso dos materiais e nós de agora: sai antes de os materiais mudarem.
            Rig.Stop();
            // As texturas comprimidas entram nos materiais do Piglet, que também são a base dos materiais do Extra.
            ExtraMaterials.Restore();
            var byMaterial = new Dictionary<string, List<(string Prop, Texture2D Tex)>>(StringComparer.Ordinal);
            int failed = 0;
            foreach (var t in s.Textures)
            {
                if (t.Texture == null)
                {
                    try
                    {
                        // Result só com a tarefa concluída sem erro: nunca espera leitura na thread principal.
                        if (!t.Read.IsCompletedSuccessfully) throw t.Read.Exception?.GetBaseException() ?? new InvalidDataException("leitura não terminou");
                        t.Texture = t.Read.Result.Create($"extra/{s.Package.Id}/{Path.GetFileNameWithoutExtension(t.Path)}", s.Aniso);
                    }
                    catch (Exception e)
                    {
                        ExtraMod.Log.Warning($"{t.Info.File}: {e.Message}" + (t.Previous != null ? " (mantida a versão anterior)" : ""));
                        if (t.Previous == null) { failed++; continue; }
                        t.Texture = t.Previous;
                    }
                }
                foreach (var u in t.Info.Uses)
                {
                    if (!byMaterial.TryGetValue(u.Material, out var list)) byMaterial[u.Material] = list = new();
                    list.Add((u.Property, t.Texture));
                }
            }
            var roots = Roots(s);
            int applied = 0, materials = 0;
            var done = new HashSet<IntPtr>();
            foreach (var root in roots)
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || !done.Add(m.Pointer)) continue;
                        if (!byMaterial.TryGetValue(BaseName(m.name), out var list)) continue;
                        materials++;
                        foreach (var (prop, tex) in list)
                            if (m.HasProperty(prop)) { m.SetTexture(prop, tex); applied++; }
                    }
            s.Public.TexturasAplicadas = applied;
            int extraMaterials = 0;
            try { extraMaterials = ExtraMaterials.Apply(roots, s.Manifest, s.MaterialsToml, file => s.Textures.FirstOrDefault(t => t.Info.File == file)?.Texture, s.Aniso); }
            catch (Exception e) { ExtraMaterials.Restore(); ExtraMod.Log.Warning("materiais do Extra: " + e); }
            s.Public.MateriaisExtra = extraMaterials;
            try { if (extraMaterials > 0) ExtraProbes.Start(ExtraMaterials.Renderers.ToList()); else ExtraProbes.Stop(); }
            catch (Exception e) { ExtraProbes.Stop(); ExtraMod.Log.Warning("sondas do Extra: " + e); }
            StartRig(s, roots);
            var inUse = new HashSet<IntPtr>(s.Textures.Where(t => t.Texture != null).Select(t => t.Texture.Pointer));
            foreach (var r in s.Retired) if (r != null && !inUse.Contains(r.Pointer)) Object.Destroy(r);
            s.Retired.Clear();
            Publish(s, log: false);
            foreach (var (g, title, detail) in s.LoadProblems) Avisos.Notificar(ExtraMod.Name, "carga", g, $"Extra: {title}", detail, 10f);
            s.LoadProblems.Clear();
            var msg = $"{applied} textura(s) comprimida(s) em {materials} material(is), {extraMaterials} material(is) do Extra"
                      + (ShaderBundle.Loaded ? "" : " (sem bundle: materiais do Piglet)") + (failed > 0 ? $", {failed} falharam" : "");
            ExtraMod.Log.Msg($"{s.Package.Id}: {msg}");
            if (failed > 0) Problem(s, Gravidade.Aviso, $"{failed} textura(s) do pacote não carregaram", "Veja o log; rode extra build de novo.");
            else if (ExtraMod.DevMode.Value) Avisos.Notificar(ExtraMod.Name, "aplicado", Gravidade.Info, $"Extra: {s.Package.Name}", msg, 6f);
            Pacotes.NotifyApplied();
        }

        // O jogo tira rodas, portas e volante da raiz do GLB e pendura no veículo: a busca é na raiz do veículo,
        // mais o modelo se ele ainda não estiver dentro dela.
        static List<Transform> Roots(State s)
        {
            var roots = new List<Transform>();
            if (Veiculo.Raiz != null) roots.Add(Veiculo.Raiz);
            if (s.PigletRoot != null && !s.PigletRoot.WasCollected && (Veiculo.Raiz == null || !s.PigletRoot.transform.IsChildOf(Veiculo.Raiz))) roots.Add(s.PigletRoot.transform);
            return roots;
        }

        static void StartRig(State s, List<Transform> roots)
        {
            try { Rig.StopModelAnimations(roots, s.PigletRoot); }
            catch (Exception e) { ExtraMod.Log.Warning("animações do modelo: " + e.Message); }
            try { Rig.Start(roots, s.Rig, s.Package.Id, s.Nodes); }
            catch (Exception e) { Rig.Stop(); ExtraMod.Log.Warning("rig do Extra: " + e); }
            Publish(s, log: false);
        }

        // O Piglet e o jogo podem acrescentar " (Instance)" ao copiar o material.
        static string BaseName(string n) => n.EndsWith(" (Instance)", StringComparison.Ordinal) ? n.Substring(0, n.Length - 11) : n;

        static void Poll(State s)
        {
            var toml = Path.Combine(s.Package.Folder, PackageFile.FileName);
            var ts = Stamp(toml);
            if (ts != s.TomlStamp)
            {
                s.TomlStamp = ts;
                var p = PackageFile.Load(s.Package.Folder);
                if (p.Diagnostics.HasErrors)
                {
                    // Mantém a última versão válida; só os problemas da nova aparecem.
                    Publish(s, p);
                    ExtraMod.Log.Warning($"{p.Id}: pacote.toml com erro, mantida a versão anterior");
                }
                else
                {
                    s.Package = p;
                    Publish(s);
                    int before = s.Aniso;
                    ReadRuntimeSettings(s, p);
                    if (before != s.Aniso) foreach (var t in s.Textures.Where(t => t.Texture != null)) t.Texture.anisoLevel = s.Aniso;
                    Avisos.Notificar(ExtraMod.Name, "recarregado", Gravidade.Info, $"Extra: {p.Name}", "pacote.toml recarregado", 4f);
                }
            }

            var matsPath = Path.Combine(s.Package.Folder, MaterialSchema.FileName);
            var mst = Stamp(matsPath);
            if (mst != s.MaterialsStamp)
            {
                s.MaterialsStamp = mst;
                var md = MaterialFile.Load(s.Package.Folder);
                if (md.Diagnostics.HasErrors) { Publish(s, shownMaterials: md); ExtraMod.Log.Warning($"{s.Package.Id}: materiais.toml com erro, mantida a versão anterior"); }
                else
                {
                    s.MaterialsToml = md;
                    Publish(s);
                    s.Applied = false;
                    Avisos.Notificar(ExtraMod.Name, "recarregado", Gravidade.Info, $"Extra: {s.Package.Name}", "materiais.toml recarregado", 4f);
                }
            }

            var rigStamp = Stamp(Path.Combine(s.Package.Folder, RigSchema.FileName));
            if (rigStamp != s.RigStamp)
            {
                s.RigStamp = rigStamp;
                s.Rig = RigFile.Load(s.Package.Folder);
                // Seção com erro fica desligada e o resto roda: o rig novo vale mesmo com problemas, que vão para o aviso.
                if (s.Applied) StartRig(s, Roots(s)); else Publish(s);
                Avisos.Notificar(ExtraMod.Name, "recarregado", Gravidade.Info, $"Extra: {s.Package.Name}", "rig.toml recarregado", 4f);
            }

            var manifestPath = Path.Combine(s.GeneratedDir, BuildManifest.FileName);
            var ms = Stamp(manifestPath);
            bool manifestChanged = ms != s.ManifestStamp && s.Manifest != null;
            if (manifestChanged)
            {
                s.ManifestStamp = ms;
                try
                {
                    var m = BuildManifest.Read(manifestPath);
                    if (m.StrippedGlbSha256 != s.Manifest.StrippedGlbSha256)
                        Avisos.Notificar(ExtraMod.Name, "modelo", Gravidade.Aviso, $"Extra: {s.Package.Name}", "o modelo mudou no build: troque de ônibus para ver os nós novos", 8f);
                    else ReloadTextures(s, m);
                }
                catch (Exception e) { ExtraMod.Log.Warning("build.json: " + e.Message); }
                return;
            }
            // Textura trocada à mão (mesmo nome) sem build: recarrega só ela.
            var changed = s.Textures.Where(t => Stamp(t.Path) != t.Stamp).ToList();
            if (changed.Count > 0) ReloadTextures(s, s.Manifest, changed.Select(t => t.Info.File).ToHashSet());
        }

        // Lê em segundo plano e aplica pelo Frame quando tudo terminar; a textura anterior fica até a nova abrir.
        static void ReloadTextures(State s, BuildManifest m, HashSet<string> only = null)
        {
            var old = s.Textures.ToList();
            var keep = new List<LoadedTexture>();
            foreach (var info in m.Textures)
            {
                var prev = old.FirstOrDefault(t => t.Info.File == info.File);
                var path = Generated(s, info.File);
                if (path == null) { ExtraMod.Log.Warning($"build.json: {info.File} aponta para fora da pasta do pacote"); if (prev != null) keep.Add(prev); continue; }
                if (prev != null && prev.Info.Sha256 == info.Sha256 && (only == null || !only.Contains(info.File))) { keep.Add(prev); continue; }
                // Hash conferido só com build novo; arquivo trocado à mão vale como está (é o modo desenvolvedor).
                var sha = only != null ? null : info.Sha256;
                keep.Add(new LoadedTexture { Info = info, Path = path, Stamp = Stamp(path), Read = ReadAsync(path, sha), Previous = prev?.Texture });
            }
            foreach (var t in old) if (t.Texture != null && !keep.Contains(t)) s.Retired.Add(t.Texture);
            s.Manifest = m;
            s.Textures.Clear(); s.Textures.AddRange(keep);
            s.Applied = false;
        }

        static void ReadRuntimeSettings(State s, PackageFile p) => s.Aniso = (int)(p.Document.Integer("texturas", "anisotropia") ?? 8);

        static void Publish(State s, PackageFile shown = null, bool log = true, TomlDocument shownMaterials = null)
        {
            var p = shown ?? s.Package;
            var all = new DiagnosticList();
            all.AddRange(p.Diagnostics);
            if ((shownMaterials ?? s.MaterialsToml) is TomlDocument md) all.AddRange(md.Diagnostics);
            if (s.Rig != null) all.AddRange(s.Rig.Diagnostics);
            all.AddRange(Rig.Problems);
            s.Public.Id = s.Package.Id; s.Public.Nome = s.Package.Name; s.Public.Versao = s.Package.Version; s.Public.Pasta = s.Package.Folder;
            s.Public.Problemas = all.Sorted().Select(d => d.ToString()).ToList();
            if (log) foreach (var d in all.Sorted())
                if (d.Level == DiagnosticLevel.Error) ExtraMod.Log.Warning($"{p.Id}: {d}");
                else if (ExtraMod.DevMode.Value) ExtraMod.Log.Msg($"{p.Id}: {d}");

            var errors = all.Where(d => d.Level == DiagnosticLevel.Error).ToList();
            var warnings = all.Where(d => d.Level == DiagnosticLevel.Warning).ToList();
            if (errors.Count > 0)
            {
                var first = errors[0];
                var where = first.Line > 0 ? $"{first.File}, linha {first.Line}" : first.File;
                Avisos.Definir(ExtraMod.Name, NoticeId, true, Gravidade.Falha, $"{p.Name}: {where}: {first.Message}",
                    (first.Suggestion ?? "") + (errors.Count > 1 ? $" (+{errors.Count - 1} erro(s) no log)" : ""));
            }
            else if (warnings.Count > 0 && ExtraMod.DevMode.Value)
            {
                var first = warnings[0];
                Avisos.Definir(ExtraMod.Name, NoticeId, true, Gravidade.Aviso, $"{p.Name}: {first.File}, linha {first.Line}: {first.Message}", first.Suggestion);
            }
            else Avisos.Definir(ExtraMod.Name, NoticeId, false, Gravidade.Info, "");
        }

        static void Problem(State s, Gravidade g, string title, string detail)
        {
            ExtraMod.Log.Warning($"{s.Package?.Id}: {title}. {detail}");
            if (s.Spawned) Avisos.Notificar(ExtraMod.Name, "carga", g, $"Extra: {title}", detail, 10f);
            else s.LoadProblems.Add((g, title, detail));
        }

        static DateTime Stamp(string path)
        {
            try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue; }
            catch (Exception) { return DateTime.MinValue; }
        }

        static void Release()
        {
            var s = _s;
            _s = null;
            if (s == null) return;
            Rig.Stop();
            ExtraProbes.Stop();
            ExtraMaterials.Restore();
            var all = new Dictionary<IntPtr, Texture2D>();
            foreach (var t in s.Textures.Select(t => t.Texture).Concat(s.Retired)) if (t != null) all[t.Pointer] = t;
            foreach (var t in all.Values) Object.Destroy(t);
            Avisos.Limpar(ExtraMod.Name);
        }

        internal static string Describe()
        {
            var s = _s;
            if (s == null) return "nenhum pacote Extra no ônibus";
            int ok = s.Textures.Count(t => t.Texture != null);
            return $"{s.Package.Id} {s.Package.Version} cache={(s.CachedGlb != null)} spawn={s.Spawned} aplicado={s.Applied} texturas={ok}/{s.Textures.Count} " +
                   $"aplicadas={s.Public.TexturasAplicadas} aniso={s.Aniso} problemas={s.Public.Problemas.Count} modelo={(s.PigletRoot != null && !s.PigletRoot.WasCollected ? s.PigletRoot.name : "-")}";
        }

        internal static IEnumerable<string> TextureReport()
        {
            var s = _s;
            if (s == null) yield break;
            foreach (var t in s.Textures)
                yield return t.Texture == null ? $"{t.Info.File}: não carregada"
                    : $"{t.Info.File}: {t.Texture.format} {t.Texture.width}x{t.Texture.height} mips={t.Texture.mipmapCount} aniso={t.Texture.anisoLevel} usos={string.Join(",", t.Info.Uses.Select(u => u.Material + "." + u.Property))}";
        }
    }
}
