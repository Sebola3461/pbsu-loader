namespace PBSLoaderCommonExtra.Core.Shell;

/// <summary>
/// Motor e câmbio do VPP para a casca. Com <c>engine1manual</c> vazio, o jogo troca o motor por um padrão dele (E0),
/// então os dois arquivos são sempre gerados. Os valores são os do ônibus de teste da E0; motor e câmbio próprios do
/// Extra chegam na etapa de física (N9).
/// </summary>
internal static class EngineDefaults
{
    public const string Engine = """
        [engine]
        idle_rpm=600
        idle_rpm_torque=1200
        idle_rpm_curve_bias=0.5
        peak_rpm=1100
        peak_rpm_torque=1600
        peak_rpm_curve_bias=0.3
        max_rpm=2500
        inertia=5
        friction_torque=60
        rotational_friction=0.67
        viscous_friction=0.08
        use_rpm_limiter=1
        rpm_limiter_trigger=2300
        rpm_limiter_cutoff_time=0.075
        idle_control=1
        max_idle_throttle=1
        can_stall=1
        stall_sensitivity=0.3
        stalled_friction_torque=1000
        starter_effectiveness=1
        max_fuel_per_rev=0.7


        """;

    public const string Automatic = """
        [clutch_torque_converter]
        lock_rpm=1130
        lock_ratio_bias=0.2

        [automatic_gearbox]
        num_forward_ratios=4
        fwd_ratio_1=4.85
        fwd_ratio_2=3.13
        fwd_ratio_3=2.0
        fwd_ratio_4=1.22
        reverse_ratio=-3.98
        gear_change_time=0.8
        gear_transition_time=0.8
        gear_down_rpm=1100
        gear_up_rpm=1780
        start_gear=1
        next_gear_min_speed=2.46
        strict_park_mode=1


        """;

    public const string Manual = """
        [clutch_disk_friction]
        max_torque_transfer=2500

        [manual_gearbox]
        num_forward_ratios=6
        fwd_ratio_1=9.201
        fwd_ratio_2=5.230
        fwd_ratio_3=3.145
        fwd_ratio_4=2.034
        fwd_ratio_5=1.374
        fwd_ratio_6=1.000
        reverse_ratio=-8.649
        gear_change_time=0.5
        gear_transition_time=0.5


        """;

    public const string Driveline = """
        [differential]
        gearRatio=3.5

        [steering]
        max_steer_angle=43
        toe_angle=0
        use_ackerman=1

        [brakes]
        max_brake_torque=21000
        brake_bias=0.65
        handbrake_torque=13000
        handbrakeAxle=0


        """;
}
