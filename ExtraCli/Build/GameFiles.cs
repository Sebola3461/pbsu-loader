using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Extra.Format;

namespace Extra.Cli.Build
{
    internal sealed class WheelInfo
    {
        internal string Tag;        // fl, fr, rl, rr, rl2...
        internal bool Left, Front;
        internal int Axle;          // 1 = dianteiro
        internal Vector3 Center;
        internal float Radius;
        internal string Node;
        internal Vector3 Origin;    // origem do nó no espaço do jogo
    }

    internal sealed class DoorLeaf
    {
        internal bool Right;
        internal int Number, Leaf;
        internal Box Bounds;
        internal string Node;
    }

    /// <summary>Peças que o jogo liga pelo nome do nó (E0 1.2), medidas no modelo já convertido.</summary>
    internal sealed class GameParts
    {
        internal readonly List<WheelInfo> Wheels = new();
        internal readonly List<DoorLeaf> Doors = new();
        internal GltfNode Steering;
        internal Box Body;
        internal Box CollisionBody;   // o modelo sem as rodas
        internal readonly List<string> UnknownWheels = new();

        static readonly Regex WheelRx = new("_wheel_(f|r)(l|r)(\\d?)_", RegexOptions.Compiled);
        static readonly Regex DoorRx = new("_(r|l)door_(\\d)x(\\d)_", RegexOptions.Compiled);

        internal static GameParts From(GltfGeometry g)
        {
            var p = new GameParts { Body = g.Bounds };
            var seen = new HashSet<string>();
            foreach (var n in g.Nodes)
            {
                var m = WheelRx.Match(n.Name);
                if (m.Success && n.TreeBounds.Valid)
                {
                    var tag = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value;
                    if (!seen.Add("w" + tag)) continue;
                    bool front = m.Groups[1].Value == "f";
                    var digit = m.Groups[3].Value;
                    // O jogo só liga _wheel_fl_/_wheel_fr_ na frente e _wheel_rl_, _wheel_rl2_.._wheel_rl5_ atrás (E0);
                    // outro nome não vira eixo, senão dois eixos cairiam na mesma seção leftwheelN.
                    if ((front && digit.Length > 0) || (!front && digit.Length > 0 && (digit[0] < '2' || digit[0] > '5')))
                    {
                        p.UnknownWheels.Add(n.Name);
                        continue;
                    }
                    int extra = digit.Length > 0 ? digit[0] - '0' : 1;
                    var s = n.TreeBounds.Size;
                    p.Wheels.Add(new WheelInfo
                    {
                        Tag = tag, Front = front, Left = m.Groups[2].Value == "l",
                        Axle = front ? 1 : 1 + extra,
                        Center = n.TreeBounds.Center, Radius = Math.Max(s.Y, s.Z) / 2f, Node = n.Name,
                        Origin = GltfGeometry.ToGame(n.World.Translation),
                    });
                }
                var d = DoorRx.Match(n.Name);
                if (d.Success && n.TreeBounds.Valid && seen.Add("d" + d.Value))
                    p.Doors.Add(new DoorLeaf { Right = d.Groups[1].Value == "r", Number = int.Parse(d.Groups[2].Value), Leaf = int.Parse(d.Groups[3].Value), Bounds = n.TreeBounds, Node = n.Name });
            }
            p.Steering = g.Find("_steering_wheel_");
            var wheelNodes = new HashSet<int>();
            foreach (var n in g.Nodes.Where(n => WheelRx.IsMatch(n.Name))) Mark(g, n, wheelNodes);
            foreach (var n in g.Nodes.Where(n => !wheelNodes.Contains(n.Index))) p.CollisionBody.Add(n.OwnBounds);
            if (!p.CollisionBody.Valid) p.CollisionBody = p.Body;
            return p;
        }

        static void Mark(GltfGeometry g, GltfNode n, HashSet<int> set)
        {
            if (!set.Add(n.Index)) return;
            foreach (var c in n.Children) if (c >= 0 && c < g.Nodes.Count) Mark(g, g.Nodes[c], set);
        }
    }

    /// <summary>Escreve o .ini e os arquivos auxiliares no formato que o CarregaModBusV1 do jogo lê (caminho A).</summary>
    internal sealed class GameFiles
    {
        readonly PackageFile _pkg;
        readonly TomlDocument _d;
        readonly GameParts _parts;
        readonly DiagnosticList _diags;
        readonly Dictionary<string, string> _files = new();

        internal GameFiles(PackageFile pkg, GameParts parts, DiagnosticList diags) { _pkg = pkg; _d = pkg.Document; _parts = parts; _diags = diags; }

        static string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        static string OneLine(string s) => (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('[', '(').Replace(']', ')').Trim();
        static string Pos(Vector3 v) => $"posX={F(v.X)}\nposY={F(v.Y)}\nposZ={F(v.Z)}\n";
        static Vector3 V(double[] a) => new((float)a[0], (float)a[1], (float)a[2]);

        /// <summary>Gera os arquivos. Chave = caminho relativo à pasta do pacote (o .ini vai em "../").</summary>
        internal Dictionary<string, string> Generate(string folderName, string modelRel)
        {
            const string G = BuildManifest.OutputFolder;
            var ini = new StringBuilder();
            ini.Append("; Gerado pelo extra build (PBSLoaderExtra). Edite o pacote.toml e rode extra build de novo.\n\n");
            // Texto do pacote numa linha só: uma quebra de linha no nome abriria uma seção nova no .ini.
            ini.Append($"[mod]\nname={OneLine(_pkg.Name)}\nbusModVersion=2\n");
            if (File.Exists(Path.Combine(_pkg.Folder, "preview.png"))) ini.Append("preview=preview.png\n");
            ini.Append($"\n[config]\nbaseDir={folderName}\n");
            var luzes = _d.Text("chassi", "luzes");
            if (!string.IsNullOrEmpty(luzes) && Check(luzes, "chassi", "luzes")) ini.Append($"lights1={luzes}\n");
            ini.Append($"engine1auto={G}/engine1auto.txt\nengine1manual={G}/engine1manual.txt\nwheels1={G}/wheels1.txt\n");
            var sons = _d.Text("chassi", "sons");
            if (!string.IsNullOrEmpty(sons) && Check(sons, "chassi", "sons")) ini.Append($"sounds1={sons}\n");
            // Colisor de caixa: o de malha do corpo inteiro encosta nas rodas e custa mais na física.
            ini.Append($"models1={G}/models.txt\nuseMeshCollider=0\n\n[folders]\nskins={G}/skins\n\n[doors]\n");
            var doors = DoorFiles().ToList();
            foreach (var (key, _) in doors) ini.Append($"{key}={G}/{key}.txt\n");

            var b = _parts.Body;
            float ground = _parts.Wheels.Count > 0 ? _parts.Wheels.Min(w => w.Center.Y - w.Radius) : b.Min.Y;
            // O carregador já descarta opção inválida; a conferência aqui garante que nada fora da lista chega ao .ini.
            var template = _d.Text("chassi", "template");
            if (!PackageSchema.Templates.Contains(template)) template = "4x2";
            ini.Append($"\n[data]\ntemplate={template}\nmass1={F(_d.Number("chassi", "massaKg") ?? 11000)}\n");
            var com = _d.Vector("chassi", "centroDeMassa") is double[] c ? V(c) : new Vector3(b.Center.X, ground + 0.6f, b.Center.Z);
            ini.Append($"\n[posCenterOfMass1]\n{Pos(com)}");
            // A caixa não pode encostar no chão: com as rodas dentro, o ônibus se apoia nela e não anda. Começa
            // 0,4 m acima do chão, como a do Torino (0,44 m).
            var col = _parts.CollisionBody;
            var colBox = new Box();
            colBox.Add(new Vector3(col.Min.X, Math.Max(col.Min.Y, ground + 0.4f), col.Min.Z));
            colBox.Add(col.Max);
            ini.Append($"\n[collision1]\n{Pos(colBox.Center)}sizeX={F(colBox.Size.X)}\nsizeY={F(colBox.Size.Y)}\nsizeZ={F(colBox.Size.Z)}\n");

            var steer = _parts.Steering?.TreeBounds.Center ?? new Vector3(b.Min.X + b.Size.X * 0.22f, ground + 1.7f, b.Max.Z - 0.9f);
            // Medidas relativas ao volante tiradas do Torino OF 1519 (cabeça, corpo, câmera de comando).
            var head = CabinPoint("cabecaMotorista", steer + new Vector3(0, 0.36f, -0.66f));
            var mirrorL = CabinPoint("espelhoEsquerdo", new Vector3(b.Min.X - 0.05f, head.Y + 0.1f, b.Max.Z - 0.35f));
            var mirrorR = CabinPoint("espelhoDireito", new Vector3(b.Max.X + 0.05f, head.Y + 0.1f, b.Max.Z - 0.35f));
            var pass = CabinPoint("cameraPassageiro", new Vector3(b.Center.X, head.Y + 0.1f, b.Min.Z + b.Size.Z * 0.2f));
            ini.Append($"\n[leftMirror]\n{Pos(mirrorL)}rotX=\nrotY=\nrotZ=\n");
            ini.Append($"\n[rightMirror]\n{Pos(mirrorR)}rotX=\nrotY=\nrotZ=\n");
            ini.Append($"\n[middleMirror]\n{Pos(new Vector3(b.Center.X, head.Y + 0.45f, b.Max.Z - 0.3f))}rotX=\nrotY=\nrotZ=\n");
            ini.Append($"\n[posDriverHead]\n{Pos(head)}");
            ini.Append($"\n[posPassengerCam1]\n{Pos(pass)}");
            ini.Append($"\n[posDriverHumanoid]\n{Pos(head + new Vector3(0, -0.72f, 0.14f))}");
            ini.Append($"\n[posTicketTakerHumanoid]\nenabled=0\n{Pos(new Vector3(-head.X, head.Y - 0.35f, head.Z - 0.3f))}rotX=\nrotY=-90\nrotZ=\n");
            ini.Append($"\n[posSmoke1]\nenabled=0\n{Pos(new Vector3(b.Min.X + 0.3f, ground + 0.35f, b.Min.Z + 0.1f))}rotX=0\nrotY=0\nrotZ=0\n");
            ini.Append($"\n[command_camera_1]\n{Pos(steer + new Vector3(0.36f, 0.03f, -0.32f))}rotX=0\nrotY=0\nrotZ=0\n");
            ini.Append($"\n[air_conditioner]\nenabled=0\n");

            _files[$"../{folderName}.ini"] = ini.ToString();
            _files[$"{G}/models.txt"] = Models(modelRel, steer);
            _files[$"{G}/wheels1.txt"] = Wheels();
            var (auto, manual) = Engine();
            _files[$"{G}/engine1auto.txt"] = auto;
            _files[$"{G}/engine1manual.txt"] = manual;
            foreach (var (key, text) in doors) _files[$"{G}/{key}.txt"] = text;
            return _files;
        }

        Vector3 CabinPoint(string key, Vector3 def) => _d.Vector("cabine", key) is double[] v ? V(v) : def;

        bool Check(string rel, string section, string key)
        {
            if (_pkg.Resolve(rel) is string full && File.Exists(full)) return true;
            _diags.Error(PackageFile.FileName, _d.LineOf(section, key), $"[{section}] {key}: \"{rel}\" não existe na pasta do pacote", "O arquivo foi ignorado.");
            return false;
        }

        string Models(string modelRel, Vector3 steer)
        {
            var s = new StringBuilder($"[part1_gltf]\nmodel1={modelRel}\n");
            if (_parts.Steering == null) return s.ToString();
            var eixo = _d.Text("volante", "eixo");
            s.Append($"\n[steering_wheel]\n{Pos(steer)}rotX={F(_d.Number("volante", "inclinacaoGraus") ?? -20)}\nrotY=0\nrotZ=0\n");
            s.Append($"rotate_on_X={(eixo == "x" ? 1 : 0)}\nrotate_on_Y={(eixo == "y" ? 1 : 0)}\nrotate_on_z={(eixo == "z" ? 1 : 0)}\n");
            s.Append($"totalTurningAngle={F((_d.Number("volante", "voltasTotais") ?? 2.5) * 360)}\n");
            return s.ToString();
        }

        double Axle(string key, bool front, double def) =>
            _d.Number(front ? "rodas.dianteiras" : "rodas.traseiras", key) ?? _d.Number("rodas", key) ?? def;

        string Wheels()
        {
            var s = new StringBuilder("; Gerado pelo extra build. Posições e raio saem dos nós _wheel_*_ do modelo.\n");
            // O jogo numera por lado: eixo 1 = dianteiro, 2.. = traseiros, na ordem do nome (rl, rl2, rl3...).
            foreach (var w in _parts.Wheels.OrderBy(w => w.Axle).ThenBy(w => w.Left ? 0 : 1))
            {
                double off = Axle("deslocamentoM", w.Front, 0.115);
                s.Append($"\n[{(w.Left ? "left" : "right")}wheel{w.Axle}]\n{Pos(w.Center)}");
                s.Append($"mass={F(Axle("massaKg", w.Front, 90))}\nradius={F(w.Radius)}\nwcenterx={F(w.Left ? -off : off)}\n");
                s.Append($"suspensionDistance={F(Axle("suspensaoM", w.Front, 0.8))}\nsuspensionAnchor={F(Axle("ancoraSuspensao", w.Front, 0.4))}\n");
                s.Append($"springRate={F(Axle("molaNpm", w.Front, 202257))}\ndamperRate={F(Axle("amortecedorNspm", w.Front, 24215))}\ngroundPenetration=0.001\n");
            }
            return s.ToString();
        }

        (string, string) Engine()
        {
            var motor = _d.Text("chassi", "motor") ?? "padrao";
            if (motor != "padrao")
            {
                if (_pkg.Resolve(motor) is string full && File.Exists(full)) { var t = File.ReadAllText(full); return (t, t); }
                _diags.Error(PackageFile.FileName, _d.LineOf("chassi", "motor"), $"motor \"{motor}\" não existe na pasta do pacote", "Usando o preset padrao.");
            }
            var rear = _parts.Wheels.Where(w => !w.Front).ToList();
            var ack = rear.Count > 0 ? new Vector3(0, rear.Average(w => w.Center.Y), rear.Average(w => w.Center.Z)) : new Vector3(0, 0.5f, -2.7f);
            return (EnginePreset.Text(automatic: true, ack), EnginePreset.Text(automatic: false, ack));
        }

        IEnumerable<(string Key, string Text)> DoorFiles()
        {
            foreach (var sec in _d.Children("portas"))
            {
                var lado = _d.Text(sec, "lado");
                var num = (int)(_d.Integer(sec, "numero") ?? 0);
                if (lado == null || num < 1) continue;
                bool right = lado == "direito";
                var leaves = _parts.Doors.Where(l => l.Right == right && l.Number == num).OrderBy(l => l.Leaf).ToList();
                if (leaves.Count == 0)
                {
                    _diags.Error(PackageFile.FileName, _d.LineOf(sec, "numero"),
                        $"[{sec}]: o modelo não tem o nó _{(right ? "r" : "l")}door_{num}x1_", "Sem a folha, a porta não abre; ela foi ignorada.");
                    continue;
                }
                var all = new Box(); foreach (var l in leaves) all.Add(l.Bounds);
                float deg = (float)(_d.Number(sec, "aberturaGraus") ?? 90);
                // Folha 1 gira na borda dianteira e folha 2 na traseira, em sentidos opostos; do lado esquerdo, espelhado.
                var p1 = _d.Vector(sec, "pivo") is double[] a ? V(a) : new Vector3(leaves[0].Bounds.Center.X, leaves[0].Bounds.Max.Y, leaves[0].Bounds.Max.Z);
                var l2 = leaves.FirstOrDefault(l => l.Leaf == 2) ?? leaves[0];
                var p2 = _d.Vector(sec, "pivo2") is double[] b2 ? V(b2) : new Vector3(l2.Bounds.Center.X, l2.Bounds.Max.Y, l2.Bounds.Min.Z);
                float s1 = right ? -deg : deg;
                var key = $"{(right ? "right" : "left")}door{num}";
                var t = new StringBuilder($"; Gerado pelo extra build a partir de [{sec}] e dos nós _{(right ? "r" : "l")}door_{num}xN_.\n\n[{key}]\n");
                t.Append($"posX={F(right ? all.Max.X : all.Min.X)}\nposY=0\nposZ={F(all.Center.Z)}\n");
                t.Append($"isEntrance={(_d.Bool(sec, "entrada") ? 1 : 0)}\nisExit={(_d.Bool(sec, "saida") ? 1 : 0)}\ngetPathsFromModel=1\nmaxPathsToCheck=30\n");
                t.Append($"anim_type=1\nanim_rotate_1={F(s1)}\nanim_rotate_2={F(-s1)}\n");
                t.Append($"anim_time_1={F(_d.Number(sec, "tempoAberturaS") ?? 1.5)}\nanim_time_2={F(_d.Number(sec, "tempoFechamentoS") ?? 1.0)}\n");
                t.Append($"\n[anim1_door1]\n{Pos(p1)}\n[anim1_door2]\n{Pos(p2)}\n[doorlight]\nenabled=0\n");
                yield return (key, t.ToString());
            }
        }
    }
}
