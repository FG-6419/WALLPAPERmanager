using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap> Uniforms = new(() => LoadSheet("Uniforms.png"));

    internal sealed partial class Textures
    {
        private static void Material(int type, int x, int y, ref float r, ref float g, ref float b)
        {
            if (type < 3) return;
            float light = (r + g + b) / 765;
            float wave = MathF.Cos(x * .042f + MathF.Sin(y * .037f) * 2 + light);
            float grain = MathF.Sin(x * 127 + y * 31);
            float gain = type switch
            {
                3 => .85f + grain * .09f, 4 => .72f, 5 => .68f + grain * .05f,
                6 => .54f + .46f * MathF.Abs(MathF.Sin(x * .21f) * MathF.Cos(y * .21f)),
                7 => .9f + wave * .2f, _ => .77f + wave * .3f
            };
            float shine = type switch
            {
                3 => 32 * light, 4 => 154 * MathF.Pow(Math.Max(0, wave), 16),
                5 => 15 * (1 - light), 6 => MathF.Abs(MathF.Cos(x * .21f) + MathF.Sin(y * .21f)) < .16f ? 65 : 0,
                7 => 56 * Square(Math.Max(0, wave)), _ => 126 * MathF.Pow(MathF.Abs(wave), 6)
            };
            r = r * gain + shine; g = g * gain + shine; b = b * gain + shine;
        }

        private static Color Hosiery(Costume c, Color skin, int x, int y)
        {
            Color tint = Color.FromArgb(c.Tint);
            return c.Stockings switch
            {
                2 => skin,
                3 => Math.Abs((x + y) % 32) < 4 || Math.Abs((x - y) % 32) < 4 ? tint : skin,
                4 when y < 37 => skin,
                4 when y < 70 => y % 10 < 3 ? Color.FromArgb(190, 160, 117) : tint,
                5 => Color.FromArgb((skin.R + 2 * tint.R) / 3, (skin.G + 2 * tint.G) / 3, (skin.B + 2 * tint.B) / 3),
                _ => tint
            };
        }

        private static Bitmap Uniform(int id, Costume c)
        {
            bool nurse = id == Wardrobe.Nurse;
            const int w = 887;
            int center = nurse ? 354 : 433;
            var image = Uniforms.Value.Clone(new Rectangle(nurse ? 0 : w, 0, w, w), PixelFormat.Format32bppArgb);
            var data = image.LockBits(new Rectangle(0, 0, w, w), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var src = new int[w*w];
                var dst = new int[src.Length];
                Marshal.Copy(data.Scan0, src, 0, src.Length);
                var tone = c.Skin switch { 1 => Color.Bisque, 2 => Color.Peru, 3 => Color.Sienna,
                    4 => Color.FromArgb(79,45,37), _ => Color.FromArgb(132,66,43) };
                for (int y = 0; y < w; y++)
                for (int x = 0; x < w; x++)
                {
                    int dx = x - center;
                    float weight = Math.Max(0, 1 - Square((y - 465) / 157f)) * Math.Clamp((260 - Math.Abs(dx)) / 85f, 0, 1);
                    int sx = center + (int)Math.Round(dx / (1 + weight * (c.Chest - 100) * .003f));
                    int sy = y + (int)(weight * (c.ChestHeight - 100) * .4f);
                    ShapeVolume(ref sx, ref sy, c.ChestVolume, center, 465, 190, 137);
                    if (y is > 105 and < 282 && Math.Abs(dx) > 85 && c.HairStyle != 0)
                        sx += (int)((c.HairStyle == 1 ? .17 : -.15) * dx * (1 - Square((y-193)/89f)));
                    if ((uint)sx >= w) continue;
                    bool hat = nurse ? y < 65 + Square(dx / 14f) && y < 107 : y < 97 && Math.Abs(dx) > 40 && y < Math.Abs(dx) - 13;
                    if (!c.Hat && hat)
                    {
                        if (y < 43 + Square(dx / 14f) || Math.Abs(dx) > 99) continue;
                        sy = 93; sx = center - 60 + dx / 4;
                    }
                    int px = src[sy*w+sx];
                    if ((px >>> 24) < 135) continue;
                    float r = px >> 16 & 255, g = px >> 8 & 255, b = px & 255;
                    float light = (r + g + b) / 3;
                    bool skin = r > g * 1.12f && g > b && g > r * .42f && (y < 293 || nurse && y > 459);
                    if (hat && c.Hat)
                    {
                        if (c.HatMode > 0) Dye(c.HatMode, c.HatColor, light / (nurse ? 210 : 62), x,y,ref r,ref g,ref b);
                    }
                    else if (skin)
                    {
                        if (c.Skin > 0) { r = tone.R * light/176; g = tone.G * light/176; b = tone.B * light/176; }
                    }
                    else if (nurse ? y < 299 && b > r : y < 283 && (Math.Abs(dx) > 73 || y < 120) || y < 557 && dx < -77 && dx > -181)
                    {
                        dst[y*w+x] = HairShade(px, nurse ? 7 : 1, c);
                        continue;
                    }
                    else if (y > 283)
                    {
                        if (c.ClothMode > 0) Dye(c.ClothMode,c.ClothColor,light/(nurse ? 218 : 65),x,y,ref r,ref g,ref b);
                        float gain = c.Fabric == 1 ? .8f : c.Fabric == 2 ? 1.28f : 1;
                        r *= gain; g *= gain; b *= gain;
                        Material(c.Fabric,x,y,ref r,ref g,ref b);
                    }
                    dst[y*w+x] = (px & unchecked((int)0xff000000)) | Byte(r)<<16 | Byte(g)<<8 | Byte(b);
                }
                Marshal.Copy(dst,0,data.Scan0,dst.Length);
            }
            finally { image.UnlockBits(data); }
            return image;
        }

        // Landmarks in each source sprite: eyes, eye spacing, torso and wrist.
        private record struct Landmarks(int X,int Y,int Gap,int Center,int Shoulder,int Waist,int Hip,int WristX,int WristY);
        private static readonly Lazy<Bitmap> Portraits = new(() => LoadSheet("Portraits.png"));

        private static void FinishBody(Bitmap image, int id, Costume c)
        {
            if (c.Portrait == 0 && c.Face == 0 && c.Eyes == 0 && c.Makeup == 0 && c.Necklace == 0 && !c.Earrings && !c.Bracelet &&
                c.Waist == 100 && c.Hips == 100 && c.Shoulders == 100 && c.Arms == 100) return;
            Landmarks p = id switch
            {
                Wardrobe.Nurse => new(354,175,35,354,350,662,831,693,648),
                Wardrobe.Cat => new(433,179,35,433,350,662,831,779,659),
                Wardrobe.Bunny => new(405,321,32,395,465,790,933,603,813),
                Wardrobe.Witch => new(425,280,32,405,463,762,919,602,865),
                Wardrobe.Broom => new(981,196,23,963,292,480,555,1160,610),
                Wardrobe.DriverIndex => new(920,139,23,960,230,436,534,1100,437),
                < 2 when c.Hand(id)==6 => new(287,118,22,251,274,517,645,348,415),
                < 2 => new(364,119,23,350,269,513,651,596,460),
                _ => new(403,163,27,406,296,517,620,619,474)
            };
            if (c.Portrait is >= 1 and <= 3 && id is >= 2 and not (5 or 7))
            {
                var sheet = Portraits.Value;
                int mid = c.Portrait switch { 1 => 357, 2 => 1084, _ => 1813 };
                float shade = c.Skin switch { 1 => 1.14f, 2 => .84f, 3 => .61f, 4 => .39f, 5 => .54f, _ => 1f };
                for (int y = p.Y - 2*p.Gap; y <= p.Y + 3*p.Gap; y++)
                for (int x = p.X - 2*p.Gap; x <= p.X + 2*p.Gap; x++)
                {
                    float dx = (x-p.X)/(float)p.Gap, dy = (y-p.Y)/(float)p.Gap;
                    float alpha = Math.Clamp((1-Square(dx/2)-Square((dy-.66f)/2.37f))*3,0,1);
                    if (alpha == 0) continue;
                    Color before = image.GetPixel(x,y);
                    if (id == Wardrobe.Cat && dy < 1.1f && Square((Math.Abs(dx)-1)/.61f)+Square(dy/.28f)>1) continue;
                    Color face = sheet.GetPixel(mid+(int)(dx*130), 266+(int)(dy*144));
                    alpha *= face.A/255f;
                    int Blend(byte a, byte b) => Byte(a*(1-alpha)+b*shade*alpha);
                    image.SetPixel(x,y,Color.FromArgb(before.A,Blend(before.R,face.R),Blend(before.G,face.G),Blend(before.B,face.B)));
                }
            }
            using (var g = Graphics.FromImage(image))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float d = p.Gap;
                using var gold = new Pen(Color.Gold, d*.16f);
                if (c.Necklace != 0)
                {
                    using var chain = new Pen(c.Necklace switch { 1 => Color.Gold, 2 => Color.Silver, _ => Color.Black },
                        d * (c.Necklace == 3 ? .55f : .115f));
                    float h = c.Necklace == 3 ? .7f*d : 3*d;
                    g.DrawArc(chain,p.X-1.6f*d,p.Shoulder-h*.65f,3.2f*d,h,5,170);
                    if (c.Necklace != 3) g.FillEllipse(Brushes.Gold,p.X-d*.18f,p.Shoulder+h*.35f,d*.36f,d*.51f);
                }
                if (c.Earrings)
                    foreach (int side in new[]{-1,1}) g.DrawEllipse(gold,p.X+side*d*2-d*.22f,p.Y+d*1.05f,d*.44f,d*.74f);
                if (c.Bracelet) g.DrawArc(gold,p.WristX-d*.39f,p.WristY-d,d*.78f,d*2,80,209);
            }
            int w=image.Width,hgt=image.Height;
            var data=image.LockBits(new Rectangle(0,0,w,hgt),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
            try
            {
                var src=new int[w*hgt];
                var dst=new int[src.Length];
                Marshal.Copy(data.Scan0,src,0,src.Length);
                for(int y=0;y<hgt;y++)
                {
                    float Band(int mid,float radius)=>Math.Max(0,1-Square((y-mid)/radius));
                    float scale=1+.002f*((c.Shoulders-100)*Band(p.Shoulder,135)+(c.Waist-100)*Band(p.Waist,124)+(c.Hips-100)*Band(p.Hip,139));
                    float face=Band(p.Y+p.Gap,2.4f*p.Gap);
                    for(int x=0;x<w;x++)
                    {
                        float dx=(x-p.X)/(float)p.Gap, dy=(y-p.Y)/(float)p.Gap;
                        float side=Math.Clamp((Math.Abs(x-p.Center)-p.Gap*4f)/(p.Gap*3),0,1);
                        float arm=side*Band(p.WristY,Math.Max(90,p.WristY-p.Shoulder))*(c.Arms-100)*.0015f;
                        float shape=c.Face switch {1=>-.13f,2=>.14f,3=>dy>1?.09f:-.04f,_=>0};
                        int sx=(int)Math.Round(p.Center+(x-p.Center)/(scale+arm) - shape*face*(x-p.X)*Math.Clamp(3-Math.Abs(dx),0,1));
                        int sy=y-(int)(arm*(y-p.Shoulder)*.53f);
                        if((uint)sx>=w || (uint)sy>=hgt) continue;
                        int pixel=src[sy*w+sx];
                        if((pixel>>>24)==0) continue;
                        float r=pixel>>16&255,g=pixel>>8&255,b=pixel&255;
                        void Tint(Color color,float amount)
                        {
                            r+=(color.R-r)*amount;g+=(color.G-g)*amount;b+=(color.B-b)*amount;
                        }
                        float iris = Square(Math.Abs(dx)-1)+Square(dy);
                        if(c.Eyes!=0 && iris is > .006f and < .054f && r+g+b is > 54 and < 552)
                            Tint(c.Eyes switch {1=>Color.SteelBlue,2=>Color.SeaGreen,3=>Color.SaddleBrown,_=>Color.SlateGray},.58f);
                        if(c.Makeup!=0 && r>g*1.15f)
                        {
                            float lips=Math.Clamp(1-Square(dx/.93f)-Square((dy-1.98f)/.36f),0,1);
                            float blush=Math.Max(0,1-Square((Math.Abs(dx)-1.3f)/.8f)-Square((dy-.94f)/.64f));
                            Tint(c.Makeup switch {1=>Color.PaleVioletRed,2=>Color.Crimson,_=>Color.Purple},lips*.64f+blush*.2f);
                        }
                        dst[y*w+x]=(pixel&unchecked((int)0xff000000))|Byte(r)<<16|Byte(g)<<8|Byte(b);
                    }
                }
                Marshal.Copy(dst,0,data.Scan0,dst.Length);
            }
            finally { image.UnlockBits(data); }
        }
    }
}
