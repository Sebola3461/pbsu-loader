using System.Collections.Generic;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonUtils.Midia;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>A model to copy, inactive in the scene. +z faces out of the bus.</summary>
    internal sealed record PartModel(GameObject Template, float Height);

    /// <summary>Models of the parts that buses do not have as a separate piece. Made by <c>tools/RepairParts</c>.</summary>
    internal static class PartModels
    {
        const string Folder = "models", Texture = "pbsl_parts.png";

        static readonly Dictionary<PartKind, PartModel?> Loaded = new();
        static Material? _skin;

        public static PartModel? Of(PartKind kind)
        {
            if (Loaded.TryGetValue(kind, out PartModel? model) && (model == null || (model.Template != null && !model.Template.WasCollected))) return model;
            return Loaded[kind] = FileOf(kind) is string file ? Load(file) : null;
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

        static PartModel? Load(string file)
        {
            if (ModFiles.Extract(file, Folder) is not string path) return null;
            GameObject template = Carregar.Modelo(path);
            if (template == null) return null;
            template.name = "PBSLoaderCommonFailuresSimulation_" + file;
            Bounds? total = null;
            Material skin = Skin();
            foreach (MeshRenderer renderer in template.GetComponentsInChildren<MeshRenderer>())
            {
                renderer.sharedMaterial = skin;
                Bounds sum = total ?? renderer.bounds;
                sum.Encapsulate(renderer.bounds);
                total = sum;
            }
            Object.DontDestroyOnLoad(template);
            template.SetActive(false);
            return total is Bounds bounds ? new PartModel(template, bounds.size.y) : null;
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
