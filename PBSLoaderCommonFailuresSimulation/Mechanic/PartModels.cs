using System.Collections.Generic;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonMultiplayer.Protocol.Visual;
using PBSLoaderCommonUtils.Midia;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>A model to copy, inactive in the scene. +z faces out of the bus.</summary>
    internal sealed record PartModel(GameObject Template, float Height);

    /// <summary>Models of the tools, and of the parts that buses do not have as a separate piece. Made by <c>tools/RepairParts</c>.</summary>
    internal static class PartModels
    {
        const string Folder = "models", Texture = "pbsl_parts.png";

        static readonly Dictionary<string, PartModel?> Loaded = new();
        static Material? _skin;

        public static PartModel? Of(PartKind kind) => FileOf(kind) is string file ? Get(file) : null;

        public static PartModel? Get(string file)
        {
            if (Loaded.TryGetValue(file, out PartModel? model) && (model == null || (model.Template != null && !model.Template.WasCollected))) return model;
            return Loaded[file] = Load(file);
        }

        static string? FileOf(PartKind kind) => kind switch
        {
            PartKind.Radiator => "radiator.3ds",
            PartKind.Engine => "engine.3ds",
            PartKind.Gearbox => "gearbox.3ds",
            PartKind.AirSystem => "air_tank.3ds",
            PartKind.Door => "door_cylinder.3ds",
            PartKind.AirConditioner => "air_conditioner.3ds",
            _ => null,
        };

        // Lido aqui, e não por Carregar.Modelo: com o BetterLoading instalado, qualquer .3ds aberto pelo leitor do jogo conta
        // como tela de carregamento, e as câmeras param de desenhar o mundo por uns dois segundos.
        static PartModel? Load(string file)
        {
            if (ModFiles.Read(file) is not byte[] bytes) return null;
            var template = new GameObject("PBSLoaderCommonFailuresSimulation_" + file);
            template.SetActive(false);
            Object.DontDestroyOnLoad(template);
            Bounds? total = null;
            foreach (ThreeDsObject piece in ThreeDsReader.Read(bytes).Objects)
            {
                Mesh mesh = MeshOf(piece.Mesh);
                var holder = new GameObject(piece.Name);
                holder.transform.SetParent(template.transform, false);
                holder.AddComponent<MeshFilter>().sharedMesh = mesh;
                holder.AddComponent<MeshRenderer>().sharedMaterial = Skin();
                Bounds sum = total ?? mesh.bounds;
                sum.Encapsulate(mesh.bounds);
                total = sum;
            }
            return total is Bounds bounds ? new PartModel(template, bounds.size.y) : null;
        }

        static Mesh MeshOf(MeshData data)
        {
            var mesh = new Mesh { hideFlags = HideFlags.DontUnloadUnusedAsset };
            mesh.vertices = Vectors(data.Positions);
            mesh.normals = Vectors(data.Normals!);
            var uvs = new Vector2[data.VertexCount];
            for (int i = 0; i < uvs.Length; i++) uvs[i] = new Vector2(data.Uvs![i * 2], data.Uvs[i * 2 + 1]);
            mesh.uv = uvs;
            mesh.triangles = data.SubMeshes[0];
            mesh.RecalculateBounds();
            return mesh;
        }

        static Vector3[] Vectors(float[] values)
        {
            var vectors = new Vector3[values.Length / 3];
            for (int i = 0; i < vectors.Length; i++) vectors[i] = new Vector3(values[i * 3], values[i * 3 + 1], values[i * 3 + 2]);
            return vectors;
        }

        static Material Skin()
        {
            if (_skin != null && !_skin.WasCollected) return _skin;
            _skin = ToolMaterial.New(Color.white);
            _skin.hideFlags = HideFlags.DontUnloadUnusedAsset;
            if (ModFiles.Extract(Texture, Folder) is string path) _skin.mainTexture = Carregar.Textura(path);
            return _skin;
        }
    }

    internal static class ToolMaterial
    {
        public static Material New(Color color)
        {
            var material = new Material(Shader.Find("Standard") ?? Shader.Find("Sprites/Default")!);
            if (material.HasProperty("_Color")) material.color = color;
            return material;
        }
    }
}
