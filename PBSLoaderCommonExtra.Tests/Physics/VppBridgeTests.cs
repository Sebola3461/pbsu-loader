using PBSLoaderCommonExtra.Core.Physics.Powertrain;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Physics;

public class VppBridgeTests
{
    [Theory]
    [InlineData(0, GearSelector.Drive)]
    [InlineData(1, GearSelector.Park)]
    [InlineData(2, GearSelector.Reverse)]
    [InlineData(3, GearSelector.Neutral)]
    [InlineData(4, GearSelector.Drive)]
    [InlineData(5, GearSelector.Low)]
    [InlineData(99, GearSelector.Neutral)]
    public void SelectorFollowsTheVppEnum(int raw, GearSelector expected)
    {
        Assert.Equal(expected, VppBridge.SelectorFromVpp(raw));
    }

    [Fact]
    public void FinalDriveConversionKeepsWheelTorqueAndSpeed()
    {
        const double model = 4.8, vpp = 3.5, wheelW = 20;

        double modelShaft = VppBridge.ModelShaft(wheelW * vpp, model, vpp);
        double vppTorque = VppBridge.VppTorque(1000, model, vpp);

        Assert.Equal(wheelW * model, modelShaft, 9);
        Assert.Equal(1000 * model, vppTorque * vpp, 9);
        double vppInertia = 2.0;
        double vppShaft = wheelW * vpp;
        Assert.Equal(vppInertia * vppShaft * vppShaft, VppBridge.ModelInertia(vppInertia, model, vpp) * modelShaft * modelShaft, 6);
        Assert.Equal(3.5, VppBridge.EffectiveDifferentialRatio(5.5125, 0.45, 3.7), 6);
        Assert.Equal(3.7, VppBridge.EffectiveDifferentialRatio(0, 0.45, 3.7), 6);
        Assert.Equal(3.7, VppBridge.EffectiveDifferentialRatio(5.5125, 0, 3.7), 6);
    }

    [Theory]
    [InlineData(true, -1, false, false)]
    [InlineData(false, 1, false, true)]
    [InlineData(false, 1, true, true)]
    [InlineData(true, 0, false, true)]
    [InlineData(false, 0, false, false)]
    [InlineData(true, 0, true, false)]
    public void IgnitionKeyFollowsTheVppEngine(bool wasOn, int key, bool stalled, bool expected)
    {
        Assert.Equal(expected, VppBridge.EngineOn(wasOn, key, stalled));
    }

    [Fact]
    public void EffectiveInertiaIncludesTheBusOnlyWhenTheTyresGrip()
    {
        const double shaft = 0.44, mass = 11000, radius = 0.5, diff = 3.5;
        double vehicle = 10;
        double gripShaft = vehicle / radius * diff;

        double gripping = VppBridge.EffectiveVppInertia(shaft, mass, radius, diff, gripShaft, vehicle);
        double spinning = VppBridge.EffectiveVppInertia(shaft, mass, radius, diff, gripShaft * 3, vehicle);

        Assert.Equal(shaft + mass * radius * radius / (diff * diff), gripping, 6);
        Assert.Equal(shaft, spinning);
        Assert.Equal(shaft, VppBridge.EffectiveVppInertia(shaft, 0, radius, diff, 0, 0));
        Assert.Equal(shaft, VppBridge.EffectiveVppInertia(shaft, mass, 0, diff, 0, 0));
        Assert.True(VppBridge.EffectiveVppInertia(shaft, mass, radius, diff, 0.2 / radius * diff, 0) > 100);
    }

    [Fact]
    public void ShaftLimitIsConvertedToVppRpm()
    {
        double modelMax = 100;
        double vppRpm = VppBridge.VppMaxRpm(modelMax, 5.857, 3.5);

        Assert.Equal(modelMax * 3.5 / 5.857 / TorqueConverterModel.RpmToRadPerSec, vppRpm, 6);
        Assert.Equal(VppBridge.UnlimitedRpm, VppBridge.VppMaxRpm(double.PositiveInfinity, 5.857, 3.5));
        Assert.Equal(VppBridge.UnlimitedRpm, VppBridge.VppMaxRpm(0, 5.857, 3.5));
        Assert.Equal(VppBridge.UnlimitedRpm, VppBridge.VppMaxRpm(1e9, 1, 1));
    }

    [Theory]
    [InlineData(10000, 1)]
    [InlineData(2500, 0.25)]
    [InlineData(0, 0)]
    public void PedalScale(int raw, double expected)
    {
        Assert.Equal(expected, VppBridge.Pedal(raw), 9);
    }

    [Theory]
    [InlineData(1500.25, 1500250)]
    [InlineData(-2, -2000)]
    [InlineData(double.NaN, 0)]
    [InlineData(1e12, int.MaxValue)]
    [InlineData(-1e12, int.MinValue)]
    public void DataBusValues(double value, int expected)
    {
        Assert.Equal(expected, VppBridge.ToDataBus(value));
    }
}
