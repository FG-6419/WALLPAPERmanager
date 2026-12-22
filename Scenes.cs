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
public enum SceneKind { None, Aurora, Mountains, Ocean, Clouds, Flow, Diner, Hospital, Christmas, Cabin, Gotham, Alley, Witch, Lounge, Cyber }

/// <summary>Tageszeit der Szenen: nach der Uhr (Sonnenstand) oder fest.</summary>
public enum SceneTime { Auto, Morning, Day, Evening, Night }

public sealed record SceneAnimation(int Speed = 100, int Frequency = 100, int Weather = 0, int Strength = 65)
{
    internal static readonly SceneAnimation Default = new();
    internal float Rate => Math.Clamp(Speed, 10, 300) / 100f;
    internal float Density => Math.Clamp(Frequency, 0, 300) / 100f;

    internal static int Period(SceneKind kind) => kind switch
    {
        SceneKind.Ocean => 100, SceneKind.Diner => 13, SceneKind.Hospital => 42,
        SceneKind.Gotham => 35, SceneKind.Alley => 17, SceneKind.Christmas => 23, SceneKind.Cyber => 19,
        _ => 0
    };

    // Maximal drei gleichzeitige Durchfahrten, damit langsame Objekte nicht überlappen.
    internal float Events(SceneKind kind) => kind == SceneKind.Christmas ? Density : Math.Min(Density, 3 * Rate);

    internal string Description(SceneKind kind)
    {
        string effect = kind switch
        {
            SceneKind.Ocean => "Piratenschiff", SceneKind.Diner => "Oldtimer",
            SceneKind.Hospital => "Yacht", SceneKind.Gotham => "Hubschrauber",
            SceneKind.Alley => "Taxi", SceneKind.Christmas => "Schneefall und Sternschnuppen bei Nacht",
            SceneKind.Cyber => "Neongleiter", SceneKind.Cabin => "Wolken vor den Fenstern", SceneKind.Witch => "Glühwürmchen",
            _ => "Lichtschimmer und schwebende Partikel"
        };
        if (Density == 0) return $"{effect} aus. Die Grundanimation läuft weiter.";
        if (Period(kind) == 0) return $"Die Häufigkeit regelt die Dichte der Effekte ({effect}).";
        return $"{effect} · etwa alle {Period(kind) / Events(kind):0.#} s" +
            (Events(kind) < Density ? " (Abstand bei niedrigem Tempo begrenzt)" : "");
    }
}

internal static class Scenes
{
    public static readonly SceneKind[] All = { SceneKind.Ocean, SceneKind.Christmas, SceneKind.Witch, SceneKind.Lounge, SceneKind.Hospital, SceneKind.Gotham, SceneKind.Cabin, SceneKind.Diner, SceneKind.Alley, SceneKind.Cyber };
    public static readonly SceneTime[] Times = { SceneTime.Auto, SceneTime.Morning, SceneTime.Day, SceneTime.Evening, SceneTime.Night };

    // Alte Nummern sind auch in Profilen und Pinwänden gespeichert.
    public static SceneKind Resolve(SceneKind k) => k == SceneKind.None || Array.IndexOf(All, k) >= 0 ? k : SceneKind.Ocean;

    public static string Name(SceneKind k) => Resolve(k) switch
    {
        SceneKind.Cyber => "Neon City",
        SceneKind.Ocean => "Piratenwelt",
        SceneKind.Christmas => "Weihnachtswelt",
        SceneKind.Witch => "Hexenwald",
        SceneKind.Lounge => "Champagnerbar",
        SceneKind.Hospital => "Krankenzimmer",
        SceneKind.Gotham => "Gotham City",
        SceneKind.Cabin => "Flugzeug",
        SceneKind.Diner => "Diner",
        SceneKind.Alley => "New York – Hinterhof",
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
        public float SunX, Seed, Morning, World;
        public float Cycle, Gap, Density, Weather;
        public float Strength, WeatherTime, Reserved1, Reserved2;
    }

    private static readonly ConcurrentDictionary<string, byte[]?> Bytecode = new();

    private readonly ID3D11Device _dev;
    private readonly ID3D11DeviceContext _ctx;
    private ID3D11Texture2D? _tex;
    private ID3D11RenderTargetView? _rtv;
    private ID3D11VertexShader? _vs;
    private ID3D11PixelShader? _ps;
    private ID3D11ShaderResourceView? _backdrop, _movingObjects;
    private ID3D11SamplerState? _sampler;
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

    // Vormultipliziertes Alpha hält Takelage und Baumkronen beim Verkleinern sauber.
    private ID3D11ShaderResourceView LoadTexture(string name)
    {
        using var stream = typeof(SceneRenderer).Assembly.GetManifestResourceStream(name)!;
        using var bitmap = new Bitmap(stream);
        var desc = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)bitmap.Width,
            (uint)bitmap.Height, 1, 0, BindFlags.ShaderResource | BindFlags.RenderTarget)
            { MiscFlags = ResourceOptionFlags.GenerateMips };
        using var tex = _dev.CreateTexture2D(desc);
        var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try { _ctx.UpdateSubresource(tex, 0, null, data.Scan0, (uint)data.Stride, 0); }
        finally { bitmap.UnlockBits(data); }
        var view = _dev.CreateShaderResourceView(tex);
        _ctx.GenerateMips(view);
        return view;
    }

    private void ReleaseTextures()
    {
        _backdrop?.Dispose(); _backdrop = null;
        _movingObjects?.Dispose(); _movingObjects = null;
        _sampler?.Dispose(); _sampler = null;
    }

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
    public bool Render(SceneKind kind, double time, SceneTime sceneTime, float seed = 0, SceneAnimation? animation = null)
    {
        if (_tex == null || kind == SceneKind.None) return false;
        kind = Scenes.Resolve(kind);
        if (_vs == null)
        {
            var vs = GetBytecode("VS", "vs_4_0");
            if (vs == null) return false;
            _vs = _dev.CreateVertexShader(vs);
            _cb = _dev.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<Params>(), BindFlags.ConstantBuffer));
        }
        if (_ps == null || _psKind != kind)
        {
            var ps = GetBytecode(kind == SceneKind.Ocean ? "PS_Ocean" : "PS_World", "ps_4_0");
            if (ps == null) return false;
            ReleaseTextures();
            _ps?.Dispose();
            _ps = _dev.CreatePixelShader(ps);
            _psKind = kind;
        }

        var sun = Scenes.Sun(sceneTime, DateTime.Now);
        var anim = animation ?? SceneAnimation.Default;
        int period = SceneAnimation.Period(kind);
        float events = anim.Events(kind);
        double offset = kind switch
        {
            SceneKind.Ocean => .064, SceneKind.Hospital => .25, SceneKind.Gotham => .15,
            SceneKind.Cyber => .055, SceneKind.Diner or SceneKind.Alley => .04, _ => 0
        };
        if (period > 0 && kind is not (SceneKind.Ocean or SceneKind.Christmas)) offset += seed * 17 / period;
        double cycle = period == 0 ? 0 : time * events / period + offset;
        var p = new Params
        {
            ResX = _w, ResY = _h,
            Cycle = (float)(cycle - 2 * Math.Floor(cycle / 2)),
            Gap = events > 0 ? anim.Rate / events : 0, Density = anim.Density, Weather = anim.Weather,
            Strength = Math.Clamp(anim.Strength,0,100)/100f, WeatherTime = (float)(time%20000),
            Time = (float)(time * anim.Rate % 20000.0),   // Gleitkomma-Genauigkeit der Rauschfunktionen
            SunElev = sun.Elev, SunX = sun.X, Morning = sun.Morning ? 1 : 0, Seed = seed, World = (int)kind,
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
        _sampler ??= _dev.CreateSamplerState(SamplerDescription.LinearClamp);
        _backdrop ??= LoadTexture(kind == SceneKind.Ocean ? "SeaCastle.png" : $"World{kind}.png");
        _ctx.PSSetSampler(0, _sampler);
        _ctx.PSSetShaderResource(0, _backdrop);
        if (kind is SceneKind.Ocean or SceneKind.Diner or SceneKind.Hospital or SceneKind.Gotham or SceneKind.Alley or SceneKind.Cyber)
        {
            _movingObjects ??= LoadTexture(kind switch { SceneKind.Ocean => "SeaShip.png", SceneKind.Cyber => "WorldSpeeder.png", _ => "WorldTraffic.png" });
            _ctx.PSSetShaderResource(1, _movingObjects);
        }
        _ctx.Draw(3, 0);
        _ctx.PSSetShaderResource(0, null!);
        _ctx.PSSetShaderResource(1, null!);
        _ctx.PSSetSampler(0, null);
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
        ReleaseTextures();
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
    float World;
    float Cycle;
    float Gap;
    float Density;
    float Weather;
    float Strength, WeatherTime, Reserved1, Reserved2;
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
float Bell(float x) { return exp(-x*x); }
float GoldF() { return Bell((SunElev-1.5)/8.0); }

float3 Palette(float3 night, float3 day, float3 dawn, float3 dusk)
{
    return lerp(lerp(night,day,DayF()),lerp(dusk,dawn,Morning),GoldF());
}
float3 SkyColor(float h)
{
    float3 zen=Palette(float3(.018,.031,.105),float3(.045,.28,.54),float3(.27,.44,.67),float3(.32,.39,.56));
    float3 mid=Palette(float3(.065,.13,.255),float3(.29,.62,.84),float3(.81,.71,.75),float3(.87,.57,.40));
    float3 low=Palette(float3(.25,.36,.49),float3(.88,.946,.985),float3(1,.84,.67),float3(.97,.64,.44));
    return lerp(lerp(low,mid,smoothstep(-.09,.45,h)),zen,smoothstep(.22,1.08,h));
}
float3 Lamp()
{
    return Palette(float3(.65,.84,1),float3(1,.99,.86),float3(1,.83,.57),float3(1,.57,.23));
}
float2 LightPos(float aspect,float horizon)
{
    float y=horizon+(1-horizon)*(.128+clamp(SunElev,-15,60)*.013);
    return lerp(float2(lerp(SunX,.5,.26*GoldF())*aspect,y+.035*GoldF()),float2(.728*aspect,.789),NightF());
}
float Stars(float2 p, float scale)
{
    float2 g=p*scale, cell=floor(g);
    float h=hash12(cell+Seed);
    float2 o=.2+.6*float2(hash12(cell+17.3),hash12(cell+41.9));
    float r=length(frac(g)-o);
    float bright=smoothstep(.944,1,h);
    return bright*(1-smoothstep(.012,.065+.095*bright,r))*(.78+.22*sin(Time*(1+h)+h*376));
}
float3 Sky(float2 p,float2 light,float horizon)
{
    float h=saturate((p.y-horizon)/(1-horizon));
    float3 c=SkyColor(h);
    float2 delta=p-light;
    float r=length(delta);
    float n=NightF(), g=GoldF();
    float halo=exp(-r*4.4)*.36+exp(-r*13)*.48+exp(-r*43)*.35;
    c+=Lamp()*halo*(.53-.32*n);
    c+=float3(1,.51,.22)*g*Bell(delta.x*2.7)*Bell(h*5)*.22;
    if(n>.001)
    {
        float gas=fbm(p*float2(2.5,4.0)+Seed);
        float dust=Bell((p.y-.53-.35*sin(p.x*1.6)+.25*gas)*6);
        c+=n*(float3(.19,.13,.27)*gas*gas*dust+
            (.75*Stars(p,60)+.43*Stars(p+2.7,124))*smoothstep(.04,.5,h));
    }
    float disc=1-smoothstep(.013+.015*n,.019+.015*n,r);
    float3 moon=float3(.82,.92,1)*(.89+.17*fbm(delta*105));
    return lerp(c,lerp(float3(1,.995,.86),moon,n),disc);
}

float4 Out(float3 c,float4 pos)
{
    float2 uv=pos.xy/Res-.5;
    c*=1.028-.36*dot(uv,uv);
    return float4(saturate(c+(hash12(pos.xy)-.5)/180),1);
}

// Zwei Driftgeschwindigkeiten für die großen Wolken und ihre feinen Ausläufer.
float CloudField(float2 q)
{
    float warp=fbm3(q*.61+float2(0,Time*.014));
    q+=warp*.81;
    return fbm(q)+.13*fbm3(q*6.3+Time*.025)+.17*warp;
}

// Winkelabhängige Lichtdurchlässigkeit: die Strahlen bleiben an die
// Lichtquelle gebunden, während sich das Wolkenfeld davor bewegt.
float3 ScatteredLight(float2 v,float cover)
{
    float r=length(v);
    float2 dir=v/max(r,.0001);
    float beams=fbm3(dir*3.3+float2(Time*.069,Seed));
    beams+=.11*vnoise(dir*18+Time*.08);
    float spread=exp(-r*3.6)*smoothstep(.012,.085,r);
    float rays=spread*smoothstep(.38,.86,beams)*(.36+.64*saturate(-dir.y+.21));
    float bloom=exp(-r*18)*.62+exp(-r*47)*1.23;
    float streak=Bell(v.y*140)*exp(-abs(v.x)*13)*.24;
    return lerp(float3(1,.69,.43),float3(.92,.97,1),DayF())*
        (bloom*.79+streak+rays*(.19+.23*GoldF()))*(1-.88*cover)*(1-NightF());
}

float3 Cirrus(float3 sky,float2 p,float2 light,float horizon)
{
    float h=p.y-horizon;
    float2 v=p-light;
    float r=length(v);
    float2 q=float2(p.x*3.7+Time*.038+Seed,log(1+max(h,0)*5)*2.65);
    float field=CloudField(q);
    float density=field-.64-.14*exp(-r*10);
    float cov=smoothstep(-.044,.045,density)*smoothstep(.013,.109,h);
    float edge=Bell((density-.016)*24)*(.25+.75*exp(-r*3));
    float3 shade=Palette(float3(.033,.06,.114),float3(.42,.56,.71),float3(.52,.39,.44),float3(.32,.245,.245));
    float3 lit=lerp(SkyColor(.08),float3(1,.97,.89),.37*(1-NightF()));
    float3 tint=lerp(shade,lit,saturate(.51-1.94*density+.22*sin(q.y*4)+.32*edge));
    tint+=Lamp()*exp(-r*4)*(.36+.89*edge)*(1-.75*NightF());
    float3 c=lerp(sky,tint,cov*(.94-.49*NightF()));
    c+=ScatteredLight(v,cov);
    return lerp(c,SkyColor(.045),.28*exp(-max(h,0)*19));
}

// Ein Baum pro Zelle. Die Kronen wachsen in überlappenden Astquirlen.
float Pines(float2 p,float root,float size,float seed)
{
    float x=p.x/size*3.2+seed;
    float rnd=hash12(float2(floor(x),seed));
    float h=(p.y-root)/(size*(.35+.65*rnd));
    float width=abs(frac(x)-.5+.24*(rnd-.5));
    float whorl=frac((8+4*rnd)*h+rnd+.75*width);
    float crown=(1-h)*(.36+.35*(1-whorl)+.075*sin(h*127+rnd*43));
    crown+=.023*sin(253*h+width*15);
    crown=max(crown,.022);
    float aa=min(.15,1.25/(size*Res.y));
    return max(1-smoothstep(-.07,.06,h),(1-smoothstep(crown-aa,crown+aa,width))*step(h,1));
}

Texture2D Chateau : register(t0);
Texture2D MovingObjects : register(t1);
SamplerState SeaFilter : register(s0);

// Die bernsteinfarbenen Scheiben sind Lichtquellen, unabhängig von
// der Helligkeit des Mauerwerks oder der Schiffsplanken.
float3 SeaLight(float4 pixel,float2 uv,float distanceFade,float windowZone)
{
    float3 rgb=pixel.rgb/max(.001,pixel.a);
    float amber=smoothstep(.15,.43,rgb.r-rgb.b)*smoothstep(.41,.78,rgb.r)
        *smoothstep(.08,.27,rgb.g-rgb.b)*windowZone;
    float lamps=1-smoothstep(3,10,SunElev);
    float3 ambient=Palette(float3(.21,.32,.54),float3(1.05,1.08,1.12),
        float3(.92,.85,.85),float3(.88,.74,.72));
    float3 c=rgb*ambient*(1-.64*amber);
    c+=float3(1,.54,.127)*lamps*amber*1.35;
    c+=Lamp()*GoldF()*.125*pow(saturate(uv.x),3)*rgb;
    return lerp(c,SkyColor(.14),distanceFade);
}

float3 Castle(float3 c,float2 p,float aspect)
{
    float size=min(.697,aspect*.426);
    // Bei Hochformat bleibt die Klippe am Wasser, ohne das Schloss zu strecken.
    float baseY=max(-.013,.355-.54*size);
    float2 uv=float2(p.x/size+.125,1-(p.y-baseY)/size);
    float lod=max(0,log2(1254/(size*Res.y)));
    if(uv.x>1.13 || uv.y<0 || uv.y>1.035) return c;
    float waves=fbm3(float2(p.x*46,p.y*315+Time*1.1));
    float wet=smoothstep(.74,.97,uv.y);
    float shore=uv.x+.012*(waves-.5)-.99+.50*max(0,uv.y-.86);
    float foam=Bell((shore-.029)*28)*wet*smoothstep(.31,.73,waves);
    c=lerp(c,SkyColor(.09),.85*foam);
    c+=float3(1,.49,.13)*wet*Bell((shore-.052)*15)*smoothstep(.52,.78,waves)
        *(1-smoothstep(3,10,SunElev))*.53;
    if(uv.x>=1 || uv.y>=1) return c;
    float4 img=Chateau.SampleLevel(SeaFilter,uv,lod);
    float3 stone=SeaLight(img,uv,.026,1-smoothstep(.64,.74,uv.y));
    float3 blur=Chateau.SampleLevel(SeaFilter,uv,lod+2.35).rgb;
    stone+=float3(1,.47,.12)*smoothstep(.24,.56,blur.r-blur.b)*.29*
        (1-smoothstep(3,10,SunElev))*(1-smoothstep(.65,.72,uv.y));
    return lerp(c,stone,img.a);
}

// Die Periode teilt den Zeitzyklus der Szene. Der Rücksprung liegt
// hinter dem rechten Rand, der Neubeginn links hinter dem Schloss.
float3 Privateer(float3 sea,float2 p,float aspect,float phase)
{
    float size=min(.38,aspect*.244);
    if (phase>=1) return sea;
    float x=lerp(-size*.59,aspect+size*.99,phase);
    float swell=sin(Time*1.16+1.4*x);
    float heave=.006*swell+.002*sin(Time*2.07);
    float pitch=.023*cos(Time*1.16+1.4*x)+.009*sin(Time*.71);
    float2 q=(p-float2(x,.351))/size;
    if(q.x< -1.65 || q.x>.59 || q.y>1.04) return sea;
    float water=fbm3(float2(p.x*42-Time*.87,p.y*353+Time*.95));
    float stern=saturate((-q.x-.26)*.76);
    float trail=Bell((q.y+.023+.035*stern)/(.018+.072*stern))*stern*(1-stern)*3.9;
    trail*=1-smoothstep(.935,.995,phase);
    float bow=Bell((q.x-.33)*12)*Bell((q.y-.002)*39);
    float3 foam=lerp(SkyColor(.08),Lamp(),.42);
    sea=lerp(sea,foam,saturate((trail+bow)*smoothstep(.29,.76,water)));
    if(abs(q.x)>.57) return sea;
    float waterline=q.y+.022*(water-.45);
    float depth=max(0,-waterline);
    float2 reflected=float2(q.x+(water-.44)*(.035+depth*.7),abs(waterline)+depth*.54);
    float2 local=lerp(q,reflected,1-smoothstep(-.006,.002,waterline));
    local.y-=heave;
    local=mul(float2x2(cos(pitch),sin(pitch),-sin(pitch),cos(pitch)),local);
    float2 uv=float2(.5+local.x,.914-local.y);
    if(any(uv<0) || any(uv>1)) return sea;
    float lod=max(0,log2(1254/(size*Res.y)));
    float4 img=MovingObjects.SampleLevel(SeaFilter,uv,lod+depth*3);
    float windows=(1-smoothstep(.15,.245,uv.x))*smoothstep(.54,.65,uv.y);
    float3 ship=SeaLight(img,uv,.092,windows);
    float reflection=(.5+.19*water)*exp(-depth*4.6);
    float coverage=lerp(reflection,1,smoothstep(-.009,.004,waterline));
    float3 c=lerp(sea,ship,img.a*coverage);
    return lerp(c,foam,.56*Bell(waterline*85)*smoothstep(.36,.79,water)*img.a);
}

// Meer: Bewegte Wellenkämme und Küstenlandschaft.
float3 weatherLayer(float3 c, float2 uv, float exposure);
float4 PS_Ocean(V2P i) : SV_Target
{
    float aspect=Res.x/Res.y;
    float2 p=float2(i.uv.x*aspect,i.uv.y);
    float h=.425;
    float2 sun=LightPos(aspect,h);
    float3 c;
    if(p.y>=h)
    {
        c=Cirrus(Sky(p,sun,h),p,sun,h);
        float island=h+.078*fbm(float2(7*p.x+Seed,1.9))-.15*min(p.x,aspect-p.x);
        c=lerp(c,SkyColor(.57)*.74,.47*(1-smoothstep(island-.002,island+.002,p.y)));
    }
    else
    {
        float d=h-p.y;
        float z=1/(d+.083);
        float2 w=float2((p.x-aspect*.5)*z,z);
        float t=Time*.65;
        float swell=fbm3(w*float2(2.6,6)+float2(.33*t,-t));
        float detail=fbm3(w*float2(6,23)+float2(-t,1.3*t)+swell);
        float chop=vnoise(w*float2(17,58)+float2(t,-t*2.4)+detail*2);
        float slope=(swell-.44)*.9+(detail-.43)*.65+(chop-.5)*.25;
        float3 deep=Palette(float3(.003,.028,.088),float3(.008,.20,.267),float3(.052,.15,.295),float3(.066,.044,.185));
        float3 surf=lerp(deep,SkyColor(.18),.44)+float3(0,.15,.14)*DayF();
        c=lerp(deep,surf,saturate(.31+slope*1.6));
        c=lerp(c,SkyColor(.09),saturate(.34-d*.85+slope*.53));
        float path=(p.x-sun.x+.12*slope)/(.036+d*.49);
        float sparkle=smoothstep(.18,.47,slope+.18*(chop-.5));
        float3 steel=lerp(float3(.13,.16,.22),float3(.55,.61,.69),saturate(.43+1.6*slope));
        c=lerp(c,steel,.74*GoldF());
        c+=lerp(Lamp(),float3(1,.86,.71),GoldF())*(.28*Bell(path*.58)+2.3*sparkle*Bell(path));
        c+=float3(.65,.84,.94)*smoothstep(.29,.49,slope)*(.24+.37*DayF());
        c=lerp(c,SkyColor(0),.49*exp(-d*23));
        c+=ScatteredLight(p-sun,0)*exp(-d*15);
    }
    // Warmes Streulicht im Dunst über dem Horizont.
    c=lerp(c,SkyColor(.08)+Lamp()*.12,Bell((p.y-h)*17)*.38*GoldF());
    if (Gap>0)
    {
        float phase = frac(Cycle)*Gap;
        c=Privateer(c,p,aspect,phase);
        if (Gap<1) c=Privateer(c,p,aspect,phase+Gap);
        if (Gap<.5) c=Privateer(c,p,aspect,phase+2*Gap);
    }
    c=Castle(c,p,aspect);
    // Zwei zerklüftete Klippen mit bewegtem Schaum am Fuß.
    [unroll] for(int k=0;k<2;k++)
    {
        float2 local=(p-float2(aspect*(.665-.133*k),.224-.047*k))/(1-.43*k);
        if(abs(local.x)<.22 && abs(local.y)<.17)
        {
            float rough=ridged(local*float2(20,15)+k);
            float coast=length(local*float2(1,3))-.124+.03*rough;
            float spray=fbm3(local*float2(27,88)+float2(Time*.36,-Time*.78));
            float foam=Bell((coast+.028*(spray-.5))*37)*smoothstep(.24,.69,spray);
            c=lerp(c,lerp(SkyColor(.08),Lamp(),.36),foam*.86);
            float ridge=k==0 ? .086-4.9*local.x*local.x+.021*sin(local.x*43)
                             : .084-.59*abs(local.x+.04)-.27*local.x;
            ridge+=.046*(rough-.45)+.012*(vnoise(local*123)-.5);
            float foot=local.y+.019+.021*spray-.17*abs(local.x);
            float rock=smoothstep(-.003,.003,min(min(ridge-local.y,foot),.142-abs(local.x)+.041*(rough-.45)));
            float vein=ridged(float2(local.x*43-local.y*25,local.y*18));
            float gleam=saturate(.4+local.x*3+rough-.64*vein+local.y*3);
            float3 stone=lerp(float3(.065,.067,.088),SkyColor(.59)*.54,gleam);
            stone+=Lamp()*.17*Bell((ridge-local.y)*91);
            stone+=SkyColor(.07)*smoothstep(.42,.79,vein)*.32;
            stone=lerp(stone,SkyColor(.09),.63*Bell(foot*74)*spray);
            c=lerp(c,stone,rock);
        }
    }
    return Out(weatherLayer(c,float2(i.uv.x,1-i.uv.y),1),i.pos);
}

// Alle Effekte sind am Bild verankert, auch auf Hochformat- und Ultrawide-Monitoren.
float glowAt(float2 uv, float2 center, float2 radius)
{
    float2 d = (uv-center)/radius;
    return exp(-dot(d,d));
}

float dust(float2 p, float cells, float2 velocity, float size, float stretch)
{
    float2 q = (p - velocity * Time) * cells;
    q.x += .23 * sin(1.7*q.y/cells + Time*.68);
    float2 cell = floor(q);
    float h = hash12(cell+Seed);
    float2 d = frac(q)-.2-.6*float2(h,hash12(cell+17));
    d.y /= stretch;
    float r = max(.65*cells/Res.y,size*(.5+h));
    return (1-smoothstep(0,r,length(d)))*(.55+.45*sin(Time*1.6+43*h));
}

// Fenster und Himmel aus Bildposition und Farbe bestimmen. Die Koordinaten
// liegen vor dem Monitorbeschnitt, damit Rahmen und Horizont deckungsgleich bleiben.
float windowBand(float x, float a, float b)
{
    return smoothstep(a-.004,a+.004,x)*(1-smoothstep(b-.004,b+.004,x));
}

float skyMask(float2 uv, float3 rgb)
{
    float x=uv.x, y=uv.y;
    float blue = rgb.b-rgb.r;
    float cool = smoothstep(.015,.11,blue)*smoothstep(.10,.30,rgb.b);
    if (World==6) // Diner
    {
        float pane = max(windowBand(x,0,.39)*smoothstep(.09,.24,y), windowBand(x,.423,.635)*smoothstep(.27,.30,y));
        float glass = smoothstep(.14,.31,rgb.b)*smoothstep(.10,.26,rgb.g);
        return pane*glass*(1-smoothstep(.35,.404,y));
    }
    if (World==7) // Krankenzimmer
    {
        float pane = windowBand(x,.295,.846)*smoothstep(.054-.073*x,.071-.073*x,y);
        float horizon = .38-.054*smoothstep(.47,.80,x);
        return pane*(1-smoothstep(horizon-.025,horizon+.035,y))*smoothstep(.24,.56,rgb.g);
    }
    if (World==8) // Schnee und Gebirgskamm behalten ihre Struktur
        return cool*(1-smoothstep(.13,.41,y))*smoothstep(.18,.48,rgb.b);
    if (World==9)
    {
        float glass = smoothstep(-.032,.058,blue)*smoothstep(.48,.84,rgb.b);
        return glass*windowBand(y,.13,.43)*smoothstep(.21,.32,abs(x-.5));
    }
    if (World==10)
        return cool*(1-smoothstep(.115,.47,y))*windowBand(x,.156,.926);
    if (World==11)
        return cool*windowBand(x,.584,.754)*(1-smoothstep(.115,.37,y));
    if (World==12)
    {
        float haze = smoothstep(.10,.45,rgb.b)*smoothstep(.0,.11,rgb.b-min(rgb.r,rgb.g));
        return haze*(1-smoothstep(.17,.57,y))*(1-smoothstep(.43,.69,x));
    }
    if (World==14) return cool*(1-smoothstep(.15,.55,y))*windowBand(x,.35,.82);
    float panes = max(windowBand(x,.138,.307),windowBand(x,.389,.464)*smoothstep(.1,.18,y));
    return panes*(1-smoothstep(.306,.408,y))*smoothstep(.15,.37,rgb.b);
}

float3 worldLighting(float3 c, float2 uv, float bright, float warm, float sky)
{
    float day = smoothstep(0,11,SunElev);
    float dark = 1-smoothstep(-9,0,SunElev);
    float dusk = 1-day-dark;
    float luma = dot(c,float3(.26,.64,.10));
    float indoor = (World==6 || World==7 || World==9 || World==13) ? 1 : 0;
    float3 daylight = lerp(float3(.29,.64,.96),float3(.88,.94,1),smoothstep(0,.42,uv.y));
    float cloud = smoothstep(.16,.94,luma);
    daylight = lerp(daylight,float3(.98,.99,1),cloud*.78);
    float3 horizon = lerp(float3(1,.38,.14),float3(1,.76,.53),Morning);
    float3 twilight = lerp(float3(.26,.25,.56),horizon,smoothstep(.0,.33,uv.y));
    twilight += .23*cloud;
    float3 midnight = float3(.008,.025,.085)+float3(.07,.12,.21)*(luma+.34*uv.y);
    // Vollmond nur in den beiden Nachtmotiven erhalten.
    if (World==10 || World==12)
    {
        float2 center = World==10 ? float2(.762,.075) : float2(.247,.092);
        float moon = glowAt(uv,center,float2(.055,.098));
        sky = max(sky,saturate(moon*3)*smoothstep(.46,.79,luma));
        midnight = lerp(midnight,c,cloud*saturate(moon*1.8));
        daylight = lerp(daylight,float3(.48,.75,.98),saturate(moon*1.7));
    }
    float3 skyColor = daylight*day + twilight*dusk + midnight*dark;
    float lamp = bright*max(warm,smoothstep(.24,.64,max(c.r,c.b)-c.g));
    if (World==7 || World==9) lamp *= .12;
    float3 night = c*lerp(float3(.25,.34,.55),float3(.49,.51,.65),indoor);
    night = lerp(night,c*float3(1.09,1,.95),lamp);
    if (World==7)
    {
        // Direktes Sonnenlicht auf Wasser und Boden verschwindet nachts.
        float reflection = glowAt(uv,float2(.409,.455),float2(.085,.24));
        night = lerp(night, float3(.24,.29,.43)*luma, reflection*.87);
    }
    float3 noon = c*float3(1.02,1.05,1.1);
    // Indirektes Tageslicht auf dunklen Fassaden, Böden und Möbeln.
    float bounce = World==7 || World==9 ? .035 : lerp(.22,.105,indoor);
    noon += bounce*float3(.75,.91,1)*smoothstep(.015,.24,luma)*(1-luma);
    float3 evening = c*lerp(float3(1.04,.78,.70),float3(1.06,.94,.87),Morning);
    float3 room = noon*day+evening*dusk+night*dark;
    return lerp(room,skyColor,sky);
}

// Objektkoordinaten relativ zur Fahrzeugbreite, Ursprung unten in der Mitte.
// Die vier Ausschnitte teilen sich eine Textur mit vormultipliziertem Alpha.
float3 vehicle(float3 scene, float2 uv, float night, float u, float dir)
{
    float t = Time + Seed*17;
    bool diner = World==6, boat = World==7, heli = World==10;
    if (u>=1) return scene;
    float x, y, width, mask = 1;
    float4 rect;
    if (diner)
    {
        if (uv.x>.365 || uv.y>.515) return scene;
        float travel = saturate(u*1.35);
        float distanceAlong = dir>0 ? travel : 1-travel;
        x = .425-.595*exp(-2.12*distanceAlong);
        y = .493-.248*x;
        width = .43*(.41-x);
        mask = (windowBand(uv.x,-.1,.046)+windowBand(uv.x,.079,.218)
              + windowBand(uv.x,.237,.29)+windowBand(uv.x,.304,.339));
        mask *= 1-smoothstep(.312,.339,uv.x);
        mask *= 1-smoothstep(.422,.431,uv.y+.21*(uv.x-.31));
        rect = float4(.136,.022,.864,.248);
    }
    else if (boat)
    {
        if (uv.y<.33 || uv.y>.49 || uv.x<.29 || uv.x>.70) return scene;
        x = .481+dir*(u-.5)*.57;
        y = .414+.0014*sin(t*1.55);
        width = .072;
        mask = windowBand(uv.x,.297,.378)+windowBand(uv.x,.389,.545)+windowBand(uv.x,.557,.696);
        mask *= 1-smoothstep(.61,.68,uv.x);
        mask *= 1-smoothstep(.413,.421,uv.y)*(1-smoothstep(.40,.417,uv.x));
        rect = float4(.118,.728,.882,.978);
    }
    else if (heli)
    {
        if (uv.y>.63) return scene;
        x = .5+dir*(u*1.72-.86);
        y = .154+.046*sin(t*.4)+.007*sin(t*1.15);
        width = .107+.021*sin(t*.31);
        rect = float4(.119,.505,.866,.727);
        float depth = uv.y-y+.008;
        float beam = uv.x-x-dir*(.022+depth*(.18+.34*sin(t*.71)));
        scene += float3(.56,.76,1)*night*Bell(beam/(.004+.12*abs(depth)))
            *smoothstep(0,.015,depth)*(1-smoothstep(.03,.46,depth))*.36;
    }
    else
    {
        x = .5+dir*(u*3.1-.94);
        y = dir>0?.85:.78;
        width = dir>0?.412:.347;
        rect = float4(.14,.255,.86,.495);
    }
    float2 q = (uv-float2(x,y))*float2(dir,.563)/width;
    if (abs(q.x)>1.3 || q.y<-.4 || q.y>.55 || mask<=0) return scene;
    float3 c = scene;
    float h = (rect.w-rect.y)/(rect.z-rect.x);
    float2 local = q;
    float opacity = 1;
    if (boat)
    {
        float wake = saturate(-q.x-.34);
        float water = vnoise(float2(uv.x*137-t*1.9,uv.y*860));
        c += (.10+.35*water)*Bell((q.y-.035*wake)*47)*wake*(1-wake)*3;
        if (q.y>0) { local.y=-q.y; local.x+=.12*(water-.5); opacity=.34*exp(-q.y*10); }
    }
    else if (heli)
    {
        float blink = pow(saturate(cos(t*5)),18);
        c += float3(1,.08,.02)*blink*glowAt(q,float2(-.482,-.28),float2(.048,.048));
    }
    else
    {
        c *= 1-.65*glowAt(q,float2(0,0),float2(.46,.036));
        if (q.y>0)
        {
            local.y = -q.y*1.3;
            local.x += .048*(vnoise(float2(q.x*20,uv.y*350+t*2))-.5);
            opacity = diner ? 0 : .46*exp(-q.y*5);
        }
    }
    if (abs(local.x)<.5 && local.y<=0 && local.y>=-h && opacity>0)
    {
        // Die Radnaben drehen sich relativ zum Blech. Das Profil bleibt am Boden.
        if (!diner && !heli && !boat)
        {
            float2 hub = float2(local.x<0 ? -.257 : .299,-.074);
            float2 spoke = local-hub;
            if (dot(spoke,spoke)<.003)
            {
                float angle = (u*3.1)/(width*.074);
                float sn,cs;
                sincos(angle,sn,cs);
                local = hub+float2(cs*spoke.x+sn*spoke.y,-sn*spoke.x+cs*spoke.y);
            }
        }
        float2 tex = lerp(rect.xy,rect.zw,float2(local.x+.5,1+local.y/h));
        float lod = max(0,log2(1254*(rect.z-rect.x)/(width*min(Res.x,Res.y*1.777))));
        float4 sprite = MovingObjects.SampleLevel(SeaFilter,tex,lod);
        float3 tint = lerp(float3(1,.97,.94),float3(.48,.53,.73),night);
        if (!diner && !boat && !heli) tint += float3(.28,.03,.13)*saturate(.6-q.x);
        c = c*(1-opacity*sprite.a)+sprite.rgb*tint*opacity;
    }
    if (!heli && !boat)
    {
        float3 headlights = float3(1,.88,.62);
        float3 tail = float3(1,.035,.01);
        c += (.22+.86*night)*(headlights*glowAt(q,float2(.467,-.131),float2(.056,.043))
                           +tail*glowAt(q,float2(-.47,-.15),float2(.049,.04)));
        c += night*headlights*.29*glowAt(q,float2(.71,.004),float2(.28,.055));
        c += night*tail*.26*glowAt(q,float2(-.46,.064),float2(.045,.126));
    }
    return lerp(scene,c,mask);
}

// Kurvenflug mit perspektivischer Größenänderung und pulsierendem Ionenstrahl.
float3 speeder(float3 c, float2 uv, float night)
{
    if (Gap<=0 || uv.y>.56) return c;
    float u=frac(Cycle)*Gap*1.55;
    if (u>.5) return c;
    float dir = Cycle<1 ? 1 : -1;
    float x=.5+dir*(u*4-1);
    float y=.235+.083*sin(u*10+.4)+.036*dir;
    float w=.175+.075*sin(u*6.283);
    float2 q=(uv-float2(x,y))*float2(dir,.563)/w;
    float slope=.117*cos(u*10+.4);
    q.y-=q.x*slope;
    if (q.x< -1.65 || q.x>.57 || abs(q.y)>.245) return c;
    float tail=max(0,-q.x-.43);
    float power=.86+.09*sin(Time*17)+.05*sin(Time*27);
    float jet=q.y-.023+.014*sin(tail*12-Time*6)*tail;
    float core=Bell(jet*41)*exp(-tail*5);
    float plume=Bell(jet*14)*exp(-tail*3);
    c+=power*float3(.15,.83,1)*(core+plume*.65)*smoothstep(.38,.47,-q.x);
    float2 tex=float2(q.x+.5,.5+3*q.y);
    if(all(tex>=0) && all(tex<=1))
    {
        float lod=max(0,log2(2172/(w*min(Res.x,Res.y*1.777))));
        float4 ship=MovingObjects.SampleLevel(SeaFilter,tex,lod);
        float neon=saturate(abs(ship.r-ship.b)*3+abs(ship.g-ship.r)*2);
        float3 tint=lerp(float3(1,.99,1),float3(.49,.54,.79),night);
        c=c*(1-ship.a)+ship.rgb*lerp(tint,float3(1.25,1.2,1.4),neon);
    }
    c+=float3(.12,.83,1)*power*glowAt(q,float2(-.458,.02),float2(.112,.085));
    return c;
}

float3 traffic(float3 scene, float2 uv, float night)
{
    if (Gap<=0) return scene;
    float u = frac(Cycle)*Gap;
    // Bei dichtem Verkehr alle Fahrzeuge in derselben Spur in eine Richtung bewegen.
    float dir = Gap<1 || Cycle<1 ? 1 : -1;
    scene = vehicle(scene,uv,night,u,dir);
    if (Gap<1) scene = vehicle(scene,uv,night,u+Gap,dir);
    if (Gap<.5) scene = vehicle(scene,uv,night,u+2*Gap,dir);
    return scene;
}

float3 weatherLayer(float3 c, float2 uv, float exposure)
{
    if (Weather==0 || Strength<=0) return c;
    float2 p=uv*float2(1.777,1);
    float t=WeatherTime;
    float gust=.12+.08*sin(t*.71);
    float power=Strength*exposure;
    if (Weather==1 || Weather==3)
    {
        float2 q=float2(p.x+gust*p.y,p.y*.19);
        float rain=dust(q,52,float2(0,.35),.043,5)+dust(q,27,float2(0,.48),.035,5);
        c=c*(1-.18*power)+power*float3(.63,.78,1)*rain*.59;
        if (Weather==3)
        {
            float cycle=t/9;
            float h=hash12(float2(floor(cycle),Seed));
            float age=frac(cycle)*9-1-h*5;
            float flash=Bell(age*9)+.44*Bell((age-.29)*13);
            float x=.15+.7*frac(h*8);
            float y=uv.y;
            float path=x+.08*y+.11*(fbm3(float2(y*13,h*16))-.5)+.013*(vnoise(float2(y*170,h*65))-.5);
            float branch=path+.33*(y-.18)+.02*sin(y*54);
            float bolt=Bell((uv.x-path)*870)+.36*Bell((uv.x-path)*117);
            bolt+=.61*Bell((uv.x-branch)*1000)*windowBand(y,.18,.38);
            c+=float3(.68,.77,1)*flash*Strength*(.23+.46*exposure*Bell((uv.x-x)*5)+
                exposure*bolt*(1-smoothstep(.28,.61,y)));
        }
    }
    else if (Weather==2)
    {
        float snow=dust(p,26,float2(.025,.056),.06,1.3)+dust(p,12,float2(.035,.11),.056,1.4);
        c=lerp(c,float3(.94,.97,1),saturate(power*snow));
    }
    else if (Weather==4)
    {
        float f=fbm3(float2(p.x*4-t*.15,p.y*9+t*.06));
        c=lerp(c,lerp(float3(.29,.34,.45),float3(.84,.9,.95),DayF()),power*f*.93);
    }
    return c;
}

float4 PS_World(V2P i) : SV_Target
{
    float aspect = (Res.x/Res.y)/(1672.0/941.0);
    float2 uv = (i.pos.xy/Res-.5)*min(float2(aspect,1/aspect),1)+.5;
    float2 p = uv * float2(1.777,1);
    float t = Time;
    float3 c = Chateau.Sample(SeaFilter,uv).rgb;
    float bright = smoothstep(.60,.98,max(c.r,max(c.g,c.b)));
    float warm = smoothstep(.03,.38,c.r-c.b);
    float nightLights = 1-smoothstep(-2,10,SunElev);
    float outside = skyMask(uv,c);
    c = worldLighting(c,uv,bright,warm,outside);
    float shimmer = sin(4*t+uv.x*29+uv.y*8);
    float twinkle = pow(saturate(.5+.5*sin(2*t+29*hash12(floor(p*95)))),6);
    // SceneKind: Diner, Krankenzimmer, Weihnachtswelt, Flugzeug
    if (World == 6)
    {
        float neon = .6+.35*sin(t*2.7)+.05*sin(t*38);
        c += float3(1,.08,.04)*glowAt(uv,float2(.88,.12),float2(.12,.15))*neon*.29;
        c += bright*(.08*shimmer+.14*neon)*saturate(abs(c.r-c.b)*3);
        c = traffic(c,uv,nightLights);
    }
    else if (World == 7)
    {
        float sun = smoothstep(-4,3,SunElev)*glowAt(uv,float2(.412,.322),float2(.25,.36));
        float rays = vnoise(float2((uv.x+.28*uv.y)*37+.38*t,t*.11));
        c += float3(1,.75,.34)*sun*(.14*rays+.08+.06*sin(t*.71));
        c += dust(p,11,float2(-.009,-.017),.029,1)*sun*.9;
        c = traffic(c,uv,nightLights);
        float sweep = frac(t*.65);
        c += float3(.1,1,.6)*glowAt(uv,float2(.249+.044*sweep,.30),float2(.003,.026))*.68;
    }
    else if (World == 8)
    {
        c += float3(1,.7,.25)*warm*bright*(.43*twinkle+.08*shimmer);
        c += float3(1,.69,.22)*glowAt(uv,float2(.18,.06),float2(.05,.085))*(.2+.16*sin(2*t));
        float meteor = Gap>0 ? frac(Cycle)*max(1,12*Gap) : 12;
        float2 d = uv-float2(.35+meteor*.43,.01+meteor*.14);
        c += nightLights*float3(.8,.9,1)*Bell((d.y-.326*d.x)*600)*Bell(d.x*19)*step(d.x,0)*(1-smoothstep(.75,1,meteor));
        float count = sqrt(max(.01,Density));
        float snow = dust(p,26*count,float2(.018,.056),.06,1.3)*.65
                   + dust(p,14*count,float2(.027,.10),.049,1.4)*.83
                   + dust(p,6*count,float2(.05,.17),.04,1.3)*.72;
        c = lerp(c,float3(.96,.98,1),saturate(snow)*step(.001,Density)*(Weather==0?1:0));
    }
    else if (World == 9)
    {
        float sky = outside;
        float clouds = fbm3(float2((abs(uv.x-.5)+t*.048)*13,uv.y*47));
        c = lerp(c,lerp(float3(1,.97,.94),float3(.14,.20,.32),NightF()),sky*.65*min(1,Density)*smoothstep(.32,.68,clouds+.1*(Density-1)));
        c += float3(1,.83,.57)*(.045+.044*sin(t*1.1+uv.y*7))*abs(uv.x-.5)*3;
    }
    // Gotham und Hinterhof: Regen, nasse Reflexe, wandernde Lichtkegel bzw. Blaulicht.
    else if (World == 10 || World == 11)
    {
        bool alley = World == 11;
        float floorMask = smoothstep(alley?.55:.73,alley?.69:.79,uv.y);
        float ripple = vnoise(float2(uv.x*54,uv.y*240+t*6))-.5;
        float2 wet = uv+float2(.005,.012)*ripple*floorMask;
        c = lerp(c,Chateau.Sample(SeaFilter,wet).rgb,.58*floorMask*(1-nightLights*.65));
        if (alley)
        {
            float pulse = sin(t*5);
            float3 flash = float3(.08,.38,1)*saturate(pulse)+float3(1,.035,.09)*saturate(-pulse);
            c += flash*(.35*glowAt(uv,float2(.706,.52),float2(.12,.08))+.18*floorMask*Bell((uv.x-.7+ripple*.09)*6));
            c += float3(.42,.27,.54)*glowAt(uv,float2(.4,.44),float2(.055,.185))*fbm3(p*15+float2(0,t*.84))*.55;
        }
        else
        {
            c += float3(.45,.6,.85)*fbm3(float2(p.x*7-t*.17,p.y*16))*Bell((uv.y-.49)*9)*.3;
            c += warm*bright*twinkle*.2;
        }
        c = traffic(c,uv,nightLights);
        float2 rain = float2(p.x+.14*p.y,p.y*.25);
        if (Weather==0) c += float3(.68,.82,1)*dust(rain,48,float2(0,.29),.032,5)*.32;
    }
    else if (World == 14)
    {
        c = speeder(c,uv,nightLights);
        float beam = frac(t*.094)-uv.x;
        float3 neon = lerp(float3(.08,.72,1),float3(1,.04,.57),.5+.5*sin(t*.91));
        float rail = .59-.49*(uv.x-.65);
        float pulse = Bell((uv.y-rail)*38)*smoothstep(.64,.74,uv.x);
        c += neon*step(.001,Density)*(pulse*Bell(beam*12)+.33*bright*(.5+.5*sin(t*Density*3+uv.x*11)));
        c += neon*step(.001,Density)*dust(p,9*sqrt(max(.01,Density)),float2(.012,-.06),.039,1.7);
    }
    else if (World == 12)
    {
        float fog = fbm3(float2(p.x*6+t*.26,p.y*14-t*.13));
        c += float3(.42,.34,.72)*fog*Bell((uv.y-.67)*9)*.42;
        c += warm*bright*(.14+.09*shimmer);
        float count = sqrt(max(.01,Density));
        c += step(.001,Density)*float3(.22,1,.79)*(dust(p,6*count,float2(.014,-.032),.041,1)+.52*dust(p,10*count,float2(-.021,-.026),.029,1));
    }
    else
    {
        c += float3(1,.76,.35)*bright*(twinkle*.52+.06*shimmer);
        float2 tower = uv-float2(.252,.17);
        float shaft = tower.y+.018-abs(tower.x)*(.32+.45*sin(t*.54));
        c += float3(1,.81,.52)*nightLights*.32*Bell(shaft/(.004+.08*abs(tower.x)))*outside;
        float glint = step(.001,Density)*Bell((uv.x-.53-.45*sin(.47*t*Density)+uv.y*.14)*15);
        c += float3(1,.67,.28)*glint*(.06+.21*bright);
        c += step(.001,Density)*float3(1,.75,.39)*dust(p,7*sqrt(max(.01,Density)),float2(.006,-.025),.029,1)*.52;
    }
    float exposure = (World==6 || World==7 || World==9 || World==13) ? outside : 1;
    return float4(saturate(weatherLayer(c,uv,exposure)),1);
}
""";
}
