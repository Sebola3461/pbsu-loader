using System;
using System.Collections.Generic;
using Il2Cpp;
using MelonLoader;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Mapas;
using PBSLoaderCommonUtils.Partida;
using UnityEngine;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Sincroniza jogadores andando a pé (integração sem dependência rígida com o mod FreeWalk):
    /// detecta o objeto <c>AndarAPe_Jogador</c> localmente, envia <see cref="PlayerWalkerState"/> a 12 Hz e renderiza
    /// nos outros clientes um <see cref="PedestrianFigure"/> com animação nativa de caminhada/parado e agachamento.
    /// </summary>
    internal sealed class RemoteWalkerManager : IDisposable
    {
        const string FreeWalkBodyName = "AndarAPe_Jogador";
        const float LocalSendIntervalSeconds = 1f / 12f;
        const float LocalFindIntervalSeconds = 0.25f;
        const float InterpDurationSeconds = 0.12f;
        const float StaleTimeoutSeconds = 3.0f;

        sealed class WalkerAvatar
        {
            public ushort PlayerId;
            public PedestrianFigure? Figure;
            public GameObject? Root => Figure is { Alive: true } figure ? figure.Root : null;
            /// <summary>Dono do ônibus em que está, ou 0 na rua. Posição e direção são do ônibus ou do mapa, conforme o caso.</summary>
            public ushort BusOwnerId;
            public Vector3 PrevPosition;
            public Vector3 TargetPosition;
            public float PrevYaw;
            public float TargetYaw;
            public float SpeedMs;
            public float SmoothedSpeed;
            public bool Crouching;
            public float SmoothedScaleY = 1f;
            public float LastPacketTime;
        }

        readonly ServerConnection _connection;
        readonly RemoteRoster _roster;
        readonly MapAnchor _anchor;
        readonly GuestBuses _guestBuses;
        readonly Func<ushort, Transform?> _frontSectionOf;
        readonly Dictionary<ushort, WalkerAvatar> _avatars = new();
        readonly List<ushort> _stale = new();

        GameObject? _localBody;
        float _nextBodyLookup;
        float _nextLocalSend;
        bool _wasWalkingLocally;
        Vector3 _lastLocalPosition;
        ushort _lastLocalBusOwner;
        float _lastLocalSampleTime;

        internal RemoteWalkerManager(ServerConnection connection, RemoteRoster roster, MapAnchor anchor, GuestBuses guestBuses,
            Func<ushort, Transform?> frontSectionOf)
        {
            _guestBuses = guestBuses;
            _frontSectionOf = frontSectionOf;
            _connection = connection;
            _roster = roster;
            _anchor = anchor;
            _roster.PlayerRemoved += OnPlayerRemoved;
            _roster.PlayerVehicleChanged += OnPlayerVehicleChanged;
        }

        internal bool IsWalking(ushort playerId) => _avatars.ContainsKey(playerId);

        internal bool IsLocalWalking => _wasWalkingLocally;

        internal void Apply(PlayerWalkerState state, float nowSeconds)
        {
            if (!_roster.TryGet(state.PlayerId, out _)) return;
            if (!state.IsActive)
            {
                Remove(state.PlayerId);
                return;
            }

            Move(state.PlayerId, busOwnerId: 0, LocalVehicleCapture.ToUnity(state.Position), state.YawDegrees, state.SpeedMs, state.IsCrouching, nowSeconds);
        }

        internal void Apply(WalkerAboard state, float nowSeconds)
        {
            if (!_roster.TryGet(state.PlayerId, out _)) return;
            Move(state.PlayerId, state.OwnerId, LocalVehicleCapture.ToUnity(state.Local), state.YawDegrees, state.SpeedMs, state.IsCrouching, nowSeconds);
        }

        void Move(ushort playerId, ushort busOwnerId, Vector3 position, float yaw, float speedMs, bool crouching, float nowSeconds)
        {
            if (!_avatars.TryGetValue(playerId, out WalkerAvatar? avatar))
                _avatars[playerId] = avatar = new WalkerAvatar { PlayerId = playerId, BusOwnerId = busOwnerId, TargetPosition = position, TargetYaw = yaw };
            bool sameSpace = avatar.BusOwnerId == busOwnerId;
            float reached = Progress(avatar, nowSeconds);
            avatar.PrevPosition = sameSpace ? Vector3.Lerp(avatar.PrevPosition, avatar.TargetPosition, reached) : position;
            avatar.PrevYaw = sameSpace ? Mathf.LerpAngle(avatar.PrevYaw, avatar.TargetYaw, reached) : yaw;
            avatar.BusOwnerId = busOwnerId;
            avatar.TargetPosition = position;
            avatar.TargetYaw = yaw;
            avatar.SpeedMs = speedMs;
            avatar.Crouching = crouching;
            avatar.LastPacketTime = nowSeconds;
            if (avatar.Root == null && CanSpawnInScene()) SpawnAvatar(avatar);
        }

        static float Progress(WalkerAvatar avatar, float nowSeconds) =>
            avatar.LastPacketTime <= 0f ? 1f : Math.Clamp((nowSeconds - avatar.LastPacketTime) / InterpDurationSeconds, 0f, 1f);

        // Sem o ônibus na cena, o boneco espera onde estava.
        void Place(WalkerAvatar avatar, float nowSeconds)
        {
            float t = Progress(avatar, nowSeconds);
            Vector3 position = Vector3.Lerp(avatar.PrevPosition, avatar.TargetPosition, t);
            Quaternion facing = Quaternion.Euler(0f, Mathf.LerpAngle(avatar.PrevYaw, avatar.TargetYaw, t), 0f);
            if (avatar.BusOwnerId == 0) avatar.Root!.transform.SetPositionAndRotation(_anchor.ToWorld(position), facing);
            else if (_frontSectionOf(avatar.BusOwnerId) is { } bus)
                avatar.Root!.transform.SetPositionAndRotation(bus.position + bus.rotation * position, bus.rotation * facing);
        }

        internal void Tick(float nowSeconds, float deltaSeconds)
        {
            TickLocal(nowSeconds);
            TickRemote(nowSeconds, deltaSeconds);
        }

        internal bool TryGetHeadAnchor(ushort playerId, out Transform? root, out float headHeight)
        {
            if (_avatars.TryGetValue(playerId, out WalkerAvatar? avatar) && avatar.Root != null && !avatar.Root.WasCollected)
            {
                root = avatar.Root.transform;
                headHeight = avatar.Crouching ? 1.35f : 1.95f;
                return true;
            }
            root = null;
            headHeight = 0f;
            return false;
        }

        internal void ResetScene()
        {
            if (_wasWalkingLocally)
            {
                _wasWalkingLocally = false;
                _connection.Send(new PlayerWalkerState(0, WalkerFlags.None, System.Numerics.Vector3.Zero, 0f, 0f).Encode(), reliable: true);
            }
            _localBody = null;
            foreach (WalkerAvatar a in _avatars.Values) DestroyAvatar(a);
            _avatars.Clear();
        }

        void TickLocal(float nowSeconds)
        {
            bool driving = Sdk.Fase == Fase.Dirigindo && _anchor.SceneName.Length > 0;
            if (!driving)
            {
                if (_wasWalkingLocally) StopLocalWalking();
                return;
            }

            if (_localBody == null || _localBody.WasCollected)
            {
                _localBody = null;
                if (nowSeconds >= _nextBodyLookup)
                {
                    _nextBodyLookup = nowSeconds + LocalFindIntervalSeconds;
                    _localBody = GameObject.Find(FreeWalkBodyName);
                }
            }

            bool walking = _localBody != null && !_localBody.WasCollected && _localBody.activeInHierarchy;
            if (!walking)
            {
                if (_wasWalkingLocally) StopLocalWalking();
                return;
            }

            if (nowSeconds < _nextLocalSend && _wasWalkingLocally) return;
            _nextLocalSend = nowSeconds + LocalSendIntervalSeconds;

            Transform body = _localBody!.transform;
            WalkerFlags flags = body.localScale.y < 0.85f ? WalkerFlags.Active | WalkerFlags.Crouching : WalkerFlags.Active;
            if (_guestBuses.OwnerOf(AndarAPe.GuestBus) is ushort owner)
            {
                Vector3 feet = AndarAPe.LocalFeet;
                float speed = LocalSpeed(feet, owner, nowSeconds);
                _connection.Send(new WalkerAboard(0, owner, WithPace(flags, speed), LocalVehicleCapture.ToNumerics(feet), AndarAPe.LocalYawDegrees, speed).Encode(), reliable: false);
                return;
            }

            Vector3 mapPos = _anchor.ToMap(body.position);
            float yaw = body.eulerAngles.y;
            if (Mathf.Abs(yaw) < 0.01f && Camera.main != null && !Camera.main.WasCollected)
                yaw = Camera.main.transform.eulerAngles.y;
            float mapSpeed = LocalSpeed(mapPos, busOwnerId: 0, nowSeconds);
            _connection.Send(new PlayerWalkerState(0, WithPace(flags, mapSpeed), LocalVehicleCapture.ToNumerics(mapPos), yaw, mapSpeed).Encode(), reliable: false);
        }

        static WalkerFlags WithPace(WalkerFlags flags, float speedMs) => speedMs > 2.8f ? flags | WalkerFlags.Running : flags;

        /// <summary>Velocidade no plano desde a última amostra; zero ao começar a andar e ao entrar ou sair de um ônibus.</summary>
        float LocalSpeed(Vector3 position, ushort busOwnerId, float nowSeconds)
        {
            float dt = nowSeconds - _lastLocalSampleTime;
            bool comparable = _wasWalkingLocally && _lastLocalBusOwner == busOwnerId && dt > 0.01f;
            Vector3 delta = position - _lastLocalPosition;
            delta.y = 0f;
            (_lastLocalPosition, _lastLocalBusOwner, _lastLocalSampleTime, _wasWalkingLocally) = (position, busOwnerId, nowSeconds, true);
            return comparable ? Math.Clamp(delta.magnitude / dt, 0f, 12f) : 0f;
        }

        void StopLocalWalking()
        {
            _wasWalkingLocally = false;
            _localBody = null;
            _connection.Send(new PlayerWalkerState(0, WalkerFlags.None, System.Numerics.Vector3.Zero, 0f, 0f).Encode(), reliable: true);
        }

        void TickRemote(float nowSeconds, float deltaSeconds)
        {
            if (_avatars.Count == 0) return;
            float dt = Math.Max(0.005f, deltaSeconds);
            _stale.Clear();

            foreach (WalkerAvatar avatar in _avatars.Values)
            {
                if (nowSeconds - avatar.LastPacketTime > StaleTimeoutSeconds)
                {
                    _stale.Add(avatar.PlayerId);
                    continue;
                }
                if (avatar.Root == null || avatar.Root.WasCollected)
                {
                    if (!CanSpawnInScene()) continue;
                    SpawnAvatar(avatar);
                    if (avatar.Root == null) continue;
                }

                Place(avatar, nowSeconds);

                float targetScaleY = avatar.Crouching ? 0.72f : 1f;
                avatar.SmoothedScaleY = Mathf.Lerp(avatar.SmoothedScaleY, targetScaleY, Math.Min(1f, dt * 10f));
                avatar.Root.transform.localScale = new Vector3(1f, avatar.SmoothedScaleY, 1f);

                avatar.SmoothedSpeed = Mathf.Lerp(avatar.SmoothedSpeed, avatar.SpeedMs, Math.Min(1f, dt * 10f));
                avatar.Figure!.Animate(avatar.SmoothedSpeed > 0.15f ? avatar.SmoothedSpeed : 0f, seated: false);
            }

            foreach (ushort id in _stale) Remove(id);
        }

        bool CanSpawnInScene() =>
            Sdk.Fase == Fase.Dirigindo && !Mapa.CarregandoTiles && _anchor.SceneName.Length > 0;

        internal int AvatarsSpawned { get; private set; }

        void SpawnAvatar(WalkerAvatar avatar)
        {
            AvatarsSpawned++;
            avatar.Figure = PedestrianFigure.Spawn($"MP_Pedestre_{avatar.PlayerId}", avatar.PlayerId);
            Place(avatar, Time.unscaledTime);
        }

        internal bool TryGetAvatarRoot(ushort playerId, out GameObject? root)
        {
            root = _avatars.TryGetValue(playerId, out WalkerAvatar? avatar) ? avatar.Root : null;
            return root != null;
        }

        void OnPlayerRemoved(RemotePlayer player) => Remove(player.Id);

        void OnPlayerVehicleChanged(RemotePlayer player) => Remove(player.Id);

        void Remove(ushort playerId)
        {
            if (!_avatars.Remove(playerId, out WalkerAvatar? avatar)) return;
            DestroyAvatar(avatar);
        }

        static void DestroyAvatar(WalkerAvatar avatar)
        {
            avatar.Figure?.Destroy();
            avatar.Figure = null;
        }

        public void Dispose()
        {
            _roster.PlayerRemoved -= OnPlayerRemoved;
            _roster.PlayerVehicleChanged -= OnPlayerVehicleChanged;
            ResetScene();
        }
    }
}
