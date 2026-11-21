using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Extra.Format;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace Extra.Runtime
{
    /// <summary>
    /// Rig do pacote (rig.toml, nota contrato-rig): ponteiros, luzes por emissão ou objeto, peças visíveis, propriedades
    /// de material, clipes e partes. Compilado na carga; por quadro só avalia delegates e mexe em transforms e
    /// materiais, sem alocar.
    /// </summary>
    internal static class Rig
    {
        // Fora deste raio, com a câmera fora do ônibus, as seções "interior" não são avaliadas (DESENHO 6.5).
        const float InteriorRadiusM = 15f;
        // Passo maior que isso (tranco, pausa) faria a mola explodir; a física da agulha anda no máximo isso por quadro.
        const float MaxStepS = 0.05f;
        const float SpringDamping = 0.6f;
        const string StaticPose = "Static Pose";

        sealed class Filter
        {
            internal float Smooth, Spring;
            internal double Value, Velocity;
            internal bool Started;

            internal double Step(double target, float dt)
            {
                if (!Started || (Smooth <= 0 && Spring <= 0)) { Started = true; Value = target; Velocity = 0; return Value; }
                if (Smooth > 0) { Value += (target - Value) * (1 - Math.Exp(-dt / Smooth)); return Value; }
                // Segunda ordem com amortecimento 0,6: assenta em ~"mola" segundos, passando ~10% do alvo.
                double wn = 4.0 / (SpringDamping * Spring);
                double a = wn * wn * (target - Value) - 2 * SpringDamping * wn * Velocity;
                Velocity += a * dt;
                Value += Velocity * dt;
                return Value;
            }
        }

        abstract class Part
        {
            internal RigItem Item;
            internal bool Interior;
            internal abstract void Update(float dt);
            internal virtual void Restore() { }
            internal abstract string Status();
        }

        sealed class Needle : Part
        {
            internal Transform Node;
            internal Func<double> Input;
            internal Filter Filter;
            internal Vector3 RestPos, RestScale, UnityAxis;
            internal Quaternion RestRot;
            internal double Shown;
            internal override string Status() => $"{Shown:0.##}";

            internal override void Update(float dt)
            {
                if (Node == null || Node.WasCollected) return;
                double raw = Filter.Step(RigFile.Evaluate(Item.Map, Input()), dt);
                Shown = raw;
                double v = raw * Item.AxisSign;
                switch (Item.Motion)
                {
                    // Blender é destro e o Unity canhoto: o giro em torno do eixo convertido troca de sinal.
                    case RigMotion.Rotate: Node.localRotation = RestRot * Quaternion.AngleAxis((float)-v, UnityAxis); break;
                    case RigMotion.Move: Node.localPosition = RestPos + RestRot * (UnityAxis * (float)v); break;
                    default:
                        var s = RestScale;
                        s[UnityIndex(Item.Axis)] *= (float)raw;
                        Node.localScale = s;
                        break;
                }
            }

            internal override void Restore()
            {
                if (Node == null || Node.WasCollected) return;
                Node.localPosition = RestPos; Node.localRotation = RestRot; Node.localScale = RestScale;
            }
        }

        sealed class ObjectLight : Part
        {
            internal GameObject Target;
            internal Func<bool> When;
            internal bool RestActive, Last;
            internal bool Started;
            internal override string Status() => Last ? "acesa" : "apagada";

            internal override void Update(float dt)
            {
                if (Target == null || Target.WasCollected) return;
                bool on = When();
                if (Started && on == Last) return;
                Started = true; Last = on;
                Target.SetActive(on);
            }

            internal override void Restore() { if (Target != null && !Target.WasCollected) Target.SetActive(RestActive); }
        }

        sealed class Visible : Part
        {
            internal Renderer[] Renderers;
            internal bool[] RestEnabled;
            internal Func<bool> When;
            internal bool Last, Started;
            internal override string Status() => Last ? "visível" : "oculto";

            internal override void Update(float dt)
            {
                bool on = When();
                if (Started && on == Last) return;
                Started = true; Last = on;
                foreach (var r in Renderers) if (r != null && !r.WasCollected) r.enabled = on;
            }

            internal override void Restore()
            {
                for (int i = 0; i < Renderers.Length; i++) if (Renderers[i] != null && !Renderers[i].WasCollected) Renderers[i].enabled = RestEnabled[i];
            }
        }

        /// <summary>Emissão de um material: o Extra usa _EmissionColor (HDR, linear); o Piglet, _emissiveFactor.</summary>
        sealed class Emission
        {
            internal readonly List<(Material Mat, int Prop, Vector4 Initial)> Slots = new();
            internal float Last = float.NaN;

            internal void Set(float factor)
            {
                if (factor == Last) return;
                Last = factor;
                foreach (var (m, prop, rest) in Slots)
                    if (m != null && !m.WasCollected) m.SetVector(prop, new Vector4(rest.x * factor, rest.y * factor, rest.z * factor, rest.w));
            }

            internal void Restore()
            {
                foreach (var (m, prop, rest) in Slots) if (m != null && !m.WasCollected) m.SetVector(prop, rest);
                Last = float.NaN;
            }
        }

        sealed class MaterialLight : Part
        {
            internal Emission Emission;
            internal Func<bool> When;
            internal Func<double> Intensity;

            internal override void Update(float dt) => Emission.Set(When() ? (float)(Intensity?.Invoke() ?? 1) : 0f);
            internal override string Status() => $"emissão {Emission.Last:0.##}";
            internal override void Restore() => Emission.Restore();
        }

        sealed class MaterialValue : Part
        {
            internal Emission Emission;
            internal List<(Material Mat, int Prop, Vector2 Initial)> Uvs;
            internal Func<double> Value;
            internal float Last = float.NaN;
            internal override string Status() => $"{Last:0.##}";

            internal override void Update(float dt)
            {
                float v = (float)Value();
                if (v == Last) return;
                Last = v;
                if (Emission != null) { Emission.Set(Math.Max(0, v)); return; }
                bool x = Item.Property == "uvX";
                foreach (var (m, prop, rest) in Uvs)
                    if (m != null && !m.WasCollected) m.SetTextureOffset(prop, x ? new Vector2(rest.x + v, rest.y) : new Vector2(rest.x, rest.y + v));
            }

            internal override void Restore()
            {
                Emission?.Restore();
                if (Uvs != null) foreach (var (m, prop, rest) in Uvs) if (m != null && !m.WasCollected) m.SetTextureOffset(prop, rest);
            }
        }

        sealed class ClipTime : Part
        {
            internal AnimationState State;
            internal Animator Owner;
            internal Func<double> Input;   // clipe: sinal; parte: alvo 0/1
            internal Filter Filter;
            internal float Last = float.NaN;
            internal bool IsPart;
            internal float Progress, Duration;
            internal string[] States;
            internal int StateIndex;
            internal bool Started;
            internal override string Status() => IsPart ? $"{States[StateIndex]} ({Progress:0.00})" : $"tempo {Last:0.00}";

            internal override void Update(float dt)
            {
                float t;
                if (IsPart)
                {
                    float target = Input() > 0.5 ? 1f : 0f;
                    // No spawn ou na recarga a peça já nasce no estado da condição, sem animar até ele.
                    if (!Started) { Started = true; Progress = target; }
                    Progress = Mathf.MoveTowards(Progress, target, Duration > 0 ? dt / Duration : 1f);
                    if (Progress >= 1f) StateIndex = 1; else if (Progress <= 0f) StateIndex = 0;
                    t = Progress;
                }
                else t = Mathf.Clamp01((float)Filter.Step(RigFile.Evaluate(Item.Map, Input()), dt));
                if (t == Last) return;
                Last = t;
                State.normalizedTime = t;
                Owner.Dirty = true;
            }
        }

        /// <summary>Um componente Animation do modelo: um Sample() por quadro só quando algum tempo mudou.</summary>
        sealed class Animator
        {
            internal Animation Animation;
            internal bool Dirty, RestEnabled, RestPlayAutomatically;
            internal readonly List<AnimationState> States = new();
            internal readonly List<(AnimationState State, float Weight, float Speed)> RestStates = new();
        }

        static readonly List<Part> _parts = new();
        static readonly List<Animator> _animators = new();
        static readonly Dictionary<string, Emission> _emissions = new(StringComparer.Ordinal);
        static readonly List<Sinal> _signals = new();
        static readonly List<Action> _ticks = new();
        static readonly Dictionary<string, ClipTime> _partStates = new(StringComparer.Ordinal);
        static readonly ExprClock Clock = new() { Seconds = () => Time.time, Frame = () => Time.frameCount };
        static readonly Stopwatch _sw = new();
        static double _msTotal, _msMax; static int _frames; static long _allocated;
        static int _skippedInterior;
        static bool _anyInterior, _interiorOn = true;
        static int _nextInteriorCheck;
        const int InteriorCheckFrames = 15;

        internal static bool Active => _parts.Count > 0;
        internal static DiagnosticList Problems { get; private set; } = new();

        // loadedNodes pode ser null.
        internal static void Start(IReadOnlyList<Transform> roots, RigDefinition def, string packageId, IReadOnlyDictionary<string, Transform> loadedNodes)
        {
            Stop();
            Problems = new DiagnosticList();
            if (def == null || def.Items.Count == 0) return;
            var nodes = IndexNodes(roots, loadedNodes);
            var resolver = new Resolver(_signals, _partStates);
            // Partes primeiro: as outras seções podem ler estado.<parte>.
            foreach (var item in def.Items.OrderBy(i => i.Kind == RigKind.Part ? 0 : 1))
            {
                try
                {
                    var part = Build(item, roots, nodes, resolver);
                    if (part != null) _parts.Add(part);
                }
                catch (ExprError e)
                {
                    Problems.Error(RigSchema.FileName, item.Line, $"[{item.Section}], coluna {e.Column}: {e.Message}");
                }
                catch (RigMissing e)
                {
                    Problems.Error(RigSchema.FileName, item.Line, $"[{item.Section}]: {e.Message}");
                }
            }
            foreach (var a in _animators)
            {
                // Sem isto o Animation tocaria o clipe padrão sozinho no spawn e brigaria com o tempo do rig.
                a.RestPlayAutomatically = a.Animation.playAutomatically;
                a.Animation.playAutomatically = false;
                a.Animation.Stop();
                // Desligado, o motor não avalia os clipes todo quadro; o rig amostra só quando um tempo muda.
                a.RestEnabled = a.Animation.enabled;
                a.Animation.enabled = false;
                foreach (var st in a.States) { a.RestStates.Add((st, st.weight, st.speed)); st.enabled = true; st.weight = 1; st.speed = 0; }
                a.Dirty = true;
            }
            _anyInterior = _parts.Any(p => p.Interior);
            ExtraMod.Log.Msg($"{packageId}: rig com {_parts.Count} de {def.Items.Count} seção(ões), {_signals.Count} sinal(is)" +
                             (Problems.Count > 0 ? $", {Problems.Count} problema(s)" : ""));
        }

        /// <summary>
        /// O Piglet deixa o Animation com playAutomatically: sem isto, um GLB com action toca o clipe sozinho no spawn,
        /// com ou sem rig.toml. O rig liga só os clipes que usa.
        /// </summary>
        internal static void StopModelAnimations(IReadOnlyList<Transform> roots, GameObject model)
        {
            var seen = new HashSet<IntPtr>();
            void StopAll(Transform root)
            {
                if (root == null || root.WasCollected) return;
                foreach (var anim in root.GetComponentsInChildren<Animation>(true))
                {
                    if (anim == null || !seen.Add(anim.Pointer)) continue;
                    anim.playAutomatically = false;
                    anim.Stop();
                }
            }
            foreach (var r in roots) StopAll(r);
            if (model != null && !model.WasCollected) StopAll(model.transform);
        }

        internal static void Stop()
        {
            for (int i = _parts.Count - 1; i >= 0; i--)
            {
                try { _parts[i].Restore(); } catch (Exception e) { ExtraMod.Log.Warning("rig, restaurar: " + e.Message); }
            }
            foreach (var em in _emissions.Values) em.Restore();
            foreach (var a in _animators)
            {
                if (a.Animation == null || a.Animation.WasCollected) continue;
                foreach (var (st, weight, speed) in a.RestStates) if (st != null) { st.enabled = false; st.weight = weight; st.speed = speed; }
                // A Static Pose do Piglet é a pose do GLB: amostrada sozinha, devolve os nós como vieram.
                var rest = a.Animation[StaticPose];
                if (rest != null)
                {
                    rest.enabled = true; rest.weight = 1; rest.normalizedTime = 0;
                    a.Animation.Sample();
                    rest.enabled = false;
                }
                a.Animation.enabled = a.RestEnabled;
                a.Animation.playAutomatically = a.RestPlayAutomatically;
            }
            foreach (var s in _signals) Sinais.Soltar(s);
            _signals.Clear(); _parts.Clear(); _animators.Clear(); _emissions.Clear(); _partStates.Clear(); _ticks.Clear();
        }

        internal static void LateFrame()
        {
            if (_parts.Count == 0) return;
            long before = GC.GetAllocatedBytesForCurrentThread();
            _sw.Restart();
            float dt = Mathf.Min(Time.deltaTime, MaxStepS);
            // atraso, subiu e desceu precisam ver todo quadro, mesmo os que um "e" ou uma seção pulada não alcançam.
            for (int i = 0; i < _ticks.Count; i++) _ticks[i]();
            // A consulta da câmera cria wrappers do IL2CPP (aloca): só com seção interior, e a cada poucos quadros.
            if (_anyInterior && Time.frameCount >= _nextInteriorCheck)
            {
                _interiorOn = InteriorVisible();
                _nextInteriorCheck = Time.frameCount + InteriorCheckFrames;
            }
            bool interiorOn = !_anyInterior || _interiorOn;
            for (int i = 0; i < _parts.Count; i++)
            {
                var p = _parts[i];
                if (p.Interior && !interiorOn) { _skippedInterior++; continue; }
                p.Update(dt);
            }
            for (int i = 0; i < _animators.Count; i++)
            {
                var a = _animators[i];
                if (!a.Dirty || a.Animation == null || a.Animation.WasCollected) continue;
                a.Dirty = false;
                a.Animation.Sample();
            }
            _sw.Stop();
            double ms = _sw.Elapsed.TotalMilliseconds;
            _msTotal += ms; _frames++; if (ms > _msMax) _msMax = ms;
            _allocated += GC.GetAllocatedBytesForCurrentThread() - before;
        }

        static bool InteriorVisible()
        {
            if (Veiculo.CameraDentro) return true;
            var cam = Vista.Camera;
            return cam != null && Veiculo.Raiz != null && (cam.transform.position - Veiculo.Raiz.position).sqrMagnitude < InteriorRadiusM * InteriorRadiusM;
        }

        sealed class RigMissing : Exception { internal RigMissing(string m) : base(m) { } }

        // O jogo tira peças da raiz do GLB (rodas, volante, a traseira _t1_ vai para a raiz da cena): o índice da carga
        // acha essas; as raízes de agora acham o que nasceu depois.
        static Dictionary<string, Transform> IndexNodes(IReadOnlyList<Transform> roots, IReadOnlyDictionary<string, Transform> loaded)
        {
            var d = new Dictionary<string, Transform>(StringComparer.Ordinal);
            if (loaded != null)
                foreach (var kv in loaded) if (kv.Value != null && !kv.Value.WasCollected) d[kv.Key] = kv.Value;
            foreach (var root in roots)
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (!d.ContainsKey(t.name)) d[t.name] = t;
            return d;
        }

        static Part Build(RigItem item, IReadOnlyList<Transform> roots, Dictionary<string, Transform> nodes, Resolver r)
        {
            Transform Node()
            {
                if (item.Node == null) return null;
                // O Piglet troca "." por "_" no nome do nó ("_steering_wheel_.002" vira "_steering_wheel__002").
                if (!nodes.TryGetValue(item.Node, out var t) && !nodes.TryGetValue(item.Node.Replace('.', '_'), out t))
                    throw new RigMissing($"o nó \"{item.Node}\" não existe no modelo.");
                return t;
            }
            Func<double> Number(string text) => Compile(text, ExprType.Number, r).Number;
            Func<bool> Logic(string text) => Compile(text, ExprType.Logic, r).Logic;

            switch (item.Kind)
            {
                case RigKind.Needle:
                {
                    if (RigSchema.GameNeedleMark(item.Node) is string mark) throw new RigMissing(RigSchema.GameNeedleMessage(item.Node, mark));
                    var n = Node();
                    return new Needle
                    {
                        Item = item, Node = n, Input = Number(item.Signal), Interior = item.Interior,
                        Filter = new Filter { Smooth = item.Smooth, Spring = item.Spring },
                        RestPos = n.localPosition, RestRot = n.localRotation, RestScale = n.localScale,
                        UnityAxis = UnityAxisOf(item.Axis),
                    };
                }
                case RigKind.Light:
                {
                    var when = Logic(item.When);
                    var go = item.Node != null ? Node().gameObject : null;
                    var obj = go != null ? new ObjectLight { Item = item, Target = go, When = when, RestActive = go.activeSelf } : null;
                    if (item.Material == null) return obj;
                    var light = new MaterialLight { Item = item, Emission = EmissionOf(roots, item.Material), When = when, Intensity = item.Signal != null ? Number(item.Signal) : null };
                    if (obj == null) return light;
                    _parts.Add(light);
                    return obj;
                }
                case RigKind.Visible:
                {
                    var rs = Node().GetComponentsInChildren<Renderer>(true).ToArray();
                    return new Visible { Item = item, Renderers = rs, RestEnabled = rs.Select(x => x.enabled).ToArray(), When = Logic(item.When) };
                }
                case RigKind.Material:
                {
                    var value = Number(item.Signal);
                    if (item.Property == "emissao") return new MaterialValue { Item = item, Emission = EmissionOf(roots, item.Material), Value = value };
                    var uvs = new List<(Material, int, Vector2)>();
                    foreach (var m in MaterialsNamed(roots, item.Material))
                    {
                        int prop = Shader.PropertyToID(m.HasProperty("_BaseMap") ? "_BaseMap" : m.HasProperty("_baseColorTexture") ? "_baseColorTexture" : "_MainTex");
                        uvs.Add((m, prop, m.GetTextureOffset(prop)));
                    }
                    return new MaterialValue { Item = item, Uvs = uvs, Value = value };
                }
                case RigKind.Clip:
                case RigKind.Part:
                {
                    var (owner, state) = FindClip(roots, item.Clip);
                    var c = new ClipTime { Item = item, Owner = owner, State = state };
                    if (item.Kind == RigKind.Clip)
                    {
                        c.Input = Number(item.Signal);
                        c.Filter = new Filter { Smooth = item.Smooth, Spring = item.Spring };
                        return c;
                    }
                    var when = Logic(item.When);
                    c.IsPart = true;
                    c.Input = () => when() ? 1 : 0;
                    c.Duration = item.DurationS ?? (state.clip != null ? state.clip.length : 1f);
                    c.States = item.States;
                    _partStates["estado." + item.Name] = c;
                    return c;
                }
            }
            return null;
        }

        static CompiledExpr Compile(string text, ExprType type, Resolver r)
        {
            var c = ExpressionCompiler.Compile(text, r, Clock, type);
            _ticks.AddRange(c.Ticks);
            return c;
        }

        // Blender (x, y, z) = Unity (x, z, y).
        static int UnityIndex(int blenderAxis) => blenderAxis switch { 1 => 2, 2 => 1, _ => 0 };
        static Vector3 UnityAxisOf(int blenderAxis) => blenderAxis switch { 1 => Vector3.forward, 2 => Vector3.up, _ => Vector3.right };

        static IEnumerable<Material> MaterialsNamed(IReadOnlyList<Transform> roots, string name)
        {
            var seen = new HashSet<IntPtr>();
            // O Piglet troca "." por "_" nos nomes (como nos nós): "Lanternas.SetaR" chega como "Lanternas_SetaR".
            string alt = name.Replace('.', '_');
            string extra = ExtraMaterials.Prefix + name, extraAlt = ExtraMaterials.Prefix + alt;
            foreach (var root in roots)
                foreach (var rd in root.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in rd.sharedMaterials)
                    {
                        if (m == null) continue;
                        var n = m.name.EndsWith(" (Instance)", StringComparison.Ordinal) ? m.name.Substring(0, m.name.Length - 11) : m.name;
                        if ((n == name || n == extra || n == alt || n == extraAlt) && seen.Add(m.Pointer)) yield return m;
                    }
        }

        static Emission EmissionOf(IReadOnlyList<Transform> roots, string name)
        {
            if (_emissions.TryGetValue(name, out var em)) return em;
            em = new Emission();
            foreach (var m in MaterialsNamed(roots, name))
            {
                string prop = m.HasProperty("_EmissionColor") ? "_EmissionColor" : m.HasProperty("_emissiveFactor") ? "_emissiveFactor" : null;
                if (prop == null) continue;
                int id = Shader.PropertyToID(prop);
                em.Slots.Add((m, id, m.GetVector(id)));
            }
            if (em.Slots.Count == 0) throw new RigMissing($"o material \"{name}\" não existe no modelo.");
            _emissions[name] = em;
            return em;
        }

        static (Animator, AnimationState) FindClip(IReadOnlyList<Transform> roots, string clip)
        {
            var names = new List<string>();
            foreach (var root in roots)
                foreach (var anim in root.GetComponentsInChildren<Animation>(true))
                {
                    var e = anim.GetEnumerator();
                    while (e.MoveNext())
                    {
                        var st = e.Current?.TryCast<AnimationState>();
                        if (st == null) continue;
                        names.Add(st.name);
                        if (st.name != clip) continue;
                        var owner = _animators.FirstOrDefault(a => a.Animation.Pointer == anim.Pointer);
                        if (owner == null) { owner = new Animator { Animation = anim }; _animators.Add(owner); }
                        if (!owner.States.Contains(st)) owner.States.Add(st);
                        return (owner, st);
                    }
                }
            var list = names.Where(n => n != StaticPose).Distinct().ToList();
            throw new RigMissing($"o clipe \"{clip}\" não existe no modelo (clipes: {(list.Count > 0 ? string.Join(", ", list) : "nenhum; exporte com animações")}).");
        }

        sealed class Resolver : ISignalResolver
        {
            readonly List<Sinal> _used;
            readonly Dictionary<string, ClipTime> _states;
            internal Resolver(List<Sinal> used, Dictionary<string, ClipTime> states) { _used = used; _states = states; }

            public SignalBinding Resolve(string name)
            {
                if (_states.TryGetValue(name, out var part))
                    return new SignalBinding { Type = ExprType.Text, Values = part.States, Text = () => part.States[part.StateIndex] };
                var s = Sinais.Usar(name);
                if (s == null) return null;
                _used.Add(s);
                return s.Tipo switch
                {
                    TipoSinal.Logico => new SignalBinding { Type = ExprType.Logic, Logic = () => s.Logico },
                    TipoSinal.Texto => new SignalBinding { Type = ExprType.Text, Values = s.Valores, Text = () => s.Texto },
                    _ => new SignalBinding { Type = ExprType.Number, Number = () => s.Numero },
                };
            }

            public string Suggest(string name) => Sinais.Parecido(name);
        }

        internal static void ResetStats() { _msTotal = 0; _msMax = 0; _frames = 0; _allocated = 0; _skippedInterior = 0; }

        internal static string Describe()
        {
            if (_parts.Count == 0 && Problems.Count == 0) return "rig: nenhum";
            var kinds = string.Join(", ", _parts.GroupBy(p => p.Item.Kind).Select(g => $"{g.Key} {g.Count()}"));
            return $"rig: {_parts.Count} seção(ões) ({kinds}), {_animators.Count} Animation, {_signals.Count} sinal(is), " +
                   $"media {(_frames > 0 ? _msTotal / _frames : 0):F4} ms max {_msMax:F3} ms em {_frames} quadros, " +
                   $"alocado {(_frames > 0 ? _allocated / (double)_frames : 0):F1} B/quadro, interior pulado {_skippedInterior}" +
                   (Problems.Count > 0 ? " | problemas: " + string.Join(" | ", Problems.Sorted().Select(d => d.ToString())) : "");
        }

        internal static string PartLines() =>
            _parts.Count == 0 ? "" : string.Join("\n", _parts.Select(p => $"[{p.Item.Section}] {p.Status()}"));

        internal static string SignalLines() =>
            _signals.Count == 0 ? "nenhum sinal em uso" : string.Join("\n", _signals.Distinct().Select(s => $"{s.Nome} = {s}{(s.Unidade.Length > 0 ? " " + s.Unidade : "")}"));

        internal static string Signals() =>
            "sinais: " + string.Join(" | ", _signals.Distinct().Select(s => $"{s.Nome}={s}"));
    }
}
