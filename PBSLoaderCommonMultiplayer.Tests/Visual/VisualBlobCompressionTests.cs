using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using PBSLoaderCommonMultiplayer.Protocol.Content;
using PBSLoaderCommonMultiplayer.Protocol.Visual;
using Xunit;

namespace PBSLoaderCommonMultiplayer.Tests.Visual
{
    public class VisualBlobCompressionTests
    {
        static readonly byte[] Raw = Encoding.UTF8.GetBytes(string.Concat(
            Enumerable.Range(0, 20_000).Select(i => $"v {i * 7919 % 1000} {i * 104729 % 997} peca_{i % 37};")));

        [Fact]
        public void CompressedBytesOpenWithTheBrotliStreamUsedByTheReceiver()
        {
            byte[] blob = VisualBlobCodec.Compress(Raw, long.MaxValue);

            Assert.True(blob.Length < Raw.Length);
            Assert.Equal(Raw, Decompress(blob));
        }

        [Fact]
        public void PackageOverTheLimitIsTriedAgainAtTheSmallestSize()
        {
            int fast = VisualBlobCodec.Compress(Raw, long.MaxValue).Length;

            byte[] smaller = VisualBlobCodec.Compress(Raw, fast - 1);

            Assert.True(smaller.Length < fast);
            Assert.Equal(Raw, Decompress(smaller));
        }

        [Fact]
        public void PackageThatNeverFitsIsRejected() =>
            Assert.Throws<ContentRejectedException>(() => VisualBlobCodec.Compress(Raw, 10));

        static byte[] Decompress(byte[] blob)
        {
            using var brotli = new BrotliStream(new MemoryStream(blob), CompressionMode.Decompress);
            using var output = new MemoryStream();
            brotli.CopyTo(output);
            return output.ToArray();
        }
    }
}
