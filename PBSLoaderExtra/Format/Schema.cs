using System;
using System.Collections.Generic;
using System.Linq;

namespace Extra.Format
{
    internal enum ValueKind { Text, Integer, Number, Boolean, Vector3, Choice, TextList, PointList }

    internal sealed class KeySchema
    {
        internal string Name;
        internal ValueKind Kind;
        internal object Default;      // null = sem padrão (obrigatória quando Required)
        internal bool Required;
        internal string[] Choices;    // só em Choice
        internal double? Min, Max;    // só em Integer/Number
        internal string Description;
    }

    /// <summary>
    /// Uma seção do arquivo. <see cref="Name"/> "" é a raiz; "portas.*" aceita qualquer subseção de portas
    /// (cada uma é um item com nome escolhido pelo criador).
    /// </summary>
    internal sealed class SectionSchema
    {
        internal string Name;
        internal string Description;
        internal bool AnyKeys;        // chaves livres, todas texto (ex.: [dependencias])
        internal string[] AllowedChildren; // nomes aceitos depois do ponto em "x.*" (null = qualquer)
        internal readonly List<KeySchema> Keys = new();

        // "*" sozinho: qualquer seção de primeiro nível (materiais.toml, uma seção por material).
        internal bool IsPattern => Name == "*" || Name.EndsWith(".*", StringComparison.Ordinal);
        internal string Prefix => Name == "*" ? "" : IsPattern ? Name.Substring(0, Name.Length - 1) : Name;

        internal bool Matches(string[] parts)
        {
            if (Name == "*") return parts.Length == 1 && parts[0].Length > 0;
            if (IsPattern) return parts.Length == 2 && parts[0] == Prefix.TrimEnd('.') && parts[1].Length > 0;
            return string.Join(".", parts) == Name;
        }

        internal KeySchema Key(string name) => Keys.FirstOrDefault(k => k.Name == name);

        internal SectionSchema Text(string name, string def, string desc, bool required = false) => Add(name, ValueKind.Text, def, desc, required);
        internal SectionSchema Int(string name, long? def, string desc, double? min = null, double? max = null, bool required = false)
        { Add(name, ValueKind.Integer, def, desc, required); Keys[^1].Min = min; Keys[^1].Max = max; return this; }
        internal SectionSchema Num(string name, double? def, string desc, double? min = null, double? max = null)
        { Add(name, ValueKind.Number, def, desc, false); Keys[^1].Min = min; Keys[^1].Max = max; return this; }
        internal SectionSchema Bool(string name, bool def, string desc) => Add(name, ValueKind.Boolean, def, desc, false);
        internal SectionSchema Vec3(string name, string desc) => Add(name, ValueKind.Vector3, null, desc, false);
        internal SectionSchema TextList(string name, string desc) => Add(name, ValueKind.TextList, null, desc, false);
        internal SectionSchema Points(string name, string desc) => Add(name, ValueKind.PointList, null, desc, false);
        internal SectionSchema Choice(string name, string def, string desc, params string[] choices)
        { Add(name, ValueKind.Choice, def, desc, def == null); Keys[^1].Choices = choices; return this; }
        // Sem padrão e sem obrigação: vale o que o GLB disser.
        internal SectionSchema OptionalChoice(string name, string desc, params string[] choices)
        { Add(name, ValueKind.Choice, null, desc, false); Keys[^1].Choices = choices; return this; }

        SectionSchema Add(string name, ValueKind kind, object def, string desc, bool required)
        {
            Keys.Add(new KeySchema { Name = name, Kind = kind, Default = def, Description = desc, Required = required });
            return this;
        }
    }

    internal sealed class FileSchema
    {
        internal string FileName;
        internal string Title;
        internal readonly List<SectionSchema> Sections = new();

        internal SectionSchema Section(string name, string description, bool anyKeys = false, string[] children = null)
        {
            var s = new SectionSchema { Name = name, Description = description, AnyKeys = anyKeys, AllowedChildren = children };
            Sections.Add(s);
            return s;
        }

        internal SectionSchema Find(string[] parts) => Sections.FirstOrDefault(s => s.Matches(parts));
        internal SectionSchema Find(string section) => Find(TolerantToml.SplitName(section));
    }

    /// <summary>
    /// Fonte da verdade do pacote.toml. O carregador, o extra doctor e o JSON Schema publicado (extra schema) saem
    /// daqui; mudar uma chave é mudar só este arquivo.
    /// </summary>
    internal static class PackageSchema
    {
        internal static readonly string[] Templates =
        {
            "4x2", "4x2_forward", "4x4", "4x4H", "6x2", "6x2_nodirectional", "6x4", "8x2", "8x2_nodirectional",
            "articulated_puller", "articulated_pusher", "articulated_pusher_double", "biarticulated",
        };

        internal static readonly FileSchema Package = Build();

        static FileSchema Build()
        {
            var f = new FileSchema { FileName = "pacote.toml", Title = "Pacote do PBSLoaderExtra" };
            f.Section("", "Identidade do pacote")
                .Text("id", null, "Identificador único, autor.nome (ex.: fulano.torino2014). Só letras minúsculas, números, ponto e hífen", required: true)
                .Text("nome", null, "Nome que aparece para o jogador")
                .Text("autor", "", "Quem fez")
                .Text("versao", "1.0.0", "Versão do pacote (semver)")
                .Choice("tipo", "onibus", "Tipo de pacote", "onibus", "mapa", "prefabs", "veiculos")
                .Text("sdkMinimo", "2.2", "Versão mínima da PBSLoaderCommonUtils")
                .Text("extraMinimo", "0.1", "Versão mínima do PBSLoaderExtra")
                .Text("descricao", "", "Descrição curta");
            f.Section("modelo", "Modelo 3D")
                .Text("arquivo", "modelo.glb", "GLB do modelo, relativo à pasta do pacote")
                .Choice("frente", "+z", "Para onde aponta a frente do ônibus no GLB. +z é o padrão do glTF (o que o Blender exporta com a frente no -Y); -z quando o arquivo já está na convenção do jogo", "+z", "-z")
                .Text("interior", "", "GLB do interior (ainda não usado; reservado para a E1b)");
            f.Section("dependencias", "Outros pacotes de que este depende: \"id\" = \"versão mínima\"", anyKeys: true);
            f.Section("chassi", "Chassi clássico que o jogo monta (caminho A)")
                .Choice("template", "4x2", "Prefab base do jogo", Templates)
                .Num("massaKg", 11000, "Massa do veículo", 1000, 60000)
                .Vec3("centroDeMassa", "Centro de massa em metros (x, y, z do jogo). Padrão: centro do corpo, a 0,6 m do chão")
                .Text("motor", "padrao", "Preset de motor e câmbio do Extra (padrao) ou arquivo .txt do pacote no formato do jogo")
                .Text("sons", "", "Arquivo de sons do pacote no formato do jogo (opcional)")
                .Text("luzes", "", "Arquivo de luzes do pacote no formato do jogo (opcional)");
            f.Section("rodas", "Física das rodas (vale para todas; [rodas.dianteiras] e [rodas.traseiras] sobrescrevem)")
                .Num("massaKg", 90, "Massa de cada roda", 1, 1000)
                .Num("suspensaoM", 0.8, "Curso da suspensão", 0.01, 3)
                .Num("ancoraSuspensao", 0.4, "Ponto da suspensão em repouso (0..1)", 0, 1)
                .Num("molaNpm", 202257, "Rigidez da mola (N/m)", 1000, 10000000)
                .Num("amortecedorNspm", 24215, "Amortecedor (N·s/m)", 100, 1000000)
                .Num("deslocamentoM", 0.115, "Deslocamento do centro da roda para fora (wcenterx)", -1, 1);
            foreach (var eixo in new[] { "rodas.*" })
                f.Section(eixo, "Física de um eixo, sobrescreve [rodas]", children: new[] { "dianteiras", "traseiras" })
                    .Num("massaKg", null, "Massa de cada roda", 1, 1000)
                    .Num("suspensaoM", null, "Curso da suspensão", 0.01, 3)
                    .Num("ancoraSuspensao", null, "Ponto da suspensão em repouso (0..1)", 0, 1)
                    .Num("molaNpm", null, "Rigidez da mola (N/m)", 1000, 10000000)
                    .Num("amortecedorNspm", null, "Amortecedor (N·s/m)", 100, 1000000)
                    .Num("deslocamentoM", null, "Deslocamento do centro da roda para fora", -1, 1);
            f.Section("volante", "Volante (nó _steering_wheel_)")
                .Num("inclinacaoGraus", -20, "Inclinação da coluna em graus, em torno do X", -90, 90)
                .Num("voltasTotais", 2.5, "Voltas de batente a batente", 0.5, 10)
                .Choice("eixo", "y", "Eixo local em que o volante gira", "x", "y", "z");
            f.Section("portas.*", "Uma porta. As folhas são os nós _rdoor_Nx1_/_Nx2_ (direita) ou _ldoor_ (esquerda) do GLB")
                .Choice("lado", null, "Lado do ônibus", "direito", "esquerdo")
                .Int("numero", null, "Número da porta no jogo (1..6)", 1, 6, required: true)
                .Bool("entrada", true, "Passageiros entram por ela")
                .Bool("saida", true, "Passageiros saem por ela")
                .Num("aberturaGraus", 90, "Quanto a folha gira para abrir", 1, 180)
                .Num("tempoAberturaS", 1.5, "Tempo para abrir", 0.1, 10)
                .Num("tempoFechamentoS", 1.0, "Tempo para fechar", 0.1, 10)
                .Vec3("pivo", "Eixo da folha 1 (x, y, z do jogo). Padrão: borda dianteira do nó")
                .Vec3("pivo2", "Eixo da folha 2. Padrão: borda traseira do nó");
            f.Section("cabine", "Pontos da cabine (x, y, z do jogo). Sem valor, saem das medidas do modelo")
                .Vec3("cabecaMotorista", "Olhos do motorista")
                .Vec3("espelhoEsquerdo", "Câmera do espelho esquerdo")
                .Vec3("espelhoDireito", "Câmera do espelho direito")
                .Vec3("cameraPassageiro", "Câmera do salão");
            f.Section("texturas", "Texturas comprimidas pelo extra build")
                .Int("tamanhoMaximo", 2048, "Lado máximo; maiores são reduzidas", 64, 8192)
                .Int("anisotropia", 8, "Filtro anisotrópico (aplicado no jogo, recarrega a quente)", 1, 16)
                .Bool("normalDirectX", false, "Mapas normais com o verde para baixo (Substance, 3ds Max)");
            return f;
        }
    }

    /// <summary>
    /// Fonte da verdade do materiais.toml: uma seção por material do GLB, pelo nome. Sem valor, vale o PBR do GLB.
    /// Tipos e propriedades de shader: nota contrato-materiais.
    /// </summary>
    internal static class MaterialSchema
    {
        internal const string FileName = "materiais.toml";

        internal static readonly string[] Types = { "padrao", "plastico", "pintura", "vidro", "emissivo" };

        internal static readonly FileSchema Materials = Build();

        static FileSchema Build()
        {
            var f = new FileSchema { FileName = FileName, Title = "Materiais do PBSLoaderExtra" };
            f.Section("*", "Um material do GLB, pelo nome")
                .Choice("tipo", "padrao", "padrao, plastico (com detalhe), pintura (verniz, flocos, camadas), vidro ou emissivo", Types)
                .Vec3("cor", "Multiplica a cor base (0..1, sRGB). Sem valor: a do GLB")
                .Num("opacidade", null, "Opacidade (0..1). Sem valor: a do GLB", 0, 1)
                .Num("metal", null, "Metal (0..1): substitui o fator do GLB; o canal B do ORM ainda multiplica. Sem valor: o do GLB", 0, 1)
                .Num("rugosidade", null, "Rugosidade (0..1): substitui o fator do GLB; o canal G do ORM ainda multiplica. Sem valor: a do GLB", 0, 1)
                .Num("oclusao", null, "Força da oclusão (0..1): substitui a do GLB. Sem valor: a do GLB", 0, 1)
                .Num("normalEscala", null, "Força do mapa normal", 0, 4)
                .Bool("normalDirectX", false, "Mapa normal deste material com o verde para baixo (Substance); o extra build corrige")
                .OptionalChoice("alfa", "opaco, mascara ou mistura. Sem valor: o do GLB", "opaco", "mascara", "mistura")
                .Num("corteAlfa", null, "Limite do alfa no modo mascara", 0, 1)
                .Bool("interior", false, "Peça do salão: reflete a sonda interior, não a de fora")
                .Num("nits", 0, "Brilho do emissivo em candelas por m² (convertido pela constante do DESENHO 7.7)", 0, 1000000)
                .Vec3("corEmissiva", "Cor do emissivo (0..1, sRGB). Sem valor: a do GLB ou branco")
                .Num("verniz", 0, "pintura: força do verniz", 0, 1)
                .Num("vernizRugosidade", 0.05, "pintura: rugosidade do verniz", 0, 1)
                .Num("flocos", 0, "pintura: quantidade de flocos metálicos", 0, 1)
                .Num("flocosEscala", 1, "pintura: tamanho dos flocos", 0.01, 100)
                .TextList("camadas", "pintura: até 4 imagens RGBA do pacote, aplicadas por máscara sobre a base")
                .Num("transmissao", 0.6, "vidro: quanto da luz passa", 0, 1)
                .Num("sujeira", 0, "vidro: quanto de sujeira", 0, 1)
                .Text("sujeiraMapa", "", "vidro: imagem de sujeira do pacote")
                .Num("chuva", 0, "vidro: quanto de gota de chuva", 0, 1)
                .Text("detalhe", "", "plastico: mapa normal de detalhe do pacote")
                .Num("detalheEscala", 1, "plastico: força do detalhe", 0, 4)
                .Num("detalheRepeticao", 8, "plastico: quantas vezes o detalhe se repete", 0.01, 1000);
            return f;
        }
    }
}
