using System;
using MelonLoader;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Validation;
using PBSLoaderCommonUtils.Linhas;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Informa ao servidor dedicado a linha escolhida na tela de linhas do jogo, na entrada e a cada troca. Só manda com
    /// <see cref="SessionFeatures.HasRoutes"/>: a sala P2P e o servidor antigo não anunciam o recurso.
    /// </summary>
    internal sealed class RoutePublisher
    {
        const float CheckIntervalSeconds = 2f;

        readonly ServerConnection _connection;
        float _nextCheckAt;

        internal RoutePublisher(ServerConnection connection) => _connection = connection;

        internal bool Supported { get; set; }

        /// <summary>Última linha enviada, ou null antes do primeiro envio.</summary>
        internal string? Sent { get; private set; }

        internal void Tick(float timeSeconds)
        {
            if (!Supported || timeSeconds < _nextCheckAt) return;
            _nextCheckAt = timeSeconds + CheckIntervalSeconds;
            string? route;
            try { route = TextRules.NormalizeRoute(Linha.Nome); }
            catch (Exception e)
            {
                MelonLogger.Warning($"[Multiplayer] linha não lida: {e.Message}");
                return;
            }
            if (route == null || string.Equals(route, Sent, StringComparison.Ordinal)) return;
            Sent = route;
            _connection.Send(new SetRoute(route).Encode(), reliable: true);
            MelonLogger.Msg($"[Multiplayer] linha informada ao servidor: \"{route}\"");
        }
    }
}
