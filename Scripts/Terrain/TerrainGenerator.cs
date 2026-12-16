using Godot;

namespace DraftWarfare.Terrain;

public enum TerrainTemplateKind
{
    ValleyHighlands = 0,
    TwinTowersBridge = 1,
    StepFortressChasm = 2
}

/// <summary>
/// Procedural draft-paper terrain mask generator supporting distinct tactical silhouettes per stage (A2-02).
/// Pixel RGBA convention:
///   A = 255 -> solid terrain, A = 0 -> air
///   B = 255 -> watercolor earth, B = 120 -> Washi Tape patched strip (rendered specially by shader)
/// </summary>
public static class TerrainGenerator
{
    public const byte MaterialWatercolorEarth = 255;
    public const byte MaterialWashiTape = 120;

    public static void GenerateStageMask(
        byte[] rgbaBuffer,
        int width,
        int height,
        TerrainTemplateKind template)
    {
        System.Array.Clear(rgbaBuffer, 0, rgbaBuffer.Length);

        switch (template)
        {
            case TerrainTemplateKind.TwinTowersBridge:
                GenerateTwinTowersBridge(rgbaBuffer, width, height);
                break;

            case TerrainTemplateKind.StepFortressChasm:
                GenerateStepFortressChasm(rgbaBuffer, width, height);
                break;

            default:
                GenerateValleyHighlands(rgbaBuffer, width, height);
                break;
        }
    }

    /// <summary>
    /// Stage 1: Classic left/right highlands + central rolling valley with a carveable right cliff overhang.
    /// </summary>
    private static void GenerateValleyHighlands(byte[] buf, int width, int height)
    {
        for (int x = 24; x < width - 24; x++)
        {
            float nx = x / (float)width;
            float topY = 795.0f
                - 235.0f * Gaussian(nx, 0.17f, 0.14f)
                - 65.0f * Gaussian(nx, 0.33f, 0.08f)
                - 60.0f * Gaussian(nx, 0.51f, 0.075f)
                - 255.0f * Gaussian(nx, 0.82f, 0.145f)
                + Mathf.Sin(nx * Mathf.Tau * 5.0f) * 10.0f
                + Mathf.Cos(nx * Mathf.Tau * 11.0f + 0.7f) * 5.0f;

            float bottomY = 1005.0f
                - 32.0f * Gaussian(nx, 0.76f, 0.09f)
                + Mathf.Sin(nx * Mathf.Tau * 3.0f + 0.4f) * 14.0f
                + Mathf.Cos(nx * Mathf.Tau * 7.0f) * 6.0f;

            FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
        }
    }

    /// <summary>
    /// Stage 2 (Elite): Twin steep highlands connected by a suspended draft-paper arch bridge over a central chasm.
    /// Blasting the bridge supports triggers dramatic Flood Fill floating-island collapse!
    /// </summary>
    private static void GenerateTwinTowersBridge(byte[] buf, int width, int height)
    {
        for (int x = 24; x < width - 24; x++)
        {
            float nx = x / (float)width;

            // Left plateau (x ~ 0..0.34)
            if (nx < 0.36f)
            {
                float topY = 560.0f
                    + 95.0f * SmoothStep(0.24f, 0.36f, nx)
                    + Mathf.Sin(nx * Mathf.Tau * 6.0f) * 7.0f;
                float bottomY = 1010.0f - 85.0f * SmoothStep(0.26f, 0.36f, nx);
                FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
            }

            // Right twin-tiered fortress cliff (x ~ 0.62..1.0)
            if (nx > 0.60f)
            {
                float topY = 545.0f
                    + 115.0f * (1.0f - SmoothStep(0.60f, 0.74f, nx))
                    - 42.0f * Gaussian(nx, 0.85f, 0.08f)
                    + Mathf.Cos(nx * Mathf.Tau * 7.0f) * 7.0f;
                float bottomY = 1008.0f - 95.0f * (1.0f - SmoothStep(0.60f, 0.72f, nx));
                FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
            }

            // Suspended central paper bridge (x = 0.30..0.67) spanning over the chasm!
            // Plus a central destructible spire pillar rising from the bridge.
            if (nx >= 0.30f && nx <= 0.67f)
            {
                float arch = 1.0f - Mathf.Pow((nx - 0.485f) / 0.19f, 2.0f);
                float bridgeTop = 648.0f - 48.0f * Mathf.Max(0.0f, arch)
                    - 85.0f * Gaussian(nx, 0.49f, 0.042f); // Central spire peak
                float bridgeBottom = 730.0f - 28.0f * Mathf.Max(0.0f, arch);
                FillColumn(buf, width, height, x, bridgeTop, bridgeBottom, MaterialWatercolorEarth);
            }
        }
    }

    /// <summary>
    /// Stage 3 (Boss): Player terraced ridge vs. elevated Boss bastion plateau with an overhanging sniper shelf
    /// and a deep abyssal trench in the middle.
    /// </summary>
    private static void GenerateStepFortressChasm(byte[] buf, int width, int height)
    {
        for (int x = 24; x < width - 24; x++)
        {
            float nx = x / (float)width;

            // Left terraced ridge
            if (nx < 0.38f)
            {
                float stepDrop = 70.0f * SmoothStep(0.24f, 0.28f, nx);
                float topY = 575.0f + stepDrop + Mathf.Sin(nx * Mathf.Tau * 5.0f) * 6.0f;
                float bottomY = 1012.0f - 120.0f * SmoothStep(0.30f, 0.38f, nx);
                FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
            }

            // Central stone arch/island platform (connected by thin bridge legs that can be blasted!)
            if (nx >= 0.34f && nx <= 0.64f)
            {
                float topY = 700.0f - 55.0f * Gaussian(nx, 0.47f, 0.06f) + Mathf.Sin(nx * Mathf.Tau * 9.0f) * 5.0f;
                float bottomY = 820.0f + 90.0f * Gaussian(nx, 0.48f, 0.055f);
                FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
            }

            // Right elevated Boss fortress plateau (x = 0.60..1.0)
            if (nx >= 0.59f)
            {
                // Stepped terrace at x=0.60..0.72 (Rover guard perch), high Boss bastion at x=0.73..0.95
                float bossTier = 110.0f * SmoothStep(0.70f, 0.75f, nx);
                float topY = 635.0f - bossTier + Mathf.Cos(nx * Mathf.Tau * 6.0f) * 5.0f;
                float bottomY = 1005.0f - 60.0f * (1.0f - SmoothStep(0.59f, 0.69f, nx));
                FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
            }
        }
    }

    private static void FillColumn(
        byte[] buf,
        int width,
        int height,
        int x,
        float topY,
        float bottomY,
        byte materialCode)
    {
        int yStart = Mathf.Clamp(Mathf.RoundToInt(topY), 150, height - 50);
        int yEnd = Mathf.Clamp(Mathf.RoundToInt(bottomY), yStart + 20, height - 20);
        int stride = width * 4;

        for (int y = yStart; y <= yEnd; y++)
        {
            int idx = y * stride + x * 4;
            buf[idx] = 255;
            buf[idx + 1] = 255;
            buf[idx + 2] = materialCode;
            buf[idx + 3] = 255;
        }
    }

    private static float Gaussian(float x, float mean, float sigma)
    {
        float d = (x - mean) / sigma;
        return Mathf.Exp(-0.5f * d * d);
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0), 0.0f, 1.0f);
        return t * t * (3.0f - 2.0f * t);
    }
}
