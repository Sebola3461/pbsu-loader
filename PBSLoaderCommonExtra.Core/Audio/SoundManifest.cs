using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Expressions;
using PBSLoaderCommonExtra.Core.Toml;

namespace PBSLoaderCommonExtra.Core.Audio;

/// <summary>Um parâmetro de evento do FMOD ligado a uma expressão do estado.</summary>
/// <param name="Name">Nome do parâmetro no FMOD Studio.</param>
/// <param name="Value">Expressão.</param>
public sealed record SoundParameter(string Name, string Value);

/// <summary>Um item de <c>[[evento]]</c> do <c>som.toml</c>.</summary>
/// <param name="Path">Caminho do evento no FMOD (<c>event:/...</c>).</param>
/// <param name="While">Expressão: o evento toca enquanto ela for verdadeira (contínuo), ou null.</param>
/// <param name="Trigger">Expressão: o evento toca uma vez quando ela passa a verdadeira, ou null.</param>
/// <param name="Parameters">Parâmetros do evento.</param>
/// <param name="Node">Nó do modelo onde o som fica, ou null para o centro do ônibus.</param>
/// <param name="InsideVolume">Volume com a câmera dentro do ônibus.</param>
/// <param name="OutsideVolume">Volume com a câmera fora.</param>
public sealed record SoundEventSection(string Path, string? While, string? Trigger, IReadOnlyList<SoundParameter> Parameters,
    string? Node, double InsideVolume, double OutsideVolume);

/// <summary>O <c>som.toml</c> já validado: bancos do FMOD Studio (relativos ao pacote) e eventos.</summary>
/// <param name="Banks">Bancos, na ordem de carga (o Master primeiro).</param>
/// <param name="Events">Eventos ligados ao estado.</param>
/// <param name="MuteGameEngine">Silenciar o som de motor da casca do jogo (motor, retarder, câmbio).</param>
/// <param name="Automatic">Ligar sozinho os eventos e parâmetros com nomes da convenção (<see cref="SoundConventions"/>).</param>
/// <param name="Roles">Eventos com papel dado na tabela <c>[papeis]</c>, para bancos com nomes fora da convenção.</param>
/// <param name="Names">Nomes dos arquivos de GUIDs de <c>som/</c>, para bancos sem o <c>Master.strings.bank</c>.</param>
public sealed record SoundManifest(IReadOnlyList<string> Banks, IReadOnlyList<SoundEventSection> Events, bool MuteGameEngine = true,
    bool Automatic = true, IReadOnlyDictionary<SoundRole, string>? Roles = null, SoundNames? Names = null)
{
    /// <summary>
    /// Há um <c>Master.bank</c> entre os bancos. Sem ele o FMOD carrega os outros, mas nenhum evento toca: o mixer e os
    /// barramentos moram no Master do mesmo projeto (nos mods da SCS, o do projeto modelo deles).
    /// </summary>
    public bool HasMasterBank => Banks.Any(b => Path.GetFileName(b).Equals("Master.bank", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Resultado da leitura do <c>som.toml</c>.</summary>
/// <param name="Manifest">O som, ou null se faltou ou deu erro.</param>
/// <param name="Diagnostics">Problemas encontrados.</param>
/// <param name="Missing">O pacote não tem <c>som.toml</c> (o ônibus fica com o som da casca).</param>
public sealed record SoundReadResult(SoundManifest? Manifest, IReadOnlyList<PackageDiagnostic> Diagnostics, bool Missing);

/// <summary>Lê o <c>som.toml</c> de um pacote, conferindo os bancos e as expressões contra o estado do pacote.</summary>
public static class SoundManifestReader
{
    /// <summary>Nome do arquivo na pasta do pacote.</summary>
    public const string FileName = "som.toml";

    /// <summary>Única versão do formato aceita.</summary>
    public const int SupportedFormat = 1;

    /// <summary>Maior banco aceito, em bytes.</summary>
    public const long MaxBankBytes = 256L * 1024 * 1024;

    const string EventArrayName = "evento";
    const string RolesTableName = "papeis";

    /// <summary>Pasta do pacote de onde os bancos vêm quando o som.toml não os lista.</summary>
    public const string BankFolder = "som";

    /// <summary>
    /// Bancos de <see cref="BankFolder"/>, caminhos relativos ao pacote: o Master e o Master.strings primeiro (os outros
    /// dependem deles), depois os demais em ordem alfabética.
    /// </summary>
    public static IReadOnlyList<string> DiscoverBanks(string packageDirectory)
    {
        string folder = Path.Combine(packageDirectory, BankFolder);
        if (!Directory.Exists(folder)) return Array.Empty<string>();
        return Directory.GetFiles(folder, "*.bank")
            .Select(Path.GetFileName)
            .OrderBy(name => name!.Equals("Master.bank", StringComparison.OrdinalIgnoreCase) ? 0
                : name!.Equals("Master.strings.bank", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(name => BankFolder + "/" + name)
            .ToList();
    }

    /// <summary>Lê o <c>som.toml</c> de <paramref name="packageDirectory"/>; <paramref name="values"/> são os do pacote.</summary>
    public static SoundReadResult Read(string packageDirectory, IReadOnlyList<ValueDefinition> values)
    {
        var diagnostics = new List<PackageDiagnostic>();
        string? text = TomlFiles.ReadText(Path.Combine(packageDirectory, FileName), FileName, diagnostics, out bool missing);
        if (missing)
        {
            // Sem som.toml: o som é todo automático com os bancos de som/, se houver.
            IReadOnlyList<string> found = DiscoverBanks(packageDirectory);
            return found.Count == 0
                ? new SoundReadResult(null, diagnostics, true)
                : new SoundReadResult(new SoundManifest(found, Array.Empty<SoundEventSection>(), Names: NamesOf(packageDirectory)), diagnostics, false);
        }
        if (text is null) return new SoundReadResult(null, diagnostics, false);

        TomlDocument? document = TomlDocumentParser.Parse(text, FileName, diagnostics);
        if (document is null) return new SoundReadResult(null, diagnostics, false);

        var root = new SectionReader(document.Root, FileName, diagnostics);
        int? format = root.Integer("formato", required: true);
        IReadOnlyList<string>? banks = root.StringList("bancos", required: false, minCount: 1, maxCount: 32) ?? DiscoverBanks(packageDirectory);
        bool? automatic = root.Bool("automatico", required: false, fallback: true);
        bool? mute = root.Bool("silenciar_motor_do_jogo", required: false, fallback: true);
        root.ReportUnknownKeys();
        if (format is not null && format != SupportedFormat)
            root.ReportAt("formato", DiagnosticCodes.UnsupportedFormat, $"Formato {format} não é suportado (esta versão lê o formato {SupportedFormat}).");
        foreach (TomlSection section in document.Sections.Where(s => !(s.Name == EventArrayName && s.IsArrayItem) && !(s.Name == RolesTableName && !s.IsArrayItem)))
            diagnostics.Add(TomlFiles.SectionError(DiagnosticCodes.UnknownKey, section, FileName, $"Seção desconhecida [{section.Name}]; o som.toml só tem [papeis] e [[evento]]."));

        if (banks.Count == 0)
            root.ReportAtSection(DiagnosticCodes.MissingRequired, $"Nenhum banco: liste em \"bancos\" ou ponha os .bank na pasta {BankFolder}/ do pacote.");
        CheckBanks(root, banks, packageDirectory);
        StateRegistry registry = StateRegistry.Create(values);
        var events = new List<SoundEventSection>();
        foreach (TomlSection section in document.Sections.Where(s => s.Name == EventArrayName && s.IsArrayItem))
            if (ReadEvent(new SectionReader(section, FileName, diagnostics), registry) is { } e) events.Add(e);

        var roles = new Dictionary<SoundRole, string>();
        foreach (TomlSection section in document.Sections.Where(s => s.Name == RolesTableName && !s.IsArrayItem))
            ReadRoles(new SectionReader(section, FileName, diagnostics), section, roles);

        bool failed = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        return new SoundReadResult(failed ? null : new SoundManifest(banks, events, mute ?? true, automatic ?? true, roles, NamesOf(packageDirectory)), diagnostics, false);
    }

    static SoundNames NamesOf(string packageDirectory) => SoundNames.FromFolder(Path.Combine(packageDirectory, BankFolder));

    // [papeis]: cada chave é um papel da convenção (motor, partida, porta_abrir...) e o valor, o caminho do evento.
    static void ReadRoles(SectionReader reader, TomlSection section, Dictionary<SoundRole, string> roles)
    {
        foreach (TomlEntry entry in section.Entries)
        {
            string? path = reader.String(entry.Key, required: false);
            if (SoundConventions.RoleOf(entry.Key) is not { } role)
            {
                reader.ReportAt(entry.Key, DiagnosticCodes.UnknownKey, $"\"{entry.Key}\" não é um papel de som (motor, partida, desligar, retarder, porta_abrir, porta_fechar...).");
                continue;
            }

            if (path is null) continue;
            if (!path.StartsWith("event:/", StringComparison.Ordinal))
                reader.ReportAt(entry.Key, DiagnosticCodes.InvalidValue, $"\"{entry.Key}\" precisa do caminho do evento, começando com \"event:/\".");
            else
                roles[role] = path;
        }
    }

    static void CheckBanks(SectionReader reader, IReadOnlyList<string> banks, string packageDirectory)
    {
        foreach (string bank in banks)
        {
            if (!bank.EndsWith(".bank", StringComparison.OrdinalIgnoreCase))
                reader.ReportAt("bancos", DiagnosticCodes.InvalidValue, $"\"{bank}\" não é um .bank do FMOD Studio.");
            else if (!PackageManifestReader.IsInsideDirectory(bank, packageDirectory))
                reader.ReportAt("bancos", DiagnosticCodes.UnsafePath, $"\"{bank}\" precisa ser relativo e ficar dentro da pasta do pacote.");
            else if (new FileInfo(Path.Combine(packageDirectory, bank)) is not { Exists: true } info)
                reader.ReportAt("bancos", DiagnosticCodes.FileNotFound, $"O banco \"{bank}\" não existe na pasta do pacote.");
            else if (info.Length > MaxBankBytes)
                reader.ReportAt("bancos", DiagnosticCodes.InvalidValue, $"O banco \"{bank}\" passa de {MaxBankBytes / 1024 / 1024} MB.");
        }
    }

    static SoundEventSection? ReadEvent(SectionReader reader, StateRegistry registry)
    {
        string? path = reader.String("nome", required: true);
        string? whileText = reader.String("quando", required: false);
        string? trigger = reader.String("disparo", required: false);
        IReadOnlyList<string>? parameters = reader.StringList("parametros", required: false, minCount: 0, maxCount: 32) ?? Array.Empty<string>();
        string? node = reader.String("no", required: false);
        double? inside = reader.Number("volume_interno", required: false, 0, 2, 1);
        double? outside = reader.Number("volume_externo", required: false, 0, 2, 1);
        reader.ReportUnknownKeys();
        if (path is null || parameters is null || inside is null || outside is null) return null;

        bool valid = true;
        if (!path.StartsWith("event:/", StringComparison.Ordinal))
        {
            reader.ReportAt("nome", DiagnosticCodes.InvalidValue, "O nome do evento começa com \"event:/\" (copie do FMOD Studio).");
            valid = false;
        }

        if ((whileText is null) == (trigger is null))
        {
            reader.ReportAtSection(DiagnosticCodes.InvalidValue, "O evento precisa de \"quando\" (contínuo) ou de \"disparo\" (uma vez), não dos dois.");
            valid = false;
        }

        if (whileText is not null) valid &= CheckExpression(reader, registry, "quando", whileText);
        if (trigger is not null) valid &= CheckExpression(reader, registry, "disparo", trigger);
        var parsed = new List<SoundParameter>();
        foreach (string item in parameters)
        {
            int equals = item.IndexOf('=');
            string name = equals > 0 ? item[..equals].Trim() : "";
            if (name.Length == 0)
            {
                reader.ReportAt("parametros", DiagnosticCodes.InvalidValue, $"\"{item}\" precisa ser \"NOME = expressão\".");
                valid = false;
                continue;
            }

            string expression = item[(equals + 1)..].Trim();
            valid &= CheckExpression(reader, registry, "parametros", expression);
            parsed.Add(new SoundParameter(name, expression));
        }

        return valid ? new SoundEventSection(path, whileText, trigger, parsed, node, inside.Value, outside.Value) : null;
    }

    static bool CheckExpression(SectionReader reader, StateRegistry registry, string key, string text)
    {
        if (Expression.Compile(text, registry, out ExpressionError? error) is not null) return true;
        reader.ReportAt(key, DiagnosticCodes.InvalidValue, $"Expressão inválida \"{text}\" na coluna {error!.Column}: {error.Message}");
        return false;
    }
}

/// <summary>O que fazer com um evento depois de um passo.</summary>
/// <param name="Start">Começar a tocar (contínuo).</param>
/// <param name="Stop">Parar (contínuo).</param>
/// <param name="Fire">Tocar uma vez (disparo).</param>
public readonly record struct SoundCommand(bool Start, bool Stop, bool Fire);

/// <summary>Liga um evento do <c>som.toml</c> ao estado: diz quando tocar, parar ou disparar e os valores dos parâmetros.</summary>
public sealed class SoundEventLogic
{
    readonly StateRegistry _registry;
    readonly Expression? _while;
    readonly Expression? _trigger;
    readonly Expression[] _parameters;
    readonly double[] _values;
    bool _playing;
    bool? _lastTrigger;

    /// <summary>Liga o evento ao estado do ônibus.</summary>
    /// <exception cref="ArgumentException">Expressão inválida (o leitor já recusa).</exception>
    public SoundEventLogic(SoundEventSection section, StateRegistry registry)
    {
        Section = section;
        _registry = registry;
        _while = section.While is null ? null : Compile(section.While);
        _trigger = section.Trigger is null ? null : Compile(section.Trigger);
        _parameters = section.Parameters.Select(p => Compile(p.Value)).ToArray();
        _values = new double[_parameters.Length];
    }

    /// <summary>A seção do <c>som.toml</c>.</summary>
    public SoundEventSection Section { get; }

    /// <summary>Valores dos parâmetros calculados no último <see cref="Update"/>, na ordem da seção.</summary>
    public IReadOnlyList<double> ParameterValues => _values;

    /// <summary>Avalia o estado. O disparo não toca ao entrar no ônibus com a expressão já verdadeira.</summary>
    public SoundCommand Update()
    {
        for (int i = 0; i < _parameters.Length; i++)
        {
            double value = _parameters[i].Evaluate(_registry.Values);
            if (double.IsFinite(value)) _values[i] = value;
        }

        if (_while is not null)
        {
            bool on = _while.IsTrue(_registry.Values);
            if (on == _playing) return default;
            _playing = on;
            return new SoundCommand(on, !on, false);
        }

        bool now = _trigger!.IsTrue(_registry.Values);
        bool fire = _lastTrigger == false && now;
        _lastTrigger = now;
        return new SoundCommand(false, false, fire);
    }

    Expression Compile(string text) =>
        Expression.Compile(text, _registry, out _) ?? throw new ArgumentException($"Invalid expression \"{text}\".");
}
