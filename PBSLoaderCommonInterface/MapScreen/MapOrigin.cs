using UnityEngine;

namespace PBSLoaderCommonInterface.MapScreen
{
    /// <summary>
    /// Origem do mapa no mundo. O jogo desloca todos os objetos-raiz quando a câmera se afasta do zero
    /// (<c>FloatingOriginMove.MoveSaPorra</c>); um objeto vazio criado na origem anda junto e diz o quanto. O Multiplayer
    /// usa a mesma técnica (<c>MapAnchor</c>).
    /// </summary>
    internal sealed class MapOrigin
    {
        GameObject _anchor;

        /// <summary>Precisa rodar a cada quadro desde a troca de cena, para a âncora existir antes do primeiro deslocamento.</summary>
        internal void Ensure()
        {
            if (_anchor != null && !_anchor.WasCollected) return;
            _anchor = new GameObject("PBSLoaderCommonInterface.OrigemDoMapa");
            _anchor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        }

        internal Vector3 Offset => _anchor != null && !_anchor.WasCollected ? _anchor.transform.position : Vector3.zero;
    }
}
