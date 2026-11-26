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

    // Distância do pivô a cada ponta da articulação (articulationN_start/end), ao longo do ônibus.
    const float ArticulationHalfLengthM = 0.3f;

    /// <summary>
    /// Guinada máxima entre duas partes para a qual as caixas de colisão não se tocam; o <c>limite_graus</c> do
    /// <c>fisica.toml</c> não passa disso.
    /// </summary>
    public const float MaxArticulationDegrees = 55f;

    // Arfagem entre as partes que a folga também cobre (a tração do empurrador levanta o reboque alguns graus).
    const float ArticulationPitchDegrees = 5f;
    const float ArticulationMarginM = 0.1f;

    // Onde fica o centro de massa de uma parte entre a junta (0) e o eixo dela (1). O peso que fica na junta pesa na
    // traseira da parte da frente, atrás do eixo dela, e alivia o eixo dianteiro. No empurrador o motor está no reboque
    // e o centro de massa fica praticamente sobre o eixo (o articulado nativo usa 0,91).
    const float PusherTrailerAxleShare = 0.9f;
    const float PartAxleShare = 0.7f;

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
        float centerOfMassY = ground + (float)manifest.Wheels.RadiusM + 0.1f;
        IReadOnlyList<PartLayout> parts = layout.Parts ?? Array.Empty<PartLayout>();
        IReadOnlyList<PartSection> partSections = manifest.Parts ?? Array.Empty<PartSection>();

        ini.Section("data").Key("template", Template(manifest.Chassis)).Key("mass1", manifest.Chassis.MassKg);
        for (int i = 0; i < parts.Count; i++) ini.Key($"mass{i + 2}", partSections[i].MassKg);

        List<(Vector3 Min, Vector3 Max)> boxes = CollisionBoxes(layout, ground);
        ini.Section("posCenterOfMass1").Position(new Vector3(0, centerOfMassY, AxlesMiddleZ(layout)));
        CollisionBox(ini, 1, boxes[0]);
        for (int i = 0; i < parts.Count; i++)
        {
            PartLayout part = parts[i];
            float axleZ = (part.WheelLeft.Z + part.WheelRight.Z) / 2;
            float share = manifest.Chassis.Traction == Traction.Pusher ? PusherTrailerAxleShare : PartAxleShare;
            ini.Section($"posCenterOfMass{i + 2}").Position(new Vector3(0, centerOfMassY, part.Joint.Z + (axleZ - part.Joint.Z) * share));
            CollisionBox(ini, i + 2, boxes[i + 1]);
            ini.Section($"posJoint{i + 1}").Position(part.Joint)
                .Section($"articulation{i + 1}_start").Position(part.Joint + new Vector3(0, 0, ArticulationHalfLengthM))
                .Section($"articulation{i + 1}_end").Position(part.Joint - new Vector3(0, 0, ArticulationHalfLengthM));
        }

        if (layout.SteeringWheel is Vector3 steering)
            ini.Section("posDriverHead").Position(steering + new Vector3(0, 0.4f, -0.4f));
        return ini.ToString();
    }

    /// <summary>Template do jogo para o chassi: o número de partes e qual delas tem o motor.</summary>
    internal static string Template(ChassisSection chassis) => chassis.Type switch
    {
        ChassisType.Articulated => chassis.Traction == Traction.Puller ? "articulated_puller" : "articulated_pusher",
        ChassisType.BiArticulated => "biarticulated",
        _ => "4x2",
    };

    static List<(Vector3 Min, Vector3 Max)> CollisionBoxes(ModelLayout layout, float ground)
    {
        var boxes = new List<(Vector3 Min, Vector3 Max)> { Lifted(layout.BoundsMin, layout.BoundsMax, ground) };
        foreach (PartLayout part in layout.Parts ?? Array.Empty<PartLayout>()) boxes.Add(Lifted(part.BoundsMin, part.BoundsMax, ground));
        IReadOnlyList<PartLayout> parts = layout.Parts ?? Array.Empty<PartLayout>();
        for (int i = 0; i < parts.Count; i++) ClearJoint(boxes, i, parts[i].Joint);
        return boxes;
    }

    static (Vector3 Min, Vector3 Max) Lifted(Vector3 min, Vector3 max, float ground)
    {
        float bottom = Math.Max(min.Y, ground + CollisionGroundGapM);
        return (min with { Y = bottom }, max with { Y = Math.Max(max.Y, bottom + 0.5f) });
    }

    // A junta do jogo deixa as partes colidirem entre si: a caixa da frente termina no pivô e a de trás começa atrás
    // dele o bastante para a quina dela, girando até MaxArticulationDegrees (e arfando), não entrar na outra, e vice-versa.
    static void ClearJoint(List<(Vector3 Min, Vector3 Max)> boxes, int front, Vector3 joint)
    {
        (Vector3 frontMin, Vector3 frontMax) = boxes[front];
        (Vector3 rearMin, Vector3 rearMax) = boxes[front + 1];
        frontMin.Z = Math.Clamp(joint.Z, frontMin.Z, frontMax.Z);
        float ahead = frontMin.Z - joint.Z;

        float halfWidth = new[] { frontMin.X, frontMax.X, rearMin.X, rearMax.X }.Max(MathF.Abs);
        float height = Math.Max(frontMax.Y, rearMax.Y) - joint.Y;
        float yaw = MaxArticulationDegrees * MathF.PI / 180, pitch = ArticulationPitchDegrees * MathF.PI / 180;
        float swing = halfWidth * MathF.Sin(yaw) + height * MathF.Sin(pitch);
        float behind = Math.Max(Math.Max((swing - ahead) / MathF.Cos(yaw), swing - ahead * MathF.Cos(yaw)), 0) + ArticulationMarginM;

        rearMax.Z = Math.Max(Math.Min(rearMax.Z, joint.Z - behind), rearMin.Z + 0.5f);
        boxes[front] = (frontMin, frontMax);
        boxes[front + 1] = (rearMin, rearMax);
    }

    static void CollisionBox(IniWriter ini, int part, (Vector3 Min, Vector3 Max) box)
    {
        Vector3 center = (box.Min + box.Max) / 2;
        Vector3 size = box.Max - box.Min;
        ini.Section($"collision{part}").Position(center).Key("sizeX", size.X).Key("sizeY", size.Y).Key("sizeZ", size.Z);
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
        IReadOnlyList<PartLayout> parts = layout.Parts ?? Array.Empty<PartLayout>();
        for (int i = 0; i < parts.Count; i++)
        {
            Wheel(text, $"leftwheel{i + 3}", parts[i].WheelLeft, manifest, -WheelCenterOffsetM);
            Wheel(text, $"rightwheel{i + 3}", parts[i].WheelRight, manifest, WheelCenterOffsetM);
        }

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
