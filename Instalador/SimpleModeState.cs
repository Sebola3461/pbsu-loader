namespace PbsuLoader
{
    enum SimpleStep { Checking, ChooseFolder, Installing, Preparing, NeedsPreparation, Ready }

    /// <summary>Espaço para instalar numa pasta. <see cref="Available"/> é null quando o disco não pôde ser lido.</summary>
    sealed class FolderSpace
    {
        public long Required, Downloaded, PackageSize;
        public long? Available;

        public bool Fits => Available == null || Available >= Required;
    }

    /// <summary>Retrato da tela inicial num momento. O controlador troca o objeto inteiro; ninguém altera um já publicado.</summary>
    sealed class SimpleModeState
    {
        public SimpleStep Step = SimpleStep.Checking;
        /// <summary>Pasta onde instalar ou, depois de achado, a do jogo.</summary>
        public string Folder;
        public FolderSpace Space;
        public SetupStatus Setup;

        public GameInstallPhase Phase;
        public long Done, Total;
        public double? BytesPerSecond;
        public System.TimeSpan? Remaining;
        public bool Stopping;

        /// <summary>Chave do texto do erro, ou null.</summary>
        public string ErrorKey;
        public string ErrorDetail;

        public bool IsBusy => Step == SimpleStep.Checking || Step == SimpleStep.Installing || Step == SimpleStep.Preparing;

        public SimpleModeState Copy() => (SimpleModeState)MemberwiseClone();
    }
}
