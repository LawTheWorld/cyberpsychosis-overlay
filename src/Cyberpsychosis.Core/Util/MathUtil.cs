namespace Cyberpsychosis.Core.Util;

public static class MathUtil
{
    public static double Clamp01(double v) => double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 1);
    public static float Clamp01(float v) => float.IsNaN(v) ? 0 : Math.Clamp(v, 0f, 1f);
    public static double Lerp(double a, double b, double t) => a + (b - a) * t;
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    public static double SmoothStep(double edge0, double edge1, double x)
    {
        if (edge1 == edge0) return x < edge0 ? 0 : 1;
        var t = Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3 - 2 * t);
    }

    /// <summary>Frame-rate independent exponential approach toward a target.</summary>
    public static double Approach(double current, double target, double dt, double timeConstant)
    {
        if (timeConstant <= 1e-6) return target;
        var k = 1 - Math.Exp(-dt / timeConstant);
        return current + (target - current) * k;
    }

    /// <summary>Probability that a Poisson process with the given rate fires at least once within dt.</summary>
    public static double PoissonProbability(double ratePerSecond, double dt)
        => ratePerSecond <= 0 || dt <= 0 ? 0 : 1 - Math.Exp(-ratePerSecond * dt);
}
