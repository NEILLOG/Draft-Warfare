using Godot;

namespace DraftWarfare.Terrain;

public enum TerrainTemplateKind
{
    ValleyHighlands = 0,
    TwinTowersBridge = 1,
    StepFortressChasm = 2
}

/// <summary>
/// Procedural draft-paper terrain mask generator supporting distinct tactical silhouettes,
/// seamless left/right off-screen hill extensions (for high-arc camera zoom-out),
/// and hidden indestructible Bedrock foundations beneath watercolor topsoil.
/// Pixel RGBA convention:
///   A = 255 -> solid terrain, A = 0 -> air
///   B = 255 -> destructible watercolor earth
///   B = 120 -> destructible Washi Tape bridge / parapet
///   B = 40  -> hidden indestructible Bedrock (rendered identically to watercolor earth)
/// </summary>
public static class TerrainGenerator
{
    public const byte MaterialWatercolorEarth = 255;
    public const byte MaterialWashiTape = 120;
    public const byte MaterialBedrock = 40;

    public static void GenerateStageMask(
        byte[] rgbaBuffer,
        int totalWidth,
        int height,
        TerrainTemplateKind template,
        int playableWidth = 1920,
        int sideMarginPx = 0)
    {
        System.Array.Clear(rgbaBuffer, 0, rgbaBuffer.Length);

        switch (template)
        {
            case TerrainTemplateKind.TwinTowersBridge:
                GenerateTwinTowersBridge(rgbaBuffer, totalWidth, height, playableWidth, sideMarginPx);
                break;

            case TerrainTemplateKind.StepFortressChasm:
                GenerateStepFortressChasm(rgbaBuffer, totalWidth, height, playableWidth, sideMarginPx);
                break;

            default:
                GenerateValleyHighlands(rgbaBuffer, totalWidth, height, playableWidth, sideMarginPx);
                break;
        }
    }

    private static void GenerateValleyHighlands(byte[] buf, int totalWidth, int height, int playableWidth, int sideMarginPx)
    {
        for (int x = 0; x < totalWidth; x++)
        {
            float rawNx = (x - sideMarginPx) / (float)playableWidth;
            float nx = Mathf.Clamp(rawNx, 0.0f, 1.0f);
            float outerWave = rawNx < 0.0f
                ? Mathf.Sin(rawNx * 7.5f) * 18.0f + Mathf.Abs(rawNx) * 35.0f
                : (rawNx > 1.0f ? Mathf.Sin((rawNx - 1.0f) * 7.5f) * 18.0f + (rawNx - 1.0f) * 35.0f : 0.0f);

            float topY = 780.0f
                - 210.0f * Gaussian(nx, 0.17f, 0.14f)
                - 55.0f * Gaussian(nx, 0.34f, 0.085f)
                - 68.0f * Gaussian(nx, 0.50f, 0.085f)
                - 225.0f * Gaussian(nx, 0.82f, 0.145f)
                + Mathf.Sin(rawNx * Mathf.Tau * 5.0f) * 9.0f
                + Mathf.Cos(rawNx * Mathf.Tau * 11.0f + 0.7f) * 4.5f
                - outerWave;

            float bedrockTopY = 895.0f
                - 78.0f * Gaussian(nx, 0.16f, 0.16f)
                - 40.0f * Gaussian(nx, 0.50f, 0.12f)
                - 82.0f * Gaussian(nx, 0.84f, 0.16f)
                + Mathf.Sin(rawNx * Mathf.Tau * 3.0f) * 12.0f;

            float bottomY = height - 4.0f;

            FillColumn(buf, totalWidth, height, x, topY, bedrockTopY + 8.0f, MaterialWatercolorEarth);
            FillColumn(buf, totalWidth, height, x, bedrockTopY, bottomY, MaterialBedrock);
        }
    }

    private static void GenerateTwinTowersBridge(byte[] buf, int totalWidth, int height, int playableWidth, int sideMarginPx)
    {
        for (int x = 0; x < totalWidth; x++)
        {
            float rawNx = (x - sideMarginPx) / (float)playableWidth;
            float nx = Mathf.Clamp(rawNx, 0.0f, 1.0f);

            // Left plateau + seamless scenic extension off-screen left
            if (rawNx < 0.36f)
            {
                float extRise = rawNx < 0.0f ? Mathf.Abs(rawNx) * 32.0f + Mathf.Sin(rawNx * 6.0f) * 14.0f : 0.0f;
                float topY = 560.0f
                    + 95.0f * SmoothStep(0.24f, 0.36f, nx)
                    + Mathf.Sin(rawNx * Mathf.Tau * 6.0f) * 7.0f
                    - extRise;
                float bedrockTopY = 815.0f + 80.0f * SmoothStep(0.22f, 0.35f, nx) + Mathf.Sin(rawNx * Mathf.Tau * 4.0f) * 8.0f;
                float bottomY = (height - 4.0f) - 80.0f * SmoothStep(0.26f, 0.36f, nx);

                FillColumn(buf, totalWidth, height, x, topY, bottomY, MaterialWatercolorEarth);
                if (rawNx < 0.30f)
                {
                    FillColumn(buf, totalWidth, height, x, bedrockTopY, bottomY, MaterialBedrock);
                }
            }

            // Right fortress cliff + seamless scenic extension off-screen right
            if (rawNx > 0.60f)
            {
                float extRise = rawNx > 1.0f ? (rawNx - 1.0f) * 32.0f + Mathf.Cos((rawNx - 1.0f) * 6.0f) * 14.0f : 0.0f;
                float topY = 545.0f
                    + 115.0f * (1.0f - SmoothStep(0.60f, 0.74f, nx))
                    - 42.0f * Gaussian(nx, 0.85f, 0.08f)
                    + Mathf.Cos(rawNx * Mathf.Tau * 7.0f) * 7.0f
                    - extRise;
                float bedrockTopY = 810.0f + 85.0f * (1.0f - SmoothStep(0.65f, 0.78f, nx)) + Mathf.Cos(rawNx * Mathf.Tau * 4.0f) * 8.0f;
                float bottomY = (height - 4.0f) - 90.0f * (1.0f - SmoothStep(0.60f, 0.72f, nx));

                FillColumn(buf, totalWidth, height, x, topY, bottomY, MaterialWatercolorEarth);
                if (rawNx > 0.68f)
                {
                    FillColumn(buf, totalWidth, height, x, bedrockTopY, bottomY, MaterialBedrock);
                }
            }

            // Central destructible bridge over the chasm
            if (rawNx >= 0.30f && rawNx <= 0.67f)
            {
                float arch = 1.0f - Mathf.Pow((rawNx - 0.485f) / 0.19f, 2.0f);
                float bridgeTop = 648.0f - 42.0f * Mathf.Max(0.0f, arch)
                    - 72.0f * Gaussian(rawNx, 0.49f, 0.040f);
                float bridgeBottom = 720.0f - 24.0f * Mathf.Max(0.0f, arch);
                FillColumn(buf, totalWidth, height, x, bridgeTop, bridgeBottom, MaterialWatercolorEarth);
            }
        }
    }

    private static void GenerateStepFortressChasm(byte[] buf, int totalWidth, int height, int playableWidth, int sideMarginPx)
    {
        for (int x = 0; x < totalWidth; x++)
        {
            float rawNx = (x - sideMarginPx) / (float)playableWidth;
            float nx = Mathf.Clamp(rawNx, 0.0f, 1.0f);

            // Left terraced ridge + seamless off-screen left extension
            if (rawNx < 0.39f)
            {
                float extRise = rawNx < 0.0f ? Mathf.Abs(rawNx) * 28.0f + Mathf.Sin(rawNx * 5.0f) * 14.0f : 0.0f;
                float stepDrop = 65.0f * SmoothStep(0.24f, 0.28f, nx);
                float topY = 575.0f + stepDrop + Mathf.Sin(rawNx * Mathf.Tau * 5.0f) * 6.0f - extRise;
                float bedrockTopY = 825.0f + 55.0f * SmoothStep(0.24f, 0.36f, nx);
                float bottomY = (height - 4.0f) - 90.0f * SmoothStep(0.31f, 0.39f, nx);

                FillColumn(buf, totalWidth, height, x, topY, bottomY, MaterialWatercolorEarth);
                if (rawNx < 0.33f)
                {
                    FillColumn(buf, totalWidth, height, x, bedrockTopY, bottomY, MaterialBedrock);
                }
            }

            // Central destructible island
            if (rawNx >= 0.34f && rawNx <= 0.64f)
            {
                float topY = 700.0f - 52.0f * Gaussian(rawNx, 0.48f, 0.06f) + Mathf.Sin(rawNx * Mathf.Tau * 9.0f) * 5.0f;
                float bottomY = 815.0f + 85.0f * Gaussian(rawNx, 0.48f, 0.055f);
                FillColumn(buf, totalWidth, height, x, topY, bottomY, MaterialWatercolorEarth);
            }

            // Right elevated Boss fortress + seamless off-screen right extension
            if (rawNx >= 0.59f)
            {
                float extRise = rawNx > 1.0f ? (rawNx - 1.0f) * 26.0f + Mathf.Cos((rawNx - 1.0f) * 5.0f) * 12.0f : 0.0f;
                float bossTier = 105.0f * SmoothStep(0.70f, 0.75f, nx);
                float topY = 635.0f - bossTier + Mathf.Cos(rawNx * Mathf.Tau * 6.0f) * 5.0f - extRise;
                float bedrockTopY = 830.0f - 55.0f * SmoothStep(0.70f, 0.78f, nx);
                float bottomY = (height - 4.0f) - 60.0f * (1.0f - SmoothStep(0.59f, 0.69f, nx));

                FillColumn(buf, totalWidth, height, x, topY, bottomY, MaterialWatercolorEarth);
                if (rawNx > 0.65f)
                {
                    FillColumn(buf, totalWidth, height, x, bedrockTopY, bottomY, MaterialBedrock);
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
        int yStart = Mathf.Clamp(Mathf.RoundToInt(topY), 150, height - 40);
        int yEnd = Mathf.Clamp(Mathf.RoundToInt(bottomY), yStart + 10, height - 2);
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
