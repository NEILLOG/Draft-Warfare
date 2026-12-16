using Godot;

namespace DraftWarfare.Core;

/// <summary>
/// Unified cross-platform typography provider (A2-04).
/// Automatically prefers a bundled open-source handwriting font at res://Assets/Fonts/handwriting_main.ttf (or .otf),
/// falling back cleanly to a consistent Win/macOS CJK SystemFont stack so both platforms render crisp Traditional Chinese.
/// </summary>
public static class FontPalette
{
    private const string PrimaryTtfPath = "res://Assets/Fonts/handwriting_main.ttf";
    private const string PrimaryOtfPath = "res://Assets/Fonts/handwriting_main.otf";

    private static Font? _cachedMainFont;
    private static bool _initialized;

    public static Font? MainFont
    {
        get
        {
            if (!_initialized)
            {
                Initialize();
            }
            return _cachedMainFont ?? ThemeDB.FallbackFont;
        }
    }

    public static bool UsingBundledHandwritingFont { get; private set; }

    public static void Initialize()
    {
        _initialized = true;
        UsingBundledHandwritingFont = false;

        if (ResourceLoader.Exists(PrimaryTtfPath))
        {
            Font? loaded = ResourceLoader.Load<Font>(PrimaryTtfPath);
            if (loaded != null)
            {
                _cachedMainFont = loaded;
                UsingBundledHandwritingFont = true;
                return;
            }
        }

        if (ResourceLoader.Exists(PrimaryOtfPath))
        {
            Font? loaded = ResourceLoader.Load<Font>(PrimaryOtfPath);
            if (loaded != null)
            {
                _cachedMainFont = loaded;
                UsingBundledHandwritingFont = true;
                return;
            }
        }

        // Cross-platform CJK SystemFont fallback preferring rounded/handwritten local fonts if installed
        var sysFont = new SystemFont
        {
            FontNames = new[]
            {
                "ChenYuluoyan-Thin",
                "jf-openhuninn-2.0",
                "LXGW WenKai TC",
                "PingFang TC",
                "Hiragino Sans CNS",
                "Microsoft JhengHei",
                "Noto Sans CJK TC",
                "Sans-Serif"
            },
            FontWeight = 500
        };

        _cachedMainFont = sysFont;
    }
}
