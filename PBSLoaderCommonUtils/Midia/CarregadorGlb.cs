using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PBSLoaderCommonUtils.Midia
{
    // Cargas glTF pelo CarregaGLB do jogo (o mesmo componente que monta ônibus e tiles) e os patches que alimentam
    // Ganchos.ModeloGlbPedido/ModeloGlbCarregou. O Piglet avança por quadro dentro do CarregaGLB.Update.
    internal static class CarregadorGlb
    {
        sealed class Carga
        {
            internal CarregaGLB Carregador;
            internal Action<GameObject> Pronto;
            internal string Caminho;
            internal float Inicio;
        }

        // Um modelo grande leva segundos; o limite só existe para não segurar a carga para sempre se o Piglet abortar
        // sem chamar OnComplete nem Fudeu.
        const float LimiteS = 120f;

        static readonly List<Carga> _cargas = new();
        // Caminho efetivo de cada CarregaGLB em andamento (OnComplete não recebe o caminho). O carregador fica junto
        // para podar os que morreram sem OnComplete (troca de cena no meio).
        static readonly Dictionary<IntPtr, (CarregaGLB Carregador, string Caminho)> _caminhos = new();
        static readonly HashSet<IntPtr> _falhas = new();

        internal static bool EhGltf(string caminho) =>
            caminho.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) || caminho.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase);

        internal static void Iniciar(string caminho, Action<GameObject> pronto)
        {
            var go = new GameObject("PBSU_carregador_glb");
            var c = go.AddComponent<CarregaGLB>();
            _cargas.Add(new Carga { Carregador = c, Pronto = pronto, Caminho = caminho, Inicio = Time.realtimeSinceStartup });
            c.StartCoroutine(c.CarregaModelo(caminho));
        }

        internal static void Quadro()
        {
            for (int i = _cargas.Count - 1; i >= 0; i--)
            {
                var k = _cargas[i];
                GameObject modelo = null;
                bool vivo = k.Carregador != null && !k.Carregador.WasCollected;
                IntPtr ptr = vivo ? k.Carregador.Pointer : IntPtr.Zero;
                if (vivo && k.Carregador.jaTerminouEssaCaralha) modelo = k.Carregador._model;
                else if (vivo && !_falhas.Contains(ptr) && Time.realtimeSinceStartup - k.Inicio < LimiteS) continue;

                _cargas.RemoveAt(i);
                if (ptr != IntPtr.Zero) { _falhas.Remove(ptr); _caminhos.Remove(ptr); }
                if (modelo == null) MelonLogger.Warning($"[Midia] modelo glTF não carregou: {k.Caminho}");
                else if (vivo && modelo.transform.IsChildOf(k.Carregador.transform)) modelo.transform.SetParent(null, true);
                if (vivo) Object.Destroy(k.Carregador.gameObject);
                var pronto = k.Pronto;
                Sdk.Seguro(() => pronto(modelo), "Midia.Modelo " + Path.GetFileName(k.Caminho));
            }
        }

        // CarregaModelo só monta o iterador; o arquivo é lido quando a corrotina começa. Trocar o campo do iterador
        // aqui equivale a um Prefix que troca o argumento, sem depender de ref string no trampolim do Il2CppInterop.
        [HarmonyPatch(typeof(CarregaGLB), nameof(CarregaGLB.CarregaModelo))]
        static class PatchPedido
        {
            static void Postfix(CarregaGLB __instance, string caminho, Il2CppSystem.Collections.IEnumerator __result)
            {
                if (__instance == null || __result == null) return;
                string final = caminho;
                try
                {
                    final = Ganchos.AvisarModeloGlbPedido(caminho);
                    if (!ReferenceEquals(final, caminho) && !TrocarCaminho(__result, final)) final = caminho;
                }
                catch (Exception e) { Sdk.Registrar(e, "Ganchos.ModeloGlbPedido"); final = caminho; }
                if (_caminhos.Count > 256) PodarMortos();
                _caminhos[__instance.Pointer] = (__instance, final);
            }
        }

        // O nome do iterador (_CarregaModelo_d__3) é gerado pelo compilador e pode mudar numa versão nova do jogo. Num
        // método à parte, o tipo ausente vira exceção aqui dentro (registrada no try de quem chama) em vez de quebrar o
        // JIT do Postfix, que roda em toda carga de ônibus e tile.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool TrocarCaminho(Il2CppSystem.Collections.IEnumerator iterador, string caminho)
        {
            var it = iterador.TryCast<CarregaGLB._CarregaModelo_d__3>();
            if (it == null) return false;
            it.caminho = caminho;
            return true;
        }

        static void PodarMortos()
        {
            var mortos = new List<IntPtr>();
            foreach (var kv in _caminhos)
                if (kv.Value.Carregador == null || kv.Value.Carregador.WasCollected) mortos.Add(kv.Key);
            foreach (var p in mortos) _caminhos.Remove(p);
        }

        static string CaminhoDe(CarregaGLB c) => _caminhos.TryGetValue(c.Pointer, out var v) ? v.Caminho : null;

        [HarmonyPatch(typeof(CarregaGLB), "OnComplete")]
        static class PatchCarregou
        {
            static void Postfix(CarregaGLB __instance, GameObject importedModel)
            {
                if (__instance == null) return;
                var caminho = CaminhoDe(__instance);
                if (!Possui(__instance.Pointer)) _caminhos.Remove(__instance.Pointer);
                Ganchos.AvisarModeloGlbCarregou(importedModel, caminho ?? "");
            }
        }

        [HarmonyPatch(typeof(CarregaGLB), "Fudeu")]
        static class PatchFalhou
        {
            static void Postfix(CarregaGLB __instance, Il2CppSystem.Exception merda)
            {
                if (__instance == null) return;
                var caminho = CaminhoDe(__instance);
                MelonLogger.Warning($"[Midia] Piglet falhou ao importar {caminho ?? "?"}: {merda?.Message}");
                if (Possui(__instance.Pointer)) _falhas.Add(__instance.Pointer);
                else _caminhos.Remove(__instance.Pointer);
            }
        }

        static bool Possui(IntPtr ptr)
        {
            foreach (var k in _cargas)
                if (k.Carregador != null && !k.Carregador.WasCollected && k.Carregador.Pointer == ptr) return true;
            return false;
        }
    }
}
