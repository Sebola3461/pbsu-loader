using System;
using System.Collections.Generic;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Entrada;

namespace PBSLoaderCommonInterface
{
    /// <summary>
    /// Botões só de ícone que ficam na tela durante a partida, abaixo da seta do menu lateral. Somem com o menu aberto.
    /// <code>TripButtons.Add(atalhoDaFoto, "\uE722", () => _ligado);</code>
    /// </summary>
    public static class TripButtons
    {
        internal sealed class Entry
        {
            internal Atalho Shortcut;
            internal string Icon;
            internal Func<bool> Visible;

            internal bool IsVisible()
            {
                if (Visible == null) return true;
                try { return Visible(); }
                catch (Exception error) { Sdk.Registrar(error, "TripButtons " + Shortcut.Chave); return false; }
            }
        }

        static readonly List<Entry> _entries = new();

        internal static IReadOnlyList<Entry> Entries => _entries;
        internal static int VisibleCount { get; set; }
        internal static float ContentTop => TripButtonLayout.ContentTop(VisibleCount);

        /// <summary>
        /// Acrescenta o botão de um atalho com ação: o clique roda a ação, e a dica mostra o nome e a tecla dele. Chame no
        /// OnLateInitializeMelon; um botão acrescentado no meio da partida só aparece na próxima. Repetir o atalho troca o
        /// botão.
        /// </summary>
        /// <param name="shortcut">Atalho já registrado, com ação.</param>
        /// <param name="icon">Caractere da Segoe Fluent Icons.</param>
        /// <param name="visible">Lido a cada quadro da partida; null deixa o botão sempre visível.</param>
        public static void Add(Atalho shortcut, string icon, Func<bool> visible = null)
        {
            if (shortcut == null) throw new ArgumentNullException(nameof(shortcut));
            if (!shortcut.TemAcao) throw new ArgumentException("o atalho precisa ter uma ação", nameof(shortcut));
            if (string.IsNullOrEmpty(icon)) throw new ArgumentException("ícone vazio", nameof(icon));
            _entries.RemoveAll(entry => entry.Shortcut.Chave == shortcut.Chave);
            _entries.Add(new Entry { Shortcut = shortcut, Icon = icon, Visible = visible });
        }
    }
}
