using UnityEngine;

namespace Extra.Runtime
{
    /// <summary>Modo de validação dos shaders do Extra (DESENHO 7.9): a global _ExtraDebugView do contrato-materiais.</summary>
    internal static class DebugView
    {
        static readonly string[] Names = { "normal", "albedo", "rugosidade", "metal", "normal do mapa", "fora da faixa" };
        static readonly int Property = Shader.PropertyToID("_ExtraDebugView");

        internal static int Current { get; private set; }

        internal static string Set(int mode)
        {
            Current = mode < 0 || mode >= Names.Length ? 0 : mode;
            Shader.SetGlobalFloat(Property, Current);
            return $"ok vista {Current} ({Names[Current]})";
        }

        internal static void Next()
        {
            var msg = Set((Current + 1) % Names.Length);
            PBSLoaderCommonUtils.Interface.Avisos.Notificar(ExtraMod.Name, "vista", PBSLoaderCommonUtils.Interface.Gravidade.Info,
                "Extra: vista de validação", msg.Substring(3), 3f);
        }
    }
}
