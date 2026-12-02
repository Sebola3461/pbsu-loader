namespace PBSLoaderCommonExtra.Core.Diagnostics;

/// <summary>Gravidade de um diagnóstico do pacote.</summary>
public enum DiagnosticSeverity
{
    /// <summary>O pacote não pode ser usado.</summary>
    Error,

    /// <summary>O pacote funciona, mas algo merece atenção.</summary>
    Warning,
}

/// <summary>
/// Um problema encontrado num arquivo do pacote. A mensagem é para o criador do mod (em português); o código é estável
/// e serve para documentação e testes.
/// </summary>
/// <param name="Code">Código estável, por exemplo <c>EXTRA004</c>.</param>
/// <param name="Severity">Gravidade.</param>
/// <param name="File">Arquivo relativo à pasta do pacote.</param>
/// <param name="Line">Linha, a partir de 1; 0 quando não se aplica.</param>
/// <param name="Column">Coluna, a partir de 1; 0 quando não se aplica.</param>
/// <param name="Message">Mensagem para o criador.</param>
/// <param name="Suggestion">Sugestão de correção, quando houver.</param>
public sealed record PackageDiagnostic(
    string Code,
    DiagnosticSeverity Severity,
    string File,
    int Line,
    int Column,
    string Message,
    string? Suggestion = null)
{
    /// <summary>Texto de uma linha no formato <c>arquivo(linha,coluna): erro CODIGO: mensagem</c>.</summary>
    public override string ToString()
    {
        string where = Line > 0 ? $"{File}({Line},{Column})" : File;
        string kind = Severity == DiagnosticSeverity.Error ? "erro" : "aviso";
        string hint = Suggestion is null ? "" : $" {Suggestion}";
        return $"{where}: {kind} {Code}: {Message}{hint}";
    }
}

/// <summary>Códigos dos diagnósticos do pacote.</summary>
public static class DiagnosticCodes
{
    /// <summary>Arquivo obrigatório ausente.</summary>
    public const string FileNotFound = "EXTRA001";

    /// <summary>Arquivo maior que o limite.</summary>
    public const string FileTooLarge = "EXTRA002";

    /// <summary>Erro de sintaxe TOML.</summary>
    public const string TomlSyntax = "EXTRA003";

    /// <summary>Chave ou seção desconhecida.</summary>
    public const string UnknownKey = "EXTRA004";

    /// <summary>Campo ou seção obrigatória ausente.</summary>
    public const string MissingRequired = "EXTRA005";

    /// <summary>Valor do tipo errado.</summary>
    public const string WrongType = "EXTRA006";

    /// <summary>Valor fora da faixa ou do formato aceito.</summary>
    public const string InvalidValue = "EXTRA007";

    /// <summary>Versão do formato não suportada.</summary>
    public const string UnsupportedFormat = "EXTRA008";

    /// <summary>Caminho que sai da pasta do pacote ou é absoluto.</summary>
    public const string UnsafePath = "EXTRA009";

    /// <summary>O mesmo nó do modelo usado para duas coisas.</summary>
    public const string DuplicateNode = "EXTRA010";

    /// <summary>Recurso que esta versão do Extra ainda não suporta.</summary>
    public const string NotSupported = "EXTRA011";

    /// <summary>Chave ou seção repetida.</summary>
    public const string DuplicateKey = "EXTRA012";

    /// <summary>Listas ou tabelas aninhadas fundo demais.</summary>
    public const string NestingTooDeep = "EXTRA013";

    /// <summary>GLB inválido ou com recurso que o jogo não lê.</summary>
    public const string InvalidModel = "EXTRA014";

    /// <summary>Nó citado no pacote.toml que não existe no GLB.</summary>
    public const string NodeNotFound = "EXTRA015";

    /// <summary>Mais de um nó com o mesmo nome no GLB.</summary>
    public const string AmbiguousNode = "EXTRA016";

    /// <summary>Não foi possível gravar a casca na pasta do jogo.</summary>
    public const string WriteFailed = "EXTRA017";

    /// <summary>Dois pacotes com o mesmo id.</summary>
    public const string DuplicateId = "EXTRA018";
}
