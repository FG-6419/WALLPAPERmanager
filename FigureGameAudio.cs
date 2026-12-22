using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

internal sealed partial class FigureGame
{
    // One stereo output with short queued buffers. All sounds are synthesized locally.
    private sealed class GameAudio : IDisposable
    {
        private const int Rate = 44100, Frames = 441;
        private sealed class Voice(float[] clip, float gain, float pan, float speed)
        {
            public float Position;
            public readonly float[] Clip = clip;
            public readonly float Left = gain*MathF.Sqrt(1-pan);
            public readonly float Right = gain*MathF.Sqrt(1+pan);
            public readonly float Step = speed;
        }
        private readonly List<Voice> voices = new();
        private readonly Dictionary<int,float[]> clips = new();
        private readonly AutoResetEvent ready = new(false);
        private Thread? worker;
        private volatile bool stopping;
        private bool muted;
        public bool Muted
        {
            get => muted;
            set { lock (voices) { muted=value; if (value) voices.Clear(); } }
        }

        public void Play(Fx? kind, int volume, float pan)
        {
            if (stopping || muted) return;
            int id = kind.HasValue ? (int)kind.Value : -1;
            if (!clips.TryGetValue(id,out var clip)) clips[id] = clip = Synthesize(kind);
            lock (voices)
            {
                if (voices.Count>=16) voices.RemoveAt(0);
                voices.Add(new Voice(clip,Math.Clamp(volume,0,100)*.01f,
                    Math.Clamp(pan,-1,1)*.76f,.96f+.08f*Random.Shared.NextSingle()));
            }
            if (worker == null)
            {
                worker = new Thread(Output) { IsBackground=true, Name="Figurenspiel Audio" };
                worker.Start();
            }
            ready.Set();
        }

        private static float[] Synthesize(Fx? kind)
        {
            var samples = new float[kind==null ? Rate/3 : Rate*5/4];
            var random = new Random(73);
            double low=0, mid=0;
            for (int i=0;i<samples.Length;i++)
            {
                double time = i/(double)Rate;
                double n = random.NextDouble()*2-1;
                low += .027*(n-low);
                mid += .32*(n-mid);
                double shot = (.62*Math.Sin(Math.Tau*(83*time-6*Math.Exp(-125*time)))+
                    1.65*mid)*Math.Exp(-33*time)+(n-mid)*Math.Exp(-180*time);
                double t = time-.055;
                double Note(double hz, double start=0, double decay=9, bool square=false)
                {
                    double u = t-start;
                    if (u<=0) return 0;
                    double angle = Math.Tau*hz*u;
                    double tone = square ? Math.Tanh(4*Math.Sin(angle)) :
                        Math.Sin(angle)+.28*Math.Sin(angle*2.013)+.13*Math.Sin(angle*3.97);
                    return tone*Math.Min(1,450*u)*Math.Exp(-decay*u);
                }
                double cue = t<0 ? 0 : kind switch
                {
                    Fx.Boom => (5*low+mid+.8*Math.Sin(Math.Tau*(46*t-4*Math.Exp(-20*t))))*Math.Exp(-4.6*t),
                    Fx.Puzzle => Note(435,0,38)+Note(335,.07,31)+Note(262,.155,28)+Note(184,.28,23)
                        +mid*Math.Exp(-7*t)*Math.Cos(44*t),
                    Fx.Smoke => (mid+Math.Sin(Math.Tau*(940-390*t)*t+3*Math.Sin(22*t)))*
                        Math.Sin(Math.Min(Math.PI,3.8*t))*Math.Exp(-2*t)+.5*Note(1319,.24,6),
                    Fx.Gold => .72*(Note(1047)+Note(1568,.074,6)+Note(2093,.147,8)+
                        .48*Note(3136,.18,12)+.46*Note(1568,.29,8)),
                    Fx.Pixels => .62*(Note(523,0,28,true)+Note(784,.05,25,true)+Note(1047,.1,23,true)+
                        Note(1568,.15,18,true)+Note(2093,.205,13,true)),
                    Fx.Hearts => .78*(Note(523)+Note(659,.09)+Note(784,.18)+Note(1047,.27,6)),
                    Fx.Snow => .62*(Note(1568,0,6)+Note(2093,.082,6)+Note(2637,.166,7)+Note(3136,.24,6)),
                    Fx.Dissolve => .48*(Note(784,0,4)+Note(1175,.13,5)+Note(1568,.26,6)),
                    Fx.Stars => .75*(Note(880)+Note(1319,.08)+Note(1760,.145)+Note(2217,.235,6)),
                    _ => 0
                };
                double value = shot+.87*cue;
                if (i>=Rate*13/100) value += .18*samples[i-Rate*13/100];
                samples[i]=(float)(value*Math.Min(1,Math.Min(i/35d,(samples.Length-i)/1500d)));
            }
            return samples;
        }

        private void Mix(short[] pcm, float[] mix)
        {
            Array.Clear(mix);
            lock (voices)
            {
                for (int j=voices.Count-1;j>=0;j--)
                {
                    var v = voices[j];
                    for (int i=0;i<Frames && v.Position<v.Clip.Length-1;i++)
                    {
                        int k=(int)v.Position;
                        float s=v.Clip[k]+(v.Clip[k+1]-v.Clip[k])*(v.Position-k);
                        mix[i*2]+=s*v.Left;
                        mix[i*2+1]+=s*v.Right;
                        v.Position+=v.Step;
                    }
                    if (v.Position>=v.Clip.Length-1) voices.RemoveAt(j);
                }
            }
            for (int i=0;i<mix.Length;i++) pcm[i]=(short)(31000*MathF.Tanh(mix[i]));
        }

        [StructLayout(LayoutKind.Sequential, Pack=2)]
        private struct WaveFormat
        {
            public ushort Tag, Channels;
            public uint Rate, Bytes;
            public ushort Align, Bits, Extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Header
        {
            public IntPtr Data;
            public uint Length, Recorded;
            public IntPtr User;
            public uint Flags, Loops;
            public IntPtr Next, Reserved;
        }
        [DllImport("winmm.dll")] private static extern uint waveOutOpen(out IntPtr h, uint id, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern uint waveOutPrepareHeader(IntPtr h,IntPtr p,int size);
        [DllImport("winmm.dll")] private static extern uint waveOutWrite(IntPtr h,IntPtr p,int size);
        [DllImport("winmm.dll")] private static extern uint waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] private static extern uint waveOutUnprepareHeader(IntPtr h,IntPtr p,int size);
        [DllImport("winmm.dll")] private static extern uint waveOutClose(IntPtr h);

        private void Output()
        {
            IntPtr device=IntPtr.Zero;
            int size=Marshal.SizeOf<Header>();
            var buffers=new List<IntPtr>();
            var pcm=new short[Frames*2];
            var mix=new float[pcm.Length];
            static void Check(uint result)
            {
                if (result!=0) throw new InvalidOperationException($"Windows Audio {result}");
            }
            try
            {
                var format=new WaveFormat { Tag=1, Channels=2, Rate=Rate, Bytes=Rate*4, Align=4, Bits=16 };
                Check(waveOutOpen(out device,uint.MaxValue,ref format,ready.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000));
                for (int i=0;i<3;i++)
                {
                    var p=Marshal.AllocHGlobal(size+Frames*4);
                    buffers.Add(p);
                    Marshal.StructureToPtr(new Header { Data=p+size, Length=Frames*4 },p,false);
                    Check(waveOutPrepareHeader(device,p,size));
                }
                int next=0;
                while (!stopping)
                {
                    bool idle;
                    lock (voices) idle=voices.Count==0;
                    var p=buffers[next];
                    const uint InQueue=16;
                    if (idle || (Marshal.PtrToStructure<Header>(p).Flags&InQueue)!=0)
                    {
                        ready.WaitOne(100);
                        continue;
                    }
                    Mix(pcm,mix);
                    Marshal.Copy(pcm,0,p+size,pcm.Length);
                    Check(waveOutWrite(device,p,size));
                    next=(next+1)%buffers.Count;
                }
            }
            catch (Exception ex) { Log.Write("Figurenspiel Audio: "+ex.Message); }
            finally
            {
                if (device!=IntPtr.Zero)
                {
                    waveOutReset(device);
                    foreach (var p in buffers)
                        if (waveOutUnprepareHeader(device,p,size)==0) Marshal.FreeHGlobal(p);
                    waveOutClose(device);
                }
            }
        }

        public void Dispose()
        {
            if (stopping) return;
            stopping=true;
            ready.Set();
            worker?.Join();
            ready.Dispose();
        }
    }
}
