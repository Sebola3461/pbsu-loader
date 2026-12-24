using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MelonLoader;
using UnityEngine;

namespace PBSLoaderCommonUtils.Partida
{
    // O ônibus do jogador visto de dentro, em coordenadas de Veiculo.Raiz. Os caminhos dos passageiros são objetos vazios do
    // modelo com nome "_<lado><porta><caminho><ordem>_", como "_r2y11_" (porta R2, caminho y, 11º ponto).
    internal static class Interior
    {
        static readonly Regex NomePonto = new(@"^_([rl])(\d+)([a-z])(\d+)_", RegexOptions.IgnoreCase);

        static Transform _de;
        static int _geracao = -1, _nPortas = -1;
        static WalkableBus _local;

        /// <summary>O ônibus do jogador, ou null sem ônibus.</summary>
        internal static WalkableBus Local { get { Atualizar(); return _local; } }

        internal static InteriorMap Map => Local?.Map;
        internal static Bounds Caixa => Map is { } map ? BoundsOf(map) : default;
        internal static bool TemCaminhos => Map is { HasPaths: true };
        internal static IReadOnlyList<InteriorDoorway> Portas => Map?.Doors ?? System.Array.Empty<InteriorDoorway>();
        internal static float PisoSalao => Map?.SaloonFloor ?? 0f;

        internal static Porta PortaDe(InteriorDoorway door) => Veiculo.Portas.Todas[door.Index];

        static Bounds BoundsOf(InteriorMap map) => new(map.Center.ToUnity(), (map.Max - map.Min).ToUnity());

        internal static void Atualizar()
        {
            var raiz = Veiculo.Raiz;
            if (raiz == _de && Veiculo.Geracao == _geracao && Veiculo.Portas.Todas.Count == _nPortas) return;
            _de = raiz; _geracao = Veiculo.Geracao; _nPortas = Veiculo.Portas.Todas.Count;
            _local = null;
            if (raiz == null) return;
            var caixa = CaixaDosColisores(raiz, out bool temColisor);
            var caminhos = LerCaminhos(raiz);
            var pontosDaPorta = caminhos.GroupBy(c => c.Porta).ToDictionary(g => g.Key, g => g.SelectMany(c => c.Pontos).ToList());
            var map = new InteriorMap(caixa.min.ToNumerics(), caixa.max.ToNumerics(),
                caminhos.ConvertAll(c => (IReadOnlyList<System.Numerics.Vector3>)c.Pontos.ConvertAll(p => p.ToNumerics())), LerPortas(raiz, caixa, pontosDaPorta));
            _local = new WalkableBus(raiz, map, i => i < Veiculo.Portas.Todas.Count && Veiculo.Portas.Todas[i].Aberta);
            MelonLogger.Msg($"[AndarAPe] interior de {raiz.name}: caixa {Pedestre.Fmt(caixa.center)} tamanho {Pedestre.Fmt(caixa.size)}{(temColisor ? "" : " (sem colisor)")}, " +
                            $"{caminhos.Count} caminhos, {map.SegmentCount} trechos, salão y {map.SaloonFloor:0.00}, portas: " +
                            string.Join(", ", map.Doors.Select(d => $"{PortaDe(d)} z {d.MinZ:0.00}..{d.MaxZ:0.00}")));
        }

        static List<(string Porta, List<Vector3> Pontos)> LerCaminhos(Transform raiz)
        {
            var grupos = new Dictionary<(string Porta, string Letra), SortedList<int, Vector3>>();
            foreach (var t in raiz.GetComponentsInChildren<Transform>(true))
            {
                var m = NomePonto.Match(t.name);
                if (!m.Success) continue;
                var chave = (m.Groups[1].Value.ToLowerInvariant() + m.Groups[2].Value, m.Groups[3].Value.ToLowerInvariant());
                if (!grupos.TryGetValue(chave, out var g)) grupos[chave] = g = new SortedList<int, Vector3>();
                g[int.Parse(m.Groups[4].Value)] = raiz.InverseTransformPoint(t.position);
            }
            return grupos.Select(g => (g.Key.Porta, g.Value.Values.ToList())).ToList();
        }

        // A faixa em z é a dos pontos de caminho junto à parede (degraus), com folga para a folha.
        static List<InteriorDoorway> LerPortas(Transform raiz, Bounds caixa, Dictionary<string, List<Vector3>> pontosDaPorta)
        {
            var portas = Veiculo.Portas.Todas;
            var vaos = new List<InteriorDoorway>();
            for (int i = 0; i < portas.Count; i++)
            {
                var p = portas[i];
                float lado = p.Lado == Lado.Direito ? 1f : -1f, z0 = float.MaxValue, z1 = float.MinValue;
                if (pontosDaPorta.TryGetValue((p.Lado == Lado.Direito ? "r" : "l") + p.Numero, out var pts))
                    foreach (var q in pts)
                        if (lado * (q.x - caixa.center.x) > caixa.extents.x - InteriorMap.DoorStepMetres) { z0 = Mathf.Min(z0, q.z); z1 = Mathf.Max(z1, q.z); }
                if (z0 > z1 && p.Jogo != null) z0 = z1 = raiz.InverseTransformPoint(p.Jogo.transform.position).z;
                if (z0 <= z1) vaos.Add(new InteriorDoorway(i, lado, z0 - 0.42f, z1 + 0.42f, NomeDaPorta(p)));
            }
            return vaos;
        }

        static string NomeDaPorta(Porta p)
        {
            int max = Veiculo.Portas.Todas.Where(o => o.Lado == p.Lado).Max(o => o.Numero);
            return p.Numero == 1 ? "porta frontal" : p.Numero == max ? "porta traseira" : max == 3 && p.Numero == 2 ? "porta do meio" : "porta " + p.Numero;
        }

        // A caixa pelo colisor sólido da carroceria (o mesmo que bate em paredes). A Veiculo.Caixa vem dos
        // renderers e pega peças soltas que a deixam bem maior que o ônibus.
        static Bounds CaixaDosColisores(Transform raiz, out bool tem)
        {
            tem = false; var b = new Bounds();
            foreach (var c in raiz.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger || !c.enabled) continue;
                Bounds lb;
                var mc = c.TryCast<MeshCollider>();
                var bc = c.TryCast<BoxCollider>();
                if (mc != null && mc.sharedMesh != null) lb = mc.sharedMesh.bounds;
                else if (bc != null) lb = new Bounds(bc.center, bc.size);
                else continue; // rodas, esferas dos botões
                if (lb.size.magnitude < 1f) continue;
                for (int i = 0; i < 8; i++)
                {
                    var canto = new Vector3((i & 1) == 0 ? lb.min.x : lb.max.x, (i & 2) == 0 ? lb.min.y : lb.max.y, (i & 4) == 0 ? lb.min.z : lb.max.z);
                    var l = raiz.InverseTransformPoint(c.transform.TransformPoint(canto));
                    if (!tem) { b = new Bounds(l, Vector3.zero); tem = true; } else b.Encapsulate(l);
                }
            }
            if (!tem) b = Veiculo.Caixa;
            return b;
        }

        internal static bool DentroXZ(Vector3 l, float margem) => Map is { } map && map.ContainsXZ(l.ToNumerics(), margem);

        internal static bool Dentro(Vector3 mundo)
        {
            if (Local is not { } bus) return false;
            var p = bus.ToLocal(mundo);
            return DentroXZ(p, 0f) && p.y > bus.Map.Min.Y - 0.5f && p.y < bus.Map.Max.Y;
        }

        /// <summary>
        /// Posição local real do posto do motorista: usa a câmera atual apenas quando ela já está na cabine dianteira;
        /// se o jogador apertou para descer em câmera externa, traseira ou livre, estima pela dianteira esquerda da carroceria
        /// (ou pelo volante/câmera do motorista do modelo) para nunca nascer no fundo nem travar fora do banco.
        /// </summary>
        internal static Vector3 PosicaoMotorista(Transform raiz, Transform cam)
        {
            var caixa = Caixa;
            if (cam != null && Il2Cpp.MouseOrbitCSHARP.tahNaCameraInterna && !Il2Cpp.MouseOrbitCSHARP.tahNaCameraLivre)
            {
                var lCam = raiz.InverseTransformPoint(cam.position);
                if (DentroXZ(lCam, 0f) && lCam.z >= caixa.center.z - 0.5f)
                    return lCam;
            }

            // Tenta achar o volante ou câmera do motorista na metade dianteira do ônibus.
            foreach (var t in raiz.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (!n.Contains("volante") && !n.Contains("steering") && !n.Contains("cameramotorista") && n != "cam1" && n != "camera1")
                    continue;
                var l = raiz.InverseTransformPoint(t.position);
                if (DentroXZ(l, -0.2f) && l.z >= caixa.center.z)
                    return new Vector3(l.x, l.y, l.z - 0.35f);
            }

            // Fallback seguro: posto do motorista na dianteira esquerda da carroceria.
            float zFrente = caixa.max.z - Mathf.Min(1.6f, caixa.extents.z * 0.35f);
            float xEsq = caixa.center.x - caixa.extents.x * 0.42f;
            return new Vector3(xEsq, PisoSalao + 1.15f, zFrente);
        }

        /// <summary>Centro do vão da porta (local), um pouco abaixo dos olhos de quem está no salão: onde fica o aviso.</summary>
        internal static Vector3 CentroDaPorta(InteriorDoorway d) => new(Map.Wall(d.Side), PisoSalao + 0.9f, d.CenterZ);

        internal static Bounds? DoorBounds(Porta door)
        {
            const float Depth = 0.25f, Height = 1.9f;
            foreach (var d in Portas)
                if (PortaDe(d) == door) return new Bounds(CentroDaPorta(d), new Vector3(Depth, Height, d.MaxZ - d.MinZ));
            return null;
        }
    }
}
