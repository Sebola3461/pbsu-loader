namespace PBSLoaderCommonInterface
{
    // Canto superior esquerdo da partida, de cima para baixo: a seta do menu lateral, os botões dos mods e o que vem
    // depois (retrovisor virtual, painéis). Medidas na tela de referência de 1920x1080.
    internal static class TripButtonLayout
    {
        internal const float Margin = 24f, ButtonSize = 44f, Gap = 8f;
        const float ContentGap = 16f;

        internal static float FirstButtonTop => Margin + ButtonSize + Gap;

        internal static float ContentTop(int visibleButtons) =>
            Margin + ButtonSize + ContentGap + visibleButtons * (ButtonSize + Gap);
    }
}
