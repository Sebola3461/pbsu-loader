using System.Collections.Generic;

namespace PBSLoaderCommonExtra.Core.Toml;

/// <summary>Tipo de um valor TOML que o Extra aceita.</summary>
public enum TomlValueKind
{
    /// <summary>Texto.</summary>
    String,

    /// <summary>Inteiro.</summary>
    Integer,

    /// <summary>Número com casas decimais.</summary>
    Float,

    /// <summary>Verdadeiro ou falso.</summary>
    Boolean,

    /// <summary>Lista entre colchetes.</summary>
    Array,

    /// <summary>Qualquer outro tipo (data, tabela em linha): o Extra não usa.</summary>
    Other,
}

/// <summary>Um valor com a posição de onde veio no arquivo.</summary>
/// <param name="Key">Nome da chave; vazio para itens de lista.</param>
/// <param name="Kind">Tipo do valor.</param>
/// <param name="Value">string, long, double, bool ou <see cref="IReadOnlyList{TomlEntry}"/> (lista).</param>
/// <param name="Line">Linha, a partir de 1.</param>
/// <param name="Column">Coluna, a partir de 1.</param>
public sealed record TomlEntry(string Key, TomlValueKind Kind, object? Value, int Line, int Column);

/// <summary>Uma tabela (<c>[nome]</c>), um item de lista de tabelas (<c>[[nome]]</c>) ou a raiz do arquivo.</summary>
/// <param name="Name">Nome da tabela; vazio na raiz.</param>
/// <param name="IsArrayItem">Veio de <c>[[nome]]</c>.</param>
/// <param name="Line">Linha do cabeçalho (1 na raiz).</param>
/// <param name="Column">Coluna do cabeçalho.</param>
/// <param name="Entries">Chaves na ordem do arquivo.</param>
public sealed record TomlSection(string Name, bool IsArrayItem, int Line, int Column, IReadOnlyList<TomlEntry> Entries);

/// <summary>Arquivo TOML lido, com posições, sem interpretar o significado das chaves.</summary>
/// <param name="Root">Chaves antes da primeira tabela.</param>
/// <param name="Sections">Tabelas e itens de lista de tabelas, na ordem do arquivo.</param>
public sealed record TomlDocument(TomlSection Root, IReadOnlyList<TomlSection> Sections);
