using System;
using System.Linq;
using MoonSharp.Interpreter;
using PBSLoaderCommonExtra.Core.State;

namespace PBSLoaderCommonExtra.Core.Screens;

/// <summary>Dados da linha, paradas e passageiros lidos do jogo para as telas Lua (letreiro LED, TV de paradas).</summary>
/// <param name="Name">Nome completo da linha escolhida (ex.: "100 CIRCULAR CENTRO").</param>
/// <param name="CurrentStop">Nome do ponto em que o ônibus está parado agora, ou vazio.</param>
/// <param name="NextStop">Nome do próximo ponto à frente, ou vazio.</param>
/// <param name="NextStopDistanceM">Distância em metros até o próximo ponto, ou -1.</param>
/// <param name="Passengers">Quantidade de passageiros a bordo.</param>
/// <param name="DestinationIndex">Índice do letreiro no teclado do jogo, ou -1.</param>
public readonly record struct RouteSnapshot(
    string Name,
    string CurrentStop,
    string NextStop,
    double NextStopDistanceM,
    int Passengers,
    int DestinationIndex)
{
    /// <summary>Sem dados de linha.</summary>
    public static RouteSnapshot Empty => new("", "", "", -1, 0, -1);

    /// <summary>Primeiro termo da linha quando parece código/número (ex.: "875P-10" em "875P-10 METRO BARRA FUNDA"), ou vazio.</summary>
    public string Code
    {
        get
        {
            string trimmed = (Name ?? "").Trim();
            int sep = trimmed.IndexOfAny(new[] { ' ', '\t', '/' });
            if (sep <= 0) return "";
            string first = trimmed[..sep].Trim();
            return first.Any(char.IsDigit) ? first : "";
        }
    }

    /// <summary>Destino sem o código inicial (ou o nome completo quando não há código).</summary>
    public string Destination
    {
        get
        {
            string trimmed = (Name ?? "").Trim();
            string code = Code;
            if (code.Length == 0) return trimmed;
            return trimmed[code.Length..].TrimStart(' ', '-', '/', '–');
        }
    }
}

/// <summary>
/// Script Lua de uma tela do painel, em sandbox: só a API <c>tela</c>, <c>estado</c> e <c>linha</c>, sem arquivo,
/// rede ou processo. Cada chamada roda como corrotina com limite de instruções; erro ou estouro param o script e a
/// mensagem vai para a tela.
/// </summary>
public sealed class ScreenScript
{
    /// <summary>Instruções Lua por chamada antes de o script ser parado (laço infinito não trava o jogo).</summary>
    public const long InstructionLimit = 500_000;

    /// <summary>Maior texto que <c>string.rep</c> pode criar.</summary>
    public const int MaxRepeatLength = 64 * 1024;

    static readonly Rgba ErrorBackground = new(70, 0, 0);
    static readonly Rgba ErrorText = new(255, 220, 200);

    readonly Script _script;
    readonly ScreenCanvas _canvas;
    readonly StateRegistry _registry;
    readonly Func<RouteSnapshot> _routeReader;
    readonly string _chunk;

    /// <summary>Prepara o script; nada roda até <see cref="Start"/>.</summary>
    public ScreenScript(string chunkName, string code, ScreenCanvas canvas, StateRegistry registry, Func<RouteSnapshot>? routeReader = null)
    {
        _chunk = chunkName;
        _canvas = canvas;
        _registry = registry;
        _routeReader = routeReader ?? (() => RouteSnapshot.Empty);
        _script = new Script(CoreModules.Preset_SoftSandbox);
        _script.Options.DebugPrint = _ => { };
        _script.Globals["tela"] = ScreenTable();
        _script.Globals["estado"] = StateTable();
        _script.Globals["linha"] = RouteTable();
        // O limite de instruções não pega uma alocação enorme numa só chamada: string.rep("x", 1e9) derrubaria o jogo.
        _script.Globals.Get("string").Table["rep"] = Callback(a =>
        {
            string text = a.AsType(0, "rep", DataType.String).String;
            double count = a.AsType(1, "rep", DataType.Number).Number;
            string separator = a.Count > 2 && !a[2].IsNil() ? a.AsType(2, "rep", DataType.String).String : "";
            if (!(count >= 1)) return DynValue.NewString("");
            double length = text.Length * count + separator.Length * (count - 1);
            if (length > MaxRepeatLength) throw new ScriptRuntimeException($"string.rep passaria de {MaxRepeatLength} caracteres");
            return DynValue.NewString(string.Join(separator, Enumerable.Repeat(text, (int)count)));
        });
        Code = code;
    }

    string Code { get; }

    /// <summary>Mensagem do erro que parou o script, ou null.</summary>
    public string? Error { get; private set; }

    /// <summary>Confere a sintaxe; devolve a mensagem com a linha, ou null.</summary>
    public static string? CheckSyntax(string chunkName, string code)
    {
        try
        {
            new Script(CoreModules.Preset_SoftSandbox).LoadString(code, null, chunkName);
            return null;
        }
        catch (InterpreterException e)
        {
            return e.DecoratedMessage ?? e.Message;
        }
    }

    /// <summary>Roda o corpo do script (declara as funções). Devolve false se deu erro.</summary>
    public bool Start()
    {
        try
        {
            return Run(_script.LoadString(Code, null, _chunk));
        }
        catch (InterpreterException e)
        {
            return Fail(e.DecoratedMessage ?? e.Message);
        }
    }

    /// <summary>Chama <c>desenhar()</c>, se o script a declarou e não parou.</summary>
    public void Draw() => Call("desenhar");

    /// <summary>Chama <c>ao_evento(nome)</c>, se o script a declarou e não parou.</summary>
    public void Event(string name) => Call("ao_evento", DynValue.NewString(name));

    void Call(string function, params DynValue[] args)
    {
        if (Error is not null) return;
        DynValue target = _script.Globals.Get(function);
        if (target.Type != DataType.Function) return;
        Run(target, args);
    }

    bool Run(DynValue function, params DynValue[] args)
    {
        try
        {
            DynValue coroutine = _script.CreateCoroutine(function);
            coroutine.Coroutine.AutoYieldCounter = InstructionLimit;
            coroutine.Coroutine.Resume(args);
            if (coroutine.Coroutine.State == CoroutineState.ForceSuspended)
                return Fail($"{_chunk}: passou de {InstructionLimit} instruções numa chamada (laço sem fim?)");
            return true;
        }
        catch (InterpreterException e)
        {
            return Fail(e.DecoratedMessage ?? e.Message);
        }
    }

    bool Fail(string message)
    {
        Error = message;
        _canvas.Clear(ErrorBackground);
        int columns = Math.Max(1, (_canvas.Width - 4) / (ScreenCanvas.GlyphWidth + 1));
        var text = new System.Text.StringBuilder("ERRO NO SCRIPT\n");
        for (int i = 0; i < message.Length; i += columns) text.Append(message, i, Math.Min(columns, message.Length - i)).Append('\n');
        _canvas.Text(2, 2, text.ToString(), 1, ErrorText);
        return false;
    }

    Table ScreenTable()
    {
        var table = new Table(_script);
        table["largura"] = _canvas.Width;
        table["altura"] = _canvas.Height;
        table["limpar"] = Callback(a => { _canvas.Clear(Color(a, 0)); return DynValue.Nil; });
        table["retangulo"] = Callback(a =>
        {
            _canvas.FillRect(Int(a, 0), Int(a, 1), Int(a, 2), Int(a, 3), Color(a, 4));
            return DynValue.Nil;
        });
        table["texto"] = Callback(a =>
        {
            string text = a.AsStringUsingMeta(null, 2, "texto");
            int scale = a.Count > 3 && !a[3].IsNil() ? Int(a, 3) : 1;
            return DynValue.NewNumber(_canvas.Text(Int(a, 0), Int(a, 1), text, scale, Color(a, 4)));
        });
        table["medir"] = Callback(a =>
            DynValue.NewNumber(ScreenCanvas.MeasureText(a.AsType(0, "medir", DataType.String).String, a.Count > 1 && !a[1].IsNil() ? Int(a, 1) : 1)));
        table["barra"] = Callback(a =>
        {
            _canvas.Bar(Int(a, 0), Int(a, 1), Int(a, 2), Int(a, 3), a.AsType(4, "barra", DataType.Number).Number, Color(a, 5), Color(a, 6));
            return DynValue.Nil;
        });
        return table;
    }

    Table StateTable()
    {
        var table = new Table(_script);
        table["ler"] = Callback(a =>
        {
            int index = Index(a);
            double value = _registry.Get(index);
            return _registry.Definitions[index].Kind == ValueKind.Flag ? DynValue.NewBoolean(value != 0) : DynValue.NewNumber(value);
        });
        table["mudar"] = Callback(a =>
        {
            int index = Index(a);
            ValueDefinition definition = _registry.Definitions[index];
            if (definition.Origin != ValueOrigin.Package)
                throw new ScriptRuntimeException($"\"{definition.Name}\" não é do pacote; o script só muda [[estado]] e [[parametro]]");
            DynValue value = a[1];
            _registry.Set(index, value.Type == DataType.Boolean ? (value.Boolean ? 1 : 0) : a.AsType(1, "mudar", DataType.Number).Number);
            return DynValue.Nil;
        });
        return table;
    }

    Table RouteTable()
    {
        var table = new Table(_script);
        table["nome"] = Callback(_ => DynValue.NewString(_routeReader().Name ?? ""));
        table["codigo"] = Callback(_ => DynValue.NewString(_routeReader().Code));
        table["destino"] = Callback(_ => DynValue.NewString(_routeReader().Destination));
        table["parada_atual"] = Callback(_ => DynValue.NewString(_routeReader().CurrentStop ?? ""));
        table["proxima_parada"] = Callback(_ => DynValue.NewString(_routeReader().NextStop ?? ""));
        table["distancia_proxima_m"] = Callback(_ => DynValue.NewNumber(_routeReader().NextStopDistanceM));
        table["passageiros"] = Callback(_ => DynValue.NewNumber(_routeReader().Passengers));
        table["letreiro"] = Callback(_ => DynValue.NewNumber(_routeReader().DestinationIndex));
        return table;
    }

    int Index(CallbackArguments a)
    {
        string name = a.AsType(0, "estado", DataType.String).String;
        int index = _registry.IndexOf(name);
        return index >= 0 ? index : throw new ScriptRuntimeException($"estado desconhecido: \"{name}\"");
    }

    static DynValue Callback(Func<CallbackArguments, DynValue> body) => DynValue.NewCallback((_, args) => body(args));

    static int Int(CallbackArguments a, int index)
    {
        double value = a.AsType(index, "tela", DataType.Number).Number;
        return double.IsFinite(value) ? (int)Math.Clamp(Math.Round(value), -100_000, 100_000) : 0;
    }

    static Rgba Color(CallbackArguments a, int index)
    {
        string text = a.AsType(index, "cor", DataType.String).String;
        return Rgba.Parse(text) ?? throw new ScriptRuntimeException($"cor inválida: \"{text}\" (use \"#RRGGBB\")");
    }
}
