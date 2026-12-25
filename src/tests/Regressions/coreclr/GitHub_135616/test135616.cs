// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Xunit;

namespace GitHub_135616;

internal static class EarthPilotReadout
{
    public enum RecoveryVerdict
    {
        NoFuel,
        Impossible,
        TooLate,
        Marginal,
        Feasible
    }

    public static double RecoveryDeltaVLowerBound(double radiusMeters, double speedMetersPerSecond, double floorRadiusMeters,
        double airRadiusMeters, double gravitationalParameter)
    {
        if (!double.IsFinite(radiusMeters) || radiusMeters <= 0) throw new ArgumentOutOfRangeException(nameof(radiusMeters));
        if (!double.IsFinite(speedMetersPerSecond) || speedMetersPerSecond < 0) throw new ArgumentOutOfRangeException(nameof(speedMetersPerSecond));
        if (!double.IsFinite(floorRadiusMeters) || floorRadiusMeters <= 0) throw new ArgumentOutOfRangeException(nameof(floorRadiusMeters));
        if (!double.IsFinite(airRadiusMeters) || airRadiusMeters <= 0) throw new ArgumentOutOfRangeException(nameof(airRadiusMeters));
        if (!double.IsFinite(gravitationalParameter) || gravitationalParameter <= 0) throw new ArgumentOutOfRangeException(nameof(gravitationalParameter));
        double reference = Math.Min(radiusMeters, airRadiusMeters);
        double energy = speedMetersPerSecond * speedMetersPerSecond / 2 - gravitationalParameter / radiusMeters;
        double fastest = Math.Sqrt(Math.Max(0, 2 * (energy + gravitationalParameter / reference)));
        double least = -gravitationalParameter / (floorRadiusMeters + Math.Max(reference, floorRadiusMeters));
        if (energy >= least) return 0;
        return Math.Max(0, Math.Sqrt(2 * (least + gravitationalParameter / reference)) - fastest);
    }

    public static double AvailableDeltaV(double massKilograms, double propellantKilograms, double specificImpulseSeconds)
    {
        if (!double.IsFinite(massKilograms) || massKilograms <= 0) throw new ArgumentOutOfRangeException(nameof(massKilograms));
        if (!double.IsFinite(propellantKilograms) || propellantKilograms < 0 || propellantKilograms >= massKilograms) throw new ArgumentOutOfRangeException(nameof(propellantKilograms));
        if (!double.IsFinite(specificImpulseSeconds) || specificImpulseSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(specificImpulseSeconds));
        return specificImpulseSeconds * 9.80665 * Math.Log(massKilograms / (massKilograms - propellantKilograms));
    }

    public static double BurnSeconds(double deltaV, double thrustNewtons, double massFlowKilogramsPerSecond, double massKilograms)
    {
        if (!double.IsFinite(deltaV) || deltaV < 0) throw new ArgumentOutOfRangeException(nameof(deltaV));
        if (!double.IsFinite(thrustNewtons) || thrustNewtons <= 0) throw new ArgumentOutOfRangeException(nameof(thrustNewtons));
        if (!double.IsFinite(massFlowKilogramsPerSecond) || massFlowKilogramsPerSecond < 0)
            throw new ArgumentOutOfRangeException(nameof(massFlowKilogramsPerSecond));
        if (!double.IsFinite(massKilograms) || massKilograms <= 0) throw new ArgumentOutOfRangeException(nameof(massKilograms));
        if (massFlowKilogramsPerSecond == 0) return deltaV * massKilograms / thrustNewtons;
        double fraction = 1 - Math.Exp(-deltaV * massFlowKilogramsPerSecond / thrustNewtons);
        return massKilograms / massFlowKilogramsPerSecond * fraction;
    }

    public static RecoveryVerdict Recovery(double availableDeltaV, double neededDeltaV, double burnSeconds, double secondsToAir)
    {
        if (!double.IsFinite(availableDeltaV) || availableDeltaV < 0) throw new ArgumentOutOfRangeException(nameof(availableDeltaV));
        if (!double.IsFinite(neededDeltaV) || neededDeltaV < 0) throw new ArgumentOutOfRangeException(nameof(neededDeltaV));
        if (!double.IsFinite(burnSeconds) || burnSeconds < 0) throw new ArgumentOutOfRangeException(nameof(burnSeconds));
        if (!double.IsFinite(secondsToAir) || secondsToAir < 0) throw new ArgumentOutOfRangeException(nameof(secondsToAir));
        return availableDeltaV <= 0 ? RecoveryVerdict.NoFuel
            : availableDeltaV < neededDeltaV ? RecoveryVerdict.Impossible
            : burnSeconds > secondsToAir ? RecoveryVerdict.TooLate
            : availableDeltaV < 1.15 * neededDeltaV ? RecoveryVerdict.Marginal : RecoveryVerdict.Feasible;
    }
}

public class Test135616
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Reject<T>(Action action, string message) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception(message);
    }

    [Fact]
    public static void TestEntryPoint()
    {
        Action fixture = () =>
        {
            const double mu = 3.986004418e14, air = 6_378_137 + 100_000, floor = 6_378_137 + 150_000;
            double mac = EarthPilotReadout.RecoveryDeltaVLowerBound(6_378_137 + 144_570, 3500, floor, air, mu);
            double available = EarthPilotReadout.AvailableDeltaV(400_000, 160_000, 380);
            const double allSixThrust = 15_827_933.1, allSixFlow = 4546.411483;
            foreach (double impulse in new[] { 250.0, 1000.0, 4000.0 })
            {
                double v = 0, t = 0; const double step = .001;
                while (v < impulse) { v += allSixThrust / (400_000 - allSixFlow * (t + step / 2)) * step; t += step; }
                double ideal = EarthPilotReadout.BurnSeconds(impulse, allSixThrust, allSixFlow, 400_000);
                Require(Math.Abs(ideal - t) < 2 * step, $"integrated {t:F3} s vs ideal {ideal:F3} s for {impulse} m/s");
                Require(ideal < impulse * 400_000 / allSixThrust && ideal > impulse * (400_000 - allSixFlow * ideal) / allSixThrust,
                    $"ideal time outside the constant-mass bounds for {impulse} m/s");
            }
            Require(EarthPilotReadout.BurnSeconds(0, allSixThrust, allSixFlow, 400_000) == 0, "zero impulse takes time");
            Reject<ArgumentOutOfRangeException>(() => EarthPilotReadout.BurnSeconds(1, 0, 1, 1), "zero thrust");
            Require(EarthPilotReadout.Recovery(available, mac, 1, 100) == EarthPilotReadout.RecoveryVerdict.Impossible, "Mac state not impossible");
        };
        fixture();
    }
}
