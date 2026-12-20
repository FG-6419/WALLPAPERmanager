namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    internal sealed partial class Textures
    {
        private const int Mesh = 24;

        // Lokale Verschiebung zwischen den beiden gemalten Posen. Kleine
        // Bildausschnitte statt einzelner Pixel vergleichen, damit sich auch
        // Glanzlichter und wechselnde Stofffarben stabil verhalten.
        private static PointF[,] EstimateMotion(byte[] a, byte[] b, int w, int h)
        {
            int nx = (w + Mesh - 1) / Mesh + 1, ny = (h + Mesh - 1) / Mesh + 1;
            var flow = new PointF[ny,nx];
            var next = new PointF[ny,nx];
            int Score(int x, int y, int dx, int dy, int step)
            {
                int sum = 0;
                for (int j = -4; j <= 4; j++)
                for (int i = -4; i <= 4; i++)
                {
                    int u = x+i*step, v = y+j*step;
                    if ((uint)u >= w || (uint)v >= h || (uint)(u+dx) >= w || (uint)(v+dy) >= h) continue;
                    int p = (v*w+u)*4, q = p+(dy*w+dx)*4;
                    int alpha = Math.Abs(a[p+3]-b[q+3]);
                    int tone = Math.Abs(a[p+1]-b[q+1]);
                    sum += alpha + Math.Min(75,tone);
                }
                return sum;
            }

            // Grobe Suche, dann Nachbarschaft glätten und bis auf ein Pixel verfeinern.
            foreach (int stride in new[]{ 8, 4, 2, 1 })
            {
                Parallel.For(0,ny, j =>
                {
                    for (int i=0; i<nx; i++)
                    {
                        float sx=0, sy=0;
                        int count=0;
                        for (int v=Math.Max(0,j-1); v<=Math.Min(ny-1,j+1); v++)
                        for (int u=Math.Max(0,i-1); u<=Math.Min(nx-1,i+1); u++)
                        {
                            sx += flow[v,u].X;
                            sy += flow[v,u].Y;
                            count++;
                        }
                        int cx=(int)MathF.Round(sx/count), cy=(int)MathF.Round(sy/count);
                        int best=int.MaxValue, range=stride==8 ? 4 : 2;
                        for (int y=-range; y<=range; y++)
                        for (int x=-range; x<=range; x++)
                        {
                            int dx=cx+x*stride, dy=cy+y*stride;
                            int cost=Score(i*Mesh,j*Mesh,dx,dy,stride+3) + (x*x+y*y)*45;
                            if (cost >= best) continue;
                            best=cost;
                            next[j,i]=new(dx,dy);
                        }
                    }
                });
                (flow,next)=(next,flow);
            }
            return flow;
        }

        private static byte[] InterpolateOutfit(byte[] a, byte[] b, PointF[,] field, int w, int h, float t)
        {
            var output = new byte[a.Length];
            static float Lerp(float x,float y,float k) => x+(y-x)*k;
            Parallel.For(0,h, y =>
            {
                int j=y/Mesh;
                float fy=(y%Mesh)/(float)Mesh;
                for (int x=0;x<w;x++)
                {
                    int i=x/Mesh;
                    float fx=(x%Mesh)/(float)Mesh;
                    var tl=field[j,i]; var tr=field[j,i+1];
                    var bl=field[j+1,i]; var br=field[j+1,i+1];
                    float dx=Lerp(Lerp(tl.X,tr.X,fx),Lerp(bl.X,br.X,fx),fy);
                    float dy=Lerp(Lerp(tl.Y,tr.Y,fx),Lerp(bl.Y,br.Y,fx),fy);
                    int ax=(int)MathF.Round(x-t*dx), ay=(int)MathF.Round(y-t*dy);
                    int bx=(int)MathF.Round(x+(1-t)*dx), by=(int)MathF.Round(y+(1-t)*dy);
                    int p=4*(Math.Clamp(ay,0,h-1)*w+Math.Clamp(ax,0,w-1));
                    int q=4*(Math.Clamp(by,0,h-1)*w+Math.Clamp(bx,0,w-1));
                    int o=4*(y*w+x);
                    if ((a[p+3]|b[q+3])==0) continue;
                    // Außenkonturen wechseln zügig, die deckenden Stoffe stufenlos.
                    float k = Math.Abs(a[p+3]-b[q+3])>128 ? Math.Clamp((t-.42f)*6.25f,0,1) : t;
                    for (int c=0;c<4;c++) output[o+c]=(byte)(Lerp(a[p+c],b[q+c],k)+.5f);
                }
            });
            return output;
        }
    }
}
