// Nestation New City CC BY-NC 3.0
// Based on Starlight (https://github.com/ss14Starlight/space-station-14), Modified MIT License
using Robust.Shared;
using Robust.Shared.Configuration;

namespace Content.Shared._Nestation.CCVars;

[CVarDefs]
public sealed class NestationLightCVars : CVars
{
    public static readonly CVarDef<bool> GlobalIllumination =
        CVarDef.Create("lighting.gi", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<int> GlobalIlluminationRays =
        CVarDef.Create("lighting.gi_rays", 12, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> GlobalIlluminationTemporal =
        CVarDef.Create("lighting.gi_temporal", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> GlobalIlluminationEmission =
        CVarDef.Create("lighting.gi_emission", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> GlobalIlluminationResolution =
        CVarDef.Create("lighting.gi_resolution", 0.5f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<int> GlobalIlluminationDebug =
        CVarDef.Create("lighting.gi_debug", 0, CVar.CLIENTONLY);

    public static readonly CVarDef<float> GlobalIlluminationStrength =
        CVarDef.Create("lighting.gi_strength", 0.6f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> GlobalIlluminationDistance =
        CVarDef.Create("lighting.gi_distance", 6f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> GlobalIlluminationBlur =
        CVarDef.Create("lighting.gi_blur", 4f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> GlobalIlluminationEmissionStrength =
        CVarDef.Create("lighting.gi_emission_strength", 1f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> GlobalIlluminationEmissionThreshold =
        CVarDef.Create("lighting.gi_emission_threshold", 0.1f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<bool> LightTonemap =
        CVarDef.Create("lighting.tonemap", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> LightTonemapExposure =
        CVarDef.Create("lighting.tonemap_exposure", 1f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> LightTonemapKnee =
        CVarDef.Create("lighting.tonemap_knee", 0.7f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> LightTonemapMax =
        CVarDef.Create("lighting.tonemap_max", 1.15f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> LightBoost =
        CVarDef.Create("lighting.light_boost", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> Miami =
        CVarDef.Create("lighting.miami", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> MiamiStrength =
        CVarDef.Create("lighting.miami_strength", 1f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> MiamiSaturation =
        CVarDef.Create("lighting.miami_saturation", 1.15f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> MiamiContrast =
        CVarDef.Create("lighting.miami_contrast", 1.03f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> MiamiTint =
        CVarDef.Create("lighting.miami_tint", 0.8f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> MiamiGlow =
        CVarDef.Create("lighting.miami_glow", 0f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> MiamiVignette =
        CVarDef.Create("lighting.miami_vignette", 0f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> MiamiHaze =
        CVarDef.Create("lighting.miami_haze", 0f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> MiamiWarmth =
        CVarDef.Create("lighting.miami_warmth", 0.4f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> MiamiGlowSize =
        CVarDef.Create("lighting.miami_glow_size", 1f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> MiamiGlowThreshold =
        CVarDef.Create("lighting.miami_glow_threshold", 0.02f, CVar.SERVER | CVar.REPLICATED);
}
