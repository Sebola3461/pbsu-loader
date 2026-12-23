using System;
using System.Runtime.InteropServices;

namespace PbsuLoader
{
    static class SystemSleep
    {
        const uint Continuous = 0x80000000, SystemRequired = 0x00000001;

        [DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint flags);

        /// <summary>
        /// Impede o PC de dormir por inatividade enquanto <paramref name="work"/> roda; a tela ainda pode apagar.
        /// O pedido vale para a thread que chama, então o trabalho longo tem de rodar nela.
        /// </summary>
        public static void KeepAwakeDuring(Action work)
        {
            SetThreadExecutionState(Continuous | SystemRequired);
            try { work(); }
            finally { SetThreadExecutionState(Continuous); }
        }
    }
}
