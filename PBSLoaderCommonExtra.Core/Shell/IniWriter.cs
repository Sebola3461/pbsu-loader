using System.Globalization;
using System.Numerics;
using System.Text;

namespace PBSLoaderCommonExtra.Core.Shell;

/// <summary>Monta texto no formato <c>.ini</c> dos mods do jogo: seções, chaves e números com ponto decimal.</summary>
internal sealed class IniWriter
{
    readonly StringBuilder _text = new();

    public IniWriter Section(string name)
    {
        if (_text.Length > 0) _text.Append("\r\n");
        _text.Append('[').Append(name).Append("]\r\n");
        return this;
    }

    public IniWriter Key(string key, string value)
    {
        _text.Append(key).Append('=').Append(value).Append("\r\n");
        return this;
    }

    public IniWriter Key(string key, double value) => Key(key, Number(value));

    public IniWriter Position(Vector3 position) =>
        Key("posX", position.X).Key("posY", position.Y).Key("posZ", position.Z);

    public static string Number(double value)
    {
        string text = value.ToString("0.#####", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    public override string ToString() => _text.ToString();
}
