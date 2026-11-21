using System;
using System.Collections.Generic;
using System.Globalization;
using PBSLoaderCommonUtils.Mundo;
using PBSLoaderCommonUtils.Simulacao;

namespace PBSLoaderCommonUtils.Veiculos
{
    /// <summary>
    /// Um valor do jogo com nome estável (<c>veiculo.velocidadeKmh</c>, <c>luzes.seta</c>), lido uma vez por quadro
    /// enquanto alguém o usa (<see cref="Sinais.Usar"/>). Ler <see cref="Numero"/>, <see cref="Logico"/> ou
    /// <see cref="Texto"/> não aloca.
    /// </summary>
    public sealed class Sinal
    {
        public string Nome { get; }
        public TipoSinal Tipo { get; }
        /// <summary>Unidade ("km/h", "bar"), ou "" quando não há.</summary>
        public string Unidade { get; }
        public string Descricao { get; }
        /// <summary>Faixa típica, para painéis e inspetor (o valor pode sair dela).</summary>
        public float Minimo { get; }
        public float Maximo { get; }
        /// <summary>Valores possíveis de um sinal de texto; vazio nos outros tipos.</summary>
        public IReadOnlyList<string> Valores { get; }

        /// <summary>Valor deste quadro. Lógico vale 0 ou 1; texto vale a posição em <see cref="Valores"/>.</summary>
        public double Numero { get; private set; }
        public bool Logico => Numero != 0;
        /// <summary>Texto deste quadro: sempre uma das strings de <see cref="Valores"/> (sinal de texto) ou "".</summary>
        public string Texto { get; private set; } = "";

        internal int Usos;
        readonly Func<double> _number;
        readonly Func<bool> _logic;
        readonly Func<int> _textIndex;
        bool _failed;

        internal Sinal(SignalCatalog.Entry e, Func<double> number, Func<bool> logic, Func<int> textIndex)
        {
            Nome = e.Name; Tipo = e.Kind; Unidade = e.Unit; Descricao = e.Description;
            Minimo = e.Min; Maximo = e.Max; Valores = e.Values;
            _number = number; _logic = logic; _textIndex = textIndex;
        }

        internal void Read()
        {
            try
            {
                switch (Tipo)
                {
                    case TipoSinal.Numero: Numero = _number(); break;
                    case TipoSinal.Logico: Numero = _logic() ? 1 : 0; break;
                    default:
                        int i = _textIndex();
                        Numero = i;
                        Texto = i >= 0 && i < Valores.Count ? Valores[i] : "";
                        break;
                }
                _failed = false;
            }
            catch (Exception e)
            {
                // Fica o último valor; um log por falha seguida, não um por quadro.
                if (!_failed) Sdk.Registrar(e, "Sinais." + Nome);
                _failed = true;
            }
        }

        public override string ToString() => Tipo switch
        {
            TipoSinal.Logico => Logico ? "verdadeiro" : "falso",
            TipoSinal.Texto => Texto,
            _ => Numero.ToString("0.###", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>
    /// Registro dos sinais do veículo e do mundo para rig, painéis e scripts (DESENHO-FASE-EXTRA 5.1). Os nomes seguem
    /// as fachadas do SDK. Só os sinais em uso são lidos, uma vez por quadro, depois da leitura do veículo e antes de
    /// <see cref="Sdk.Quadro"/>.
    /// </summary>
    public static class Sinais
    {
        static readonly Dictionary<string, Sinal> _byName = new(StringComparer.Ordinal);
        static readonly List<Sinal> _all = new();
        static readonly List<Sinal> _inUse = new();

        /// <summary>Todos os sinais do catálogo (os de <c>dados.</c> entram depois do primeiro <see cref="Usar"/>).</summary>
        public static IReadOnlyList<Sinal> Todos { get { EnsureBuilt(); return _all; } }

        /// <summary>O sinal com esse nome, sem ligar a leitura; null se não existe.</summary>
        public static Sinal Achar(string nome)
        {
            EnsureBuilt();
            if (string.IsNullOrEmpty(nome)) return null;
            if (_byName.TryGetValue(nome, out var s)) return s;
            return nome.StartsWith(SignalCatalog.DataPrefix, StringComparison.Ordinal) ? DataSignal(nome) : null;
        }

        /// <summary>Liga a leitura por quadro (conta os usos) e devolve o sinal; null se não existe.</summary>
        public static Sinal Usar(string nome)
        {
            var s = Achar(nome);
            if (s == null) return null;
            // dados.* entra no registro só quando alguém usa: nome digitado errado no inspetor não fica para sempre.
            if (!_byName.ContainsKey(s.Nome)) { _all.Add(s); _byName[s.Nome] = s; }
            if (s.Usos++ == 0) { _inUse.Add(s); s.Read(); }
            return s;
        }

        /// <summary>Desfaz um <see cref="Usar"/>; a leitura para quando ninguém mais usa.</summary>
        public static void Soltar(Sinal sinal)
        {
            if (sinal == null || sinal.Usos <= 0) return;
            if (--sinal.Usos == 0) _inUse.Remove(sinal);
        }

        /// <summary>Valor atual como texto (para inspetor e depuração); lê na hora se o sinal não está em uso.</summary>
        public static string Ler(string nome)
        {
            var s = Achar(nome);
            if (s == null) return "?";
            if (s.Usos == 0) s.Read();
            return s.ToString();
        }

        /// <summary>Nome do catálogo mais parecido com <paramref name="nome"/> (para "Você quis dizer"), ou null.</summary>
        public static string Parecido(string nome) => string.IsNullOrEmpty(nome) ? null : SignalCatalog.Suggest(nome);

        /// <summary>Quantos sinais estão sendo lidos por quadro.</summary>
        public static int EmUso => _inUse.Count;

        internal static void Atualizar()
        {
            for (int i = 0; i < _inUse.Count; i++) _inUse[i].Read();
        }

        static void EnsureBuilt()
        {
            if (_all.Count > 0) return;
            var numbers = new Dictionary<string, Func<double>>
            {
                ["veiculo.velocidadeKmh"] = () => Veiculo.VelocidadeKmh,
                ["veiculo.velocidadeSinalKmh"] = () => Veiculo.VelocidadeSinalKmh,
                ["veiculo.odometroTotalKm"] = () => Veiculo.OdometroTotalKm,
                ["veiculo.odometroSessaoKm"] = () => Veiculo.OdometroSessaoKm,
                ["motor.rpm"] = () => Veiculo.Motor.Rpm,
                ["motor.rpmLenta"] = () => Veiculo.Motor.RpmLenta,
                ["motor.rpmMax"] = () => Veiculo.Motor.RpmMax,
                ["motor.carga"] = () => Veiculo.Motor.Carga,
                ["motor.torqueNm"] = () => Veiculo.Motor.TorqueNm,
                ["cambio.marcha"] = () => Veiculo.Cambio.Marcha,
                ["cambio.retarderNivel"] = () => Veiculo.Cambio.RetarderNivel,
                ["cambio.retarderNiveis"] = () => Veiculo.Cambio.RetarderNiveis,
                ["pedais.acelerador"] = () => Veiculo.Pedais.Acelerador,
                ["pedais.freio"] = () => Veiculo.Pedais.Freio,
                ["pedais.embreagem"] = () => Veiculo.Pedais.Embreagem,
                ["pedais.freioDeMao"] = () => Veiculo.Pedais.FreioDeMao,
                ["pedais.direcao"] = () => Veiculo.Pedais.Direcao,
                ["ajudas.limiteKmh"] = () => Veiculo.Ajudas.LimiteKmh,
                ["portas.direitas"] = () => Veiculo.Portas.Direitas,
                ["portas.esquerdas"] = () => Veiculo.Portas.Esquerdas,
                ["cabine.limpadores"] = () => Veiculo.Cabine.Limpadores,
                ["cabine.temperaturaInterna"] = () => Veiculo.Cabine.TemperaturaInterna,
                ["cabine.passageiros"] = () => Veiculo.Cabine.PassageirosABordo,
                ["ar.pressao"] = () => Ar.Pressao,
                ["ar.pressaoCamaras"] = () => Ar.PressaoCamaras,
                ["ar.freioMolas"] = () => Ar.FreioMolas,
                ["tempo.hora"] = () => Tempo.HoraDecimal,
                ["clima.molhado"] = () => Clima.Molhado,
            };
            var logics = new Dictionary<string, Func<bool>>
            {
                ["veiculo.parado"] = () => Veiculo.Parado,
                ["veiculo.eletrica"] = () => Veiculo.EletricaLigada,
                ["motor.ligado"] = () => Veiculo.Motor.Ligado,
                ["cambio.trocando"] = () => Veiculo.Cambio.Trocando,
                ["pedais.freioDeMaoPuxado"] = () => Veiculo.Pedais.FreioDeMaoPuxado,
                ["ajudas.pilotoAutomatico"] = () => Veiculo.Ajudas.PilotoAutomatico,
                ["ajudas.limitadorAtivo"] = () => Veiculo.Ajudas.LimitadorAtivo,
                ["ajudas.absAtuando"] = () => Veiculo.Ajudas.AbsAtuando,
                ["ajudas.tracaoAtuando"] = () => Veiculo.Ajudas.TracaoAtuando,
                ["luzes.farolBaixo"] = () => Veiculo.Luzes.Farol == Farol.Baixo,
                ["luzes.farolAlto"] = () => Veiculo.Luzes.Farol == Farol.Alto,
                ["luzes.pisca"] = () => Veiculo.Luzes.PiscaAceso,
                ["luzes.re"] = () => Veiculo.Luzes.Re,
                ["luzes.freio"] = () => Veiculo.Luzes.Freio,
                ["luzes.interna1"] = () => (Veiculo.Luzes.Internas & 1) != 0,
                ["luzes.interna2"] = () => (Veiculo.Luzes.Internas & 2) != 0,
                ["luzes.interna3"] = () => (Veiculo.Luzes.Internas & 4) != 0,
                ["portas.algumaAberta"] = () => Veiculo.Portas.AlgumaAberta,
                ["cabine.buzina"] = () => Veiculo.Cabine.Buzinando,
                ["cabine.paradaSolicitada"] = () => Veiculo.Cabine.ParadaSolicitada,
                ["cabine.arCondicionado"] = () => Veiculo.Cabine.ArCondicionadoLigado,
                ["cabine.janelaMotorista"] = () => Veiculo.Cabine.JanelaMotoristaAberta,
                ["ar.alarme"] = () => Ar.Alarme,
                ["tempo.noite"] = () => Tempo.Noite,
                ["clima.chovendo"] = () => Clima.Chovendo,
            };
            for (int i = 1; i <= SignalCatalog.DoorSignals; i++)
            {
                int index = i - 1;
                logics[$"portas.porta{i}"] = () => index < Veiculo.Portas.Todas.Count && Veiculo.Portas.Todas[index].Aberta;
            }
            var texts = new Dictionary<string, Func<int>>
            {
                ["luzes.farol"] = () => (int)Veiculo.Luzes.Farol,
                ["luzes.seta"] = () => (int)Veiculo.Luzes.Seta,
                // Índice em GearValues: "R", "N", "1"...
                ["cambio.marchaTexto"] = () => Math.Min(Veiculo.Cambio.Marcha + 1, SignalCatalog.GearValues.Length - 1),
            };
            foreach (var e in SignalCatalog.All)
            {
                numbers.TryGetValue(e.Name, out var n);
                logics.TryGetValue(e.Name, out var l);
                texts.TryGetValue(e.Name, out var t);
                if (n == null && l == null && t == null) throw new InvalidOperationException("sinal sem leitor: " + e.Name);
                var s = new Sinal(e, n, l, t);
                _all.Add(s);
                _byName[e.Name] = s;
            }
        }

        // dados.<Mod>.<chave>: o mod é o trecho até o próximo ponto; o resto é a chave.
        static Sinal DataSignal(string name)
        {
            var rest = name.Substring(SignalCatalog.DataPrefix.Length);
            int dot = rest.IndexOf('.');
            if (dot <= 0 || dot == rest.Length - 1) return null;
            string mod = rest.Substring(0, dot), key = rest.Substring(dot + 1);
            var e = new SignalCatalog.Entry { Name = name, Kind = TipoSinal.Numero, Description = $"Publicado por {mod}" };
            return new Sinal(e, () => ReadData(mod, key), null, null);
        }

        static double ReadData(string mod, string key)
        {
            var v = Dados.Ler<object>(mod, key, null);
            return v switch
            {
                null => 0,
                bool b => b ? 1 : 0,
                IConvertible c => c.ToDouble(CultureInfo.InvariantCulture),
                _ => 0,
            };
        }
    }
}
