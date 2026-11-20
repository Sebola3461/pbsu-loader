using System;
using System.Collections.Generic;
using System.Linq;

namespace Extra.Format
{
    internal enum ValueKind { Text, Integer, Number, Boolean, Vector3, Choice }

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

        internal bool IsPattern => Name.EndsWith(".*", StringComparison.Ordinal);
        internal string Prefix => IsPattern ? Name.Substring(0, Name.Length - 1) : Name;

        internal bool Matches(string section) =>
            IsPattern ? section.StartsWith(Prefix, StringComparison.Ordinal) && section.Length > Prefix.Length && section.IndexOf('.', Prefix.Length) < 0
                      : section == Name;

        internal KeySchema Key(string name) => Keys.FirstOrDefault(k => k.Name == name);

        internal SectionSchema Text(string name, string def, string desc, bool required = false) => Add(name, ValueKind.Text, def, desc, required);
        internal SectionSchema Int(string name, long? def, string desc, double? min = null, double? max = null, bool required = false)
        { Add(name, ValueKind.Integer, def, desc, required); Keys[^1].Min = min; Keys[^1].Max = max; return this; }
        internal SectionSchema Num(string name, double? def, string desc, double? min = null, double? max = null)
        { Add(name, ValueKind.Number, def, desc, false); Keys[^1].Min = min; Keys[^1].Max = max; return this; }
        internal SectionSchema Bool(string name, bool def, string desc) => Add(name, ValueKind.Boolean, def, desc, false);
        internal SectionSchema Vec3(string name, string desc) => Add(name, ValueKind.Vector3, null, desc, false);
        internal SectionSchema Choice(string name, string def, string desc, params string[] choices)
        { Add(name, ValueKind.Choice, def, desc, def == null); Keys[^1].Choices = choices; return this; }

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

        internal SectionSchema Find(string section) => Sections.FirstOrDefault(s => s.Matches(section));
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
}
