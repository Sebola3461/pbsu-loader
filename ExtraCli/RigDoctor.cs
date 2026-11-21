using System;
using System.Collections.Generic;
using System.Linq;
using Extra.Format;

namespace Extra.Cli
{
    /// <summary>Confere o rig.toml contra o modelo e o catálogo de sinais (mensagens da nota contrato-rig).</summary>
    internal static class RigDoctor
    {
        internal static void Check(PreparedModel m, DiagnosticList d)
        {
            var def = RigFile.Load(m.Package.Folder);
            d.AddRange(def.Diagnostics);
            if (def.Items.Count == 0) return;

            var nodeNames = Names(m.Glb, "nodes");
            var materials = new HashSet<string>(Names(m.Glb, "materials"), StringComparer.Ordinal);
            var clips = Names(m.Glb, "animations").Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
            var nodeCount = nodeNames.GroupBy(n => n, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            // O Piglet troca "." por "_": "Ponteiro.001" e "Ponteiro_001" viram o mesmo nome no jogo.
            var collisions = nodeNames.Distinct(StringComparer.Ordinal).GroupBy(n => n.Replace('.', '_'), StringComparer.Ordinal)
                .Where(g => g.Count() > 1).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var states = new HashSet<string>(def.StateSignals, StringComparer.Ordinal);
            var resolver = new CatalogSignals(states.Contains);
            const string F = RigSchema.FileName;

            foreach (var g in def.Items.Where(i => i.Clip != null).GroupBy(i => i.Clip, StringComparer.Ordinal).Where(g => g.Count() > 1))
                d.Warning(F, g.First().Line, $"o clipe \"{g.Key}\" é comandado por {string.Join(" e ", g.Select(i => $"[{i.Section}]"))}; as seções brigam pelo tempo do clipe.",
                    "Deixe uma só: partes para porta, tampa ou janela; clipes para sinal contínuo.");
            // Luz e material na mesma emissão escrevem no mesmo quadro, e a última ganha.
            foreach (var g in def.Items.Where(i => i.Material != null && (i.Kind == RigKind.Light || i.Kind == RigKind.Material && i.Property == "emissao"))
                         .GroupBy(i => i.Material, StringComparer.Ordinal).Where(g => g.Count() > 1))
                d.Error(F, g.First().Line, $"a emissão do material \"{g.Key}\" é escrita por {string.Join(" e ", g.Select(i => $"[{i.Section}]"))}; deixe uma seção só.",
                    "Junte as condições numa expressão: quando = \"a ou b\", ou intensidade = \"se(a, 1, 0.3)\".");
            foreach (var g in def.Items.Where(i => i.Kind == RigKind.Needle).GroupBy(i => i.Node, StringComparer.Ordinal).Where(g => g.Count() > 1))
                d.Warning(F, g.First().Line, $"o nó \"{g.Key}\" é movido por {string.Join(" e ", g.Select(i => $"[{i.Section}]"))}; vale a última.");

            var clipNodes = ClipNodes(m.Glb);
            foreach (var item in def.Items)
            {
                string label = $"[{item.Section}]";
                if (item.Clip != null && clipNodes.TryGetValue(item.Clip, out var animated))
                    foreach (var node in animated)
                        if (RigSchema.GameOwnedMark(node) is string owned)
                            d.Warning(F, item.Line, $"{label}: o clipe \"{item.Clip}\" anima o nó \"{node}\", que é do jogo; o clipe não alcança a peça.",
                                "Anime uma peça sem marca do jogo, ou deixe o jogo cuidar dela pelo .ini.");
                if (item.Node != null)
                {
                    if (!nodeCount.TryGetValue(item.Node, out int count)) d.Error(F, item.Line, $"{label}: o nó \"{item.Node}\" não existe no modelo.", Near(item.Node, nodeCount.Keys));
                    else if (count > 1) d.Warning(F, item.Line, $"{label}: o nó \"{item.Node}\" aparece {count} vezes no modelo; vale o primeiro.");
                    else if (collisions.TryGetValue(item.Node.Replace('.', '_'), out var same))
                        d.Warning(F, item.Line, $"{label}: no jogo, os nós {string.Join(" e ", same.Select(x => $"\"{x}\""))} ficam com o mesmo nome; o rig pode pegar o outro.",
                            "Renomeie um deles no Blender.");
                    if (item.Kind == RigKind.Needle && RigSchema.GameNeedleMark(item.Node) is string mark)
                        d.Error(F, item.Line, $"{label}: {RigSchema.GameNeedleMessage(item.Node, mark)}");
                }
                if (item.Material != null && !materials.Contains(item.Material))
                    d.Error(F, item.Line, $"{label}: o material \"{item.Material}\" não existe no modelo.", Near(item.Material, materials));
                if (item.Clip != null && !clips.Contains(item.Clip))
                    d.Error(F, item.Line, $"{label}: o clipe \"{item.Clip}\" não existe no modelo (clipes: {(clips.Count > 0 ? string.Join(", ", clips) : "nenhum; exporte com animações")}).");

                Expression(d, label, item, "sinal", item.Kind is RigKind.Needle or RigKind.Clip ? item.Signal : null, ExprType.Number, resolver);
                if (item.Kind is RigKind.Needle or RigKind.Clip && item.Map != null && LogicResult(item.Signal, resolver))
                {
                    double top = item.Map.Max(p => p[0]);
                    if (top > 1)
                        d.Warning(F, item.Line, $"{label}: o sinal {item.Signal} é lógico (entra como 0 ou 1), mas o mapa vai até {top.ToString(System.Globalization.CultureInfo.InvariantCulture)}. Para porta, tampa ou janela use uma ligação Parte.");
                }
                Expression(d, label, item, "valor", item.Kind == RigKind.Material ? item.Signal : null, ExprType.Number, resolver);
                Expression(d, label, item, "intensidade", item.Kind == RigKind.Light ? item.Signal : null, ExprType.Number, resolver);
                Expression(d, label, item, "quando", item.When, ExprType.Logic, resolver);
            }
        }

        static void Expression(DiagnosticList d, string label, RigItem item, string key, string text, ExprType type, CatalogSignals resolver)
        {
            if (text == null) return;
            try { ExpressionCompiler.Compile(text, resolver, new ExprClock(), type); }
            catch (ExprError e)
            {
                // O sinal inexistente tem mensagem própria no contrato; o resto sai com a coluna.
                if (e.Message.StartsWith("o sinal ", StringComparison.Ordinal))
                    d.Error(RigSchema.FileName, item.Line, $"{label}: {e.Message}");
                else if (e.Message.StartsWith("o resultado precisa ser", StringComparison.Ordinal))
                    d.Error(RigSchema.FileName, item.Line, $"{label}: {key} precisa ser {ExpressionCompiler.TypeName(type)}");
                else
                    d.Error(RigSchema.FileName, item.Line, $"{label}, {key}, coluna {e.Column}: {e.Message}");
            }
        }

        // Tipo da expressão antes da conversão de lógico para número.
        static bool LogicResult(string text, CatalogSignals resolver)
        {
            try { return ExpressionCompiler.Compile(text, resolver, new ExprClock()).Type == ExprType.Logic; }
            catch (ExprError) { return false; }
        }

        static string Near(string name, IEnumerable<string> candidates) => TolerantToml.Suggest(name, candidates);

        static Dictionary<string, List<string>> ClipNodes(GlbFile glb)
        {
            var nodes = glb.Items("nodes");
            var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var a in glb.Items("animations"))
            {
                var name = a?["name"]?.GetValue<string>();
                if (string.IsNullOrEmpty(name)) continue;
                var list = map.TryGetValue(name, out var l) ? l : map[name] = new List<string>();
                foreach (var c in a["channels"] as System.Text.Json.Nodes.JsonArray ?? new System.Text.Json.Nodes.JsonArray())
                {
                    int? idx = c?["target"]?["node"]?.GetValue<int>();
                    if (idx is int i && i >= 0 && i < nodes.Count && nodes[i]?["name"]?.GetValue<string>() is string n && !list.Contains(n)) list.Add(n);
                }
            }
            return map;
        }

        static List<string> Names(GlbFile glb, string array) =>
            glb.Items(array).Select(n => n?["name"]?.GetValue<string>()).Where(n => !string.IsNullOrEmpty(n)).ToList();
    }
}
