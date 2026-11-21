using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Extra.Format;

namespace Extra.Cli
{
    internal static class Program
    {
        const string Usage = @"extra — ferramenta de criação do PBSLoaderExtra

  extra new onibus <pasta>       cria o esqueleto do pacote
  extra build <pasta> [--forcar] gera o .ini, os arquivos do jogo, o GLB do jogo, o GLB sem imagens e as texturas BC7/BC5
  extra doctor <pasta>           confere o pacote e o modelo sem gravar nada
  extra schema [pacote|materiais|rig] [arquivo.json]   escreve o JSON Schema do pacote.toml, materiais.toml ou rig.toml
  extra signals [arquivo.json]   lista os sinais (nome, tipo, unidade, faixa, valores) para o plugin
  extra check-expr ""texto"" [--tipo numero|logico|texto]   confere uma expressão do rig: ok TIPO ou erro coluna N
  extra check-expr --stdin [--tipo T]   uma expressão por linha (ou TIPO<TAB>expressão), uma resposta por linha

Saída do doctor e do build: erro, aviso ou dica, com arquivo e linha. Código de saída 1 quando há erro.";

        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            if (args.Length == 0 || args[0] is "-h" or "--help" or "ajuda") { Console.WriteLine(Usage); return args.Length == 0 ? 1 : 0; }
            try
            {
                switch (args[0])
                {
                    case "new" when args.Length >= 3: return Commands.New(args[1], args[2]);
                    case "build" when args.Length >= 2: return Commands.Build(args[1], args.Contains("--forcar"));
                    case "doctor" when args.Length >= 2: return Commands.Doctor(args[1]);
                    case "schema":
                        string which = args.Length >= 2 && args[1] is "pacote" or "materiais" or "rig" ? args[1] : "pacote";
                        int fileArg = args.Length >= 2 && args[1] == which ? 2 : 1;
                        var json = SchemaExport.Json(which switch { "materiais" => MaterialSchema.Materials, "rig" => RigSchema.Rig, _ => PackageSchema.Package });
                        if (args.Length > fileArg) File.WriteAllText(args[fileArg], json, new UTF8Encoding(false)); else Console.WriteLine(json);
                        return 0;
                    case "signals": return SignalCommands.Signals(args.Length >= 2 ? args[1] : null);
                    case "check-expr" when args.Length >= 2:
                        int t = Array.IndexOf(args, "--tipo");
                        string tipo = t > 0 && t + 1 < args.Length ? args[t + 1] : null;
                        return args[1] == "--stdin" ? SignalCommands.CheckExpressions(Console.In, tipo) : SignalCommands.CheckExpression(args[1], tipo);
                    case "--version": Console.WriteLine(Commands.Version); return 0;
                }
            }
            catch (IOException e) { Console.WriteLine("erro de arquivo: " + e.Message); return 2; }
            catch (UnauthorizedAccessException e) { Console.WriteLine("sem permissão: " + e.Message); return 2; }
            Console.WriteLine(Usage);
            return 1;
        }
    }

    /// <summary>JSON Schema (draft-07, o que o Taplo lê) gerado do <see cref="PackageSchema"/>.</summary>
    internal static class SchemaExport
    {
        internal static string Json(FileSchema f)
        {
            var root = new JsonObject
            {
                ["$schema"] = "http://json-schema.org/draft-07/schema#",
                ["title"] = f.Title,
                ["description"] = "Gerado por extra schema a partir de PBSLoaderExtra/Format/Schema.cs. Não edite à mão.",
                ["type"] = "object",
            };
            var props = new JsonObject();
            var required = new JsonArray();
            var rootSection = f.Sections.FirstOrDefault(s => s.Name.Length == 0);
            if (rootSection != null)
                foreach (var k in rootSection.Keys) { props[k.Name] = Key(k); if (k.Required) required.Add(k.Name); }
            var anyTop = f.Sections.FirstOrDefault(s => s.Name == "*");
            foreach (var s in f.Sections.Where(s => s.Name.Length > 0 && !s.IsPattern))
            {
                var pattern = f.Sections.FirstOrDefault(p => p.IsPattern && p.Prefix == s.Name + ".");
                var obj = Section(s);
                if (pattern != null)
                {
                    var child = Section(pattern);
                    if (pattern.AllowedChildren != null)
                        foreach (var c in pattern.AllowedChildren) ((JsonObject)obj["properties"])[c] = child.DeepClone();
                }
                props[s.Name] = obj;
            }
            foreach (var p in f.Sections.Where(s => s.IsPattern && s.Name != "*" && f.Sections.All(x => x.Name + "." != s.Prefix)))
                props[p.Prefix.TrimEnd('.')] = new JsonObject
                {
                    ["type"] = "object", ["description"] = p.Description,
                    ["additionalProperties"] = Section(p),
                };
            root["properties"] = props;
            root["required"] = required;
            // Arquivo de seções com nome livre (materiais.toml): qualquer seção segue o mesmo esquema.
            root["additionalProperties"] = anyTop != null ? Section(anyTop) : false;
            return root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
            });
        }

        static JsonObject Section(SectionSchema s)
        {
            var o = new JsonObject { ["type"] = "object", ["description"] = s.Description };
            if (s.AnyKeys) { o["additionalProperties"] = new JsonObject { ["type"] = "string" }; return o; }
            var p = new JsonObject(); var req = new JsonArray();
            foreach (var k in s.Keys) { p[k.Name] = Key(k); if (k.Required) req.Add(k.Name); }
            o["properties"] = p;
            if (req.Count > 0) o["required"] = req;
            o["additionalProperties"] = false;
            return o;
        }

        static JsonObject Key(KeySchema k)
        {
            var o = new JsonObject { ["description"] = k.Description };
            switch (k.Kind)
            {
                case ValueKind.Text: o["type"] = "string"; break;
                case ValueKind.Choice: o["type"] = "string"; o["enum"] = new JsonArray(k.Choices.Select(c => (JsonNode)c).ToArray()); break;
                case ValueKind.Boolean: o["type"] = "boolean"; break;
                case ValueKind.Integer: o["type"] = "integer"; break;
                case ValueKind.Number: o["type"] = "number"; break;
                case ValueKind.Vector3:
                    o["type"] = "array"; o["items"] = new JsonObject { ["type"] = "number" }; o["minItems"] = 3; o["maxItems"] = 3; break;
                case ValueKind.TextList:
                    o["type"] = "array"; o["items"] = new JsonObject { ["type"] = "string" }; break;
                case ValueKind.PointList:
                    o["type"] = "array"; o["minItems"] = 2;
                    o["items"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "number" }, ["minItems"] = 2, ["maxItems"] = 2 };
                    break;
            }
            if (k.Min.HasValue) o["minimum"] = k.Min.Value;
            if (k.Max.HasValue) o["maximum"] = k.Max.Value;
            if (k.Default != null)
                o["default"] = k.Default switch { string s => s, double d => d, long l => l, bool b => b, _ => null };
            return o;
        }
    }
}
