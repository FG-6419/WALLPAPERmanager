using System.Collections.Concurrent;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;

namespace WALLPAPERmanager;

/// <summary>Live auf der Grafikkarte gerechnete Hintergründe (keine Dateien, kein Download).</summary>
public enum SceneKind { None, Aurora, Mountains, Ocean, Clouds, Flow }

/// <summary>Tageszeit der Szenen: nach der Uhr (Sonnenstand) oder fest.</summary>
public enum SceneTime { Auto, Morning, Day, Evening, Night }

internal static class Scenes
{
    public static readonly SceneKind[] All = { SceneKind.Aurora, SceneKind.Mountains, SceneKind.Ocean, SceneKind.Clouds, SceneKind.Flow };
    public static readonly SceneTime[] Times = { SceneTime.Auto, SceneTime.Morning, SceneTime.Day, SceneTime.Evening, SceneTime.Night };

    public static string Name(SceneKind k) => k switch
    {
        SceneKind.Aurora => "Polarlicht über dem See",
        SceneKind.Mountains => "Berge im Nebel",
        SceneKind.Ocean => "Meer",
        SceneKind.Clouds => "Wolkenhimmel",
        SceneKind.Flow => "Farbfluss",
        _ => "Keine",
    };

    public static string TimeName(SceneTime t) => t switch
    {
        SceneTime.Auto => "Tagesverlauf (nach Uhrzeit)",
        SceneTime.Morning => "Morgen",
        SceneTime.Day => "Tag",
        SceneTime.Evening => "Abend",
        SceneTime.Night => "Nacht",
        _ => t.ToString(),
    };

    /// <summary>
    /// Sonnenstand: Höhe in Grad, waagrechte Position (0..1) und ob Vormittag.
    /// Für den Tagesverlauf grob für Mitteleuropa gerechnet (51° Nord, Länge aus der Zeitzone),
    /// d. h. im Sommer lange hell, im Winter früh dunkel.
    /// </summary>
    public static (float Elev, float X, bool Morning) Sun(SceneTime t, DateTime local)
    {
        switch (t)
        {
            case SceneTime.Morning: return (4f, 0.22f, true);
            case SceneTime.Day: return (40f, 0.56f, false);
            case SceneTime.Evening: return (2.5f, 0.80f, false);
            case SceneTime.Night: return (-25f, 0.5f, false);
        }
        const double Deg = Math.PI / 180;
        double lat = 51 * Deg;
        double decl = -23.44 * Deg * Math.Cos(2 * Math.PI / 365 * (local.DayOfYear + 10));
        var tz = TimeZoneInfo.Local;
        double offset = tz.GetUtcOffset(local).TotalHours;           // mit Sommerzeit
        double lon = tz.BaseUtcOffset.TotalHours * 15 - 5;            // etwas westlich der Zonenmitte (D: ~10° O)
        double solar = local.TimeOfDay.TotalHours - offset + lon / 15.0;
        double hourAngle = (solar - 12) * 15;
        double sinEl = Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(hourAngle * Deg);
        float elev = (float)(Math.Asin(Math.Clamp(sinEl, -1, 1)) / Deg);
        float x = (float)Math.Clamp(0.5 + hourAngle / 250, 0.06, 0.94);
        return (elev, x, solar < 12);
    }
}

/// <summary>
/// Rechnet eine Szene per Pixel-Shader in eine Textur (etwas kleiner als der Bildschirm, die Szenen sind weich).
/// Läuft auf dem Gerät des Pinwand-Renderers; dieser zeichnet die Textur dann per Direct2D als Hintergrund.
/// </summary>
internal sealed class SceneRenderer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Params
    {
        public float ResX, ResY, Time, SunElev;
        public float SunX, Seed, Morning, Pad;
    }

    private static readonly ConcurrentDictionary<string, byte[]?> Bytecode = new();

    private readonly ID3D11Device _dev;
    private readonly ID3D11DeviceContext _ctx;
    private ID3D11Texture2D? _tex;
    private ID3D11RenderTargetView? _rtv;
    private ID3D11VertexShader? _vs;
    private ID3D11PixelShader? _ps;
    private SceneKind _psKind;
    private ID3D11Buffer? _cb;
    private int _w, _h;

    public SceneRenderer(ID3D11Device dev)
    {
        _dev = dev;
        _ctx = dev.ImmediateContext;
    }

    public ID3D11Texture2D? Texture => _tex;
    public int Width => _w;
    public int Height => _h;

    /// <summary>Größe der Szene für einen Bildschirm: höchstens 1080 Zeilen.</summary>
    public static Size RenderSize(Size screen)
    {
        double s = Math.Min(1.0, 1080.0 / Math.Max(1, screen.Height));
        return new Size(Math.Max(16, (int)(screen.Width * s)), Math.Max(16, (int)(screen.Height * s)));
    }

    /// <summary>Legt die Zieltextur an; true, wenn sie neu ist (dann muss der Aufrufer seine Bitmap neu erzeugen).</summary>
    public bool EnsureSize(int w, int h)
    {
        if (_tex != null && w == _w && h == _h) return false;
        _rtv?.Dispose(); _tex?.Dispose();
        _w = w; _h = h;
        _tex = _dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1,
            BindFlags.RenderTarget | BindFlags.ShaderResource));
        _rtv = _dev.CreateRenderTargetView(_tex);
        return true;
    }

    /// <summary>Zeichnet die Szene; false, wenn der Shader nicht übersetzt werden konnte.</summary>
    public bool Render(SceneKind kind, double time, SceneTime sceneTime, float seed = 0)
    {
        if (_tex == null || kind == SceneKind.None) return false;
        if (_vs == null)
        {
            var vs = GetBytecode("VS", "vs_4_0");
            if (vs == null) return false;
            _vs = _dev.CreateVertexShader(vs);
            _cb = _dev.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<Params>(), BindFlags.ConstantBuffer));
        }
        if (_ps == null || _psKind != kind)
        {
            var ps = GetBytecode("PS_" + kind, "ps_4_0");
            if (ps == null) return false;
            _ps?.Dispose();
            _ps = _dev.CreatePixelShader(ps);
            _psKind = kind;
        }

        var sun = Scenes.Sun(sceneTime, DateTime.Now);
        var p = new Params
        {
            ResX = _w, ResY = _h,
            Time = (float)(time % 20000.0),   // Gleitkomma-Genauigkeit der Rauschfunktionen
            SunElev = sun.Elev, SunX = sun.X, Morning = sun.Morning ? 1 : 0, Seed = seed,
        };
        _ctx.UpdateSubresource(in p, _cb!);

        _ctx.OMSetRenderTargets(_rtv!);
        _ctx.RSSetViewport(0, 0, _w, _h);
        _ctx.RSSetState(null);
        _ctx.OMSetBlendState(null);
        _ctx.OMSetDepthStencilState(null);
        _ctx.IASetInputLayout(null);
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _ctx.VSSetShader(_vs);
        _ctx.PSSetShader(_ps);
        _ctx.PSSetConstantBuffer(0, _cb);
        _ctx.Draw(3, 0);
        _ctx.OMSetRenderTargets((ID3D11RenderTargetView)null!);   // Textur für Direct2D freigeben
        return true;
    }

    private static byte[]? GetBytecode(string entry, string profile) => Bytecode.GetOrAdd(entry, _ =>
    {
        try
        {
            var r = Compiler.Compile(Hlsl, entry, "scenes.hlsl", profile, out var blob, out var err);
            if (r.Failure || blob == null)
            {
                Log.Write($"Szene {entry}: Shader-Fehler {err?.AsString()}");
                err?.Dispose();
                return null;
            }
            var bytes = blob.AsBytes();
            blob.Dispose(); err?.Dispose();
            return bytes;
        }
        catch (Exception ex)
        {
            Log.Write($"Szene {entry}: {ex.Message}");
            return null;
        }
    });

    public void Dispose()
    {
        _ps?.Dispose(); _vs?.Dispose(); _cb?.Dispose();
        _rtv?.Dispose(); _tex?.Dispose();
        _ps = null; _vs = null; _cb = null; _rtv = null; _tex = null;
    }

    // ------------------------------------------------------------ Vorschaubild (ohne Fenster)

    private static readonly ConcurrentDictionary<string, Bitmap> PreviewCache = new();

    /// <summary>Standbild einer Szene, z. B. für die Sammlung und den Editor (zwischengespeichert, nicht freigeben).</summary>
    public static Bitmap? Preview(SceneKind kind, SceneTime time, Size size)
    {
        if (kind == SceneKind.None || size.Width < 8 || size.Height < 8) return null;
        // Tagesverlauf: Bild zur aktuellen Stunde
        string key = $"{kind}|{(time == SceneTime.Auto ? "A" + DateTime.Now.Hour : time.ToString())}|{size.Width}x{size.Height}";
        if (PreviewCache.TryGetValue(key, out var cached)) return cached;
        var bmp = RenderPreview(kind, time, size, 40);
        if (bmp != null) PreviewCache[key] = bmp;
        return bmp;
    }

    /// <summary>Rechnet ein einzelnes Bild der Szene (eigenes Grafikgerät, Ergebnis gehört dem Aufrufer).</summary>
    public static Bitmap? RenderPreview(SceneKind kind, SceneTime time, Size size, double t)
    {
        try
        {
            var levels = new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };
            if (D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels, out var dev).Failure
                && D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out dev).Failure)
                return null;
            using (dev)
            using (var sr = new SceneRenderer(dev!))
            {
                sr.EnsureSize(size.Width, size.Height);
                if (!sr.Render(kind, t, time)) return null;
                using var staging = dev!.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm,
                    (uint)size.Width, (uint)size.Height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
                var ctx = dev.ImmediateContext;
                ctx.CopyResource(staging, sr.Texture!);
                var map = ctx.Map(staging, 0, MapMode.Read);
                try
                {
                    var bmp = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    var bd = bmp.LockBits(new Rectangle(0, 0, size.Width, size.Height), ImageLockMode.WriteOnly, bmp.PixelFormat);
                    var row = new byte[size.Width * 4];
                    for (int y = 0; y < size.Height; y++)
                    {
                        Marshal.Copy(map.DataPointer + (nint)(y * map.RowPitch), row, 0, row.Length);
                        Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, row.Length);
                    }
                    bmp.UnlockBits(bd);
                    return bmp;
                }
                finally { ctx.Unmap(staging, 0); }
            }
        }
        catch (Exception ex)
        {
            Log.Write("Szenen-Vorschau: " + ex.Message);
            return null;
        }
    }

    // ------------------------------------------------------------ Shader

    private const string Hlsl = """
cbuffer P : register(b0)
{
    float2 Res;
    float Time;
    float SunElev;   // Sonnenhöhe in Grad
    float SunX;      // 0..1
    float Seed;
    float Morning;   // 1 = Vormittag
    float Pad;
};

struct V2P { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

V2P VS(uint id : SV_VertexID)
{
    V2P o;
    float2 t = float2((id << 1) & 2, id & 2);
    o.pos = float4(t.x * 2.0 - 1.0, 1.0 - t.y * 2.0, 0.0, 1.0);
    o.uv = float2(t.x, 1.0 - t.y);   // y nach oben
    return o;
}

// ---------------------------------------------------------------- Rauschen
float hash12(float2 p)
{
    float3 p3 = frac(p.xyx * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float vnoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(hash12(i), hash12(i + float2(1, 0)), u.x),
                lerp(hash12(i + float2(0, 1)), hash12(i + float2(1, 1)), u.x), u.y);
}

static const float2x2 Rot = float2x2(1.6, 1.2, -1.2, 1.6);

float fbm(float2 p)
{
    float v = 0.0, a = 0.5;
    [unroll] for (int i = 0; i < 5; i++) { v += a * vnoise(p); p = mul(Rot, p); a *= 0.5; }
    return v;
}

float fbm3(float2 p)
{
    float v = 0.0, a = 0.5;
    [unroll] for (int i = 0; i < 3; i++) { v += a * vnoise(p); p = mul(Rot, p); a *= 0.5; }
    return v;
}

// Grate für Berge
float ridged(float2 p)
{
    float v = 0.0, a = 0.55;
    [unroll] for (int i = 0; i < 5; i++)
    {
        float n = 1.0 - abs(vnoise(p) * 2.0 - 1.0);
        v += a * n * n;
        p = mul(Rot, p); a *= 0.45;
    }
    return v;
}

// ---------------------------------------------------------------- Licht nach Tageszeit
float DayF()   { return smoothstep(-4.0, 10.0, SunElev); }
float NightF() { return 1.0 - smoothstep(-14.0, -3.0, SunElev); }
float GoldF()  { return exp(-pow((SunElev - 1.5) / 7.0, 2.0)); }

// h: 0 = Horizont, 1 = oben
float3 SkyColor(float h)
{
    float d = DayF(), g = GoldF();
    float3 zen = lerp(float3(0.010, 0.016, 0.045), float3(0.13, 0.32, 0.66), d);
    float3 hor = lerp(float3(0.030, 0.045, 0.100), float3(0.60, 0.76, 0.92), d);
    float3 gz = lerp(float3(0.22, 0.20, 0.42), float3(0.20, 0.26, 0.50), Morning);
    float3 gh = lerp(float3(1.00, 0.46, 0.20), float3(1.00, 0.66, 0.45), Morning);
    zen = lerp(zen, gz, g * 0.6);
    hor = lerp(hor, gh, g * 0.85);
    return lerp(hor, zen, pow(saturate(h), 0.55));
}

float3 SunColor()
{
    return lerp(float3(1.0, 0.42, 0.15), float3(1.0, 0.96, 0.88), smoothstep(0.0, 25.0, SunElev));
}

float2 SunPos(float aspect, float horizon)
{
    return float2(SunX * aspect, horizon + SunElev / 55.0 * (0.95 - horizon));
}

float3 SunGlow(float2 p, float2 sp)
{
    float d = length(p - sp);
    float vis = smoothstep(-8.0, 0.0, SunElev);
    float disc = smoothstep(0.034, 0.030, d);
    float glow = exp(-d * 7.0) * 0.55 + exp(-d * 1.8) * 0.22 * (0.4 + GoldF());
    return SunColor() * (disc * 1.4 + glow) * vis;
}

float3 Moon(float2 p, float2 mp)
{
    float d = length(p - mp);
    float disc = smoothstep(0.026, 0.022, d);
    float shade = 0.82 + 0.18 * vnoise((p - mp) * 70.0);
    return NightF() * (float3(0.90, 0.92, 1.0) * disc * shade * 0.9 + float3(0.35, 0.45, 0.75) * exp(-d * 10.0) * 0.22);
}

float Stars(float2 p)
{
    float2 g = p * 90.0;
    float2 i = floor(g);
    float h = hash12(i + Seed);
    float2 o = float2(hash12(i + 17.3), hash12(i + 41.9)) * 0.6 + 0.2;
    float d = length(frac(g) - o);
    float tw = 0.55 + 0.45 * sin(Time * (0.8 + h * 4.0) + h * 80.0);
    return step(0.975, h) * smoothstep(0.24, 0.0, d) * tw * saturate((h - 0.975) * 40.0);
}

float Dither(float2 pos) { return (hash12(pos) - 0.5) / 160.0; }

float4 Out(float3 c, float4 pos) { return float4(saturate(c) + Dither(pos.xy), 1.0); }

// ---------------------------------------------------------------- Polarlicht über dem See
float3 AuroraLight(float2 p)
{
    float3 acc = 0;
    [unroll] for (int i = 0; i < 3; i++)
    {
        float fi = i;
        float x = p.x * (0.9 + fi * 0.25) + fi * 3.7 + Seed;
        float base = 0.55 + fi * 0.07 + 0.10 * sin(x * 1.3 + fi * 1.7 + Time * 0.015)
                   + 0.30 * (fbm3(float2(x * 0.55 + Time * 0.010, fi * 5.0)) - 0.5);
        float dy = p.y - base;
        float curtain = smoothstep(-0.045, 0.015, dy) * exp(-max(dy, 0.0) * (3.5 + fi * 1.5))
                      + exp(-abs(dy) * 30.0) * 0.35;
        float rays = 0.45 + 0.55 * vnoise(float2(x * 26.0 + fbm3(float2(x * 2.0, Time * 0.04)) * 5.0, Time * 0.12 + fi * 7.0));
        float fade = smoothstep(0.25, 0.65, vnoise(float2(x * 1.1 - Time * 0.015, fi * 9.0)));
        float3 col = lerp(float3(0.10, 1.00, 0.55), float3(0.60, 0.25, 0.95), saturate(dy * 3.0 + fi * 0.2));
        acc += col * curtain * rays * fade * (1.0 - fi * 0.25);
    }
    return acc;
}

float ShoreRidge(float x, float horizon)
{
    return horizon + 0.012 + 0.07 * pow(fbm(float2(x * 1.4 + 7.0 + Seed, 1.0)), 1.6);
}

float3 AuroraAbove(float2 p, float aspect, float horizon)
{
    float3 c = SkyColor((p.y - horizon) / (1.0 - horizon));
    float n = NightF();
    c += Stars(p) * n * 0.9;
    c += Moon(p, float2(aspect * 0.80, 0.84));
    c += SunGlow(p, SunPos(aspect, horizon));
    c += AuroraLight(p) * n * 0.85;   // nur im Dunkeln
    if (p.y < ShoreRidge(p.x, horizon))
    {
        float3 hill = lerp(float3(0.006, 0.010, 0.020), float3(0.10, 0.15, 0.18), DayF());
        hill = lerp(hill, float3(0.12, 0.07, 0.12), GoldF() * 0.5);
        c = hill;
    }
    return c;
}

float4 PS_Aurora(V2P i) : SV_Target
{
    float aspect = Res.x / Res.y;
    float2 p = float2(i.uv.x * aspect, i.uv.y);
    float horizon = 0.30;
    float3 col;
    if (p.y >= horizon)
        col = AuroraAbove(p, aspect, horizon);
    else
    {
        float d = horizon - p.y;
        float ripple = vnoise(float2(p.x * 4.0, p.y * 90.0 / (d * 6.0 + 0.3) - Time * 0.5)) - 0.5;
        float2 q = float2(p.x + ripple * 0.01 * (d * 8.0 + 0.2), horizon + d);
        float3 refl = AuroraAbove(q, aspect, horizon);
        float3 water = lerp(float3(0.004, 0.008, 0.016), float3(0.05, 0.10, 0.13), DayF());
        col = lerp(water, refl, 0.62 - d * 0.6);
        col += float3(0.6, 0.8, 1.0) * smoothstep(0.42, 0.5, ripple) * 0.015;
    }
    return Out(col, i.pos);
}

// ---------------------------------------------------------------- Berge im Nebel
float4 PS_Mountains(V2P i) : SV_Target
{
    float aspect = Res.x / Res.y;
    float2 p = float2(i.uv.x * aspect, i.uv.y);
    float horizon = 0.40;
    float3 col = SkyColor(saturate((p.y - 0.25) / 0.75));
    col += Stars(p) * NightF() * 0.8;
    col += Moon(p, float2(aspect * 0.24, 0.82));
    col += SunGlow(p, SunPos(aspect, horizon));

    // dünne hohe Wolken
    float wisp = fbm(float2(p.x * 0.9 + Time * 0.004, p.y * 5.0));
    col = lerp(col, SkyColor(0.0) * 1.1 + SunColor() * GoldF() * 0.2, smoothstep(0.55, 0.8, wisp) * smoothstep(0.55, 0.85, p.y) * 0.35);

    float3 haze = SkyColor(0.02) + NightF() * float3(0.03, 0.04, 0.07);
    float3 dark = lerp(float3(0.006, 0.008, 0.016), float3(0.05, 0.08, 0.11), DayF());
    dark = lerp(dark, float3(0.09, 0.05, 0.09), GoldF() * 0.6);

    [unroll] for (int k = 0; k < 5; k++)   // hinten nach vorne
    {
        float fk = k;
        float depth = fk / 4.0;
        float base = 0.54 - depth * 0.40;
        float amp = 0.12 + depth * 0.06;
        float freq = 1.1 + depth * 1.2;
        float ridge = base + amp * ridged(float2(p.x * freq + fk * 17.31 + Seed, fk * 3.1));
        float m = smoothstep(ridge + 0.0015, ridge - 0.0015, p.y);
        float3 mc = lerp(haze, dark, 0.30 + depth * 0.70);
        mc *= 0.80 + 0.25 * saturate((p.y - base) / amp);
        col = lerp(col, mc, m);

        // Nebel im Tal vor dieser Kette
        float fogY = base + 0.01;
        float fog = fbm3(float2(p.x * 1.8 - Time * (0.006 + fk * 0.004) + fk * 11.0, p.y * 7.0 + fk));
        float band = exp(-pow((p.y - fogY) / (0.045 + depth * 0.03), 2.0));
        col = lerp(col, haze * (0.95 + 0.15 * DayF()), saturate(band * smoothstep(0.3, 0.7, fog) * 1.3 * (1.0 - depth * 0.35)));
    }
    return Out(col, i.pos);
}

// ---------------------------------------------------------------- Meer
float4 PS_Ocean(V2P i) : SV_Target
{
    float aspect = Res.x / Res.y;
    float2 p = float2(i.uv.x * aspect, i.uv.y);
    float horizon = 0.40;
    float3 col;
    float2 sp = SunPos(aspect, horizon);
    if (p.y >= horizon)
    {
        float h = (p.y - horizon) / (1.0 - horizon);
        col = SkyColor(h);
        col += Stars(p) * NightF() * 0.9;
        col += Moon(p, float2(aspect * 0.70, 0.76));
        col += SunGlow(p, sp);
        float c = fbm(float2(p.x * 0.8 + Time * 0.005, p.y * 4.0 - Time * 0.001));
        float cov = smoothstep(0.52, 0.78, c) * smoothstep(0.0, 0.25, h) * 0.55;
        float3 cc = lerp(SkyColor(0.0) * 0.9, float3(0.95, 0.95, 0.97), DayF() * (1.0 - GoldF() * 0.6));
        cc = lerp(cc, float3(1.0, 0.6, 0.45), GoldF() * 0.6);
        col = lerp(col, cc, cov);
    }
    else
    {
        float d = horizon - p.y;
        float persp = 1.0 / (d + 0.02);
        float2 wp = float2((p.x - aspect * 0.5) * persp, persp * 1.5);
        float wave = fbm(wp * float2(1.2, 2.5) + float2(Time * 0.03, -Time * 0.12));
        float wave2 = vnoise(wp * float2(3.0, 7.0) + float2(-Time * 0.05, -Time * 0.3));
        float slope = (wave - 0.5) + (wave2 - 0.5) * 0.5;
        float3 refl = SkyColor(saturate(d * 1.2 + slope * 0.08));
        float3 deep = lerp(float3(0.004, 0.012, 0.025), float3(0.02, 0.12, 0.18), DayF());
        float fres = 0.25 + 0.75 * exp(-d * 6.0);
        col = lerp(deep, refl, fres);

        float spread = 0.015 + d * 0.5;
        float glint = pow(saturate(wave2 + slope * 0.5), 6.0) * 3.0;
        float sunPath = exp(-pow((p.x - sp.x + slope * 0.05) / spread, 2.0));
        float sunVis = smoothstep(-3.0, 3.0, SunElev) * (1.0 - smoothstep(30.0, 70.0, SunElev) * 0.6);
        col += SunColor() * sunPath * (0.25 + glint) * sunVis * 0.8;
        float moonPath = exp(-pow((p.x - aspect * 0.70 + slope * 0.05) / spread, 2.0));
        col += float3(0.6, 0.65, 0.8) * moonPath * glint * NightF() * 0.35;
        col = lerp(col, SkyColor(0.0), exp(-d * 40.0) * 0.6);
    }
    return Out(col, i.pos);
}

// ---------------------------------------------------------------- Wolkenhimmel
float4 PS_Clouds(V2P i) : SV_Target
{
    float aspect = Res.x / Res.y;
    float2 p = float2(i.uv.x * aspect, i.uv.y);
    float3 col = SkyColor(p.y * 0.9 + 0.1);
    col += Stars(p) * NightF();
    col += Moon(p, float2(aspect * 0.72, 0.72));
    float2 sp = SunPos(aspect, -0.05);
    col += SunGlow(p, sp);

    float2 q = float2(p.x * 1.1 + Time * 0.008, p.y * 2.2);
    float warp = fbm3(q * 0.7 + Time * 0.003);
    float2 cq = q * 1.4 + warp * 0.5 + float2(Time * 0.004, 0.0);
    float c1 = fbm(cq);
    float cov = smoothstep(0.47, 0.68, c1) * smoothstep(-0.1, 0.3, p.y);
    float2 toSun = normalize(sp - p + 0.0001) * 0.05;
    float c2 = fbm(cq + float2(toSun.x * 1.54, toSun.y * 3.08));
    float shade = saturate((c1 - c2) * 5.0 + 0.55);

    float d = DayF(), g = GoldF();
    float3 cLit = lerp(float3(0.13, 0.14, 0.20), float3(0.97, 0.97, 0.98), d);
    float3 cSh  = lerp(float3(0.03, 0.035, 0.06), float3(0.55, 0.60, 0.70), d);
    cLit = lerp(cLit, lerp(float3(1.0, 0.58, 0.38), float3(1.0, 0.72, 0.58), Morning), g * 0.8);
    cSh = lerp(cSh, float3(0.32, 0.22, 0.38), g * 0.7);
    col = lerp(col, lerp(cSh, cLit, shade), cov * 0.95);
    col += SunColor() * exp(-length(p - sp) * 4.0) * cov * (1.0 - cov) * 1.5 * smoothstep(-4.0, 2.0, SunElev);
    return Out(col, i.pos);
}

// ---------------------------------------------------------------- Farbfluss
float4 PS_Flow(V2P i) : SV_Target
{
    float aspect = Res.x / Res.y;
    float2 p = float2(i.uv.x * aspect, i.uv.y) * 1.2 + Seed;
    float t = Time * 0.025;
    float2 a = float2(fbm(p + float2(0.0, t)), fbm(p + float2(5.2, 1.3) - t));
    float2 b = float2(fbm(p + 3.0 * a + float2(1.7, 9.2) + t * 0.7), fbm(p + 3.0 * a + float2(8.3, 2.8) - t * 0.5));
    float f = fbm(p + 3.0 * b);

    float3 n1 = float3(0.01, 0.01, 0.05), n2 = float3(0.20, 0.06, 0.42), n3 = float3(0.02, 0.35, 0.50);
    float3 d1 = float3(0.03, 0.20, 0.52), d2 = float3(0.10, 0.62, 0.70), d3 = float3(0.90, 0.95, 0.96);
    float3 m1 = float3(0.55, 0.30, 0.55), m2 = float3(1.00, 0.62, 0.50), m3 = float3(1.00, 0.90, 0.72);
    float3 e1 = float3(0.22, 0.06, 0.30), e2 = float3(0.92, 0.28, 0.30), e3 = float3(1.00, 0.70, 0.25);
    float dd = DayF(), g = GoldF() * 0.9;
    float3 c1 = lerp(lerp(n1, d1, dd), lerp(e1, m1, Morning), g);
    float3 c2 = lerp(lerp(n2, d2, dd), lerp(e2, m2, Morning), g);
    float3 c3 = lerp(lerp(n3, d3, dd), lerp(e3, m3, Morning), g);

    float fs = smoothstep(0.25, 0.75, f);
    float3 col = lerp(c1, c2, fs);
    col = lerp(col, c3, smoothstep(0.75, 1.15, length(b)) * 0.85);
    col = lerp(col, c1, smoothstep(0.55, 0.8, a.y) * 0.5);
    col *= 0.75 + 0.45 * fs;
    float2 v = i.uv - 0.5;
    col *= 1.0 - dot(v, v) * 0.6;
    return Out(col, i.pos);
}
""";
}
