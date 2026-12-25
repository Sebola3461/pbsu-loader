using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonMultiplayer.Tests.Protocol;
using Xunit;
using static PBSLoaderCommonMultiplayer.Tests.Protocol.WorkshopMessageTests;

namespace PBSLoaderCommonMultiplayer.Tests.Sync
{
    public class WorkshopBookTests
    {
        const ushort Owner = 7, Mechanic = 4;
        static readonly Vector3 BusAt = new(100, 5, 200);
        static readonly VehicleSnapshot Bus = MessageTests.Snapshot(1, BusAt, sections: 1) with
        {
            Sections = new[] { new SectionPose(BusAt, Quaternion.CreateFromAxisAngle(Vector3.UnitY, System.MathF.PI / 2f), Vector3.Zero) },
        };

        // Com o ônibus virado para +X, a roda dianteira esquerda fica em (4, 0.5, 1.2) a partir dele.
        static readonly PlayerWalkerState ByTheTyre = new(Mechanic, WalkerFlags.Active, BusAt + new Vector3(4, 0, 3), 0f, 0f);

        readonly WorkshopBook _book = new();
        readonly RepairPart _tyre = new(Mechanic, Owner, Tyre, 0);

        public WorkshopBookTests() => _book.Set(Sheet() with { PlayerId = Owner });

        [Fact]
        public void MechanicByThePartMayRepairAndTheOwnerSettlesItOnce()
        {
            Assert.Null(_book.Refuse(_tyre, Bus, ByTheTyre, 0));

            var answer = new RepairAnswer(Mechanic, Owner, Tyre, 0, RepairOutcome.Done);
            Assert.False(_book.Settle(answer with { Index = 1 }));
            Assert.True(_book.Settle(answer));
            Assert.False(_book.Settle(answer));
        }

        [Fact]
        public void OnlyABusThatAcceptsMechanicsIsRepaired()
        {
            Assert.Equal(RepairOutcome.NotAccepted, _book.Refuse(_tyre, ownerSnapshot: null, ByTheTyre, 0));
            Assert.Equal(RepairOutcome.NotAccepted, _book.Refuse(_tyre with { OwnerId = 8 }, Bus, ByTheTyre, 0));
            Assert.Equal(RepairOutcome.NotAccepted, _book.Refuse(_tyre with { MechanicId = Owner }, Bus, ByTheTyre, 0));
            Assert.Equal(RepairOutcome.NotAccepted, _book.Refuse(_tyre with { Index = 6 }, Bus, ByTheTyre, 0));

            _book.Set(Sheet(BusSheetFlags.None) with { PlayerId = Owner });
            Assert.Equal(RepairOutcome.NotAccepted, _book.Refuse(_tyre, Bus, ByTheTyre, 0));
        }

        [Fact]
        public void MechanicHasToBeOnFootAndCloseToThePart()
        {
            Assert.Equal(RepairOutcome.TooFar, _book.Refuse(_tyre, Bus, mechanic: null, 0));
            Assert.Equal(RepairOutcome.TooFar, _book.Refuse(_tyre, Bus, ByTheTyre with { Flags = WalkerFlags.None }, 0));
            Assert.Equal(RepairOutcome.TooFar, _book.Refuse(_tyre, Bus, ByTheTyre with { Position = BusAt + new Vector3(-6, 0, 0) }, 0));
        }

        [Fact]
        public void RepairsInABurstAreRefused()
        {
            var slow = new WorkshopBook(repairTimePercent: 200);
            slow.Set(Sheet() with { PlayerId = Owner });

            foreach (var (book, wait) in new[] { (_book, 5_000L), (slow, 10_000L) })
            {
                Assert.Null(book.Refuse(_tyre, Bus, ByTheTyre, 1_000));
                Assert.Equal(RepairOutcome.TooSoon, book.Refuse(_tyre, Bus, ByTheTyre, 999 + wait));
                Assert.Null(book.Refuse(_tyre, Bus, ByTheTyre, 1_000 + wait));
            }
        }

        [Fact]
        public void OnlyAChangeOfTheMaintenanceLightIsNews()
        {
            BusSheet broken = Sheet(BusSheetFlags.HasFault) with { PlayerId = Owner };

            Assert.True(_book.Set(broken));
            Assert.False(_book.Set(broken));
            Assert.True(_book.Set(Sheet() with { PlayerId = Owner }));
        }

        [Fact]
        public void WhoLeavesTakesTheSheetAndThePendingRepairs()
        {
            _book.Refuse(_tyre, Bus, ByTheTyre, 0);

            _book.Forget(Owner);

            Assert.Empty(_book.Sheets);
            Assert.False(_book.Settle(new RepairAnswer(Mechanic, Owner, Tyre, 0, RepairOutcome.Done)));
        }
    }
}
