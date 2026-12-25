using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Security;
using PBSLoaderCommonMultiplayer.Server.Session;

namespace PBSLoaderCommonMultiplayer.Server.Moderation
{
    /// <summary>
    /// Os comandos do dono do servidor. Nome só serve para achar quem está conectado agora; o que fica gravado é a chave,
    /// porque qualquer um pode entrar com o nome de quem saiu.
    /// </summary>
    internal sealed class ServerConsole
    {
        const string Help = @"Comandos:
  jogadores                          quem está no servidor e quem saiu há pouco
  op <nome>                          dá moderador
  deop <nome>                        tira moderador
  ops                                lista os moderadores
  expulsar <nome> [motivo]
  banir <nome> [30m|12h|7d] [motivo] sem prazo, é permanente
  desbanir <nome>
  banidos                            lista os banidos
No lugar do nome vale o número da lista de jogadores (#3). Moderador também expulsa e bane pelo jogo, no painel de jogadores.";

        readonly GameSession _session;
        readonly Action<string> _write;
        readonly Dictionary<string, Action<string>> _commands;

        public ServerConsole(GameSession session, Action<string> write)
        {
            (_session, _write) = (session, write);
            _commands = new Dictionary<string, Action<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["ajuda"] = _ => _write(Help),
                ["help"] = _ => _write(Help),
                ["jogadores"] = _ => ListPlayers(),
                ["op"] = Op,
                ["deop"] = Deop,
                ["ops"] = _ => List(Book.Moderators, "Nenhum moderador.", _ => ""),
                ["expulsar"] = text => Punish(ModerationAction.Kick, text),
                ["kick"] = text => Punish(ModerationAction.Kick, text),
                ["banir"] = text => Punish(ModerationAction.Ban, text),
                ["ban"] = text => Punish(ModerationAction.Ban, text),
                ["desbanir"] = Unban,
                ["unban"] = Unban,
                ["banidos"] = _ => List(Book.ActiveBans, "Ninguém banido.", e => $", {Until(e.Until)}"),
            };
        }

        ModerationBook Book => _session.Moderation;

        public void Execute(string line)
        {
            string text = line.Trim().TrimStart('/');
            if (text.Length == 0) return;
            (string command, string rest) = SplitWord(text);
            if (_commands.TryGetValue(command, out Action<string>? run)) run(rest);
            else _write($"Comando desconhecido: {command}. Digite \"ajuda\".");
        }

        void ListPlayers()
        {
            IReadOnlyList<KnownPlayer> players = _session.KnownPlayers;
            _write(players.Count == 0 ? "Ninguém no servidor." : $"{players.Count} no servidor:");
            foreach (KnownPlayer player in players) _write("  " + Describe(player));
            if (_session.RecentlyLeft.Count == 0) return;
            _write("Saíram há pouco:");
            foreach (KnownPlayer player in _session.RecentlyLeft) _write("  " + Describe(player));
        }

        string Describe(KnownPlayer player) => $"#{player.PlayerId} {player.Name} ({Code(player.Key)}){(Book.IsModerator(player.Key) ? ", moderador" : "")}";

        void Op(string text)
        {
            if (FindPlayer(text, wholeText: true, out _) is not { } player) return;
            if (Book.IsModerator(player.Key)) _write($"{player.Name} já é moderador.");
            else Report(_session.SetModerator(player.Key, player.Name, true), $"{player.Name} agora é moderador. O cargo é da chave {Code(player.Key)} e continua se ele trocar de nome.");
        }

        void Deop(string text)
        {
            if (FindEntry(Book.Moderators, text, "moderador") is not { } moderator) return;
            Report(_session.SetModerator(moderator.Target, moderator.TargetName, false), $"{moderator.TargetName} não é mais moderador.");
        }

        void Punish(ModerationAction action, string text)
        {
            if (FindPlayer(text, wholeText: false, out string rest) is not { } player) return;
            uint minutes = 0;
            if (action == ModerationAction.Ban)
            {
                (string word, string afterWord) = SplitWord(rest);
                if (ParseMinutes(word) is { } parsed) (minutes, rest) = (parsed, afterWord);
            }
            else if (_session.KnownPlayers.All(p => p.Key != player.Key))
            {
                _write($"{player.Name} já saiu.");
                return;
            }
            bool done = _session.PunishFromConsole(action, player, minutes, rest);
            Report(done, action == ModerationAction.Kick ? $"{player.Name} expulso."
                : $"{player.Name} banido, {Until(Book.BanOf(player.Key, null)?.Until)}. Para desfazer: desbanir {Code(player.Key)}");
        }

        void Unban(string text)
        {
            if (FindEntry(Book.ActiveBans, text, "banido") is not { } ban) return;
            Report(_session.Unban(ban), $"{ban.TargetName} pode entrar de novo.");
        }

        void Report(bool saved, string success) => _write(saved ? success : $"Nada mudou: não deu para gravar o histórico de moderação ({Book.LastFailure}).");

        /// <summary>Quem o texto indica, por número ou nome; o que vem depois do nome fica em <paramref name="rest"/>.</summary>
        KnownPlayer? FindPlayer(string text, bool wholeText, out string rest)
        {
            rest = "";
            if (text.StartsWith('#')) return FindByNumber(text, out rest);
            // Quem saiu há pouco entra na busca: sem isso, "banir Ana Paula" logo depois de ela sair acertaria a Ana.
            IReadOnlyList<KnownPlayer> connected = _session.KnownPlayers;
            List<KnownPlayer> found = connected.Concat(_session.RecentlyLeft.Where(left => connected.All(p => p.Key != left.Key)))
                .Where(p => p.Name.Equals(text, StringComparison.OrdinalIgnoreCase)
                    || (!wholeText && text.StartsWith(p.Name + " ", StringComparison.OrdinalIgnoreCase))).ToList();
            if (found.Count == 1 && connected.Contains(found[0]))
            {
                rest = text.Substring(found[0].Name.Length).Trim();
                return found[0];
            }
            _write(found.Count switch
            {
                0 => "Ninguém com esse nome está no servidor agora. \"jogadores\" mostra a lista.",
                1 => "Esse jogador já saiu; use o número: " + Describe(found[0]),
                _ => "Mais de um jogador combina; use o número: " + string.Join(", ", found.Select(Describe)),
            });
            return null;
        }

        KnownPlayer? FindByNumber(string text, out string rest)
        {
            (string number, rest) = SplitWord(text);
            KnownPlayer? player = ushort.TryParse(number.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out ushort id)
                ? _session.KnownPlayers.Concat(_session.RecentlyLeft).FirstOrDefault(p => p.PlayerId == id) : null;
            if (player == null) _write($"Nenhum jogador {number}. \"jogadores\" mostra a lista.");
            return player;
        }

        ModerationEntry? FindEntry(IEnumerable<ModerationEntry> entries, string text, string what)
        {
            if (text.StartsWith('#'))
            {
                if (FindByNumber(text, out _) is not { } player) return null;
                ModerationEntry? entry = entries.FirstOrDefault(e => e.Target == player.Key);
                if (entry == null) _write($"{player.Name} não está na lista: nenhum {what} com essa chave.");
                return entry;
            }
            List<ModerationEntry> found = entries.Where(e => e.TargetName.Equals(text, StringComparison.OrdinalIgnoreCase) || Code(e.Target) == text).ToList();
            if (found.Count == 1) return found[0];
            _write(found.Count == 0 ? $"Nenhum {what} com esse nome."
                : "Mais de um com esse nome; use o código: " + string.Join(", ", found.Select(e => Code(e.Target))));
            return null;
        }

        void List(IEnumerable<ModerationEntry> entries, string empty, Func<ModerationEntry, string> extra)
        {
            List<ModerationEntry> all = entries.ToList();
            if (all.Count == 0) _write(empty);
            foreach (ModerationEntry e in all)
                _write($"  {e.TargetName} ({Code(e.Target)}){extra(e)}, por {e.ActorName} em {Local(e.Utc)}{(e.Reason.Length > 0 ? $": {e.Reason}" : "")}");
        }

        static string Code(string key) => ServerIdentity.ShortFingerprintOf(key);

        static string Until(DateTime? until) => until is { } end ? $"até {Local(end)}" : "sem prazo";

        static string Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

        static (string Word, string After) SplitWord(string text)
        {
            int space = text.IndexOf(' ');
            return space < 0 ? (text, "") : (text.Substring(0, space), text.Substring(space + 1).Trim());
        }

        /// <summary>"30m", "12h" ou "7d" em minutos; null para qualquer outra palavra, que então é o começo do motivo.</summary>
        internal static uint? ParseMinutes(string word)
        {
            if (word.Length < 2 || !ushort.TryParse(word.AsSpan(0, word.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out ushort amount) || amount == 0)
                return null;
            return char.ToLowerInvariant(word[^1]) switch { 'm' => amount, 'h' => amount * 60u, 'd' => amount * 1440u, _ => null };
        }
    }
}
