using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using PBSLoaderCommonInterface.Garagem;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonInterface
{
    internal enum CategoriaItem { Todos, Extra, Mod, Padrao }

    internal sealed class InfoSelecao
    {
        public string Bruto;
        public CategoriaItem Categoria;
        public bool EhExtra => Categoria == CategoriaItem.Extra;
        public string Nome;
        public string Subtitulo;
        public string RotuloBadge;
        public string M1Rotulo, M1Valor;
        public string M2Rotulo, M2Valor;
        public string Resumo;
        public string Pasta;
    }

    // Metadados limpos e amigáveis para telas de seleção: lê pacote.toml (Fase Extra) e .ini (mods
    // clássicos) uma única vez por arquivo, evitando mostrar sufixos técnicos como ".extra.ini" ou
    // métricas genéricas ("Origem / Formato") sem utilidade real.
    internal static class MetaSelecao
    {
        static readonly Dictionary<string, InfoSelecao> _cacheOnibus = new(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, int> _cacheSkins = new(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, int> _cacheLinhasMapa = new(StringComparer.OrdinalIgnoreCase);

        internal static string UltimoOnibusNome { get; set; }
        internal static string UltimoMapaNome { get; set; }

        internal static void LimparCache()
        {
            _cacheOnibus.Clear();
            _cacheSkins.Clear();
            _cacheLinhasMapa.Clear();
        }

        internal static InfoSelecao Onibus(string bruto)
        {
            if (string.IsNullOrEmpty(bruto))
                return new InfoSelecao { Bruto = "", Nome = "—", Subtitulo = "", RotuloBadge = UiText.Get("meta.badge_vehicle"), Categoria = CategoriaItem.Padrao };

            if (_cacheOnibus.TryGetValue(bruto, out var cached)) return cached;

            bool ehMod = bruto.StartsWith("MOD ", StringComparison.OrdinalIgnoreCase);
            bool ehExtra = bruto.IndexOf(".extra", StringComparison.OrdinalIgnoreCase) >= 0;
            var ini = ehMod ? Previa3D.IniDoItem(bruto) : null;

            string nomeLimpo = LimparNomeArquivo(bruto);
            var info = new InfoSelecao
            {
                Bruto = bruto,
                Categoria = ehExtra ? CategoriaItem.Extra : ehMod ? CategoriaItem.Mod : CategoriaItem.Padrao,
                Nome = nomeLimpo,
                RotuloBadge = ehExtra ? "FASE EXTRA" : ehMod ? UiText.Get("meta.badge_classic_mod") : UiText.Get("select.badge_default"),
                M1Rotulo = UiText.Get("select.category"),
                M1Valor = ehExtra ? "Extra" : ehMod ? UiText.Get("select.mod") : UiText.Get("meta.native"),
                M2Rotulo = UiText.Get("meta.structure"),
                M2Valor = UiText.Get("select.default"),
            };

            if (ini != null && File.Exists(ini))
            {
                info.Pasta = Path.GetDirectoryName(ini);
                LerDetalhesOnibus(ini, info);
            }
            else if (ehMod)
            {
                info.Subtitulo = ehExtra ? "FASE EXTRA" : UiText.Get("select.badge_mod");
            }
            else
            {
                info.Subtitulo = UiText.Get("meta.game_default");
                info.M1Rotulo = UiText.Get("mods.origin");
                info.M1Valor = UiText.Get("meta.native");
                info.M2Rotulo = UiText.Get("meta.format");
                info.M2Valor = UiText.Get("meta.built_in");
            }

            _cacheOnibus[bruto] = info;
            return info;
        }

        internal static InfoSelecao Pintura(string bruto, int total = 0)
        {
            bool ehMod = !string.IsNullOrEmpty(bruto) && bruto.StartsWith("MOD ", StringComparison.OrdinalIgnoreCase);
            string nome = LimparNomeArquivo(bruto);
            return new InfoSelecao
            {
                Bruto = bruto,
                Categoria = ehMod ? CategoriaItem.Mod : CategoriaItem.Padrao,
                Nome = string.IsNullOrEmpty(nome) ? UiText.Get("meta.default_paint") : nome,
                Subtitulo = ehMod ? UiText.Get("meta.additional_paint") : UiText.Get("meta.package_paint"),
                RotuloBadge = ehMod ? UiText.Get("meta.custom") : UiText.Get("meta.from_vehicle"),
                M1Rotulo = UiText.Get("select.vehicle"),
                M1Valor = !string.IsNullOrEmpty(UltimoOnibusNome) ? Cortar(UltimoOnibusNome, 22) : UiText.Get("select.selected"),
                M2Rotulo = UiText.Get("mods.options"),
                M2Valor = total > 0 ? total.ToString() : "1",
            };
        }

        internal static InfoSelecao Mapa(string bruto)
        {
            bool ehMod = !string.IsNullOrEmpty(bruto) && bruto.StartsWith("MOD ", StringComparison.OrdinalIgnoreCase);
            string nome = LimparNomeArquivo(bruto);
            int? linhas = ContarLinhasMapa(bruto);
            return new InfoSelecao
            {
                Bruto = bruto,
                Categoria = ehMod ? CategoriaItem.Mod : CategoriaItem.Padrao,
                Nome = string.IsNullOrEmpty(nome) ? "—" : nome,
                Subtitulo = ehMod ? UiText.Get("meta.map_mod") : UiText.Get("meta.default_map"),
                RotuloBadge = ehMod ? UiText.Get("meta.map_mod") : UiText.Get("meta.native_map"),
                M1Rotulo = UiText.Get("select.category"),
                M1Valor = ehMod ? UiText.Get("meta.community") : UiText.Get("meta.original"),
                M2Rotulo = linhas.HasValue ? UiText.Get("meta.lines") : UiText.Get("meta.scenery"),
                M2Valor = linhas.HasValue ? linhas.Value.ToString() : UiText.Get("meta.urban"),
            };
        }

        internal static InfoSelecao Linha(string bruto, int totalLinhas = 0)
        {
            string nome = LimparNomeArquivo(bruto);
            string codigo = ExtrairCodigoLinha(nome, out var resto);
            return new InfoSelecao
            {
                Bruto = bruto,
                Categoria = CategoriaItem.Padrao,
                Nome = !string.IsNullOrEmpty(resto) ? resto : nome,
                Subtitulo = !string.IsNullOrEmpty(codigo) ? UiText.Format("meta.line_code", codigo.ToUpperInvariant()) : UiText.Get("meta.map_route"),
                RotuloBadge = !string.IsNullOrEmpty(codigo) ? UiText.Format("meta.line_code", codigo) : UiText.Get("meta.line_badge"),
                M1Rotulo = UiText.Get("mods.origin_map"),
                M1Valor = !string.IsNullOrEmpty(UltimoMapaNome) ? Cortar(UltimoMapaNome, 22) : UiText.Get("meta.active"),
                M2Rotulo = UiText.Get("meta.available"),
                M2Valor = totalLinhas > 0 ? totalLinhas.ToString() : "—",
            };
        }

        internal static InfoSelecao Carga(string bruto)
        {
            bool ehMod = !string.IsNullOrEmpty(bruto) && bruto.StartsWith("MOD ", StringComparison.OrdinalIgnoreCase);
            return new InfoSelecao
            {
                Bruto = bruto,
                Categoria = ehMod ? CategoriaItem.Mod : CategoriaItem.Padrao,
                Nome = LimparNomeArquivo(bruto),
                Subtitulo = ehMod ? UiText.Get("meta.cargo_mod") : UiText.Get("meta.default_cargo"),
                RotuloBadge = ehMod ? UiText.Get("meta.mod_cargo") : UiText.Get("meta.default_cargo"),
                M1Rotulo = UiText.Get("select.category"),
                M1Valor = ehMod ? UiText.Get("select.mod") : UiText.Get("select.default"),
                M2Rotulo = UiText.Get("meta.hitch"),
                M2Valor = UiText.Get("meta.compatible"),
            };
        }

        static void LerDetalhesOnibus(string ini, InfoSelecao info)
        {
            try
            {
                var cfg = OnibusMod.LerIni(ini);
                string modName = Valor(cfg, "mod", "name");
                if (!string.IsNullOrWhiteSpace(modName)) info.Nome = LimparNomeArquivo(modName);

                var raizMods = Path.GetDirectoryName(ini);
                var baseDirRel = Valor(cfg, "config", "baseDir");
                var baseDir = !string.IsNullOrEmpty(baseDirRel)
                    ? Path.Combine(raizMods, baseDirRel.Replace('/', Path.DirectorySeparatorChar))
                    : Path.Combine(raizMods, Path.GetFileNameWithoutExtension(ini));

                string template = Valor(cfg, "data", "template");
                string chassiFmt = FormatarChassi(template);
                int portas = cfg.TryGetValue("doors", out var dSec) ? dSec.Count : 0;
                float massaKg = 0;
                if (float.TryParse(Valor(cfg, "data", "mass1"), NumberStyles.Float, CultureInfo.InvariantCulture, out var mIni))
                    massaKg = mIni;

                string autor = Valor(cfg, "mod", "author");
                string versao = null;
                int botoes = 0;

                // Se for pacote Fase Extra, baseDir termina em "_gerado"; o pacote.toml fica um nível acima.
                string pastaPacote = baseDir;
                if (Path.GetFileName(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    .Equals("_gerado", StringComparison.OrdinalIgnoreCase))
                    pastaPacote = Path.GetDirectoryName(baseDir);

                var pacoteToml = Path.Combine(pastaPacote, "pacote.toml");
                if (File.Exists(pacoteToml))
                {
                    info.Categoria = CategoriaItem.Extra;
                    info.RotuloBadge = "FASE EXTRA";
                    LerTomlPacote(pacoteToml, ref modName, ref autor, ref versao, ref template, ref massaKg, ref portas, ref botoes);
                    if (!string.IsNullOrWhiteSpace(modName)) info.Nome = modName.Trim();
                    chassiFmt = FormatarChassi(template);
                }

                // Contagem de skins disponíveis (cacheada por ini)
                int nSkins = ContarSkins(ini);

                info.M1Rotulo = UiText.Get("meta.chassis");
                info.M1Valor = !string.IsNullOrEmpty(chassiFmt) ? chassiFmt : UiText.Get("meta.conventional");

                if (nSkins > 0)
                {
                    info.M2Rotulo = UiText.Get("meta.paints");
                    info.M2Valor = nSkins.ToString();
                }
                else if (portas > 0)
                {
                    info.M2Rotulo = UiText.Get("meta.doors");
                    info.M2Valor = portas.ToString();
                }
                else
                {
                    info.M2Rotulo = UiText.Get("select.type");
                    info.M2Valor = info.Categoria == CategoriaItem.Extra ? UiText.Get("meta.extra_glb") : UiText.Get("meta.classic");
                }

                var sub = new List<string> { info.Categoria == CategoriaItem.Extra ? "FASE EXTRA" : UiText.Get("select.badge_mod") };
                if (!string.IsNullOrEmpty(chassiFmt)) sub.Add(chassiFmt.ToUpperInvariant());
                if (!string.IsNullOrEmpty(autor)) sub.Add(autor.ToUpperInvariant());
                info.Subtitulo = string.Join(" · ", sub);

                var res = new List<string>();
                if (!string.IsNullOrEmpty(autor)) res.Add(UiText.Get("meta.author_prefix") + autor + (!string.IsNullOrEmpty(versao) ? $" (v{versao})" : ""));
                if (massaKg >= 1000f) res.Add(UiText.Format("meta.mass", (massaKg / 1000f).ToString("0.#")));
                if (portas > 0) res.Add(portas == 1 ? UiText.Get("meta.one_door") : UiText.Format("meta.n_doors", portas));
                if (botoes > 0) res.Add(UiText.Format("meta.n_controls", botoes));
                info.Resumo = string.Join("  ·  ", res);
            }
            catch
            {
                // Fallback seguro caso um mod tenha .ini malformado
            }
        }

        static void LerTomlPacote(string path, ref string nome, ref string autor, ref string versao,
            ref string chassi, ref float massaKg, ref int portas, ref int botoes)
        {
            string secao = "";
            int nPortas = 0, nBotoes = 0;
            foreach (var raw in File.ReadAllLines(path))
            {
                var l = raw.Trim();
                if (l.Length == 0 || l[0] == '#') continue;
                if (l.StartsWith("[[") && l.EndsWith("]]"))
                {
                    secao = l.Substring(2, l.Length - 4).Trim().ToLowerInvariant();
                    if (secao == "portas") nPortas++;
                    else if (secao == "botao") nBotoes++;
                    continue;
                }
                if (l[0] == '[' && l.EndsWith("]"))
                {
                    secao = l.Substring(1, l.Length - 2).Trim().ToLowerInvariant();
                    continue;
                }
                int eq = l.IndexOf('=');
                if (eq <= 0) continue;
                var k = l.Substring(0, eq).Trim().ToLowerInvariant();
                var v = l.Substring(eq + 1).Trim().Trim('"');
                if (secao == "")
                {
                    if (k == "nome" && !string.IsNullOrEmpty(v)) nome = v;
                    else if (k == "autor" && !string.IsNullOrEmpty(v)) autor = v;
                    else if (k == "versao" && !string.IsNullOrEmpty(v)) versao = v;
                }
                else if (secao == "chassi")
                {
                    if (k == "tipo" && !string.IsNullOrEmpty(v)) chassi = v;
                    else if (k == "massa_kg" && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var m)) massaKg = m;
                }
            }
            if (nPortas > 0) portas = nPortas;
            botoes = nBotoes;
        }

        static int ContarSkins(string ini)
        {
            if (string.IsNullOrEmpty(ini)) return 0;
            if (_cacheSkins.TryGetValue(ini, out var c)) return c;
            int total = 0;
            try { total = OnibusMod.Skins(ini).Count; }
            catch { }
            _cacheSkins[ini] = total;
            return total;
        }

        static int? ContarLinhasMapa(string bruto)
        {
            if (string.IsNullOrEmpty(bruto) || !bruto.StartsWith("MOD ", StringComparison.OrdinalIgnoreCase)) return null;
            if (_cacheLinhasMapa.TryGetValue(bruto, out var c)) return c > 0 ? c : null;
            int total = 0;
            try
            {
                var pastaBuses = Il2Cpp.ProtonPaths.pastaModsBuses;
                var pastaMaps = !string.IsNullOrEmpty(pastaBuses)
                    ? Path.Combine(Path.GetDirectoryName(pastaBuses.TrimEnd('/', '\\')), "maps") : null;
                if (!string.IsNullOrEmpty(pastaMaps) && Directory.Exists(pastaMaps))
                {
                    var nome = bruto.Substring(4).Trim();
                    var mapFile = Path.Combine(pastaMaps, nome);
                    if (!File.Exists(mapFile) && !nome.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                        mapFile += ".txt";
                    if (File.Exists(mapFile))
                    {
                        var mapFolder = Path.Combine(pastaMaps, LimparNomeArquivo(nome));
                        var ep = Path.Combine(mapFolder, "entrypoints.txt");
                        if (!File.Exists(ep)) ep = Path.Combine(pastaMaps, LimparNomeArquivo(nome), "dest", "entrypoints.txt");
                        if (File.Exists(ep))
                        {
                            foreach (var l in File.ReadAllLines(ep))
                                if (l.TrimStart().StartsWith("[entrypoint", StringComparison.OrdinalIgnoreCase)) total++;
                        }
                    }
                }
            }
            catch { }
            _cacheLinhasMapa[bruto] = total;
            return total > 0 ? total : null;
        }

        static string Valor(Dictionary<string, Dictionary<string, string>> ini, string sec, string chave) =>
            ini.TryGetValue(sec, out var s) && s.TryGetValue(chave, out var v) && v.Length > 0 ? v : null;

        internal static string LimparNomeArquivo(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            if (s.StartsWith("MOD ", StringComparison.OrdinalIgnoreCase)) s = s.Substring(4).Trim();
            return Tela.NomeLegivel(s);
        }

        static string ExtrairCodigoLinha(string nome, out string resto)
        {
            resto = nome;
            if (string.IsNullOrEmpty(nome)) return null;
            // Padrão comum: "101A Centro / Terminal" ou "101-A - Centro"
            int i = 0;
            while (i < nome.Length && (char.IsDigit(nome[i]) || nome[i] == '-' || (i > 0 && char.IsLetter(nome[i]) && char.IsDigit(nome[i - 1]))))
                i++;
            if (i >= 2 && i < nome.Length - 2 && (nome[i] == ' ' || nome[i] == '-' || nome[i] == '_'))
            {
                var cod = nome.Substring(0, i).Trim('-', ' ', '_');
                var tail = nome.Substring(i).Trim(' ', '-', '_');
                if (cod.Length <= 8 && tail.Length >= 3)
                {
                    resto = tail;
                    return cod;
                }
            }
            return null;
        }

        static string FormatarChassi(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var k = raw.Trim().ToLowerInvariant();
            if (k.Contains("biarticul")) return UiText.Get("meta.biarticulated");
            if (k.Contains("superarticul")) return UiText.Get("meta.superarticulated");
            if (k.Contains("articul")) return UiText.Get("meta.articulated");
            if (k.Contains("double_decker") || k == "dd") return "Double Decker";
            return k switch
            {
                "rigido" or "4x2" or "4x2_rear" or "4x2_front" or "urban" => UiText.Get("meta.chassis_4x2"),
                "trucado" or "6x2" or "6x2_rear" => UiText.Get("meta.chassis_6x2"),
                "trucado_frontal" or "6x2_front" => UiText.Get("meta.chassis_6x2_front"),
                "trucado_duplo" or "8x2" => UiText.Get("meta.chassis_8x2"),
                "micro" or "microonibus" => UiText.Get("meta.minibus"),
                _ => Cortar(raw.Trim().Replace('_', ' ').ToUpperInvariant(), 18),
            };
        }

        internal static string Cortar(string s, int max = 32)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
            int corte = s.LastIndexOf(' ', max - 1);
            if (corte < max / 2) corte = max - 1;
            return s.Substring(0, corte).TrimEnd() + "…";
        }
    }
}
