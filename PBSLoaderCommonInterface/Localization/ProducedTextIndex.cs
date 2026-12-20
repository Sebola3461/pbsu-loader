using System;
using System.Collections.Concurrent;

namespace PBSLoaderCommonInterface.Localization
{
    // Lembra de qual chave saiu cada texto já entregue. Telas montadas uma vez só (as do Multiplayer nascem antes
    // da janela de idioma) guardam o texto pronto; ao redesenhar, ele volta à chave e sai no idioma atual.
    internal sealed class ProducedTextIndex
    {
        readonly ConcurrentDictionary<string, string> _keyByText = new(StringComparer.Ordinal);

        // Se dois textos iguais vierem de chaves diferentes, fica a primeira: o pior caso é um rótulo com a
        // tradução da outra chave, nunca um texto sumido.
        internal void Remember(string text, string key)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(key)) return;
            _keyByText.TryAdd(text, key);
        }

        internal bool TryGetKey(string text, out string key)
        {
            key = null;
            return !string.IsNullOrEmpty(text) && _keyByText.TryGetValue(text, out key);
        }
    }
}
