using Godot;

namespace DraftWarfare.Terrain;

public enum TerrainTemplateKind
{
    ValleyHighlands = 0,
    TwinTowersBridge = 1,
    StepFortressChasm = 2
}

/// <summary>
/// Procedural draft-paper terrain mask generator supporting distinct tactical silhouettes
/// and sculpted indestructible Bedrock foundations (M4) to prevent endless deep-pit stalemates.
/// Pixel RGBA convention:
///   A = 255 -> solid terrain, A = 0 -> air
///   B = 255 -> destructible watercolor earth
///   B = 120 -> destructible Washi Tape bridge / parapet
///   B = 40  -> indestructible sculpted graphite Bedrock
/// </summary>
public static class TerrainGenerator
{
    public const byte MaterialWatercolorEarth = 255;
    public const byte MaterialWashiTape = 120;
    public const byte MaterialBedrock = 40;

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
    /// Stage 1: Left/right highlands + central rolling valley resting on sculpted undulating Bedrock.
    /// Surface soil can be dramatically cratered, while the underlying Bedrock prevents hopeless deep-corner pits.
    /// </summary>
    private static void GenerateValleyHighlands(byte[] buf, int width, int height)
    {
        for (int x = 24; x < width - 24; x++)
        {
            float nx = x / (float)width;
            float topY = 780.0f
                - 210.0f * Gaussian(nx, 0.17f, 0.14f)
                - 55.0f * Gaussian(nx, 0.34f, 0.085f)
                - 68.0f * Gaussian(nx, 0.50f, 0.085f)
                - 225.0f * Gaussian(nx, 0.82f, 0.145f)
                + Mathf.Sin(nx * Mathf.Tau * 5.0f) * 9.0f
                + Mathf.Cos(nx * Mathf.Tau * 11.0f + 0.7f) * 4.5f;

            // Gently undulating Bedrock spine beneath the watercolor topsoil (higher on flanks, gently dipped in center)
            float bedrockTopY = 895.0f
                - 78.0f * Gaussian(nx, 0.16f, 0.16f)
                - 40.0f * Gaussian(nx, 0.50f, 0.12f)
                - 82.0f * Gaussian(nx, 0.84f, 0.16f)
                + Mathf.Sin(nx * Mathf.Tau * 3.0f) * 12.0f;

            float bottomY = 1020.0f;

            FillColumn(buf, width, height, x, topY, bedrockTopY + 8.0f, MaterialWatercolorEarth);
            FillColumn(buf, width, height, x, bedrockTopY, bottomY, MaterialBedrock);
        }
    }

    /// <summary>
    /// Stage 2 (Elite): Twin steep highlands anchored on flank Bedrock with a destructible bridge over a central chasm
    /// (designed pit still enables dramatic Flood Fill collapse & abyss kills!).
    /// </summary>
    private static void GenerateTwinTowersBridge(byte[] buf, int width, int height)
    {
        for (int x = 24; x < width - 24; x++)
        {
            float nx = x / (float)width;

            // Left plateau + sculpted flank bedrock
            if (nx < 0.36f)
            {
                float topY = 560.0f
                    + 95.0f * SmoothStep(0.24f, 0.36f, nx)
                    + Mathf.Sin(nx * Mathf.Tau * 6.0f) * 7.0f;
                float bedrockTopY = 815.0f + 80.0f * SmoothStep(0.22f, 0.35f, nx) + Mathf.Sin(nx * Mathf.Tau * 4.0f) * 8.0f;
                float bottomY = 1015.0f - 80.0f * SmoothStep(0.26f, 0.36f, nx);

                FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
                if (nx < 0.30f)
                {
                    FillColumn(buf, width, height, x, bedrockTopY, bottomY, MaterialBedrock);
                }
            }

            // Right twin-tiered fortress cliff + flank bedrock
            if (nx > 0.60f)
            {
                float topY = 545.0f
                    + 115.0f * (1.0f - SmoothStep(0.60f, 0.74f, nx))
                    - 42.0f * Gaussian(nx, 0.85f, 0.08f)
                    + Mathf.Cos(nx * Mathf.Tau * 7.0f) * 7.0f;
                float bedrockTopY = 810.0f + 85.0f * (1.0f - SmoothStep(0.65f, 0.78f, nx)) + Mathf.Cos(nx * Mathf.Tau * 4.0f) * 8.0f;
                float bottomY = 1015.0f - 90.0f * (1.0f - SmoothStep(0.60f, 0.72f, nx));

                FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
                if (nx > 0.68f)
                {
                    FillColumn(buf, width, height, x, bedrockTopY, bottomY, MaterialBedrock);
                }
            }

            // Suspended central paper bridge (destructible earth/arch spanning the abyss)
            if (nx >= 0.30f && nx <= 0.67f)
            {
                float arch = 1.0f - Mathf.Pow((nx - 0.485f) / 0.19f, 2.0f);
                float bridgeTop = 648.0f - 42.0f * Mathf.Max(0.0f, arch)
                    - 72.0f * Gaussian(nx, 0.49f, 0.040f);
                float bridgeBottom = 720.0f - 24.0f * Mathf.Max(0.0f, arch);
                FillColumn(buf, width, height, x, bridgeTop, bridgeBottom, MaterialWatercolorEarth);
            }
        }
    }

    /// <summary>
    /// Stage 3 (Boss): Player terraced ridge + central assault causeway + elevated Boss bastion on Bedrock.
    /// </summary>
    private static void GenerateStepFortressChasm(byte[] buf, int width, int height)
    {
        for (int x = 24; x < width - 24; x++)
        {
            float nx = x / (float)width;

            // Left terraced ridge with bedrock floor
            if (nx < 0.39f)
            {
                float stepDrop = 65.0f * SmoothStep(0.24f, 0.28f, nx);
                float topY = 575.0f + stepDrop + Mathf.Sin(nx * Mathf.Tau * 5.0f) * 6.0f;
                float bedrockTopY = 825.0f + 55.0f * SmoothStep(0.24f, 0.36f, nx);
                float bottomY = 1018.0f - 90.0f * SmoothStep(0.31f, 0.39f, nx);

                FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
                if (nx < 0.33f)
                {
                    FillColumn(buf, width, height, x, bedrockTopY, bottomY, MaterialBedrock);
                }
            }

            // Central destructible arch island + low bedrock causeway beneath so rushers can cross!
            if (nx >= 0.34f && nx <= 0.64f)
            {
                float topY = 700.0f - 52.0f * Gaussian(nx, 0.48f, 0.06f) + Mathf.Sin(nx * Mathf.Tau * 9.0f) * 5.0f;
                float bottomY = 815.0f + 85.0f * Gaussian(nx, 0.48f, 0.055f);
                FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
            }

            // Right elevated Boss fortress plateau anchored on high bedrock
            if (nx >= 0.59f)
            {
                float bossTier = 105.0f * SmoothStep(0.70f, 0.75f, nx);
                float topY = 635.0f - bossTier + Mathf.Cos(nx * Mathf.Tau * 6.0f) * 5.0f;
                float bedrockTopY = 830.0f - 55.0f * SmoothStep(0.70f, 0.78f, nx);
                float bottomY = 1015.0f - 60.0f * (1.0f - SmoothStep(0.59f, 0.69f, nx));

                FillColumn(buf, width, height, x, topY, bottomY, MaterialWatercolorEarth);
                if (nx > 0.65f)
                {
                    FillColumn(buf, width, height, x, bedrockTopY, bottomY, MaterialBedrock);
                }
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
        int yEnd = Mathf.Clamp(Mathf.RoundToInt(bottomY), yStart + 10, height - 20);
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
