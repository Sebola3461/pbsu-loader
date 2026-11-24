using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonExtra.Core.Conversion;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Rendering;
using System.Text.Json;

namespace PBSLoaderCommonExtra.Core.Shell;

/// <summary>Arquivos da casca: o <c>.ini</c> que vai para <c>buses/</c> e os auxiliares que vão para <c>_gerado/</c>.</summary>
/// <param name="IniFileName">Nome do <c>.ini</c> na pasta <c>buses</c>.</param>
/// <param name="IniText">Conteúdo do <c>.ini</c>.</param>
/// <param name="GeneratedFiles">Nome do arquivo em <c>_gerado/</c> e conteúdo.</param>
public sealed record ShellFiles(string IniFileName, string IniText, IReadOnlyDictionary<string, string> GeneratedFiles);

/// <summary>
/// Gera a casca de mod de ônibus que o jogo monta (formato <c>busModVersion=2</c>, conferido na E0 com linha e
/// passageiros funcionando).
/// </summary>
public static class ShellGenerator
{
    /// <summary>Sufixo dos <c>.ini</c> que o Extra gera; só esses ele pode apagar.</summary>
    public const string IniSuffix = ".extra.ini";

    /// <summary>Pasta, dentro do pacote, onde ficam os arquivos gerados.</summary>
    public const string GeneratedFolder = "_gerado";

    /// <summary>Nome do modelo convertido em <c>_gerado/</c>.</summary>
    public const string ModelFile = "modelo.glb";

    const float SuspensionDistanceM = 0.4f;

    // Com a suspensão comprimida a carroceria desce até o curso dela; a caixa de colisão precisa ficar acima disso com
    // folga, senão encosta no chão e o ônibus se apoia nela e não anda. Ônibus de piso baixo ficam sem colisão nessa
    // faixa até a etapa de física cuidar da colisão.
    const float CollisionGroundGapM = SuspensionDistanceM + 0.4f;

    const float WheelMassKg = 20f;
    const float WheelCenterOffsetM = 0.1f;

    /// <summary>
    /// Gera a casca do pacote que está na pasta <paramref name="packageFolderName"/> de <c>buses</c>; com
    /// <paramref name="materials"/>, grava também o plano de materiais que o mod aplica no jogo.
    /// </summary>
    public static ShellFiles Generate(PackageManifest manifest, ModelLayout layout, string packageFolderName,
        IReadOnlyList<MaterialPlan>? materials = null)
    {
        var files = new Dictionary<string, string>
        {
            ["modelo.txt"] = ModelText(manifest, layout),
            ["rodas.txt"] = WheelsText(manifest, layout),
            ["motor.txt"] = EngineText(layout, EngineDefaults.Automatic),
            ["motor_manual.txt"] = EngineText(layout, EngineDefaults.Manual),
        };
        foreach (DoorLayout door in layout.Doors) files[DoorFileName(door)] = DoorText(door, GroundY(manifest, layout));
        if (materials is not null) files[ExtraShaders.PlanFile] = JsonSerializer.Serialize(materials);

        return new ShellFiles(manifest.Id + IniSuffix, IniText(manifest, layout, packageFolderName), files);
    }

    static string IniText(PackageManifest manifest, ModelLayout layout, string packageFolderName)
    {
        var ini = new IniWriter()
            .Section("mod").Key("name", manifest.Name).Key("busModVersion", "2")
            .Section("config")
            .Key("baseDir", packageFolderName + "/" + GeneratedFolder)
            .Key("engine1auto", "motor.txt").Key("engine1manual", "motor_manual.txt")
            .Key("wheels1", "rodas.txt").Key("models1", "modelo.txt");

        ini.Section("doors");
        foreach (DoorLayout door in layout.Doors) ini.Key(DoorSectionName(door), DoorFileName(door));

        float ground = GroundY(manifest, layout);
        ini.Section("data").Key("template", "4x2").Key("mass1", manifest.Chassis.MassKg)
            .Section("posCenterOfMass1").Position(new Vector3(0, ground + (float)manifest.Wheels.RadiusM + 0.1f, AxlesMiddleZ(layout)));
        CollisionBox(ini, layout, ground);

        if (layout.SteeringWheel is Vector3 steering)
            ini.Section("posDriverHead").Position(steering + new Vector3(0, 0.4f, -0.4f));
        return ini.ToString();
    }

    static void CollisionBox(IniWriter ini, ModelLayout layout, float ground)
    {
        float bottom = Math.Max(layout.BoundsMin.Y, ground + CollisionGroundGapM);
        float top = Math.Max(layout.BoundsMax.Y, bottom + 0.5f);
        Vector3 center = new((layout.BoundsMin.X + layout.BoundsMax.X) / 2, (bottom + top) / 2, (layout.BoundsMin.Z + layout.BoundsMax.Z) / 2);
        Vector3 size = new(layout.BoundsMax.X - layout.BoundsMin.X, top - bottom, layout.BoundsMax.Z - layout.BoundsMin.Z);
        ini.Section("collision1").Position(center).Key("sizeX", size.X).Key("sizeY", size.Y).Key("sizeZ", size.Z);
    }

    static string ModelText(PackageManifest manifest, ModelLayout layout)
    {
        var text = new IniWriter().Section("part1_gltf").Key("model1", ModelFile);
        if (manifest.SteeringWheel is { } steering && layout.SteeringWheel is Vector3 position)
        {
            Vector3 euler = UnityEuler.FromQuaternion(layout.SteeringWheelRotation ?? Quaternion.Identity);
            text.Section("steering_wheel").Position(position)
                .Key("rotX", euler.X).Key("rotY", euler.Y).Key("rotZ", euler.Z)
                .Key("rotate_on_X", "0").Key("rotate_on_Y", "1").Key("rotate_on_z", "0")
                .Key("totalTurningAngle", steering.Turns * 360);
        }

        return text.ToString();
    }

    static string WheelsText(PackageManifest manifest, ModelLayout layout)
    {
        var text = new IniWriter();
        Wheel(text, "leftwheel1", layout.WheelFrontLeft, manifest, -WheelCenterOffsetM);
        Wheel(text, "rightwheel1", layout.WheelFrontRight, manifest, WheelCenterOffsetM);
        Wheel(text, "leftwheel2", layout.WheelRearLeft, manifest, -WheelCenterOffsetM);
        Wheel(text, "rightwheel2", layout.WheelRearRight, manifest, WheelCenterOffsetM);
        return text.ToString();
    }

    static void Wheel(IniWriter text, string section, Vector3 position, PackageManifest manifest, float centerOffset) =>
        text.Section(section).Position(position)
            .Key("mass", WheelMassKg).Key("radius", manifest.Wheels.RadiusM).Key("wcenterx", centerOffset)
            .Key("suspensionDistance", SuspensionDistanceM).Key("suspensionAnchor", 0.3)
            .Key("springRate", 252257).Key("damperRate", 25215).Key("groundPenetration", 0.01);

    static string EngineText(ModelLayout layout, string gearbox)
    {
        float rearAxleZ = (layout.WheelRearLeft.Z + layout.WheelRearRight.Z) / 2;
        float wheelY = (layout.WheelRearLeft.Y + layout.WheelRearRight.Y) / 2;
        string fixedPart = (EngineDefaults.Engine + gearbox + EngineDefaults.Driveline).Replace("\r\n", "\n").Replace("\n", "\r\n");
        return fixedPart + new IniWriter().Section("pos_ackerman").Key("posY", wheelY).Key("posZ", rearAxleZ);
    }

    static string DoorText(DoorLayout door, float ground)
    {
        Vector3 floor = new(door.Leaves.Average(l => l.X), ground + 0.26f, door.Leaves.Average(l => l.Z));
        var text = new IniWriter().Section(DoorSectionName(door)).Position(floor)
            .Key("isEntrance", door.Use is DoorUse.Entrance or DoorUse.Both ? "1" : "0")
            .Key("isExit", door.Use is DoorUse.Exit or DoorUse.Both ? "1" : "0")
            .Key("getPathsFromModel", "1").Key("maxPathsToCheck", "30")
            .Key("anim_type", "1").Key("anim_rotate_1", "-90").Key("anim_rotate_2", "90")
            .Key("anim_time_1", "1.5").Key("anim_time_2", "0.8");
        for (int leaf = 0; leaf < door.Leaves.Count; leaf++)
            text.Section($"anim1_door{leaf + 1}").Position(door.Leaves[leaf]);
        return text.ToString();
    }

    static string DoorSectionName(DoorLayout door) => $"{(door.Side == VehicleSide.Right ? "right" : "left")}door{door.Number}";

    static string DoorFileName(DoorLayout door) => $"porta_{(door.Side == VehicleSide.Right ? "d" : "e")}{door.Number}.txt";

    /// <summary>Altura do chão no modelo: centro das rodas menos o raio.</summary>
    static float GroundY(PackageManifest manifest, ModelLayout layout) =>
        new[] { layout.WheelFrontLeft, layout.WheelFrontRight, layout.WheelRearLeft, layout.WheelRearRight }.Average(w => w.Y)
        - (float)manifest.Wheels.RadiusM;

    static float AxlesMiddleZ(ModelLayout layout) =>
        (layout.WheelFrontLeft.Z + layout.WheelFrontRight.Z + layout.WheelRearLeft.Z + layout.WheelRearRight.Z) / 4;
}
