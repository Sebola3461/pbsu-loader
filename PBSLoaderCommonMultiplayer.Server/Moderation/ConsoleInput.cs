using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PBSLoaderCommonMultiplayer.Server.Moderation
{
    /// <summary>
    /// Linhas digitadas no console, lidas em outra thread para não parar o jogo. Depois de uma troca de versão o servidor roda
    /// num processo filho com o mesmo console: aqui a leitura para, ou as linhas seguem para o filho quando a entrada é um
    /// cano (painel de hospedagem), porque uma leitura de cano já começada não dá para cancelar.
    /// </summary>
    internal sealed class ConsoleInput
    {
        const int PollMs = 100;

        readonly TextReader _reader;
        readonly Func<bool>? _lineWaiting;
        readonly ConcurrentQueue<string> _lines = new();
        readonly object _gate = new();
        TextWriter? _child;
        volatile bool _stopped;

        /// <summary><paramref name="lineWaiting"/> diz se há algo digitado; null quando a entrada é um cano.</summary>
        internal ConsoleInput(TextReader reader, Func<bool>? lineWaiting)
        {
            (_reader, _lineWaiting) = (reader, lineWaiting);
            new Thread(ReadLoop) { IsBackground = true, Name = "console" }.Start();
        }

        public static ConsoleInput Start() => new(Console.In, Console.IsInputRedirected ? null : () => IsForeground() && Console.KeyAvailable);

        public bool TryRead(out string line) => _lines.TryDequeue(out line!);

        /// <summary>Prepara o processo filho para herdar o console ou receber as linhas do cano.</summary>
        public ProcessStartInfo HandOver(ProcessStartInfo child)
        {
            _stopped = _lineWaiting != null;
            child.RedirectStandardInput = _lineWaiting == null;
            return child;
        }

        public void ForwardTo(Process child)
        {
            if (_lineWaiting != null) return;
            lock (_gate)
            {
                _child = child.StandardInput;
                while (_lines.TryDequeue(out string? line)) Forward(line);
            }
        }

        void ReadLoop()
        {
            while (!_stopped)
            {
                if (_lineWaiting?.Invoke() == false)
                {
                    Thread.Sleep(PollMs);
                    continue;
                }
                if (_reader.ReadLine() is not { } line) return;
                lock (_gate)
                {
                    if (_child == null) _lines.Enqueue(line);
                    else Forward(line);
                }
            }
        }

        void Forward(string line)
        {
            try
            {
                _child!.WriteLine(line);
                _child.Flush();
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // O filho saiu; o próximo recebe as linhas seguintes.
            }
        }

        // No Linux, ler o terminal com o servidor em segundo plano ("servir &") faz o sistema suspender o processo.
        static bool IsForeground() => OperatingSystem.IsWindows() || GetForegroundGroup(0) == GetProcessGroup();

        [DllImport("libc", EntryPoint = "tcgetpgrp")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        static extern int GetForegroundGroup(int fileDescriptor);

        [DllImport("libc", EntryPoint = "getpgrp")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        static extern int GetProcessGroup();
    }
}
