using HarmonyLib;
using Il2CppRewired.Data;
using UnityEngine;

namespace PBSLoaderCommonUtils.Entrada
{
    /// <summary>
    /// Vínculo dos controles com o jogador que o Rewired grava no registro. Ele grava sozinho quando um controle conecta ou
    /// desconecta, inclusive com o teclado suspenso pelo <see cref="Teclado"/>, e lê de volta na próxima abertura do jogo.
    /// </summary>
    internal static class SavedControls
    {
        static UserDataStore_PlayerPrefs Store() =>
            Il2CppRewired.ReInput.userDataStore?.TryCast<UserDataStore_PlayerPrefs>();

        internal static bool SaveAssignments() => Store()?.SaveControllerAssignments() ?? false;

        /// <summary>O JSON gravado, vazio se o jogo ainda não gravou.</summary>
        internal static string ReadAssignments()
        {
            var store = Store();
            return store == null ? "" : PlayerPrefs.GetString(store.playerPrefsKey_controllerAssignments, "");
        }

        [HarmonyPatch(typeof(UserDataStore_PlayerPrefs), nameof(UserDataStore_PlayerPrefs.SaveControllerAssignments))]
        static class SaveAssignmentsPatch
        {
            static void Prefix(out bool __state) => __state = Teclado.RestoreForSaving();

            static void Finalizer(bool __state)
            {
                if (__state) Teclado.SuspendAfterSaving();
            }
        }
    }
}
