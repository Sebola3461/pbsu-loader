using System;
using System.Collections.Generic;
using UnityEngine;

namespace PBSLoaderCommonInterface
{
    /// <summary>Alguém no mapa de tela inteira. A posição é a do mundo do jogo e a direção é o giro em Y, em graus.</summary>
    public readonly record struct TripMapMarker(int Id, string Name, Color Color, Vector3 WorldPosition, float HeadingDegrees);

    /// <summary>Mapa de tela inteira da viagem, para outros mods abrirem e porem marcadores.</summary>
    public static class TripMap
    {
        static readonly Dictionary<string, Action<ICollection<TripMapMarker>>> _sources = new();

        internal static IReadOnlyDictionary<string, Action<ICollection<TripMapMarker>>> Sources => _sources;

        public static bool IsOpen => MapScreen.MapScreen.IsOpen;

        /// <summary>Não faz nada fora da partida ou com outra tela aberta.</summary>
        public static void Open() => MapScreen.MapScreen.Open();

        /// <summary><paramref name="collect"/> roda a cada quadro na thread principal, só com o mapa aberto. Um registro por dono.</summary>
        public static void RegisterMarkers(string owner, Action<ICollection<TripMapMarker>> collect) => _sources[owner] = collect;

        public static void RemoveMarkers(string owner) => _sources.Remove(owner);
    }
}
