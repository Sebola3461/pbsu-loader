using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonExtra.Core.Conversion;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Shell;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Shell;

public class ArticulatedShellTests
{
    static readonly PartSection Trailer = new(7000, "Reboque", "a", "b", "j");
    static readonly PartSection Third = new(6000, "Terceira", "c", "d", "k");

    static PackageManifest Manifest(ChassisSection chassis, params PartSection[] parts) =>
        new(1, "art", "Art", "Autor", "1.0.0",
            new ModelSection("modelo.glb", ModelFront.PositiveZ), chassis,
            new WheelsSection(0.5, "w1", "w2", "w3", "w4"), null,
            Array.Empty<DoorSection>(), null, Array.Empty<PBSLoaderCommonExtra.Core.State.ValueDefinition>(), parts);

    static PartLayout TrailerLayout(float jointZ, float axleZ, float minZ, float maxZ) =>
        new(new Vector3(-0.95f, 0.5f, axleZ), new Vector3(0.95f, 0.5f, axleZ), new Vector3(0, 0, jointZ),
            new Vector3(-1.25f, 0.2f, minZ), new Vector3(1.25f, 3f, maxZ));

    static ModelLayout Layout(params PartLayout[] parts) =>
        new(new Vector3(-0.95f, 0.5f, 3.7f), new Vector3(0.95f, 0.5f, 3.7f),
            new Vector3(-0.95f, 0.5f, -2.3f), new Vector3(0.95f, 0.5f, -2.3f),
            null, null, Array.Empty<DoorLayout>(), 0, new Vector3(-1.25f, 0.2f, -5.3f), new Vector3(1.25f, 3f, 6.5f),
            parts.Length > 0 ? parts : null);

    static float Key(string ini, string section, string key)
    {
        string[] lines = ini.Split("\r\n");
        int start = Array.IndexOf(lines, $"[{section}]");
        Assert.True(start >= 0, $"sem a seção [{section}]");
        string line = lines.Skip(start + 1).TakeWhile(l => !l.StartsWith('[')).Single(l => l.StartsWith(key + "="));
        return float.Parse(line[(key.Length + 1)..], CultureInfo.InvariantCulture);
    }

    [Theory]
    [InlineData(ChassisType.Rigid, Traction.Pusher, "4x2")]
    [InlineData(ChassisType.Articulated, Traction.Pusher, "articulated_pusher")]
    [InlineData(ChassisType.Articulated, Traction.Puller, "articulated_puller")]
    [InlineData(ChassisType.BiArticulated, Traction.Puller, "biarticulated")]
    public void TemplateFollowsTheChassis(ChassisType type, Traction traction, string template)
    {
        string ini = ShellGenerator.Generate(Manifest(new ChassisSection(type, 11000, traction)), Layout(), "p").IniText;

        Assert.Contains($"[data]\r\ntemplate={template}\r\n", ini);
    }

    [Fact]
    public void ArticulatedWritesMassJointAndCenterOfMassOfThePart()
    {
        var chassis = new ChassisSection(ChassisType.Articulated, 11000);
        string ini = ShellGenerator.Generate(Manifest(chassis, Trailer), Layout(TrailerLayout(-5.8f, -11f, -13.1f, -6.1f)), "p").IniText;

        Assert.Contains("[data]\r\ntemplate=articulated_pusher\r\nmass1=11000\r\nmass2=7000\r\n", ini);
        Assert.Contains("[posJoint1]\r\nposX=0\r\nposY=0\r\nposZ=-5.8\r\n", ini);
        Assert.Contains("[articulation1_start]\r\nposX=0\r\nposY=0\r\nposZ=-5.5\r\n", ini);
        Assert.Contains("[articulation1_end]\r\nposX=0\r\nposY=0\r\nposZ=-6.1\r\n", ini);
        Assert.Equal(-10.48f, Key(ini, "posCenterOfMass2", "posZ"), 3);
    }

    [Fact]
    public void BoxesLeaveRoomForTheMaximumArticulation()
    {
        var chassis = new ChassisSection(ChassisType.Articulated, 11000);
        string ini = ShellGenerator.Generate(Manifest(chassis, Trailer), Layout(TrailerLayout(-5.8f, -11f, -13.1f, -6.1f)), "p").IniText;

        float frontEnd = Key(ini, "collision1", "posZ") - Key(ini, "collision1", "sizeZ") / 2;
        float rearStart = Key(ini, "collision2", "posZ") + Key(ini, "collision2", "sizeZ") / 2;
        float yaw = ShellGenerator.MaxArticulationDegrees * MathF.PI / 180;

        // A quina do reboque (meia largura 1,25 m), girando até o máximo em torno da junta, não alcança a frente.
        float cornerAhead = -( -5.8f - rearStart) * MathF.Cos(yaw) + 1.25f * MathF.Sin(yaw);
        Assert.True(-5.8f + cornerAhead < frontEnd, $"quina em {-5.8f + cornerAhead}, frente termina em {frontEnd}");
        Assert.Equal(-13.1f, Key(ini, "collision2", "posZ") - Key(ini, "collision2", "sizeZ") / 2, 3);
    }

    [Fact]
    public void FrontBoxIsCutAtTheJoint()
    {
        var chassis = new ChassisSection(ChassisType.Articulated, 11000);
        ModelLayout layout = Layout(TrailerLayout(-4f, -11f, -13.1f, -6.1f));

        string ini = ShellGenerator.Generate(Manifest(chassis, Trailer), layout, "p").IniText;

        Assert.Equal(-4f, Key(ini, "collision1", "posZ") - Key(ini, "collision1", "sizeZ") / 2, 3);
    }

    [Fact]
    public void ShortPartKeepsAHalfMeterBox()
    {
        var chassis = new ChassisSection(ChassisType.Articulated, 11000);
        ModelLayout layout = Layout(TrailerLayout(-5.8f, -7f, -7.2f, -6f));

        string ini = ShellGenerator.Generate(Manifest(chassis, Trailer), layout, "p").IniText;

        Assert.Equal(0.5f, Key(ini, "collision2", "sizeZ"), 3);
    }

    [Fact]
    public void BiArticulatedWritesBothJointsAndAllWheels()
    {
        var chassis = new ChassisSection(ChassisType.BiArticulated, 11000, Traction.Puller);
        ModelLayout layout = Layout(TrailerLayout(-5.8f, -9f, -11f, -6.1f), TrailerLayout(-11.5f, -15f, -17f, -11.8f));

        ShellFiles shell = ShellGenerator.Generate(Manifest(chassis, Trailer, Third), layout, "p");

        Assert.Contains("mass2=7000\r\nmass3=6000\r\n", shell.IniText);
        Assert.Equal(-11.5f, Key(shell.IniText, "posJoint2", "posZ"), 3);
        Assert.Contains("[collision3]", shell.IniText);
        string wheels = shell.GeneratedFiles["rodas.txt"];
        Assert.Equal(-9f, Key(wheels, "leftwheel3", "posZ"), 3);
        Assert.Equal(-15f, Key(wheels, "rightwheel4", "posZ"), 3);
        Assert.Equal(0.95f, Key(wheels, "rightwheel4", "posX"), 3);
    }
}
