using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap> Nurse = new(() => LoadSheet("Nurse.png"));
    private static readonly Lazy<Bitmap> Blonde = new(() => LoadSheet("Blonde.png"));
    private static readonly Lazy<Bitmap> Clinic = new(() => LoadSheet("Clinic.png"));
    private static readonly Lazy<Bitmap> Cabin = new(() => LoadSheet("Stewardess.png"));
    private static readonly Lazy<Bitmap> Burgundy = new(() => LoadSheet("Burgundy.png"));
    private static readonly Lazy<Bitmap> Pirate = new(() => LoadSheet("Pirate.png"));
    private static readonly Lazy<Bitmap> Waitress = new(() => LoadSheet("Waitress.png"));
    private static readonly Lazy<Bitmap> Closed = new(() => LoadSheet("NurseClosed.png"));
    private static readonly Lazy<Bitmap> Cat = new(() => LoadSheet("Cat.png"));

    internal sealed partial class Textures
    {
        // Stoff über einer schattierten Unterlage mischen. Die Silhouette bleibt
        // deckend, auch wenn sich der Desktop hinter der Figur bewegt.
        private static void Sheer(int pixel, Costume c, ref float r, ref float g, ref float b)
        {
            if (c.Transparency <= 0) return;
            var lining = c.Skin switch
            {
                1 => Color.FromArgb(255,222,204), 2 => Color.FromArgb(209,146,109),
                3 => Color.FromArgb(150,90,67), 4 => Color.FromArgb(94,57,48),
                5 => Color.FromArgb(137,77,59), _ => c.BlueNurse ? Color.FromArgb(199,114,89) : Color.FromArgb(237,172,140)
            };
            float red = pixel >> 16 & 255, green = pixel >> 8 & 255, blue = pixel & 255;
            float light = (red + 2 * green + blue) / 1020;
            float saturation = (Math.Max(red, Math.Max(green,blue)) - Math.Min(red, Math.Min(green,blue))) / 255;
            float shade = .43f + .64f * MathF.Sqrt(light);
            // Farbsäume und Glanzlichter bleiben dichter als die Grundfläche.
            float transmission = Math.Min(1, c.Transparency / 100f) *
                (.92f - .42f * saturation - .52f * MathF.Pow(light, 16))
                * (.72f + .28f * Math.Min(1, light * 3));
            r += (lining.R * shade - r) * transmission;
            g += (lining.G * shade - g) * transmission;
            b += (lining.B * shade - b) * transmission;
        }

        private static void ShoeColor(Costume c, ref float r, ref float g, ref float b)
        {
            float light = (r + g + b) / 3;
            var color = c.BootMode switch
            {
                0 => Color.FromArgb(37,34,40),
                2 => Color.FromArgb(255,192,52),
                3 => Color.FromArgb(216,226,242),
                _ => Color.FromArgb(c.BootColor)
            };
            // Die schwarzen Ausgangstexturen enthalten bereits harte Reflexe.
            // Bei normaler Farbe den Tonwertumfang stark komprimieren.
            float shade = .76f + .24f * light / (light + 23);
            float highlight = 8 * Math.Min(1, light / 150);
            if (c.MetallicShoes())
            {
                shade = .16f + .86f * Math.Min(1, light / 77);
                highlight = 184 * Square(Math.Clamp((light - 42) / 104, 0, 1));
            }
            r = color.R * shade + highlight;
            g = color.G * shade + highlight;
            b = color.B * shade + highlight;
        }

        // Die gemalte Beleuchtung bleibt auch nach dem Einfärben die Grundlage.
        // Lokale Helligkeitsspitzen markieren Falten und Kanten der Oberfläche.
        private static void Material(int type, int[] pixels, int width, int x, int y,
            ref float r, ref float g, ref float b)
        {
            if (type < 2) return;
            int k = y * width + x;
            static float Luma(int p) => ((p >> 16 & 255) * .33f + (p >> 8 & 255) * .5f + (p & 255) * .17f) / 255;
            float light = Luma(pixels[k]);
            float Sample(int dx, int dy)
            {
                int i = k + dx + dy * width;
                return (uint)(x + dx) >= width || (uint)i >= pixels.Length || (pixels[i] >>> 24) < 120
                    ? light : Luma(pixels[i]);
            }
            float local = (Sample(-13,0) + Sample(13,0) + Sample(0,-13) + Sample(0,13)) * .25f;
            float ridge = Math.Clamp((light - local) * 3.4f, 0, 1);
            float highlight = Math.Clamp((light - .88f) * 5 + ridge, 0, 1);
            if (local < .6f) highlight = Math.Max(highlight, ridge);
            float gain = type switch
            {
                2 => 1, 3 => .85f + MathF.Sin(x * 127 + y * 31) * .07f,
                4 => .55f + .46f * light, 5 => .68f,
                6 => .54f + .46f * MathF.Abs(MathF.Sin(x * .21f) * MathF.Cos(y * .21f)),
                7 => .78f + .25f * local, _ => .43f + .65f * light
            };
            float shine = type switch
            {
                2 => 66 * highlight, 3 => 42 * highlight,
                4 => 191 * Square(highlight) + 32 * ridge,
                5 => 15 * (1 - light), 6 => MathF.Abs(MathF.Cos(x * .21f) + MathF.Sin(y * .21f)) < .16f ? 65 : 0,
                7 => 70 * local * light, _ => 146 * highlight + 58 * ridge
            };
            float sky = type == 8 ? 38 * Math.Max(0, Sample(0,-22) - light) : 0;
            r = r * gain + shine; g = g * gain + shine + sky*.6f; b = b * gain + shine + sky;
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

        private static readonly Lazy<Bitmap> CyberSheet = new(() => LoadSheet("WorldGirl.png"));
        private static Bitmap Uniform(int id, Costume c)
        {
            bool nurse = id == Wardrobe.Nurse;
            const int w = 724;
            int style = Math.Clamp(c.OutfitStyle, 0, 2);
            var image = new Bitmap(w, w, PixelFormat.Format32bppArgb);
            using (var canvas = Graphics.FromImage(image))
            {
                if (id == Wardrobe.Police) DrawPoliceOutfit(canvas, c);
                else if (id > Wardrobe.Cat || nurse && (c.BlueNurse || c.Clinic))
                {
                    var sheet = (id switch
                    {
                        Wardrobe.Cyber => CyberSheet,
                        Wardrobe.Pirate => Pirate,
                        Wardrobe.Waitress => Waitress,
                        Wardrobe.Stewardess => c.Burgundy ? Burgundy : Cabin,
                        _ => c.Clinic ? Clinic : Blonde
                    }).Value;
                    int width = sheet.Width / 3;
                    canvas.DrawImage(sheet, new Rectangle(0,0,w,w), new Rectangle(style*width,0,width,sheet.Height), GraphicsUnit.Pixel);
                }
                else if (nurse && style == 0) canvas.DrawImage(Closed.Value, new Rectangle(0,0,w,w));
                else canvas.DrawImage((nurse ? Nurse : Cat).Value, new Rectangle(0,0,w,w),
                    new Rectangle(style*w,0,w,w), GraphicsUnit.Pixel);
            }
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
                    int dx = x - 417;
                    float weight = Math.Max(0, 1 - Square((y - 394) / 132f)) * Math.Clamp((x - 243) / 103f, 0, 1)
                        * Math.Clamp((708 - x) / 128f, 0, 1);
                    int sx = 417 + (int)Math.Round(dx / (1 + weight * (c.Chest - 100) * .004f));
                    int sy = y + (int)(weight * (c.ChestHeight - 100) * .36f);
                    if (id == Wardrobe.Cat && y > 632 && x is > 185 and < 539)
                    {
                        // Seitlich hochgezogener Saum mit Überlappung zwischen den Beinen.
                        float lateral = Math.Clamp(Math.Abs(x - 364) / 140f, 0, 1);
                        float hem = 713 - 59 * lateral * lateral;
                        sx += (int)((x-364) * .13f * Square((y-632)/82f));
                        if (y > hem) continue;
                        sy = 632 + (int)((y - 632) * 80 / (hem - 632));
                    }
                    else if (y > 575 && x is > 135 and < 574)
                    {
                        float blend = Square((y-575)/139f) * Math.Clamp((574-x)/62f,0,1);
                        sx += (int)((x-362) * blend * (nurse ? .24f : .07f));
                    }
                    ShapeVolume(ref sx, ref sy, c.ChestVolume, 445, 392, 156, 125);
                    if (c.HairStyle != 0 && x < 298 && y < 388)
                        sx += (int)((c.HairStyle == 1 ? -.22 : .18) * (298-x) * Math.Max(0,1-Square((y-224)/164f)));
                    if ((uint)sx >= w || (uint)sy >= w || y >= (id == Wardrobe.Police ? w : 714)) continue;
                    if ((nurse && !c.Clinic || id is Wardrobe.Stewardess or Wardrobe.Waitress) && style == 2 && sy > 643 && sx > 185 &&
                        (sx < 421 && sy > 651 + Square((sx-283)/17f) ||
                         sx > 448 && sy > 653 + Square((sx-555)/14f))) continue;
                    bool hat = nurse ? sy < 83 - (sx-315)*.24f && sx > 251 && sx < 420 && sy < 82 :
                        sy < 46 || sy < 99 && sx is > 293 and < 356 && sx < 392-sy;
                    if (nurse && c.Clinic) hat = sy < 84 && sx < 343 && sy < 44 + (340-sx)*.36f;
                    if (id == Wardrobe.Cyber) hat = false;
                    if (id == Wardrobe.Waitress) hat = sy < 132 && sx < 396 && sy < 44 + Square((sx-325)/11f);
                    if (id == Wardrobe.Stewardess)
                        hat = sx is > 200 and < 378 && sy < (c.Burgundy ? 50 : 57) + Square((sx-333)/18f) && sy < 94;
                    if (id == Wardrobe.Police)
                    {
                        hat = sx >= 221 && sy < 118 && (sy < 74 + (275-sx)*.74f || sx > 373 || sy < 75 - (sx-301)*.35f);
                        if (!c.Hat && hat)
                        {
                            if (Square((sx-305)/86f) + Square((sy-114)/94f) > 1) continue;
                            int hx = 158 + (sx-215)*53/180;
                            int hy = 80 + sy;
                            dst[y*w+x] = HairShade(src[hy*w+hx], 1, c);
                            continue;
                        }
                    }
                    if (id == Wardrobe.Pirate)
                    {
                        hat = sy < 99 + Math.Max(0, 340-sx)*.35f + Math.Max(0,sx-397)*.45f && sy < 142;
                        if (!c.Hat && hat)
                        {
                            if (Square((sx-329)/100f) + Square((sy-134)/102f) > 1) continue;
                            int hx = 221 + (sx-229)*65/200;
                            int hy = 164 + (int)(.39f*sy + Square((sx-325)/23f));
                            dst[y*w+x] = HairShade(src[hy*w+hx], 4, c);
                            continue;
                        }
                    }
                    if (!c.Hat && hat)
                    {
                        if (sy < 38 + Square((sx-356)/16f)) continue;
                        sy = 166 - sy;
                        sx = 301 + (sx-356)/2;
                    }
                    int px = src[sy*w+sx];
                    if ((px >>> 24) < (id == Wardrobe.Stewardess && !c.Burgundy ? 218 : 138)) continue;
                    float r = px >> 16 & 255, g = px >> 8 & 255, b = px & 255;
                    float light = (r + g + b) / 3;
                    bool skin = r > g*1.11f && g > b*1.025f && g > r*.41f;
                    // Helle Hautreflexe verlieren ihre Eigenfarbe. Die Umgebung
                    // trennt sie von weißen Stoffflächen und glänzenden Nähten.
                    if (!skin && light > 202 && sy is > 240 and < 650 && sx is > 15 and < 708)
                    {
                        static bool Warm(int sample) =>
                            (sample >> 16 & 255) > (sample >> 8 & 255) * 1.12f &&
                            (sample >> 8 & 255) > (sample & 255) * 1.05f;
                        int k = sy*w+sx;
                        if (Warm(src[k-14]) && Warm(src[k+14]) && Warm(src[k-14*w]) && Warm(src[k+14*w]))
                        {
                            dst[y*w+x] = px;
                            continue;
                        }
                    }
                    bool hair = !c.Hat && hat || sy < 263 && (sx < 318 || sx > 447 || sy < 74 || sx < 371 && (nurse ? b > g : !skin)) ||
                        sx < 330 && sy > 250 && (nurse ? b > g && r-b > 13 && r-g < 106 && (sx < 230 || sy > 437) : light > 87 && b < r);
                    if (nurse && c.BlueNurse && !hat)
                        hair = sy < 260 && (sx < 290 || sx > 431 || sy < 67 || sx < 320 && g > 139) ||
                            sx < 310 && sy >= 260 && r > b && g > r*.59f && (sx < 130 || sy > 420);
                    if (id == Wardrobe.Waitress || nurse && c.Clinic)
                        hair = !hat && !skin && (sy < 230 && (sx < 296 || sx > 392 || sy < 96) ||
                            id == Wardrobe.Waitress && sx < 290 && b > r && r > g && sy > 200);
                    if (id == Wardrobe.Stewardess)
                        hair = !hat && (sy < 260 && (sx < 258 || sx > 401 || sy < 72 || sx < 313 && sy < 163) ||
                            sx < 273 && sy < 570 && (c.Burgundy ? b > g && r < 100 : r > b && g > r*.59f && (sx < 154 || sy > 443)));
                    if (id == Wardrobe.Police)
                    {
                        // Der Bikinibund steigt seitlich an. Nur die fest gezeichneten Beine ausblenden.
                        int hem = c.Bikini ? 642 - (int)(6 * Math.Min(1, Square((sx - 370) / 140f)))
                            : c.OutfitStyle == 5 && !c.TwoPiece ? 665 : 608;
                        if (sy > hem && r > b * 1.18f && r > g * 1.08f) continue;
                        hair = !hat && sy < 279 && sx < 273 && !skin && r >= b*.84f;
                        if (r > b*1.6f && g > b*1.35f && g > r*.68f && (hat || sy is > 260 and < 324 && sx > 365 || sy > 575 && sx > 345))
                        {
                            dst[y*w+x] = px;
                            continue;
                        }
                    }
                    if (id == Wardrobe.Pirate)
                    {
                        hair = !hat && ((sy < 264 && (sx < 296 || sx > 414 || sx+sy < 443)) ||
                            (sy < 550 && sx < 292 && r > g*1.36f && g < 121 && b < 86));
                        // Goldverzierungen an Schulter, Handschuhen und Gürtel erhalten.
                        if (!hair && !hat && sy > 240 && sx < 615 && r > g*1.11f && g > b*1.31f)
                        {
                            dst[y*w+x] = px;
                            continue;
                        }
                    }
                    if (id == Wardrobe.Cyber)
                    {
                        if (sy > (style == 2 ? 651 : 685) && skin && r-b > 32 && r-g > 24) continue;
                        if (style == 2 && sy > 684 && sy > 713 - Square((sx-365)/20f)) continue;
                        hair = sy < 368 && (sx < 289 || sy < 67 || sx < 340 && sy < 238);
                    }
                    if (hat && c.Hat)
                    {
                        if (c.HatMode > 0) Dye(c.HatMode,c.HatColor,light/(nurse ? 220 : 62),x,y,ref r,ref g,ref b);
                    }
                    else if (hair)
                    {
                        dst[y*w+x] = HairShade(px, OutfitTone(id,c), c);
                        continue;
                    }
                    else if (skin)
                    {
                        if (c.Skin > 0) { r = tone.R * light/176; g = tone.G * light/176; b = tone.B * light/176; }
                    }
                    else if (sy > 236)
                    {
                        if (c.ClothMode > 0) Dye(c.ClothMode,c.ClothColor,light/(nurse && !c.Clinic ? 226 : 80),x,y,ref r,ref g,ref b);
                        if (c.Fabric == 1) { r *= .8f; g *= .8f; b *= .8f; }
                        Material(c.Fabric,src,w,sx,sy,ref r,ref g,ref b);
                        Sheer(px, c, ref r, ref g, ref b);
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
            if (c.TwoPiece && id >= 2 && id != Wardrobe.Police && id != Wardrobe.Cyber) DrawMidriff(image, id, c);
            if (c.Portrait == 0 && c.Face == 0 && c.Eyes == 0 && c.Makeup == 0 && c.Necklace == 0 && !c.Earrings && !c.Bracelet &&
                c.Waist == 100 && c.Hips == 100 && c.Shoulders == 100 && c.Arms == 100) return;
            Landmarks p = id switch
            {
                Wardrobe.Nurse when c.Clinic => new(348,126,24,336,271,550,680,568,583),
                Wardrobe.Cyber => new(421,95,24,361,250,529,666,640,543),
                Wardrobe.Police => new(350,104,25,306,275,540,675,647,536),
                Wardrobe.Pirate => new(387,142,22,355,285,537,676,640,556),
                Wardrobe.Waitress => new(378,151,23,354,285,565,686,590,570),
                Wardrobe.Stewardess => new(c.Burgundy ? 376 : 361,130,23,346,271,572,680,573,581),
                Wardrobe.Nurse when c.BlueNurse => new(391,128,22,360,264,545,685,585,552),
                Wardrobe.Nurse => new(406,124,23,377,266,551,685,589,555),
                Wardrobe.Cat => new(410,136,23,381,280,550,680,600,632),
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
                    if (id >= Wardrobe.Nurse)
                    {
                        // Die seitliche Ansicht behält Maskenrand und Profil.
                        float eye = Square((Math.Abs(dx)-.87f)/.72f)+Square(dy/.39f);
                        float mouth = Square((dx-.55f)/.85f)+Square((dy-2)/.52f);
                        alpha *= Math.Clamp((1-Math.Min(eye,mouth))*2,0,1);
                        if (alpha == 0) continue;
                        if (mouth < 1) dx -= .55f;
                    }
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
                            float lips=Math.Clamp(1-Square((dx-(id >= Wardrobe.Nurse ? .55f : 0))/.93f)-Square((dy-1.98f)/.36f),0,1);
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
