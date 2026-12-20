using System;
using UnityEngine;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>Só a thread principal mexe nela.</summary>
    internal sealed class PreviewImage : IDisposable
    {
        internal Texture2D? Texture { get; private set; }

        internal string Note { get; private set; } = UiText.Get("mp.preview.loading");

        internal void Load(byte[]? bytes)
        {
            if (bytes == null)
            {
                Note = UiText.Get("mp.preview.none");
                return;
            }
            if (!PBSLoaderCommonMultiplayer.Protocol.Content.VehiclePreview.HasAcceptableSize(bytes))
            {
                Note = UiText.Get("mp.preview.not_accepted");
                return;
            }
            var texture = new Texture2D(2, 2) { hideFlags = HideFlags.DontUnloadUnusedAsset };
            if (!ImageConversion.LoadImage(texture, bytes))
            {
                UnityEngine.Object.Destroy(texture);
                Note = UiText.Get("mp.preview.invalid");
                return;
            }
            Texture = texture;
            Note = "";
        }

        const long RetryAfterMs = 10_000;
        long? _failedAtMs;

        internal void Failed(string message, long nowMs)
        {
            Note = UiText.Get("mp.preview.failed_prefix") + message;
            _failedAtMs = nowMs;
        }

        /// <summary>A prévia fere as regras de conteúdo; ela só muda com um manifesto novo, que tem outra chave, então não há nova tentativa.</summary>
        internal void Rejected()
        {
            Note = UiText.Get("mp.preview.not_accepted");
            _failedAtMs = null;
        }

        /// <summary>Uma falha de rede pode passar; a tela pede a prévia a cada quadro, então a nova tentativa espera.</summary>
        internal bool CanRetry(long nowMs) => _failedAtMs is long failed && nowMs - failed >= RetryAfterMs;

        public void Dispose()
        {
            if (Texture != null) UnityEngine.Object.Destroy(Texture);
            Texture = null;
        }
    }
}
