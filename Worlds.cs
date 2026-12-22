using System.Diagnostics;
using System.Drawing.Drawing2D;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;

namespace WALLPAPERmanager;

public sealed record SavedWorld(SceneKind Scene, SceneTime Time, SceneAnimation Animation, DesktopExtras Figures, Wardrobe Wardrobe)
{
    public static SavedWorld Capture(Settings s) => new(s.Scene,s.SceneTime,
        s.SceneAnimations.GetValueOrDefault(s.Scene) ?? SceneAnimation.Default,
        DesktopExtras.Take(s),s.Costumes with { Templates=null });

    public void Load(Settings s)
    {
        s.Mode = WallpaperMode.Scene;
        s.Scene = Scenes.Resolve(Scene);
        s.SceneTime = Time;
        s.SceneAnimations[s.Scene] = Animation;
        (Figures with { NotesEnabled=s.NotesEnabled }).Put(s);
        s.Costumes = Wardrobe with { Templates=s.Costumes.Templates };
    }
}

internal sealed partial class SettingsForm
{
    public event Action<SavedWorld>? WorldActivated;
    private readonly ListBox worlds = new() { Width=480, Height=145 };
    private void RefreshWorlds()
    {
        var previous=worlds.SelectedItem;
        worlds.Items.Clear();
        worlds.Items.AddRange(_s.Worlds.Keys.OrderBy(x=>x).ToArray());
        if (worlds.Items.Count>0) worlds.SelectedIndex=previous==null ? 0 : Math.Max(0,worlds.Items.IndexOf(previous));
    }

    private Control PageWorlds()
    {
        var p=Page("Welten");
        var name=new TextBox { Width=285, MaxLength=70, PlaceholderText="Name der Welt" };
        Button ButtonFor(string caption, Action run)
        {
            var b=new Button { Text=caption, AutoSize=true };
            b.Click+=(_,_)=>run();
            return b;
        }
        void ShowWorld(Settings settings)
        {
            try { using var preview=new WorldPreview(settings); preview.ShowDialog(this); }
            catch(Exception ex) { MessageBox.Show(this,ex.Message,"Vorschau nicht verfügbar"); }
        }
        p.Controls.Add(Hint("Eine Welt verbindet Szenenmotiv, Wetter, Tageszeit, Figuren und Sonderszenen. Mit „Laden“ wird sie sofort auf dem aktuellen Desktop aktiv."));
        p.Controls.Add(Section("Aktuelle Auswahl speichern"));
        p.Controls.Add(Row(name,ButtonFor("Speichern",()=>{
            string key=name.Text.Trim();
            if(key.Length==0){name.Focus();return;}
            if(_s.Worlds.ContainsKey(key) && MessageBox.Show(this,$"„{key}“ ersetzen?","Welten",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            ReadValues();
            _s.Worlds[key]=SavedWorld.Capture(_s);
            RefreshWorlds();
            worlds.SelectedItem=key;
            Changed();
        })));
        p.Controls.Add(Section("Gespeicherte Welten"));
        p.Controls.Add(worlds);
        p.Controls.Add(Row(ButtonFor("Laden",()=>{
            if (worlds.SelectedItem is not string key) return;
            var world = _s.Worlds[key];
            // Andere offene Änderungen bleiben im Entwurf.
            bool autostart = _chkAutostart.Checked;
            ReadValues();
            WorldActivated?.Invoke(world);
            world.Load(Baseline);
            world.Load(_s);
            LoadValues();
            _chkAutostart.Checked = autostart;
        }),ButtonFor("Live-Vorschau",()=>{
            if(worlds.SelectedItem is not string key)return;
            var copy=_s.Copy();
            _s.Worlds[key].Load(copy);
            ShowWorld(copy);
        }),ButtonFor("Löschen",()=>{
            if(worlds.SelectedItem is not string key || MessageBox.Show(this,$"„{key}“ löschen?","Welten",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            _s.Worlds.Remove(key);
            RefreshWorlds();
            Changed();
        })));
        p.Controls.Add(Hint("Wetter und Tageszeit findest du unter „Szenen“. Den Outfitwechsel stellst du unter „Figuren bearbeiten“ → „Kleidung und Schuhe“ ein. Die Vorschau läuft ohne Ton."));
        return p;
    }
}

internal sealed class WorldPreview : Form
{
    private readonly FigureGame? game;
    private readonly Cursor? sight;
    private float GameScale => Math.Min(ClientSize.Width/1920f, ClientSize.Height/1080f);
    private readonly Settings settings;
    private readonly SantaManager figures = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval=42 };
    private readonly Stopwatch clock = new();
    private double last;
    private const int W=960,H=540;
    private readonly Bitmap frame=new(W,H,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
    private ID3D11Device? device;
    private SceneRenderer? renderer;
    private ID3D11Texture2D? staging;

    public WorldPreview(Settings s, Screen screen, int effect) : this(s)
    {
        game = new FigureGame(effect);
        figures.Game = game;
        s.SantaEnabled = true;
        s.SantaCount = Math.Max(1, s.SantaCount);
        if (Wardrobe.Mask(s.SantaFigures) == 0) s.SantaFigures = SantaFigures.Mixed;
        s.Specials = (s.Specials ?? new()) with { Solo = false };
        Text = "Figurenspiel";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = screen.Bounds;
        TopMost = true;
        sight = FigureGame.CreateSight();
        Cursor = sight;
        game.Volume = s.Specials.Volume;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.M) game.Muted = !game.Muted;
        };
        timer.Interval = 20;
        SetStyle(ControlStyles.StandardDoubleClick, false);
        MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            game.Shoot(960+(e.X-ClientSize.Width*.5f)/GameScale, 540+(e.Y-ClientSize.Height*.5f)/GameScale);
            Invalidate();
        };
    }

    public WorldPreview(Settings s)
    {
        settings=s;
        Text="Live-Vorschau · "+Scenes.Name(s.Scene);
        DoubleBuffered=true;
        StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(W,H);
        BackColor=Color.Black;
        KeyPreview=true;
        KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Escape)Close();};
        timer.Tick+=(_,_)=>Invalidate();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var levels=new[]{FeatureLevel.Level_11_0,FeatureLevel.Level_10_1,FeatureLevel.Level_10_0};
            if(D3D11.D3D11CreateDevice(IntPtr.Zero,DriverType.Hardware,DeviceCreationFlags.BgraSupport,levels,out device).Failure)
                D3D11.D3D11CreateDevice(IntPtr.Zero,DriverType.Warp,DeviceCreationFlags.BgraSupport,levels,out device).CheckError();
            renderer=new SceneRenderer(device!);
            renderer.EnsureSize(W,H);
            staging=device!.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm,W,H,1,1,BindFlags.None,ResourceUsage.Staging,CpuAccessFlags.Read));
            settings.DesktopInactive=false;
            figures.StartPreview(settings,new Rectangle(0,0,1920,1080));
            clock.Start();
            timer.Start();
        }
        catch(Exception ex){ Fail(ex); }
    }

    private void Fail(Exception ex)
    {
        timer.Stop();
        MessageBox.Show(this,ex.Message,"Vorschau nicht verfügbar");
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if(!timer.Enabled || renderer==null || staging==null)return;
        try
        {
            double now=clock.Elapsed.TotalSeconds;
            if(!renderer.Render(settings.Scene,40+now,settings.SceneTime,0,settings.SceneAnimations.GetValueOrDefault(settings.Scene)))
                throw new InvalidOperationException("Das Szenenmotiv konnte nicht geladen werden.");
            var ctx=device!.ImmediateContext;
            ctx.CopyResource(staging,renderer.Texture!);
            var map=ctx.Map(staging,0,MapMode.Read);
            try
            {
                using var surface=new Bitmap(W,H,(int)map.RowPitch,frame.PixelFormat,map.DataPointer);
                using var canvas=Graphics.FromImage(frame);
                canvas.DrawImageUnscaled(surface,0,0);
            }
            finally { ctx.Unmap(staging,0); }
            float dt = (float)Math.Min(.15,now-last);
            last = now;
            float k = GameScale;
            float left = (ClientSize.Width-1920*k)/2, top = (ClientSize.Height-1080*k)/2;
            if (game == null)
            {
                using var g = Graphics.FromImage(frame);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(.5f,.5f);
                figures.DrawPreview(g,dt);
            }
            e.Graphics.DrawImage(frame,left,top,1920*k,1080*k);
            if (game != null && k > 0)
            {
                var g = e.Graphics;
                var state = g.Save();
                g.SetClip(new RectangleF(left,top,1920*k,1080*k));
                g.TranslateTransform(left,top);
                g.ScaleTransform(k,k);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                game.PixelScale = k;
                figures.DrawPreview(g,dt);
                game.Paint(g);
                g.Restore(state);
            }
        }
        catch(Exception ex){ Fail(ex); }
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing)
        {
            sight?.Dispose();
            game?.Dispose();timer.Dispose();figures.Dispose();frame.Dispose();
            staging?.Dispose();renderer?.Dispose();device?.Dispose();
        }
        base.Dispose(disposing);
    }
}
