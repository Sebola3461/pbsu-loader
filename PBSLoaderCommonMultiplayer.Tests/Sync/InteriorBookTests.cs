using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonMultiplayer.Tests.Protocol;
using Xunit;

namespace PBSLoaderCommonMultiplayer.Tests.Sync
{
    public class InteriorBookTests
    {
        const ushort Owner = 7, Walker = 4;
        static readonly Vector3 BusAt = new(100, 5, 200);

        readonly InteriorBook _book = new();
        readonly WalkerAboard _aboard = new(Walker, Owner, WalkerFlags.None, new Vector3(0f, 1f, 2f), 90f, 1f);
        readonly PlayerWalkerState _outside = new(Walker, WalkerFlags.Active, BusAt + new Vector3(2, 0, 2), 0f, 1f);

        public InteriorBookTests() => _book.Set(InteriorMessageTests.Interior() with { PlayerId = Owner });

        static VehicleSnapshot Bus(byte doors = 1) => MessageTests.Snapshot(1, BusAt, sections: 1) with
        {
            DoorsOpenMask = doors,
            Sections = new[] { new SectionPose(BusAt, Quaternion.CreateFromAxisAngle(Vector3.UnitY, System.MathF.PI / 2f), Vector3.Zero) },
        };

        [Fact]
        public void EnteringByAnOpenDoorPutsTheWalkerWhereTheBusIs()
        {
            PlayerWalkerState? onTheMap = _book.Admit(_aboard, Bus(), _outside);

            Assert.NotNull(onTheMap);
            Assert.True(onTheMap!.IsActive);
            Assert.True(Vector3.Distance(BusAt + new Vector3(2f, 1f, 0f), onTheMap.Position) < 0.01f, onTheMap.Position.ToString());
            Assert.Equal(Owner, _book.OwnerOfBusWith(Walker));
        }

        [Fact]
        public void NobodyEntersThroughAClosedDoorOrFromFarAway()
        {
            Assert.Null(_book.Admit(_aboard, Bus(doors: 0), _outside));
            Assert.Null(_book.Admit(_aboard, Bus(), before: null));
            Assert.Null(_book.Admit(_aboard, Bus(), _outside with { Position = BusAt + new Vector3(50, 0, 0) }));
            Assert.Null(_book.OwnerOfBusWith(Walker));
        }

        [Fact]
        public void NobodyIsInABusThatIsNotThere()
        {
            Assert.Null(_book.Admit(_aboard, ownerSnapshot: null, _outside));
            Assert.Null(_book.Admit(_aboard with { OwnerId = 8 }, Bus(), _outside));
            Assert.Null(_book.Admit(_aboard with { PlayerId = Owner }, Bus(), _outside));
            Assert.Null(_book.Admit(_aboard with { Local = new Vector3(0, 1, 30) }, Bus(), _outside));
        }

        [Fact]
        public void WhoIsInsideStaysWhenTheDoorCloses()
        {
            _book.Admit(_aboard, Bus(), _outside);

            Assert.NotNull(_book.Admit(_aboard, Bus(doors: 0), before: null));

            _book.StepOff(Walker);
            Assert.Null(_book.Admit(_aboard, Bus(doors: 0), _outside));
        }

        [Fact]
        public void OwnerWhoLeavesTakesTheInteriorAway()
        {
            _book.Admit(_aboard, Bus(), _outside);

            _book.Forget(Owner);

            Assert.Null(_book.OwnerOfBusWith(Walker));
            Assert.Empty(_book.Interiors);
        }
    }
}
