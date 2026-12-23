using System;
using System.Collections.Generic;
using System.Linq;

namespace PbsuLoader
{
    enum SimpleAction { None, Retry, Install, InstallFromZip, LocateGame, PrepareAndPlay, Play, Cancel, ChooseMods, UpdateEverything, RollBack, CreateShortcut }

    struct ScreenButton
    {
        public string Text;
        public SimpleAction Action;
        public bool Enabled;
    }

    /// <summary>O que a tela inicial mostra para um estado, já no idioma do jogador. Sem controles, para os testes lerem.</summary>
    sealed class SimpleModeScreen
    {
        public string Kicker, Title, Message, Folder, FolderNote, ProgressText, Error;
        public bool FolderNoteIsProblem, CanChangeFolder, ShowsProgress;
        /// <summary>De 0 a 1, ou null quando não há como medir.</summary>
        public double? Progress;
        public ScreenButton Primary;
        public IReadOnlyList<ScreenButton> Links = new ScreenButton[0];

        public static SimpleModeScreen From(SimpleModeState state, LauncherText text)
        {
            var screen = Create(state, text);
            screen.Kicker = text[state.Step == SimpleStep.ChooseFolder || state.Step == SimpleStep.Installing ? "kicker.install" : "kicker.launcher"];
            if (state.ErrorKey != null) screen.Error = text.Format(state.ErrorKey, state.ErrorDetail);
            return screen;
        }

        static SimpleModeScreen Create(SimpleModeState state, LauncherText text)
        {
            switch (state.Step)
            {
                case SimpleStep.ChooseFolder: return ChooseFolder(state, text);
                case SimpleStep.Installing: return Installing(state, text);
                case SimpleStep.Preparing: return Preparing(state, text);
                case SimpleStep.NeedsPreparation: return NeedsPreparation(state, text);
                case SimpleStep.Ready: return Ready(state, text);
                default: return new SimpleModeScreen { Title = text["checking.title"], Message = text["checking.message"], ShowsProgress = true };
            }
        }

        static ScreenButton Button(LauncherText text, string key, SimpleAction action, bool enabled = true)
            => new ScreenButton { Text = text[key], Action = action, Enabled = enabled };

        static SimpleModeScreen ChooseFolder(SimpleModeState state, LauncherText text)
        {
            var haveGame = Button(text, "link.have_game", SimpleAction.LocateGame);
            var screen = new SimpleModeScreen { Title = text["choose.title"], Message = text["choose.message"], Folder = state.Folder };
            if (state.Folder == null || state.Space == null)
            {
                screen.Primary = Button(text, "action.retry", SimpleAction.Retry);
                return screen;
            }
            if (state.Space.Required == 0)
            {
                screen.Message = text["choose.no_package"];
                screen.Primary = Button(text, "link.have_game", SimpleAction.LocateGame);
                screen.Folder = null;
                return screen;
            }
            bool resumes = state.Space.Downloaded > 0;
            if (resumes) screen.Message = text.Format("choose.resume_message", text.Size(state.Space.Downloaded), text.Size(state.Space.PackageSize));
            screen.CanChangeFolder = true;
            screen.FolderNote = SpaceNote(state.Space, text);
            screen.FolderNoteIsProblem = !state.Space.Fits;
            screen.Primary = Button(text, resumes ? "action.resume" : "action.install", SimpleAction.Install, state.Space.Fits);
            screen.Links = new[] { haveGame, Button(text, "link.have_zip", SimpleAction.InstallFromZip) };
            return screen;
        }

        static string SpaceNote(FolderSpace space, LauncherText text)
        {
            string required = text.Size(space.Required);
            if (space.Available == null) return text.Format("choose.space_unknown", required);
            return text.Format(space.Fits ? "choose.space" : "choose.space_short", required, text.Size(space.Available.Value));
        }

        static SimpleModeScreen Installing(SimpleModeState state, LauncherText text)
        {
            bool downloading = state.Phase == GameInstallPhase.Downloading;
            string title = downloading ? "install.downloading"
                : state.Phase == GameInstallPhase.Verifying ? "install.verifying" : "install.extracting";
            return new SimpleModeScreen
            {
                Title = text[title],
                Message = text[downloading ? "install.download_hint" : "install.files_hint"],
                Folder = state.Folder,
                ShowsProgress = true,
                Progress = Fraction(state),
                ProgressText = InstallProgress(state, text),
                Primary = Button(text, state.Stopping ? "install.stopping" : downloading ? "action.pause" : "action.cancel", SimpleAction.Cancel, !state.Stopping),
            };
        }

        static double? Fraction(SimpleModeState state) => state.Total > 0 ? Math.Min(1, (double)state.Done / state.Total) : (double?)null;

        static string InstallProgress(SimpleModeState state, LauncherText text)
        {
            if (state.Total == 0) return "";
            var parts = new List<string> { text.Format("progress.size", text.Size(state.Done), text.Size(state.Total)) };
            if (state.Phase == GameInstallPhase.Downloading && state.BytesPerSecond != null) parts.Add(text.Speed(state.BytesPerSecond.Value));
            if (state.Remaining != null) parts.Add(text.Remaining(state.Remaining.Value));
            return string.Join("  ·  ", parts);
        }

        static SimpleModeScreen Preparing(SimpleModeState state, LauncherText text) => new SimpleModeScreen
        {
            Title = text["preparing.title"],
            Message = text[state.Stopping ? "preparing.closing" : "preparing.message"],
            Folder = state.Folder,
            ShowsProgress = true,
            Progress = Fraction(state),
            ProgressText = state.Total > 0 ? text.Format("progress.steps", state.Done, state.Total) : "",
        };

        static SimpleModeScreen NeedsPreparation(SimpleModeState state, LauncherText text)
        {
            var setup = state.Setup;
            bool isUpdate = setup != null && setup.IsPlayable;
            var links = new List<ScreenButton>();
            if (setup != null && setup.MelonInstalled)
            {
                links.Add(Button(text, "link.play_without_update", SimpleAction.Play));
                links.Add(Button(text, "link.choose_mods", SimpleAction.ChooseMods));
            }
            links.Add(Button(text, "link.other_folder", SimpleAction.LocateGame));
            return new SimpleModeScreen
            {
                Title = text[isUpdate ? "prepare.update_title" : "prepare.title"],
                Message = PreparationMessage(setup, text),
                Folder = state.Folder,
                FolderNote = VersionNote(setup, text),
                FolderNoteIsProblem = true,
                Primary = Button(text, isUpdate ? "action.update" : "action.prepare", SimpleAction.PrepareAndPlay),
                Links = links,
            };
        }

        static string PreparationMessage(SetupStatus setup, LauncherText text)
        {
            if (setup == null) return text["prepare.message_unknown"];
            var lines = new List<string>();
            var names = setup.Pending.Select(e => e.Mod.Nome).ToList();
            if (setup.NeedsMelon) names.Insert(0, "MelonLoader");
            if (names.Count > 0) lines.Add(text.Format("prepare.message", string.Join(", ", names)));
            if (setup.Unavailable.Count > 0) lines.Add(text.Format("prepare.unavailable", string.Join(", ", setup.Unavailable)));
            return string.Join("\n", lines);
        }

        static string HeldNote(SetupStatus setup, LauncherText text)
        {
            var names = setup.Held.Select(e => e.Mod.Nome).ToList();
            if (setup.HoldsMelon) names.Insert(0, "MelonLoader");
            return text.Format("ready.held", string.Join(", ", names), Instalacao.ReplacedFilesFolder.TrimEnd('/').Replace('/', '\\'));
        }

        static string VersionNote(SetupStatus setup, LauncherText text)
            => setup != null && setup.GameVersion == null ? text["game.unknown_version"] : null;

        static SimpleModeScreen Ready(SimpleModeState state, LauncherText text)
        {
            var setup = state.Setup ?? new SetupStatus { HasShortcut = true };
            var lines = new List<string> { setup.HoldsUpdates ? HeldNote(setup, text) : text["ready.message"] };
            if (setup.FirstLaunchPending) lines.Add(text["ready.first_launch"]);
            if (setup.HasShortcut) lines.Add(text["ready.shortcut"]);
            var links = new List<ScreenButton> { Button(text, "link.choose_mods", SimpleAction.ChooseMods) };
            if (setup.HoldsUpdates) links.Add(Button(text, "link.update_everything", SimpleAction.UpdateEverything));
            if (setup.CanRollBack) links.Add(Button(text, "link.roll_back", SimpleAction.RollBack));
            if (!setup.HasShortcut) links.Add(Button(text, "link.create_shortcut", SimpleAction.CreateShortcut));
            links.Add(Button(text, "link.other_folder", SimpleAction.LocateGame));
            return new SimpleModeScreen
            {
                Title = text["ready.title"],
                Message = string.Join("\n", lines),
                Folder = state.Folder,
                FolderNote = VersionNote(state.Setup, text),
                FolderNoteIsProblem = true,
                Primary = Button(text, "action.play", SimpleAction.Play),
                Links = links,
            };
        }
    }
}
