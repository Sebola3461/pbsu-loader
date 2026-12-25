using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PBSLoaderCommonMultiplayer.Server.Moderation
{
    /// <summary>Quem é moderador e quem está banido: a leitura do <see cref="ModerationHistory"/>, sem outra cópia gravada.</summary>
    internal sealed class ModerationBook
    {
        readonly ModerationHistory? _history;
        readonly Func<DateTime> _utcNow;
        readonly Dictionary<string, ModerationEntry> _moderators = new();
        readonly Dictionary<string, ModerationEntry> _bans = new();

        /// <summary><paramref name="history"/>: Null deixa tudo só na memória, para os testes e o <c>medir</c>.</summary>
        public ModerationBook(ModerationHistory? history, Func<DateTime> utcNow)
        {
            (_history, _utcNow) = (history, utcNow);
            foreach (ModerationEntry entry in history?.Entries ?? Array.Empty<ModerationEntry>()) Apply(entry);
        }

        /// <summary>Última falha de gravação, para o console explicar um <see cref="Record"/> recusado.</summary>
        public string? LastFailure { get; private set; }

        public IEnumerable<ModerationEntry> Moderators => _moderators.Values.OrderBy(e => e.Utc);

        public IEnumerable<ModerationEntry> ActiveBans => _bans.Values.Where(IsActive).OrderBy(e => e.Utc);

        public bool IsModerator(string key) => _moderators.ContainsKey(key);

        /// <summary>
        /// O banimento que barra este jogador, ou null. O código do aparelho pega quem trocou de chave, mas não derruba um
        /// moderador que divide o computador com um banido.
        /// </summary>
        public ModerationEntry? BanOf(string key, string? device)
        {
            if (_bans.TryGetValue(key, out ModerationEntry? own) && IsActive(own)) return own;
            return device == null || IsModerator(key) ? null : _bans.Values.FirstOrDefault(b => b.Device == device && IsActive(b));
        }

        /// <summary>Vale só depois de gravado: falso quer dizer que nada mudou.</summary>
        public bool Record(ModerationEntry entry)
        {
            try
            {
                _history?.Append(entry);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LastFailure = e.Message;
                return false;
            }
            Apply(entry);
            return true;
        }

        bool IsActive(ModerationEntry ban) => ban.Until == null || ban.Until > _utcNow();

        void Apply(ModerationEntry entry)
        {
            switch (entry.Operation)
            {
                case ModerationOperation.Op: _moderators[entry.Target] = entry; break;
                case ModerationOperation.Deop: _moderators.Remove(entry.Target); break;
                case ModerationOperation.Ban: _bans[entry.Target] = entry; break;
                case ModerationOperation.Unban: _bans.Remove(entry.Target); break;
            }
        }
    }
}
