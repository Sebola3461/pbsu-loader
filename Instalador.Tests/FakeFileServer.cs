using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace PbsuLoader.Testes
{
    sealed class FakeReply
    {
        public int Status = 200;
        public string ContentType = "application/octet-stream", ExtraHeaders = "";
        public byte[] Body = new byte[0];
        public long? DeclaredLength; // maior que o corpo = conexão cortada no meio; negativo = resposta sem tamanho
    }

    /// <summary>Servidor http na própria máquina. Cada pedido consome a próxima resposta; a última se repete.</summary>
    sealed class FakeFileServer : IDisposable
    {
        readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Queue<Func<long, FakeReply>> _replies;
        public readonly List<long> RequestedOffsets = new List<long>();

        public FakeFileServer(params Func<long, FakeReply>[] replies)
        {
            _replies = new Queue<Func<long, FakeReply>>(replies);
            _listener.Start();
            Task.Run(Serve);
        }

        public string Url => "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "/jogo.zip";

        public static FakeReply Range(byte[] file, long from, int? cutAfter = null)
        {
            var body = file.Skip((int)from).ToArray();
            return new FakeReply
            {
                Status = from > 0 ? 206 : 200,
                ExtraHeaders = from > 0 ? "Content-Range: bytes " + from + "-" + (file.Length - 1) + "/" + file.Length + "\r\n" : "",
                DeclaredLength = body.Length,
                Body = cutAfter == null ? body : body.Take(cutAfter.Value).ToArray(),
            };
        }

        void Serve()
        {
            try
            {
                while (true)
                    using (var client = _listener.AcceptTcpClient()) Answer(client.GetStream());
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        void Answer(NetworkStream stream)
        {
            try
            {
                var reader = new StreamReader(stream, Encoding.ASCII);
                long offset = 0;
                for (string line = reader.ReadLine(); !string.IsNullOrEmpty(line); line = reader.ReadLine())
                {
                    var range = Regex.Match(line, @"^Range: bytes=(\d+)-", RegexOptions.IgnoreCase);
                    if (range.Success) offset = long.Parse(range.Groups[1].Value);
                }
                RequestedOffsets.Add(offset);
                var reply = (_replies.Count > 1 ? _replies.Dequeue() : _replies.Peek())(offset);
                var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + reply.Status + " x\r\nContent-Type: " + reply.ContentType + "\r\n"
                    + (reply.DeclaredLength < 0 ? "" : "Content-Length: " + (reply.DeclaredLength ?? reply.Body.Length) + "\r\n") + reply.ExtraHeaders + "Connection: close\r\n\r\n");
                stream.Write(head, 0, head.Length);
                stream.Write(reply.Body, 0, reply.Body.Length);
            }
            catch (IOException) { }
        }

        public void Dispose() => _listener.Stop();
    }
}
