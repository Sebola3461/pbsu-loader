using System;
using System.Collections.Generic;
using System.IO;
using MelonLoader;
using MelonLoader.Utils;
using PBSLoaderCommonInterface.MapView;
using UnityEngine;

namespace PBSLoaderCommonInterface.MapScreen
{
    /// <summary>
    /// Mapa da viagem atual: começa a ser preparado com o carregamento do jogo, sobe à placa de vídeo um quadrado por
    /// quadro e é descartado na volta ao menu.
    /// </summary>
    internal static class MapSession
    {
        const float NameCheckSeconds = 0.5f;
        const string DescriptorSuffix = ".map.txt";

        static readonly MapOrigin _origin = new();
        static readonly List<Texture2D> _textures = new();
        static MapImageJob _job;
        static float _nextNameCheck;

        internal static MapImageState State => _job?.State ?? MapImageState.Unavailable;

        internal static string MapName => _job?.MapName ?? "";

        internal static MapTileSet Tiles => _job?.Tiles;

        /// <summary>Texturas já enviadas, na ordem de <see cref="MapTileSet.Tiles"/>.</summary>
        internal static IReadOnlyList<Texture2D> Textures => _textures;

        internal static Vector3 OriginOffset => _origin.Offset;

        internal static Vector3 ToMap(Vector3 world) => world - _origin.Offset;

        internal static void Update()
        {
            if (Sdk.Fase is Fase.Menu or Fase.Selecao)
            {
                Release();
                return;
            }
            _origin.Ensure();
            FollowChosenMap();
            UploadNextTile();
        }

        static void FollowChosenMap()
        {
            if (Time.unscaledTime < _nextNameCheck) return;
            _nextNameCheck = Time.unscaledTime + NameCheckSeconds;
            string name = Sessao.Mapa, folder = Caminhos.ModsDeMapas;
            if (name.EndsWith(DescriptorSuffix, StringComparison.OrdinalIgnoreCase)) name = name[..^DescriptorSuffix.Length];
            // Logo no começo da carga o jogo ainda pode informar o mapa da viagem anterior.
            if (name.Length == 0 || folder.Length == 0 || name == _job?.MapName) return;
            Release();
            var cache = new MapImageCache(Path.Combine(MelonEnvironment.UserDataDirectory, "PBSLoaderCommonInterface", "mapas"));
            _job = new MapImageJob(folder, name, cache, line => MelonLogger.Msg("[MapaTelaCheia] " + line));
        }

        static void UploadNextTile()
        {
            MapTileSet tiles = Tiles;
            if (tiles == null || _textures.Count >= tiles.Tiles.Count) return;
            _textures.Add(Upload(tiles.Tiles[_textures.Count]));
        }

        static unsafe Texture2D Upload(MapTile tile)
        {
            var texture = new Texture2D(MapTileSet.TileSide, MapTileSet.TileSide, TextureFormat.DXT1, true)
            {
                name = $"PBSLoaderCommonInterface_Mapa_{tile.Column}_{tile.Row}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                hideFlags = HideFlags.DontUnloadUnusedAsset,
            };
            fixed (byte* chain = tile.Chain) texture.LoadRawTextureDataImpl((IntPtr)chain, tile.Chain.Length);
            texture.Apply(false, true);
            return texture;
        }

        static void Release()
        {
            if (_job == null) return;
            MapScreen.Close();
            _job.Dispose();
            _job = null;
            foreach (Texture2D texture in _textures)
                if (texture != null && !texture.WasCollected) UnityEngine.Object.Destroy(texture);
            _textures.Clear();
        }
    }
}
