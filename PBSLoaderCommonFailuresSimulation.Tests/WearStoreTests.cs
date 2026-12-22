using PBSLoaderCommonFailuresSimulation.Core;
using Xunit;

namespace PBSLoaderCommonFailuresSimulation.Tests
{
    public class WearStoreTests
    {
        [Fact]
        public void WearSurvivesTheRoundTrip()
        {
            var store = new WearStore();
            store.For("a.ini").AddKm(120.5);
            store.For("a.ini").Reset(FailureKind.FlatTire);
            store.For("b.ini").AddKm(3);

            WearStore loaded = WearStore.FromJson(store.ToJson(), out bool damaged);

            Assert.False(damaged);
            Assert.Equal(2, loaded.Count);
            Assert.Equal(120.5, loaded.For("a.ini").KmSinceService(FailureKind.Overheat));
            Assert.Equal(0, loaded.For("a.ini").KmSinceService(FailureKind.FlatTire));
            Assert.Equal(3, loaded.For("b.ini").KmSinceService(FailureKind.Wipers));
        }

        [Theory]
        [InlineData("{ not json")]
        [InlineData("{\"version\": 99, \"vehicles\": {}}")]
        [InlineData("{\"version\": 1}")]
        public void DamagedFileStartsOver(string json)
        {
            WearStore store = WearStore.FromJson(json, out bool damaged);
            Assert.True(damaged);
            Assert.Equal(0, store.Count);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("  ")]
        public void MissingFileIsAnEmptyStore(string? json)
        {
            Assert.Equal(0, WearStore.FromJson(json, out bool damaged).Count);
            Assert.False(damaged);
        }

        [Fact]
        public void UnknownKindsAndBadNumbersAreIgnored()
        {
            const string json = "{\"version\":1,\"vehicles\":{\"a\":{\"Overheat\":10,\"Teleport\":5,\"FlatTire\":-3,\"99\":4},\" \":{\"Overheat\":1}}}";
            WearStore store = WearStore.FromJson(json, out bool damaged);
            Assert.False(damaged);
            Assert.Equal(1, store.Count);
            Assert.Equal(10, store.For("a").KmSinceService(FailureKind.Overheat));
            Assert.Equal(0, store.For("a").KmSinceService(FailureKind.FlatTire));
        }

        [Fact]
        public void HazardGrowsWithKmAndIgnoresNonsense()
        {
            var ledger = new WearLedger();
            Assert.Equal(1, ledger.HazardMultiplier(FailureKind.Wipers, FailureTuning.Default));
            ledger.AddKm(FailureTuning.Default.WearDoublingKm);
            Assert.Equal(2, ledger.HazardMultiplier(FailureKind.Wipers, FailureTuning.Default), 6);
            ledger.AddKm(double.NaN);
            ledger.AddKm(-5);
            ledger.AddKm(double.PositiveInfinity);
            Assert.Equal(FailureTuning.Default.WearDoublingKm, ledger.KmSinceService(FailureKind.Wipers));
        }
    }
}
