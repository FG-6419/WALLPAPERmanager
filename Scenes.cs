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
    private ID3D11ShaderResourceView? _castle, _ship;
    private ID3D11SamplerState? _seaSampler;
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
    private ID3D11ShaderResourceView SeaTexture(string name)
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

    private void ReleaseSea()
    {
        _castle?.Dispose(); _castle = null;
        _ship?.Dispose(); _ship = null;
        _seaSampler?.Dispose(); _seaSampler = null;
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
        if (kind == SceneKind.Ocean)
        {
            _castle ??= SeaTexture("SeaCastle.png");
            _ship ??= SeaTexture("SeaShip.png");
            _seaSampler ??= _dev.CreateSamplerState(SamplerDescription.LinearClamp);
            _ctx.PSSetShaderResource(0, _castle);
            _ctx.PSSetShaderResource(1, _ship);
            _ctx.PSSetSampler(0, _seaSampler);
        }
        else if (_castle != null) ReleaseSea();
        _ctx.Draw(3, 0);
        if (kind == SceneKind.Ocean)
        {
            _ctx.PSSetShaderResource(0, null!);
            _ctx.PSSetShaderResource(1, null!);
            _ctx.PSSetSampler(0, null);
        }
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
        ReleaseSea();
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

float3 AuroraLight(float2 p)
{
    float3 sum=0;
    [unroll] for(int k=0;k<3;k++)
    {
        float t=Time*.095+k*2.13;
        float x=p.x+.13*p.y+Seed+k*3.8;
        float fold=sin(4.5*x+t)+.36*sin(10*x-t*.76)+.13*sin(21*x+t*.5);
        float y=p.y-(.53+k*.078+.092*fold+.055*sin(x*2-t));
        float a=smoothstep(-.026,.018,y)*exp(-max(0,y)*(6+k))+.24*Bell(y*61);
        float u=x*75+8*fold+Time*.35;
        float shafts=.32+.5*vnoise(float2(u,t))+.18*vnoise(float2(u*4,t));
        float3 hue=lerp(float3(.03,1,.65),float3(.23,.48,1),saturate(.24*k+2*y));
        hue=lerp(hue,float3(.64,.15,.95),smoothstep(.07,.29,y));
        sum+=hue*a*shafts*(.69+.27*sin(x*6-t))*(1-.18*k);
    }
    return sum;
}

float4 PS_Aurora(V2P i) : SV_Target
{
    float aspect=Res.x/Res.y;
    float2 p=float2(i.uv.x*aspect,i.uv.y);
    float horizon=.355;
    float2 sun=LightPos(aspect,horizon);
    float d=max(0,horizon-p.y);
    float2 q=float2(p.x,horizon+abs(p.y-horizon));
    float ripple=0;
    if(d>0)
    {
        float2 w=float2(p.x*8,log(d+.04)*69-Time*.83);
        ripple=fbm3(w)-.44;
        q+=float2(.14*ripple,d*(.63+.59*ripple));
    }
    float3 c=Cirrus(Sky(q,sun,horizon),q,sun,horizon);
    c+=AuroraLight(q)*(.09+.89*NightF());
    float x=q.x+Seed;
    float hill=horizon+.035+.20*ridged(float2(x*2,4.16));
    float3 land=lerp(SkyColor(.48),SkyColor(.03),.17);
    float rock=ridged(float2(q.x*20+q.y*11,q.y*6));
    float snow=smoothstep(.121,.15,hill-horizon-.68*(hill-q.y)+.094*(rock-.38));
    land*=.69+.67*rock;
    land=lerp(land,lerp(SkyColor(.05),Lamp(),.36),snow*(.44+.51*rock));
    c=lerp(c,land,1-smoothstep(hill-.001,hill+.001,q.y));
    float shore=horizon+.008+.041*fbm(float2(x*4.8,2));
    float tree=Pines(q,shore,.033,21);
    c=lerp(c,lerp(float3(.014,.04,.074),float3(.042,.18,.208),DayF()),tree);
    c+=Lamp()*.28*Bell((q.y-horizon-.012)*66)*fbm3(float2(q.x*4+Time*.035,q.y*45));
    if(d>0)
    {
        c=lerp(c,float3(.012,.057,.108),.18+.84*d-.22*ripple);
        c+=Lamp()*smoothstep(.09,.38,ripple)*(.14+.68*Bell((q.x-sun.x)*9));
    }
    float bank=.13-.51*min(p.x,aspect-p.x)+.051*fbm3(float2(p.x*6,7));
    c=lerp(c,float3(.009,.027,.049),Pines(p,bank,.26,9));
    return Out(c,i.pos);
}

// Verschneite Gipfel, bewaldete Hänge und ziehender Talnebel.
float4 PS_Mountains(V2P i) : SV_Target
{
    float aspect=Res.x/Res.y;
    float2 p=float2(i.uv.x*aspect,i.uv.y);
    float2 sun=LightPos(aspect,.58);
    float3 c=Cirrus(Sky(p,sun,.395),p,sun,.4);
    float3 mist=SkyColor(.06);
    float3 dark=Palette(float3(.009,.023,.06),float3(.012,.126,.157),float3(.085,.056,.152),float3(.06,.027,.106));
    float x=p.x+Seed;
    float peak=.49+.25*ridged(float2(x*1.85+1,4.3))+.05*sin(6*x);
    if(p.y<peak)
    {
        float slope=ridged(float2(x*6+p.y*3,p.y*2));
        float rock=fbm(float2(25*x+9*p.y,p.y*7));
        float fissure=ridged(float2(69*x+31*p.y+rock*2,p.y*16));
        float ice=smoothstep(.58,.615,p.y+.13*(slope-.47)+.105*(rock-.43)+.079*(fissure-.38));
        float3 stone=lerp(dark,mist,.26+.36*slope);
        c=lerp(stone,lerp(mist,Lamp(),.5),ice*(.34+.44*rock+.36*fissure));
        c=lerp(c,mist,.68*(1-smoothstep(.38,.57,p.y)));
    }
    [unroll] for(int k=0;k<4;k++)
    {
        float u=k/3.0;
        float ridge=.42-.38*u+.085*sin(x*(4+u)+4*k)+.14*fbm(float2(x*3+k*13,1.7));
        float woods=Pines(p,ridge,.012+.084*u*u,11+k);
        woods=max(woods,.86*Pines(p,ridge+.015,.014+.05*u*u,67+k));
        float3 forest=lerp(mist,dark,.52+.48*u);
        c=lerp(c,forest,woods);
        float f=fbm3(float2(x*3-Time*(.023+.008*k),p.y*16+k*7));
        float veil=Bell((p.y-ridge+.047+(f-.5)*.09)*12);
        c=lerp(c,mist,veil*(.19+.57*f)*(1-u));
    }
    c+=Lamp()*exp(-length(p-sun)*6)*.18;
    return Out(c,i.pos);
}

Texture2D Chateau : register(t0);
Texture2D Frigate : register(t1);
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
float3 Privateer(float3 sea,float2 p,float aspect)
{
    float size=min(.38,aspect*.244);
    float phase=frac(Time/100+.064);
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
    float4 img=Frigate.SampleLevel(SeaFilter,uv,lod+depth*3);
    float windows=(1-smoothstep(.15,.245,uv.x))*smoothstep(.54,.65,uv.y);
    float3 ship=SeaLight(img,uv,.092,windows);
    float reflection=(.5+.19*water)*exp(-depth*4.6);
    float coverage=lerp(reflection,1,smoothstep(-.009,.004,waterline));
    float3 c=lerp(sea,ship,img.a*coverage);
    return lerp(c,foam,.56*Bell(waterline*85)*smoothstep(.36,.79,water)*img.a);
}

// Meer: Bewegte Wellenkämme und Küstenlandschaft.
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
    c=Privateer(c,p,aspect);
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
    return Out(c,i.pos);
}

// Kumuluswolken: unterschiedlich schnelle Schichten mit beleuchteter Oberkante.
float4 PS_Clouds(V2P i) : SV_Target
{
    float aspect=Res.x/Res.y;
    float2 p=float2(i.uv.x*aspect,i.uv.y);
    float2 sun=LightPos(aspect,.23);
    float3 c=Sky(p,sun,.03);
    float cover=0;
    float3 shadow=Palette(float3(.026,.046,.115),float3(.32,.54,.79),float3(.38,.29,.55),float3(.23,.095,.34));
    float glow=exp(-length(p-sun)*3.2)*(.91-.48*NightF());
    [unroll] for(int k=0;k<3;k++)
    {
        float2 q=float2(p.x*2.7+Seed+Time*(.017+.012*k)+k*17,p.y*3.4-Time*.009);
        float warp=fbm3(q*.83);
        q+=.47*warp;
        float density=fbm(q)+.15*warp+.11*(fbm3(q*8)-.44);
        float level=.50-.19*k;
        float edge=density+(level-p.y)*1.07-.52;
        float cloud=smoothstep(-.032,.055,edge);
        cover=max(cover,cloud);
        float shade=saturate(.57-.98*edge+.38*(warp-.5)+.22*glow);
        float3 tint=lerp(shadow,SkyColor(.08),shade);
        float3 lit=lerp(tint,Lamp(),.82-.24*NightF());
        float bright=Bell((edge-.04)*9);
        float3 bank=lerp(tint,lit,bright*.89+shade*.09);
        bank+=Lamp()*glow*(.21+bright*.56);
        c=lerp(c,bank*(1.06-k*.115),cloud);
    }
    return Out(c+ScatteredLight(p-sun,cover),i.pos);
}

// Transluzente Seidenbänder mit Kantenlicht und feinen Fäden.
float4 PS_Flow(V2P i) : SV_Target
{
    float aspect=Res.x/Res.y;
    float2 p=float2((i.uv.x-.5)*aspect,i.uv.y-.5);
    float t=Time*.17+.08*Seed;
    float3 base=Palette(float3(.018,.009,.085),float3(.013,.079,.26),float3(.16,.075,.29),float3(.119,.015,.19));
    float3 a=Palette(float3(.18,.24,.94),float3(.013,.54,.88),float3(.68,.35,.87),float3(.85,.055,.34));
    float3 b=Palette(float3(.05,.96,.89),float3(.29,1,.91),float3(1,.79,.53),float3(1,.62,.18));
    float3 c=base+a*.19*Bell((p.y+.3*p.x)*2.8);
    [unroll] for(int k=0;k<6;k++)
    {
        float phase=t*(.54+.074*k)+k*1.23;
        float x=p.x+.09*sin(phase);
        float y=.17*sin(x*3.3+phase)+.095*cos(x*5.1-phase*.71)+.057*(k-2.5);
        float width=.095+.088*(1+sin(x*3.6+phase*1.4));
        float f=(p.y-y-.12*x)/width;
        float3 ink=lerp(a,b,.5+.49*sin(x*2.5+phase));
        float body=Bell(f*1.56);
        float rim=Bell((f-.52)*10);
        float silk=.5+.5*cos(f*74+phase*3);
        c=lerp(c,base+.65*ink,body*.64);
        c+=ink*(.18*body+.32*rim+.047*silk*body)+float3(.76,.88,1)*.25*Bell((f-.52)*61);
    }
    return Out(c,i.pos);
}
""";
}
