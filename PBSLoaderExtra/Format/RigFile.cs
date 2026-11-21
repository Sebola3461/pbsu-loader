using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Extra.Format
{
    /// <summary>Esquema do rig.toml (nota contrato-rig, v1).</summary>
    internal static class RigSchema
    {
        internal const string FileName = "rig.toml";
        internal static readonly string[] Axes = { "x", "y", "z", "-x", "-y", "-z" };
        internal static readonly string[] MaterialProperties = { "emissao", "uvX", "uvY" };

        // Marcas que o jogo transforma em ponteiro dele: deixa o nó original inativo e gira cópias sob PntSpeedQueGira,
        // PntRPMQueGira e VolanteQueGira. O rig num nó desses não aparece e brigaria com o jogo.
        internal static readonly string[] GameNeedleMarks = { "_speed_", "_rpm_", "_steering_wheel_" };

        internal static string GameNeedleMark(string node) =>
            node == null ? null : GameNeedleMarks.FirstOrDefault(m => node.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0);

        // Peças que o jogo move ou anima pelo .ini e tira da raiz do GLB: um clipe que mexe nelas não as alcança.
        internal static readonly string[] GameOwnedMarks = { "_rdoor_", "_ldoor_", "_wheel_", "_speed_", "_rpm_", "_steering_wheel_" };

        internal static string GameOwnedMark(string node) =>
            node == null ? null : GameOwnedMarks.FirstOrDefault(m => node.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0);

        internal static string GameNeedleMessage(string node, string mark) =>
            $"o nó \"{node}\" é um ponteiro do jogo. Tire a marca para o rig mandar.";

        internal static readonly FileSchema Rig = Build();

        static FileSchema Build()
        {
            var f = new FileSchema { FileName = FileName, Title = "Rig do PBSLoaderExtra" };
            f.Section("ponteiros.*", "Gira, move ou escala um nó por um número")
                .Text("no", null, "Nó do GLB (nome do objeto no Blender)", required: true)
                .Text("sinal", null, "Expressão numérica (ex.: veiculo.velocidadeKmh)", required: true)
                .OptionalChoice("girar", "Eixo local do Blender para girar (graus)", Axes)
                .OptionalChoice("mover", "Eixo local do Blender para mover (metros)", Axes)
                .OptionalChoice("escalar", "Eixo local do Blender para escalar (fator)", Axes)
                .Points("mapa", "Pares [entrada, saída] em ordem crescente de entrada; sem mapa, saída = entrada")
                .Num("suavizar", 0, "Constante de tempo da resposta (s)", 0, 10)
                .Num("mola", 0, "Agulha com inércia: tempo de resposta (s), passa ~10% e volta", 0, 10)
                .Bool("interior", false, "Só avalia com a câmera dentro ou a menos de 15 m");
            f.Section("luzes.*", "Liga emissivo ou objeto por uma condição (luz real é a E2b)")
                .Text("quando", null, "Expressão lógica", required: true)
                .Text("no", null, "Nó ligado e desligado (com os filhos)")
                .Text("material", null, "Material cuja emissão vai a zero quando apagada")
                .Text("intensidade", "1", "Expressão numérica que multiplica a emissão acesa (só com material)");
            f.Section("visiveis.*", "Mostra ou esconde as peças de um nó")
                .Text("no", null, "Nó do GLB", required: true)
                .Text("quando", null, "Expressão lógica: verdadeiro = visível", required: true);
            f.Section("materiais.*", "Anima uma propriedade de material")
                .Text("material", null, "Material do GLB", required: true)
                .Choice("propriedade", null, "emissao (multiplica a emissão), uvX ou uvY (deslocam a textura base)", MaterialProperties)
                .Text("valor", null, "Expressão numérica", required: true);
            f.Section("clipes.*", "Clipe do Blender comandado por sinal: o sinal escolhe o tempo (0 a 1)")
                .Text("clipe", null, "Action do Blender", required: true)
                .Text("sinal", null, "Expressão numérica", required: true)
                .Points("mapa", "Pares [entrada, tempo 0..1]; sem mapa, tempo = entrada")
                .Num("suavizar", 0, "Constante de tempo da resposta (s)", 0, 10)
                .Num("mola", 0, "Tempo de resposta com inércia (s)", 0, 10);
            f.Section("partes.*", "Estados com clipe: porta, tampa, janela")
                .Text("clipe", null, "Action do Blender", required: true)
                .Text("quando", null, "Expressão lógica: verdadeiro = estado final", required: true)
                .TextList("estados", "Nomes do início e do fim do clipe; padrão [\"fechada\", \"aberta\"]")
                .Num("duracaoS", null, "Tempo para ir de um estado ao outro (s); padrão: a duração do clipe", 0.01, 60);
            return f;
        }
    }

    internal enum RigKind { Needle, Light, Visible, Material, Clip, Part }
    internal enum RigMotion { Rotate, Move, Scale }

    /// <summary>Uma seção do rig já validada na forma (sem conferir nó, sinal nem clipe: isso depende do modelo).</summary>
    internal sealed class RigItem
    {
        internal RigKind Kind;
        internal string Section;          // "ponteiros.velocimetro"
        internal string Name;             // "velocimetro"
        internal int Line;
        internal string Node, Material, Clip;
        internal string Signal;           // expressão numérica: sinal, valor, intensidade
        internal string When;             // expressão lógica: quando
        internal RigMotion Motion;
        internal int Axis;                // 0 x, 1 y, 2 z do Blender
        internal float AxisSign = 1;
        internal double[][] Map;          // null = identidade
        internal float Smooth, Spring;
        internal bool Interior;
        internal string Property;
        internal string[] States = { "fechada", "aberta" };
        internal float? DurationS;
    }

    internal sealed class RigDefinition
    {
        internal TomlDocument Document;
        internal readonly List<RigItem> Items = new();
        internal DiagnosticList Diagnostics => Document.Diagnostics;

        /// <summary>Nomes de estado.* (um por parte), para o compilador de expressões.</summary>
        internal IEnumerable<string> StateSignals => Items.Where(i => i.Kind == RigKind.Part).Select(i => "estado." + i.Name);
    }

    internal static class RigFile
    {
        static readonly (string Prefix, RigKind Kind)[] Kinds =
        {
            ("ponteiros", RigKind.Needle), ("luzes", RigKind.Light), ("visiveis", RigKind.Visible),
            ("materiais", RigKind.Material), ("clipes", RigKind.Clip), ("partes", RigKind.Part),
        };

        /// <summary>rig.toml da pasta do pacote; ausente é um rig vazio.</summary>
        internal static RigDefinition Load(string packageFolder)
        {
            var path = Path.Combine(packageFolder, RigSchema.FileName);
            if (!File.Exists(path)) return Parse("");
            try { return Parse(File.ReadAllText(path)); }
            catch (IOException e)
            {
                var def = Parse("");
                def.Diagnostics.Error(RigSchema.FileName, 0, "não foi possível abrir: " + e.Message);
                return def;
            }
        }

        internal static RigDefinition Parse(string text)
        {
            var doc = TolerantToml.Load(text, RigSchema.FileName, RigSchema.Rig);
            var def = new RigDefinition { Document = doc };
            foreach (var (prefix, kind) in Kinds)
                foreach (var section in doc.Children(prefix))
                {
                    var s = doc.Sections[section];
                    if (s.Parts.Length != 2) continue;
                    var item = Read(doc, section, s.Parts[1], kind, s.Line);
                    if (item != null) def.Items.Add(item);
                }
            return def;
        }

        static RigItem Read(TomlDocument doc, string section, string name, RigKind kind, int line)
        {
            var d = doc.Diagnostics;
            string label = $"[{section}]";
            // Faltou chave obrigatória: o carregador já avisou; a seção não roda.
            foreach (var k in doc.Schema.Find(doc.Sections[section].Parts).Keys.Where(k => k.Required))
                if (!doc.Has(section, k.Name)) return null;

            var item = new RigItem { Kind = kind, Section = section, Name = name, Line = line };
            item.Node = doc.Text(section, "no");
            item.Material = doc.Text(section, "material");
            item.Clip = doc.Text(section, "clipe");
            switch (kind)
            {
                case RigKind.Needle:
                {
                    item.Signal = doc.Text(section, "sinal");
                    var motions = new[] { ("girar", RigMotion.Rotate), ("mover", RigMotion.Move), ("escalar", RigMotion.Scale) }
                        .Where(m => doc.Has(section, m.Item1)).ToList();
                    if (motions.Count != 1)
                    {
                        d.Error(RigSchema.FileName, line, $"{label}: use só uma entre girar, mover e escalar.",
                            motions.Count == 0 ? "Exemplo: girar = \"z\"." : null);
                        return null;
                    }
                    item.Motion = motions[0].Item2;
                    var axis = doc.Text(section, motions[0].Item1);
                    item.AxisSign = axis.StartsWith("-", StringComparison.Ordinal) ? -1 : 1;
                    item.Axis = axis.TrimStart('-')[0] - 'x';
                    if (!ReadMotionCommon(doc, section, label, item)) return null;
                    item.Interior = doc.Bool(section, "interior");
                    break;
                }
                case RigKind.Light:
                    item.When = doc.Text(section, "quando");
                    item.Signal = doc.Has(section, "intensidade") ? doc.Text(section, "intensidade") : null;
                    if (item.Node == null && item.Material == null)
                    {
                        d.Error(RigSchema.FileName, line, $"{label}: falta \"no\" ou \"material\".", "Uma luz liga um nó (objeto) ou a emissão de um material.");
                        return null;
                    }
                    if (item.Signal != null && item.Material == null)
                        d.Warning(RigSchema.FileName, doc.LineOf(section, "intensidade"), $"{label}: intensidade só vale com material; foi ignorada.");
                    break;
                case RigKind.Visible:
                    item.When = doc.Text(section, "quando");
                    break;
                case RigKind.Material:
                    item.Property = doc.Text(section, "propriedade");
                    item.Signal = doc.Text(section, "valor");
                    break;
                case RigKind.Clip:
                    item.Signal = doc.Text(section, "sinal");
                    if (!ReadMotionCommon(doc, section, label, item)) return null;
                    break;
                case RigKind.Part:
                    item.When = doc.Text(section, "quando");
                    var states = doc.TextList(section, "estados");
                    if (states.Length > 0)
                    {
                        if (states.Length != 2 || states.Any(string.IsNullOrWhiteSpace) || states[0] == states[1])
                        {
                            d.Error(RigSchema.FileName, doc.LineOf(section, "estados"), $"{label}: estados precisa de dois nomes diferentes.", "Exemplo: estados = [\"fechada\", \"aberta\"].");
                            return null;
                        }
                        item.States = states;
                    }
                    var dur = doc.Number(section, "duracaoS");
                    item.DurationS = dur.HasValue ? (float)dur.Value : null;
                    break;
            }
            return item;
        }

        static bool ReadMotionCommon(TomlDocument doc, string section, string label, RigItem item)
        {
            item.Smooth = (float)(doc.Number(section, "suavizar") ?? 0);
            item.Spring = (float)(doc.Number(section, "mola") ?? 0);
            if (item.Smooth > 0 && item.Spring > 0)
            {
                doc.Diagnostics.Error(RigSchema.FileName, doc.LineOf(section, "mola"), $"{label}: use suavizar ou mola, não os dois.");
                return false;
            }
            var map = doc.Points(section, "mapa");
            if (map != null)
            {
                for (int i = 1; i < map.Length; i++)
                    if (!(map[i][0] > map[i - 1][0]))
                    {
                        doc.Diagnostics.Error(RigSchema.FileName, doc.LineOf(section, "mapa"), $"{label}: o mapa precisa de entradas em ordem crescente.");
                        return false;
                    }
                item.Map = map;
            }
            return true;
        }

        /// <summary>Curva por pontos: linear entre pares, presa nos extremos. Sem mapa, devolve a entrada.</summary>
        internal static double Evaluate(double[][] map, double x)
        {
            if (map == null) return x;
            if (x <= map[0][0]) return map[0][1];
            for (int i = 1; i < map.Length; i++)
                if (x <= map[i][0])
                {
                    double t = (x - map[i - 1][0]) / (map[i][0] - map[i - 1][0]);
                    return map[i - 1][1] + (map[i][1] - map[i - 1][1]) * t;
                }
            return map[^1][1];
        }
    }
}
