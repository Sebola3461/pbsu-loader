using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MelonLoader;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonInterface;
using PBSLoaderCommonUtils.Entrada;

namespace PBSLoaderCommonExtra.State;

/// <summary>
/// Painel com os valores do ônibus Extra ao vivo. Só lê, a menos que a preferência de desenvolvedor esteja ligada:
/// aí clicar num estado que não vem do jogo inverte o valor dele, para testar travas e binds sem montar o botão.
/// </summary>
internal sealed class StateInspector
{
    readonly ExtraBusState _state;
    readonly MelonPreferences_Entry<bool> _editable;
    StateRegistry? _listedFrom;
    IReadOnlyList<Row> _rows = Array.Empty<Row>();

    readonly record struct Row(StateRegistry Registry, int Index);

    public StateInspector(string modName, ExtraBusState state)
    {
        _state = state;
        MelonPreferences_Category category = MelonPreferences.CreateCategory(modName, "Fase Extra");
        _editable = category.CreateEntry("InspetorEditavel", false, "Inspetor editável",
            "Desenvolvimento: permite inverter estados do ônibus pelo inspetor. O valor invertido é salvo.");

        Painel panel = Paineis.Criar(modName, "Estado", "Extra: estado do ônibus")
            .Texto(Header)
            .Lista(Rows, Name, Toggle, detalhe: Detail, altura: 520f, vazio: "Nenhum ônibus Extra em uso", compacta: true);

        // O atalho que o Paineis.Criar registra usa a chave "Painel.<id>", e o Tomlet do MelonLoader trata o ponto
        // como tabela aninhada e falha ao gravar o MelonPreferences.cfg; aqui a chave não tem ponto.
        Atalhos.Registrar(modName, "PainelEstado", "Painel: estado do ônibus", "Ctrl+Alt+E", panel.Alternar,
            "Abre e fecha o inspetor de estado do ônibus Extra");
    }

    string Header() => _state.BusId switch
    {
        null => "O ônibus atual não é Extra.",
        { } id when _editable.Value => $"{id} · clique num estado do pacote ou do Extra para inverter",
        { } id => id,
    };

    IReadOnlyList<Row> Rows()
    {
        StateRegistry? registry = _state.Session?.Registry;
        if (registry is null) return Array.Empty<Row>();
        if (!ReferenceEquals(registry, _listedFrom))
        {
            _listedFrom = registry;
            _rows = Enumerable.Range(0, registry.Definitions.Count).Select(index => new Row(registry, index)).ToArray();
        }

        return _rows;
    }

    static string Name(Row row) => row.Registry.Definitions[row.Index].Name;

    static string Detail(Row row)
    {
        ValueDefinition definition = row.Registry.Definitions[row.Index];
        string value = definition.Kind == ValueKind.Flag
            ? (row.Registry.GetFlag(row.Index) ? "sim" : "não")
            : row.Registry.Get(row.Index).ToString("0.###", CultureInfo.InvariantCulture) + (definition.Unit.Length > 0 ? " " + definition.Unit : "");
        string origin = definition.Origin switch { ValueOrigin.Game => "jogo", ValueOrigin.Extra => "extra", _ => "pacote" };
        return definition.Persist ? $"{value} · {origin} · salvo" : $"{value} · {origin}";
    }

    void Toggle(Row row)
    {
        if (!_editable.Value || !ReferenceEquals(row.Registry, _state.Session?.Registry)) return;
        ValueDefinition definition = row.Registry.Definitions[row.Index];
        if (definition.Kind != ValueKind.Flag || definition.Origin == ValueOrigin.Game) return;
        row.Registry.SetFlag(row.Index, !row.Registry.GetFlag(row.Index));
    }
}
