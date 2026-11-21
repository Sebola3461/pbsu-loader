using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Extra.Format;
using PBSLoaderCommonUtils;

namespace Extra.Cli
{
    /// <summary>Sinais do catálogo da Utils vistos fora do jogo: tipo e valores certos, leitores de valor zero.</summary>
    internal sealed class CatalogSignals : ISignalResolver
    {
        readonly Func<string, bool> _extraName;

        /// <param name="extraName">Nomes a mais aceitos como texto livre (estado.* do rig), ou null.</param>
        internal CatalogSignals(Func<string, bool> extraName = null) { _extraName = extraName; }

        public SignalBinding Resolve(string name)
        {
            var e = SignalCatalog.Find(name);
            if (e != null)
                return new SignalBinding
                {
                    Type = e.Kind switch { TipoSinal.Logico => ExprType.Logic, TipoSinal.Texto => ExprType.Text, _ => ExprType.Number },
                    Values = e.Values, Number = () => 0, Logic = () => false, Text = () => "",
                };
            if (name.StartsWith(SignalCatalog.DataPrefix, StringComparison.Ordinal) && name.Count(c => c == '.') >= 2)
                return new SignalBinding { Type = ExprType.Number, Number = () => 0 };
            if (_extraName != null && _extraName(name)) return new SignalBinding { Type = ExprType.Text, Text = () => "" };
            return null;
        }

        public string Suggest(string name) => SignalCatalog.Suggest(name);
    }

    internal static class SignalCommands
    {
        /// <summary>extra signals [arquivo.json]: o catálogo para o plugin (nome, tipo, unidade, faixa, valores).</summary>
        internal static int Signals(string file)
        {
            var list = new JsonArray();
            foreach (var e in SignalCatalog.All)
            {
                var o = new JsonObject
                {
                    ["nome"] = e.Name,
                    ["tipo"] = e.Kind switch { TipoSinal.Logico => "logico", TipoSinal.Texto => "texto", _ => "numero" },
                    ["descricao"] = e.Description,
                };
                if (e.Kind == TipoSinal.Numero) { o["unidade"] = e.Unit; o["minimo"] = e.Min; o["maximo"] = e.Max; }
                if (e.Kind == TipoSinal.Texto) o["valores"] = new JsonArray(e.Values.Select(v => (JsonNode)v).ToArray());
                list.Add(o);
            }
            var root = new JsonObject
            {
                ["versao"] = 1,
                ["descricao"] = "Gerado por extra signals a partir de PBSLoaderCommonUtils/Veiculos/SignalCatalog.cs. Também valem dados.<Mod>.<chave> (número) e estado.<parte> (texto).",
                ["sinais"] = list,
            };
            var json = root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
            });
            if (file != null) File.WriteAllText(file, json, new UTF8Encoding(false)); else Console.WriteLine(json);
            return 0;
        }

        /// <summary>extra check-expr "texto" [--tipo numero|logico|texto]: "ok TIPO" (0) ou "erro coluna N: msg" (1).</summary>
        internal static int CheckExpression(string text, string expected)
        {
            var line = Check(text, expected);
            Console.WriteLine(line);
            return line.StartsWith("ok ", StringComparison.Ordinal) ? 0 : 1;
        }

        /// <summary>
        /// --stdin: uma expressão por linha, ou "tipo&lt;TAB&gt;expressão"; uma resposta por linha, na mesma ordem e no formato
        /// do check-expr. Linha vazia responde linha vazia. Saída 1 se alguma deu erro.
        /// </summary>
        internal static int CheckExpressions(TextReader input, string expected)
        {
            int code = 0;
            string line;
            while ((line = input.ReadLine()) != null)
            {
                if (line.Length == 0) { Console.WriteLine(); continue; }
                string type = expected, text = line;
                int tab = line.IndexOf('\t');
                if (tab > 0) { type = line.Substring(0, tab); text = line.Substring(tab + 1); }
                var answer = Check(text, type);
                if (!answer.StartsWith("ok ", StringComparison.Ordinal)) code = 1;
                Console.WriteLine(answer);
                Console.Out.Flush();
            }
            return code;
        }

        static string Check(string text, string expected)
        {
            ExprType? want = expected switch { null => null, "numero" => ExprType.Number, "logico" => ExprType.Logic, "texto" => ExprType.Text, _ => (ExprType?)null };
            if (expected != null && want == null) return "erro coluna 1: o tipo aceita numero, logico ou texto";
            try
            {
                // estado.* depende das partes do pacote; aqui vale qualquer nome, o doctor confere contra o rig.toml.
                var c = ExpressionCompiler.Compile(text, new CatalogSignals(n => n.StartsWith("estado.", StringComparison.Ordinal) && n.Length > 7), new ExprClock(), want);
                return "ok " + (c.Type switch { ExprType.Logic => "logico", ExprType.Text => "texto", _ => "numero" });
            }
            catch (ExprError e)
            {
                return $"erro coluna {e.Column}: {e.Message}";
            }
        }
    }
}
