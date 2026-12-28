using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

namespace PBSLoaderCommonUtils.Entrada
{
    /// <summary>
    /// Suspende os controles de teclado do jogo (Rewired) enquanto algum mod precisa do teclado: um painel que
    /// usa teclas (ex.: ajustar espelhos pelo teclado numérico sem ligar a seta) ou o jogador digitando num campo
    /// de texto. Mesmo contrato do <see cref="Mouse"/>: chame a cada frame; quem para de pedir sai sozinho.
    /// Teclas que scripts do jogo leem direto do Input não passam pelo Rewired e continuam valendo; para cortá-las também,
    /// use <see cref="BloquearTeclasDiretas"/>.
    /// </summary>
    public static class Teclado
    {
        static readonly Dictionary<string, int> _pedidos = new();
        static readonly Dictionary<string, int> _bloqueios = new();
        static Il2CppRewired.Player _suspenso;
        static bool _keyboardChecked;

        public static void SuspenderJogo(string dono, bool precisa = true)
        {
            if (precisa) _pedidos[dono] = Time.frameCount;
            else _pedidos.Remove(dono);
        }

        /// <summary>Os controles de teclado do jogo estão suspensos agora.</summary>
        public static bool JogoSuspenso => _suspenso != null;

        /// <summary>
        /// Além do <see cref="SuspenderJogo"/>, corta as teclas que os scripts do jogo leem direto do Input (câmera nos
        /// números, portas, Esc que fecha o jogo). Para quem digita texto com o ônibus na tela, como o chat. Chame a cada
        /// quadro; enquanto vale, leia as teclas do seu campo por <see cref="TeclaDesceu"/>.
        /// </summary>
        public static void BloquearTeclasDiretas(string dono, bool precisa = true)
        {
            if (precisa)
            {
                TeclasDiretas.Instalar();
                _bloqueios[dono] = Time.frameCount;
                _pedidos[dono] = Time.frameCount;
                TeclasDiretas.Bloqueando = true;
            }
            else
            {
                _bloqueios.Remove(dono);
                _pedidos.Remove(dono);
            }
        }

        /// <summary>Tecla que desceu neste quadro, inclusive com <see cref="BloquearTeclasDiretas"/> ligado.</summary>
        public static bool TeclaDesceu(KeyCode tecla) => TeclasDiretas.Desceu(tecla);

        /// <summary>Tecla apertada agora, inclusive com <see cref="BloquearTeclasDiretas"/> ligado.</summary>
        public static bool TeclaSegurada(KeyCode tecla) => TeclasDiretas.Segurada(tecla);

        /// <summary>Oculta temporariamente LeftAlt/RightAlt das leituras diretas do jogo usando o gancho único do SDK.</summary>
        public static void OcultarAlt(bool ocultar)
        {
            if (ocultar) TeclasDiretas.Instalar();
            TeclasDiretas.OcultandoAlt = ocultar;
        }

        static bool Pedindo() => Vigente(_pedidos);

        static bool Vigente(Dictionary<string, int> pedidos)
        {
            int f = Time.frameCount;
            foreach (var kv in pedidos) if (f - kv.Value <= 1) return true;
            return false;
        }

        internal static void Aplicar()
        {
            TeclasDiretas.Bloqueando = Vigente(_bloqueios);
            bool querer = Pedindo() || Atalhos.Digitando();
            try
            {
                if (!_keyboardChecked) RepairKeyboard();
                if (querer && _suspenso == null)
                {
                    var p = TeclasDoJogo.Jogador();
                    if (p == null) return;
                    p.controllers.hasKeyboard = false;
                    _suspenso = p;
                }
                else if (!querer && _suspenso != null)
                {
                    var p = _suspenso;
                    _suspenso = null;
                    if (!p.WasCollected) p.controllers.hasKeyboard = true;
                }
            }
            catch (Exception e)
            {
                _suspenso = null;
                MelonLogger.Warning("[Teclado] " + e.Message);
            }
        }

        // Nada no jogo tira o teclado do jogador, nem a tela de controles o devolve: desligado sem pedido de um mod é
        // sempre resto gravado no registro por uma sessão anterior.
        static void RepairKeyboard()
        {
            if (_suspenso != null || !Il2CppRewired.ReInput.isReady) return;
            var player = TeclasDoJogo.Jogador();
            if (player == null) return;
            _keyboardChecked = true;
            if (player.controllers.hasKeyboard) return;
            player.controllers.hasKeyboard = true;
            SavedControls.SaveAssignments();
            MelonLogger.Msg("[Teclado] o teclado estava desligado nos controles salvos do jogo; religado");
        }

        /// <summary>Devolve o teclado só durante a gravação dos controles. Falso se não havia suspensão.</summary>
        internal static bool RestoreForSaving()
        {
            if (_suspenso == null || _suspenso.WasCollected) return false;
            _suspenso.controllers.hasKeyboard = true;
            return true;
        }

        internal static void SuspendAfterSaving()
        {
            if (_suspenso != null && !_suspenso.WasCollected) _suspenso.controllers.hasKeyboard = false;
        }

        // Ao trocar de cena o Player pode ser outro: devolve o teclado ao antigo antes.
        internal static void CenaMudou()
        {
            _keyboardChecked = false;
            TeclasDiretas.Bloqueando = false;
            TeclasDiretas.OcultandoAlt = false;
            if (_suspenso == null) return;
            try { if (!_suspenso.WasCollected) _suspenso.controllers.hasKeyboard = true; } catch { }
            _suspenso = null;
        }
    }
}
