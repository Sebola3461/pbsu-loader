using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppMep;
using PBSLoaderCommonUtils;
using UnityEngine;

namespace PBSLoaderCommonInterface
{
    // Os botões do ajuste do banco andam em passos fixos (0,05 m, 0,5° e 1° de campo de visão). No ajuste fino o clique
    // do jogo roda inteiro e o Postfix devolve a câmera para uma fração do passo, gravando também nos campos que o
    // "Salvar" do jogo lê (posicaoMotorista*, tempFOVinterior). Assim a matemática do jogo não é copiada aqui.
    internal static class AjusteFinoBanco
    {
        internal const float Fator = 0.2f;
        internal static bool Ligado;

        internal struct Estado
        {
            public bool valido;
            public Vector3 pos;
            public Quaternion rot;
            public float px, py, pz, fov;
        }

        static Estado Ler()
        {
            if (!Ligado || Sdk.ModoSeguro) return default;
            var bus = MEPControlesBus.instance;
            var t = bus != null ? bus.containerCamF1 : null;
            if (t == null) return default;
            return new Estado
            {
                valido = true, pos = t.localPosition, rot = t.localRotation,
                px = bus.posicaoMotoristaPosX, py = bus.posicaoMotoristaPosY, pz = bus.posicaoMotoristaPosZ,
                fov = MepMobileControls.tempFOVinterior,
            };
        }

        static void ReduzirPosicao(Estado a)
        {
            if (!a.valido) return;
            var bus = MEPControlesBus.instance;
            var t = bus != null ? bus.containerCamF1 : null;
            if (t == null) return;
            t.localPosition = Vector3.Lerp(a.pos, t.localPosition, Fator);
            bus.posicaoMotoristaPosX = Mathf.Lerp(a.px, bus.posicaoMotoristaPosX, Fator);
            bus.posicaoMotoristaPosY = Mathf.Lerp(a.py, bus.posicaoMotoristaPosY, Fator);
            bus.posicaoMotoristaPosZ = Mathf.Lerp(a.pz, bus.posicaoMotoristaPosZ, Fator);
        }

        // O jogo guarda o giro como componente do quaternion local: o horizontal em RotY (q.y), o vertical em RotX (q.x).
        static void ReduzirGiro(Estado a, bool horizontal)
        {
            if (!a.valido) return;
            var bus = MEPControlesBus.instance;
            var t = bus != null ? bus.containerCamF1 : null;
            if (t == null) return;
            var q = Quaternion.SlerpUnclamped(a.rot, t.localRotation, Fator);
            t.localRotation = q;
            if (horizontal) bus.posicaoMotoristaRotY = q.y;
            else bus.posicaoMotoristaRotX = q.x;
        }

        static void ReduzirFov(Estado a)
        {
            if (!a.valido) return;
            MepMobileControls.tempFOVinterior = Mathf.Lerp(a.fov, MepMobileControls.tempFOVinterior, Fator);
            MepMobileControls.instance?.SetFovInterno();
        }

        static MethodBase Metodo(string nome) => AccessTools.Method(typeof(MepMobileControls), nome);

        [HarmonyPatch]
        static class PatchPosicao
        {
            static IEnumerable<MethodBase> TargetMethods() => new[]
            {
                Metodo(nameof(MepMobileControls.BtAjusteBancoVaiProsLados)),
                Metodo(nameof(MepMobileControls.BtAjusteBancoCimaBaixo)),
                Metodo(nameof(MepMobileControls.BtAjusteBancoFrenteTras)),
            };
            static void Prefix(out Estado __state) => __state = Ler();
            static void Postfix(Estado __state) => ReduzirPosicao(__state);
        }

        [HarmonyPatch(typeof(MepMobileControls), nameof(MepMobileControls.BtAjusteBancoGiroHorizontal))]
        static class PatchGiroHorizontal
        {
            static void Prefix(out Estado __state) => __state = Ler();
            static void Postfix(Estado __state) => ReduzirGiro(__state, horizontal: true);
        }

        [HarmonyPatch(typeof(MepMobileControls), nameof(MepMobileControls.BtAjusteBancoGiroVertical))]
        static class PatchGiroVertical
        {
            static void Prefix(out Estado __state) => __state = Ler();
            static void Postfix(Estado __state) => ReduzirGiro(__state, horizontal: false);
        }

        [HarmonyPatch(typeof(MepMobileControls), nameof(MepMobileControls.BtAjusteBancoFOV))]
        static class PatchFov
        {
            static void Prefix(out Estado __state) => __state = Ler();
            static void Postfix(Estado __state) => ReduzirFov(__state);
        }
    }
}
