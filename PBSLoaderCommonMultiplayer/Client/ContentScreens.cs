using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PBSLoaderCommonInterface;
using PBSLoaderCommonMultiplayer.Protocol.Content;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonMultiplayer.Client
{
    internal sealed record ContentRow(ContentKind Kind, string Name, string ItemName, string ManifestSha256, long TotalBytes, CatalogVehicle? Vehicle);

    internal sealed class ContentScreens
    {
        /// <summary>Acima disso o download pede confirmação com o tamanho e o espaço livre.</summary>
        internal const long ConfirmAboveBytes = 100L << 20;

        readonly Func<ContentSession?> _session;
        readonly Func<ContentRow, string?, string?> _enterLine;
        string? _enterError;
        ContentCatalog? _rowsOf;
        ContentRow? _mapRow;
        IReadOnlyList<ContentRow> _vehicleRows = Array.Empty<ContentRow>();
        bool _inSessionMode;
        bool _showDrivingOptions;

        /// <summary><paramref name="enterLine"/> leva o ônibus e a pintura escolhidos para a tela de linha; devolve o motivo se não der.</summary>
        internal ContentScreens(Func<ContentSession?> session, Action backToServers, Func<ContentRow, string?, string?> enterLine)
        {
            _session = session;
            _enterLine = enterLine;
            Vehicles = BuildVehicles(backToServers);
            Skins = BuildSkins();
        }

        internal TelaCheia Vehicles { get; }

        internal TelaCheia Skins { get; }

        /// <summary>Quando verdadeiro, as telas estão abertas durante uma partida ativa para trocar ônibus sem desconectar.</summary>
        internal bool InSessionMode
        {
            get => _inSessionMode;
            set
            {
                _inSessionMode = value;
                ConfigureChrome();
            }
        }

        void ConfigureChrome()
        {
            if (_inSessionMode)
            {
                Vehicles.Titulo = UiText.Get("mp.room.switch_bus");
                Vehicles.Trilha = UiText.Get("mp.room.trail_switch");
                Vehicles.Etapas = null;
                Skins.Titulo = UiText.Get("mp.room.switch_skin");
                Skins.Trilha = UiText.Get("mp.room.trail_switch");
                Skins.Etapas = null;
            }
            else
            {
                Vehicles.Titulo = UiText.Get("mp.content.pick_bus");
                Vehicles.Trilha = UiText.Get("mp.content.trail");
                Vehicles.Etapas = ServerScreen.Steps;
                Skins.Titulo = UiText.Get("mp.pick_skin");
                Skins.Trilha = UiText.Get("mp.content.trail");
                Skins.Etapas = ServerScreen.Steps;
            }
        }

        internal ContentRow? SelectedVehicle { get; set; }

        internal string? SelectedSkin { get; set; }

        ContentSession? Session => _session();

        internal ContentRow? MapRow
        {
            get
            {
                SyncCatalog();
                return _mapRow;
            }
        }

        internal IReadOnlyList<ContentRow> VehicleRows()
        {
            SyncCatalog();
            return _vehicleRows;
        }

        internal IReadOnlyList<string> SkinRows() =>
            SelectedVehicle?.Vehicle?.Skins ?? (IReadOnlyList<string>)Array.Empty<string>();

        void SyncCatalog()
        {
            ContentCatalog? catalog = Session?.Catalog;
            if (catalog == _rowsOf) return;
            _rowsOf = catalog;
            if (catalog == null)
            {
                _mapRow = null;
                _vehicleRows = Array.Empty<ContentRow>();
                SelectedVehicle = null;
                SelectedSkin = null;
                return;
            }
            _mapRow = new ContentRow(ContentKind.Map, catalog.Map.Name, catalog.Map.Name, catalog.Map.ManifestSha256, catalog.Map.TotalBytes, null);
            _vehicleRows = catalog.Vehicles
                .Select(v => new ContentRow(ContentKind.Bus, v.DisplayName, v.Folder, v.ManifestSha256, v.TotalBytes, v))
                .ToList();
            SelectedVehicle = null;
            SelectedSkin = null;
            if (_vehicleRows.Count > 0) SelectVehicle(_vehicleRows[0]);
        }

        internal void SelectVehicle(ContentRow row)
        {
            SelectedVehicle = row;
            _enterError = null;
            if (row.Vehicle != null)
            {
                SelectedSkin = row.Vehicle.Skins.Count > 0 ? row.Vehicle.Skins[0] : null;
                Session?.Plan(row.Kind, row.ManifestSha256, row.ItemName);
                Session?.Preview(row.Vehicle);
            }
            else
            {
                SelectedSkin = null;
            }
        }

        internal void SelectSkin(string skin)
        {
            SelectedSkin = skin;
            _enterError = null;
            if (SelectedVehicle?.Vehicle != null) Session?.SkinPreview(SelectedVehicle.Vehicle, skin);
        }

        TelaCheia BuildVehicles(Action backToServers)
        {
            TelaCheia screen = Telas.Criar(PBSLoaderCommonMultiplayerMod.ModName, "veiculo", UiText.Get("mp.content.pick_bus"));
            screen.Trilha = UiText.Get("mp.content.trail");
            screen.Etapas = ServerScreen.Steps;
            screen.Etapa = 1;
            screen.Lista(VehicleRows, r => r.Name, SelectVehicle, r => r == SelectedVehicle, RowSummary,
                    UiText.Get("mp.content.no_buses"), busca: true)
                .Situacao(() => Session?.LoadingCatalog == true ? UiText.Get("mp.content.reading") : null, () => Session?.CatalogError,
                    () => Session?.LoadCatalog())
                .Previa(() => PreviewOf(SelectedVehicle), () => PreviewNote(SelectedVehicle))
                .Resumo(() => BuildVehicleHero(SelectedVehicle), UiText.Get("fullscreen.preview"))
                .Voltar(() =>
                {
                    if (InSessionMode)
                    {
                        InSessionMode = false;
                        screen.Fechar();
                    }
                    else
                    {
                        backToServers();
                    }
                })
                .Avancar(VehicleActionLabel, VehicleActionEnabled, VehicleAction)
                .Status(VehicleStatus);
            BuildVehicleDetails(screen.Detalhes);
            return screen;
        }

        TelaCheia BuildSkins()
        {
            TelaCheia screen = Telas.Criar(PBSLoaderCommonMultiplayerMod.ModName, "pintura", UiText.Get("mp.pick_skin"));
            screen.Trilha = UiText.Get("mp.content.trail");
            screen.Etapas = ServerScreen.Steps;
            screen.Etapa = 2;
            screen.Lista(SkinRows, SkinDisplayName, SelectSkin, s => s == SelectedSkin, SkinDetail,
                    UiText.Get("mp.content.no_skins"), busca: true)
                .Previa(SkinPreviewTexture, () => PreviewNote(SelectedVehicle))
                .Resumo(BuildSkinHero, UiText.Get("select.paint"))
                .Voltar(() => Vehicles.Abrir())
                .Avancar(() => InSessionMode ? UiText.Get("mp.room.switch_bus") : UiText.Get("mp.choose_line"), () => SelectedVehicle != null && SelectedSkin != null, SkinAction)
                .Status(SkinStatus);
            BuildSkinDetails(screen.Detalhes);
            return screen;
        }

        string? MapAlertMessage()
        {
            ContentRow? map = MapRow;
            ItemState? state = map == null ? null : StateOf(map);
            if (map == null || state == null || state.Installed || state.Downloading) return null;
            if (state.Error != null) return state.Error;
            if (state.Plan != null && Session != null && Session.FreeBytes > 0 && state.Plan.Fetch.BytesToDownload > Session.FreeBytes)
                return UiText.Format("mp.content.map_no_space", Bytes(state.Plan.Fetch.BytesToDownload), Bytes(Session.FreeBytes));
            return UiText.Get("mp.content.map_required_body");
        }

        NivelAlerta MapAlertLevel()
        {
            ContentRow? map = MapRow;
            ItemState? state = map == null ? null : StateOf(map);
            if (state?.Error != null) return NivelAlerta.Perigo;
            if (state?.Plan != null && Session != null && Session.FreeBytes > 0 && state.Plan.Fetch.BytesToDownload > Session.FreeBytes)
                return NivelAlerta.Perigo;
            return NivelAlerta.Aviso;
        }

        string MapAlertTitle()
        {
            ContentRow? map = MapRow;
            ItemState? state = map == null ? null : StateOf(map);
            if (state?.Error != null) return UiText.Get("mp.content.map_error");
            if (state?.Plan != null && Session != null && Session.FreeBytes > 0 && state.Plan.Fetch.BytesToDownload > Session.FreeBytes)
                return UiText.Get("mp.content.no_space");
            return UiText.Get("mp.content.map_required");
        }

        void BuildVehicleDetails(Painel details)
        {
            details
                .Se(() => InSessionMode)
                .Alerta(() => UiText.Get("mp.content.switch_note"), NivelAlerta.Aviso, UiText.Get("mp.room.switch_in_session"))
                .FimSe()
                .Se(() => Session?.Catalog != null)
                .Secao(UiText.Get("mp.content.server_map"))
                .Valor(UiText.Get("mp.step_server"), () => Session?.Catalog?.ServerName ?? "—")
                .Valor(UiText.Get("mods.origin_map"), () => Session?.Catalog?.Map.Name ?? "—")
                .Valor(UiText.Get("mp.srv.state"), () => MapRow is { } map ? RowSummary(map) : "—")
                .Alerta(MapAlertMessage, MapAlertLevel, MapAlertTitle)
                .FimSe()
                .Se(() => StateOf(MapRow)?.Downloading == true)
                .Barra(UiText.Get("mp.content.map_progress"), () => StateOf(MapRow)?.Progress ?? 0, () => ProgressOrEmpty(StateOf(MapRow)))
                .BotaoAcao(UiText.Get("mp.content.cancel_map"), () => CancelDownloadOf(MapRow), perigo: true, icone: Icones.Fechar)
                .FimSe()
                .Se(() => StateOf(SelectedVehicle)?.Error != null)
                .Alerta(() => StateOf(SelectedVehicle)?.Error ?? "", NivelAlerta.Perigo, UiText.Get("mp.content.bus_error"))
                .FimSe()
                .Se(() => StateOf(SelectedVehicle)?.Downloading == true)
                .Secao(UiText.Get("mp.content.bus_download"))
                .Barra(UiText.Get("mp.content.progress"), () => StateOf(SelectedVehicle)?.Progress ?? 0, () => ProgressOrEmpty(StateOf(SelectedVehicle)))
                .BotaoAcao(UiText.Get("mp.content.cancel"), () => CancelDownloadOf(SelectedVehicle), perigo: true, icone: Icones.Fechar)
                .FimSe()
                .Se(() => !string.IsNullOrWhiteSpace(SelectedVehicle?.Vehicle?.AuthorUrl))
                .Valor(UiText.Get("mp.author"), () => SelectedVehicle?.Vehicle?.AuthorUrl ?? "")
                .FimSe()
                .SecaoRecolhivel(() => UiText.Format("mp.driving_options", VehicleOptionsSummary()), () => _showDrivingOptions, v => _showDrivingOptions = v)
                .Se(() => _showDrivingOptions);
            AddVehicleOptions(details);
            details.FimSe();
        }

        internal static string VehicleOptionsSummary()
        {
            string gear = PrefBool("usarCambioManual", false) ? "Manual" : UiText.Get("select.automatic");
            return PrefBool("usarCobrador", false) ? UiText.Format("mp.content.gear_conductor", gear) : gear;
        }

        internal static void AddVehicleOptions(Painel details)
        {
            details.Abas(() => PrefBool("usarCambioManual", false) ? 1 : 0, i => SetPrefBool("usarCambioManual", i == 1), () => UiText.Get("select.automatic"), () => "Manual")
                .Chave(UiText.Get("select.clutch_pedal"), () => PrefBool("usarEmbreagem", false), v => SetPrefBool("usarEmbreagem", v))
                .Chave(UiText.Get("select.engine_on"), () => PrefBool("iniciarLigado", true), v => SetPrefBool("iniciarLigado", v))
                .Chave(UiText.Get("mp.content.parking_brake"), () => PrefBool("freioEstacionamento", true), v => SetPrefBool("freioEstacionamento", v))
                .Chave(UiText.Get("select.show_conductor"), () => PrefBool("usarCobrador", false), v => SetPrefBool("usarCobrador", v))
                .Chave(UiText.Get("select.custom_plates"), () => PrefBool("usarPlacas", true), v => SetPrefBool("usarPlacas", v));
        }

        static bool PrefBool(string key, bool fallback) =>
            Il2Cpp.MepPrefs.hasInitialized ? Il2Cpp.MepPrefs.GetInt(key, fallback ? 1 : 0) != 0 : fallback;

        static void SetPrefBool(string key, bool value)
        {
            if (!Il2Cpp.MepPrefs.hasInitialized) return;
            Il2Cpp.MepPrefs.SetInt(key, value ? 1 : 0);
            Il2Cpp.MepPrefs.SaveNow();
        }

        void BuildSkinDetails(Painel details)
        {
            details
                .Se(() => InSessionMode)
                .Alerta(() => UiText.Get("mp.content.switch_note"), NivelAlerta.Aviso, UiText.Get("mp.room.switch_in_session"))
                .FimSe()
                .Se(() => SelectedVehicle != null && Session?.Catalog != null)
                .Secao(UiText.Get("mp.summary"))
                .Valor(UiText.Get("mp.step_server"), () => Session?.Catalog?.ServerName ?? "—")
                .Valor(UiText.Get("mods.origin_map"), () => Session?.Catalog?.Map.Name ?? "—")
                .Valor(UiText.Get("mods.origin_bus"), () => SelectedVehicle?.Name ?? "—")
                .Valor(UiText.Get("select.paint"), () => SelectedSkin != null ? SkinDisplayName(SelectedSkin) : "—")
                .FimSe()
                .SecaoRecolhivel(() => UiText.Format("mp.driving_options", VehicleOptionsSummary()), () => _showDrivingOptions, v => _showDrivingOptions = v)
                .Se(() => _showDrivingOptions);
            AddVehicleOptions(details);
            details.FimSe();
        }

        ResumoCentral? BuildVehicleHero(ContentRow? row)
        {
            if (row == null) return null;
            ItemState? state = StateOf(row);
            string subtitle = Session?.Catalog != null ? UiText.Format("mp.content.server_value", Session.Catalog.ServerName) : "";
            (string, string)[] metrics =
            {
                (UiText.Get("mp.content.size"), Bytes(row.TotalBytes)),
                (UiText.Get("mp.srv.state"), ShortState(state)),
                (UiText.Get("meta.paints"), row.Vehicle?.Skins.Count.ToString(CultureInfo.InvariantCulture) ?? "—"),
            };

            string? highlight;
            bool alert = false;
            if (state?.Error != null)
            {
                alert = true;
                highlight = state.Error;
            }
            else
            {
                string note = PreviewNote(row);
                highlight = string.IsNullOrWhiteSpace(note) ? RowSummary(row) : note;
            }
            return new ResumoCentral(UiText.Get("mp.content.server_bus"), row.Name, subtitle, metrics, highlight, alert);
        }

        ResumoCentral? BuildSkinHero()
        {
            if (SelectedVehicle == null) return null;
            string skinName = SelectedSkin != null ? SkinDisplayName(SelectedSkin) : UiText.Get("mp.content.no_skin");
            (string, string)[] metrics =
            {
                (UiText.Get("mods.origin_bus"), SelectedVehicle.Name),
                (UiText.Get("mods.origin_map"), Session?.Catalog?.Map.Name ?? "—"),
                (UiText.Get("meta.paints"), SelectedVehicle.Vehicle?.Skins.Count.ToString(CultureInfo.InvariantCulture) ?? "—"),
            };
            return new ResumoCentral(UiText.Get("mp.room.selected_skin"), skinName, SelectedVehicle.Name, metrics,
                InSessionMode
                    ? UiText.Get("mp.content.click_switch")
                    : UiText.Get("mp.content.go_line"));
        }

        ItemState? StateOf(ContentRow? row) => row == null ? null : Session?.State(row.ManifestSha256);

        internal string RowSummary(ContentRow row)
        {
            ItemState? state = StateOf(row);
            if (state == null) return Bytes(row.TotalBytes);
            if (state.Downloading) return UiText.Get("mp.content.downloading") + Progress(state);
            if (state.Error != null) return state.Error;
            if (state.Installed) return UiText.Get("mp.content.installed");
            string summary = PlanSummary(state, row);
            return state.Notice == null ? summary : state.Notice + " " + summary;
        }

        static string PlanSummary(ItemState state, ContentRow row)
        {
            if (state.Planning) return UiText.Get("mp.content.planning_long");
            if (state.Plan == null) return Bytes(row.TotalBytes);
            long download = state.Plan.Fetch.BytesToDownload;
            return download == 0 ? UiText.Get("mp.content.ready_copied") : UiText.Get("mp.content.left_to_download") + Bytes(download);
        }

        static string ShortState(ItemState? state)
        {
            if (state == null) return UiText.Get("mp.content.available");
            if (state.Downloading) return $"{(int)(state.Progress * 100)}%";
            if (state.Error != null) return UiText.Get("mp.content.error");
            if (state.Installed) return UiText.Get("mp.content.installed");
            if (state.Planning) return UiText.Get("mp.content.planning");
            if (state.Plan == null) return UiText.Get("mp.content.pending");
            long download = state.Plan.Fetch.BytesToDownload;
            return download == 0 ? UiText.Get("mp.content.ready") : UiText.Get("mp.content.download_prefix") + Bytes(download);
        }

        static string SkinDisplayName(string skinFile)
        {
            string stem = Path.GetFileNameWithoutExtension(skinFile);
            return string.IsNullOrWhiteSpace(stem) ? skinFile : stem;
        }

        string SkinDetail(string skinFile)
        {
            IReadOnlyList<string> all = SkinRows();
            return all.Count > 0 && all[0] == skinFile ? UiText.Get("meta.default_paint") : UiText.Get("select.paint");
        }

        UnityEngine.Texture? PreviewOf(ContentRow? row) =>
            row?.Vehicle == null || Session == null ? null : Session.Preview(row.Vehicle).Texture;

        UnityEngine.Texture? SkinPreviewTexture()
        {
            if (SelectedVehicle?.Vehicle == null || Session == null) return null;
            if (SelectedSkin != null)
            {
                PreviewImage? skinPreview = Session.SkinPreview(SelectedVehicle.Vehicle, SelectedSkin);
                if (skinPreview?.Texture != null) return skinPreview.Texture;
            }
            return Session.Preview(SelectedVehicle.Vehicle).Texture;
        }

        string PreviewNote(ContentRow? row)
        {
            if (row == null) return UiText.Get("mp.content.pick_a_bus");
            if (row.Vehicle == null) return UiText.Format("mp.content.map_named", row.Name);
            return Session?.Preview(row.Vehicle).Note ?? "";
        }

        /// <summary>Por que o último UiText.Get("mp.choose_line") não abriu a tela de linha; null se abriu.</summary>
        internal string? EnterError => _enterError;

        string VehicleActionLabel()
        {
            ContentRow? map = MapRow;
            if (map == null) return UiText.Get("mp.content.loading");
            if (StateOf(map)?.Installed != true) return ActionLabel(map, UiText.Get("common.continue"), UiText.Get("mp.content.what_map"));
            return ActionLabel(SelectedVehicle, UiText.Get("select.choose_paint"), UiText.Get("mp.content.what_bus"));
        }

        bool VehicleActionEnabled()
        {
            ContentRow? map = MapRow;
            if (map == null) return false;
            if (StateOf(map)?.Installed != true) return ActionEnabled(map, installedAction: false);
            return ActionEnabled(SelectedVehicle, installedAction: true);
        }

        internal void VehicleAction()
        {
            ContentRow? map = MapRow;
            if (map == null) return;
            if (StateOf(map)?.Installed != true)
            {
                Download(map);
                return;
            }
            if (SelectedVehicle == null) return;
            if (StateOf(SelectedVehicle)?.Installed != true)
            {
                Download(SelectedVehicle);
                return;
            }
            OpenSkins();
        }

        internal void OpenSkins()
        {
            if (SelectedVehicle?.Vehicle == null) return;
            IReadOnlyList<string> skins = SelectedVehicle.Vehicle.Skins;
            if (SelectedSkin == null || !skins.Contains(SelectedSkin, StringComparer.Ordinal))
                SelectedSkin = skins.Count > 0 ? skins[0] : null;
            if (SelectedSkin != null) Session?.SkinPreview(SelectedVehicle.Vehicle, SelectedSkin);
            _enterError = null;
            Skins.Abrir();
        }

        internal void SkinAction()
        {
            if (SelectedVehicle == null || SelectedSkin == null) return;
            if (InSessionMode)
            {
                ContentRow vehicle = SelectedVehicle;
                string skin = SelectedSkin;
                Telas.Confirmar(
                    UiText.Get("mp.room.switch_now"),
                    UiText.Format("mp.content.switch_confirm", vehicle.Name, SkinDisplayName(skin)),
                    UiText.Get("mp.room.switch_bus"),
                    () => ShowEnterError(_enterError = _enterLine(vehicle, skin), UiText.Get("mp.room.switch_failed")));
                return;
            }
            ShowEnterError(_enterError = _enterLine(SelectedVehicle, SelectedSkin), UiText.Get("mp.content.join_failed"));
        }

        static void ShowEnterError(string? error, string title)
        {
            if (error != null) ErrorModal.Show(title, error);
        }

        string VehicleStatus()
        {
            ContentRow? map = MapRow;
            if (map == null) return Session?.CatalogError ?? UiText.Get("mp.content.reading");
            ItemState? mapState = StateOf(map);
            if (mapState?.Installed != true) return UiText.Get("mp.content.map_required_prefix") + RowSummary(map);
            if (SelectedVehicle == null) return UiText.Get("mp.content.pick_drive_bus");
            if (StateOf(SelectedVehicle)?.Installed == true) return UiText.Get("mp.content.ready_pick_skin");
            return RowSummary(SelectedVehicle);
        }

        string SkinStatus()
        {
            if (SelectedVehicle == null) return UiText.Get("mp.content.go_back_bus");
            if (_enterError != null) return _enterError;
            if (SelectedSkin == null) return UiText.Get("mp.content.pick_bus_skin");
            return InSessionMode
                ? UiText.Format("mp.content.skin_ready_switch", SkinDisplayName(SelectedSkin))
                : UiText.Format("mp.content.skin_ready", SkinDisplayName(SelectedSkin));
        }

        string ActionLabel(ContentRow? row, string whenInstalled, string what)
        {
            ItemState? state = row == null ? null : StateOf(row);
            if (row == null || state == null) return UiText.Get("common.continue");
            if (state.Installed) return whenInstalled;
            if (state.Downloading) return UiText.Get("mp.content.downloading") + Progress(state);
            if (PlanFailed(state)) return UiText.Get("common.retry");
            if (state.Plan == null) return UiText.Get("mp.content.planning");
            long download = state.Plan.Fetch.BytesToDownload;
            return download == 0 ? UiText.Format("mp.content.install_what", what) : UiText.Format("mp.content.download_what", what, Bytes(download));
        }

        bool ActionEnabled(ContentRow? row, bool installedAction)
        {
            ItemState? state = row == null ? null : StateOf(row);
            if (state == null || state.Downloading || state.Planning) return false;
            if (state.Installed) return installedAction;
            return state.Plan != null || PlanFailed(state);
        }

        static bool PlanFailed(ItemState state) => state.Plan == null && !state.Planning && state.Error != null;

        void Download(ContentRow row)
        {
            ContentSession? session = Session;
            ItemState? state = StateOf(row);
            if (session == null || state == null) return;
            if (PlanFailed(state))
            {
                session.Plan(row.Kind, row.ManifestSha256, row.ItemName);
                return;
            }
            if (state.Plan == null) return;
            long download = state.Plan.Fetch.BytesToDownload;
            void Start() => session.Download(row.Kind, row.ManifestSha256, row.ItemName);
            if (session.FreeBytes > 0 && download > session.FreeBytes)
            {
                Telas.Confirmar(UiText.Format("mp.content.no_space_for", row.Name),
                    UiText.Format("mp.content.no_space_body", Bytes(download), Bytes(session.FreeBytes)) +
                    UiText.Get("mp.content.free_space_hint"),
                    UiText.Get("mp.content.try_anyway"), Start);
                return;
            }
            if (download <= ConfirmAboveBytes)
            {
                Start();
                return;
            }
            Telas.Confirmar(UiText.Format("mp.content.download_confirm_title", row.Name),
                UiText.Format("mp.content.download_confirm_l1", Bytes(download), session.Server.Address, Bytes(session.FreeBytes)) +
                UiText.Get("mp.content.download_confirm_l2"),
                UiText.Format("mp.content.download_size", Bytes(download)), Start);
        }

        static string ProgressOrEmpty(ItemState? state) => state != null ? Progress(state) : "";

        void CancelDownloadOf(ContentRow? row)
        {
            if (StateOf(row) is { } state) ContentSession.CancelDownload(state);
        }

        static string Progress(ItemState state) =>
            UiText.Format("mp.content.progress_detail", (int)(state.Progress * 100), Bytes(System.Threading.Interlocked.Read(ref state.Done)), Bytes(state.Total));

        internal static string Bytes(long bytes)
        {
            CultureInfo invariant = CultureInfo.InvariantCulture;
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.0", invariant).Replace('.', ',') + " GB";
            if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0", invariant) + " MB";
            if (bytes >= 1L << 10) return (bytes / (double)(1L << 10)).ToString("0", invariant) + " KB";
            return bytes.ToString(invariant) + " B";
        }
    }
}
