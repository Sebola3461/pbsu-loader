using System.Globalization;
using System.Numerics;

namespace Extra.Cli.Build
{
    /// <summary>
    /// Preset "padrao" de motor e câmbio para o VPP do jogo: ônibus urbano a diesel, motor dianteiro de ~200 cv, seis
    /// marchas. Valores próprios do Extra (só as chaves seguem o formato do jogo).
    /// </summary>
    internal static class EnginePreset
    {
        static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        internal static string Text(bool automatic, Vector3 rearAxle)
        {
            var gearbox = automatic
                ? "[clutch_torque_converter]\nlock_rpm=1100\nlock_ratio_bias=0.25\n\n[automatic_gearbox]\n"
                : "[clutch_disk_friction]\nmax_torque_transfer=750\n\n[clutch_torque_converter]\nlock_rpm=700\nlock_ratio_bias=0.2\n\n[manual_gearbox]\n";
            var shift = automatic ? "gear_up_rpm=2300\ngear_down_rpm=1300\nstart_gear=1\nnext_gear_min_speed=3\nstrict_park_mode=1\n" : "";
            return "; Gerado pelo extra build (preset padrao do PBSLoaderExtra).\n\n" +
                   "[engine]\nidle_rpm=650\nidle_rpm_torque=650\nidle_rpm_curve_bias=0.3\npeak_rpm=1300\npeak_rpm_torque=720\n" +
                   "peak_rpm_curve_bias=0.05\nmax_rpm=2600\ninertia=2.5\nfriction_torque=95\nrotational_friction=1\nviscous_friction=0.05\n" +
                   "use_rpm_limiter=1\nrpm_limiter_trigger=2550\nrpm_limiter_cutoff_time=0.1\nidle_control=1\nmax_idle_throttle=1\n" +
                   "can_stall=1\nstall_sensitivity=0.3\nstalled_friction_torque=1000\nstarter_effectiveness=1\nmax_fuel_per_rev=0.7\n\n" +
                   gearbox +
                   "num_forward_ratios=6\nfwd_ratio_1=8.9\nfwd_ratio_2=5.1\nfwd_ratio_3=3.1\nfwd_ratio_4=2.0\nfwd_ratio_5=1.36\nfwd_ratio_6=1.0\n" +
                   "reverse_ratio=-8.4\ngear_change_time=0.5\ngear_transition_time=0.5\n" + shift +
                   "\n[differential]\ngearRatio=4.3\n\n[steering]\nmax_steer_angle=36\ntoe_angle=0\nuse_ackerman=1\n\n" +
                   $"[pos_ackerman]\nposY={F(rearAxle.Y)}\nposZ={F(rearAxle.Z)}\n\n" +
                   "[brakes]\nmax_brake_torque=17000\nbrake_bias=0.7\nhandbrake_torque=60000\nhandbrakeAxle=0\n";
        }
    }
}
