using PBSLoaderCommonExtra.Core.Physics.Systems;
using PBSLoaderCommonExtra.Core.State.Session;
using PBSLoaderCommonExtra.State;

namespace PBSLoaderCommonExtra.Physics;

/// <summary>Publica no estado do ônibus os sistemas do trem de força (a sessão de estado e os sistemas nascem em separado).</summary>
internal sealed class ExtraSystemsState
{
    readonly ExtraBusState _state;
    readonly ExtraPowertrain _powertrain;
    BusStateSession? _session;
    SystemsSimulation? _systems;
    SystemsStateBinding? _binding;

    public ExtraSystemsState(ExtraBusState state, ExtraPowertrain powertrain)
    {
        _state = state;
        _powertrain = powertrain;
    }

    public void Tick()
    {
        BusStateSession? session = _state.Session;
        SystemsSimulation? systems = _powertrain.Systems;
        if (session is null || systems is null)
        {
            (_session, _systems, _binding) = (null, null, null);
            return;
        }

        if (!ReferenceEquals(session, _session) || !ReferenceEquals(systems, _systems))
        {
            (_session, _systems) = (session, systems);
            _binding = new SystemsStateBinding(session.Registry, systems, session.Simulation);
            return;
        }

        _binding!.Publish();
    }
}
