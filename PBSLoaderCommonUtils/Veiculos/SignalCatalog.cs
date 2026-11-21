using System;
using System.Collections.Generic;

namespace PBSLoaderCommonUtils
{
    /// <summary>Tipo do valor de um <see cref="Sinal"/>.</summary>
    public enum TipoSinal { Numero, Logico, Texto }

    /// <summary>
    /// Catálogo dos sinais (nome, tipo, unidade, faixa típica, valores de texto). Sem Unity: o extra CLI liga este
    /// arquivo para gerar a lista do plugin e validar expressões fora do jogo, então a lista existe num lugar só.
    /// </summary>
    internal static class SignalCatalog
    {
        internal sealed class Entry
        {
            internal string Name;
            internal TipoSinal Kind;
            internal string Unit = "";
            internal float Min, Max = 1;
            internal string[] Values = Array.Empty<string>();
            internal string Description = "";
        }

        internal static readonly string[] HeadlightValues = { "desligado", "baixo", "alto" };
        internal static readonly string[] BlinkerValues = { "nenhuma", "esquerda", "direita", "alerta" };
        internal static readonly string[] GearValues = { "R", "N", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12" };

        internal const int DoorSignals = 6;

        static Entry N(string name, string unit, float min, float max, string description) =>
            new() { Name = name, Kind = TipoSinal.Numero, Unit = unit, Min = min, Max = max, Description = description };
        static Entry L(string name, string description) => new() { Name = name, Kind = TipoSinal.Logico, Description = description };
        static Entry T(string name, string[] values, string description) =>
            new() { Name = name, Kind = TipoSinal.Texto, Values = values, Max = 0, Description = description };

        internal static readonly IReadOnlyList<Entry> All = Build();

        static List<Entry> Build()
        {
            var list = new List<Entry>
            {
                N("veiculo.velocidadeKmh", "km/h", 0, 120, "Velocidade (sem sinal)"),
                N("veiculo.velocidadeSinalKmh", "km/h", -30, 120, "Velocidade, negativa de ré"),
                L("veiculo.parado", "Veículo parado"),
                L("veiculo.eletrica", "Elétrica (chave) ligada"),
                N("veiculo.odometroTotalKm", "km", 0, 999999, "Odômetro total do veículo"),
                N("veiculo.odometroSessaoKm", "km", 0, 500, "Distância nesta sessão"),
                L("motor.ligado", "Motor ligado"),
                N("motor.rpm", "rpm", 0, 3000, "Rotação do motor"),
                N("motor.rpmLenta", "rpm", 0, 1000, "Rotação de marcha lenta"),
                N("motor.rpmMax", "rpm", 0, 3000, "Rotação máxima"),
                N("motor.carga", "", 0, 1, "Carga do motor"),
                N("motor.torqueNm", "N·m", 0, 2000, "Torque do motor"),
                N("cambio.marcha", "", -1, 6, "Marcha: -1 ré, 0 neutro"),
                T("cambio.marchaTexto", GearValues, "Marcha como no painel"),
                L("cambio.trocando", "Troca de marcha em andamento"),
                N("cambio.retarderNivel", "", 0, 5, "Nível do retarder"),
                N("cambio.retarderNiveis", "", 0, 5, "Níveis do retarder"),
                N("pedais.acelerador", "", 0, 1, "Acelerador pedido"),
                N("pedais.freio", "", 0, 1, "Freio pedido"),
                N("pedais.embreagem", "", 0, 1, "Embreagem"),
                N("pedais.freioDeMao", "", 0, 1, "Alavanca do freio de mão"),
                L("pedais.freioDeMaoPuxado", "Freio de mão puxado"),
                N("pedais.direcao", "", -1, 1, "Volante: -1 esquerda, 1 direita"),
                L("ajudas.pilotoAutomatico", "Piloto automático ligado"),
                L("ajudas.limitadorAtivo", "Limitador de velocidade ativo"),
                N("ajudas.limiteKmh", "km/h", 0, 120, "Limite do limitador"),
                L("ajudas.absAtuando", "ABS atuando"),
                L("ajudas.tracaoAtuando", "Controle de tração atuando"),
                T("luzes.farol", HeadlightValues, "Farol"),
                L("luzes.farolBaixo", "Farol baixo aceso"),
                L("luzes.farolAlto", "Farol alto aceso"),
                T("luzes.seta", BlinkerValues, "Seta ligada"),
                L("luzes.pisca", "Fase acesa do pisca (setas e alerta)"),
                L("luzes.re", "Luz de ré"),
                L("luzes.freio", "Luz de freio"),
                L("luzes.interna1", "Luz interna 1"),
                L("luzes.interna2", "Luz interna 2"),
                L("luzes.interna3", "Luz interna 3"),
                L("portas.algumaAberta", "Alguma porta aberta"),
            };
            for (int i = 1; i <= DoorSignals; i++) list.Add(L($"portas.porta{i}", $"Porta {i} aberta (direitas e depois esquerdas)"));
            list.AddRange(new[]
            {
                N("portas.direitas", "", 0, 6, "Portas do lado direito"),
                N("portas.esquerdas", "", 0, 6, "Portas do lado esquerdo"),
                L("cabine.buzina", "Buzina tocando"),
                N("cabine.limpadores", "", 0, 2, "Limpadores: 0 parado, 1 normal, 2 rápido"),
                L("cabine.paradaSolicitada", "Parada solicitada"),
                L("cabine.arCondicionado", "Ar-condicionado ligado"),
                N("cabine.temperaturaInterna", "°C", 10, 40, "Temperatura no salão"),
                L("cabine.janelaMotorista", "Janela do motorista aberta"),
                N("cabine.passageiros", "", 0, 120, "Passageiros a bordo"),
                N("ar.pressao", "bar", 0, 10, "Pressão do reservatório"),
                N("ar.pressaoCamaras", "bar", 0, 10, "Pressão nas câmaras de freio"),
                L("ar.alarme", "Alarme de pressão baixa"),
                N("ar.freioMolas", "", 0, 1, "Freio de molas aplicado"),
                N("tempo.hora", "h", 0, 24, "Hora do dia, decimal"),
                L("tempo.noite", "Noite"),
                L("clima.chovendo", "Chovendo"),
                N("clima.molhado", "", 0, 1, "Pista molhada"),
            });
            return list;
        }

        internal const string DataPrefix = "dados.";

        static Dictionary<string, Entry> _byName;

        internal static Entry Find(string name)
        {
            if (_byName == null)
            {
                var d = new Dictionary<string, Entry>(StringComparer.Ordinal);
                foreach (var e in All) d[e.Name] = e;
                _byName = d;
            }
            return name != null && _byName.TryGetValue(name, out var found) ? found : null;
        }

        /// <summary>Nome do catálogo mais parecido (distância de edição), para "Você quis dizer".</summary>
        internal static string Suggest(string name)
        {
            string best = null; int bestDistance = int.MaxValue;
            foreach (var e in All)
            {
                int d = Distance(name.ToLowerInvariant(), e.Name.ToLowerInvariant());
                if (d < bestDistance) { bestDistance = d; best = e.Name; }
            }
            return bestDistance <= Math.Max(3, name.Length / 3) ? best : null;
        }

        static int Distance(string a, string b)
        {
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                (prev, cur) = (cur, prev);
            }
            return prev[b.Length];
        }
    }
}
