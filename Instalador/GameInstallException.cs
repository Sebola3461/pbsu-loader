using System;

namespace PbsuLoader
{
    enum GameInstallError
    {
        InvalidFolder,
        FolderNotEmpty,
        NoWritePermission,
        NotEnoughSpace,
        UnsupportedDisk,
        FileUnavailable,
        AlreadyRunning,
        SourceBlocked,
        SourceChanged,
        NetworkFailure,
        CorruptPackage,
    }

    /// <summary>Falha prevista da instalação do jogo. A tela escolhe o texto e a saída pelo <see cref="Error"/>.</summary>
    sealed class GameInstallException : Exception
    {
        public GameInstallError Error { get; }

        public GameInstallException(GameInstallError error, string message, Exception inner = null) : base(message, inner)
        {
            Error = error;
        }
    }
}
